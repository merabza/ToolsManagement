using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.FileManagersMain;
using ToolsManagement.Installer.Errors;
using WebAgentContracts.WebAgentProjectsApiContracts.V1.Responses;

namespace ToolsManagement.Installer.Html;

//Download Html-ის სერვერის მხარე: htmlDeployFolder-ის შიგთავსი zip-დება
//{hostName}-{env}-{project}-htmldownload-{date}{ext} სახელით და გაცვლის ფაილსაცავში იტვირთება.
//არქივი ფაილსაცავში რჩება; ძველებს SupportTools ჭრის SmartSchema-თი
public sealed class HtmlDownloader : MessageLogger
{
    public const string DownloadArchiveKind = "htmldownload";
    public const string LocalBackupKind = "htmllocal";

    private readonly FileStorageData _exchangeFileStorage;
    private readonly string _installerWorkFolder;
    private readonly ILogger _logger;

    // ReSharper disable once ConvertToPrimaryConstructor
    public HtmlDownloader(ILogger logger, bool useConsole, FileStorageData exchangeFileStorage,
        string installerWorkFolder, IMessagesDataManager? messagesDataManager, string? userName) : base(logger,
        messagesDataManager, userName, useConsole)
    {
        _logger = logger;
        _exchangeFileStorage = exchangeFileStorage;
        _installerWorkFolder = installerWorkFolder;
    }

    //სერვერიდან მიღებული html-ის არქივის სახელის დასაწყისი. "-html-"-ით არ იწყება, ამიტომ Update Html მას არ აიღებს
    public static string GetDownloadArchivePrefix(string serverName, string environmentName, string projectName)
    {
        return $"{serverName}-{environmentName}-{projectName}-{DownloadArchiveKind}-";
    }

    //Download Html-ის წინ ლოკალური public_html-ის სარეზერვო არქივის სახელის დასაწყისი
    public static string GetLocalBackupPrefix(string machineName, string projectName)
    {
        return $"{machineName}-{projectName}-{LocalBackupKind}-";
    }

    public async ValueTask<Result<HtmlArchiveFileParameters>> CreateAndUploadArchive(string projectName,
        string environmentName, string htmlDeployFolder, string archiveDateMask, string archiveExtension,
        string uploadTempExtension, CancellationToken cancellationToken = default)
    {
        await LogInfoAndSendMessage("starting DownloadHtml: projectName={0}, environmentName={1}, htmlDeployFolder={2}",
            projectName, environmentName, htmlDeployFolder, cancellationToken);

        string? deployFolderError = HtmlUpdater.CheckDeployFolder(htmlDeployFolder);
        if (deployFolderError is not null)
        {
            return await LogErrorAndSendMessageFromError(HtmlUpdaterErrors.WrongDeployFolder(deployFolderError),
                cancellationToken);
        }

        string? checkedWorkFolder = FileStat.CreateFolderIfNotExists(_installerWorkFolder, UseConsole);
        if (checkedWorkFolder is null)
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.InstallerWorkFolderDoesNotCreated(_installerWorkFolder), cancellationToken);
        }

        FileManager? exchangeFileManager =
            FileManagersFactory.CreateFileManager(UseConsole, _logger, checkedWorkFolder, _exchangeFileStorage);
        if (exchangeFileManager is null)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ExchangeFileManagerIsNull, cancellationToken);
        }

        string prefix = GetDownloadArchivePrefix(Environment.MachineName, environmentName, projectName);
        string archiveFileName =
            $"{prefix}{DateTime.Now.ToString(archiveDateMask, CultureInfo.InvariantCulture)}{archiveExtension}";
        string archiveFileFullName = Path.Combine(checkedWorkFolder, archiveFileName);
        try
        {
            File.Delete(archiveFileFullName);
            await ZipFile.CreateFromDirectoryAsync(htmlDeployFolder, archiveFileFullName, CompressionLevel.Optimal,
                false, cancellationToken);
            await LogInfoAndSendMessage("Html files of {0} are archived to {1}", htmlDeployFolder, archiveFileName,
                cancellationToken);

            if (!exchangeFileManager.UploadFile(archiveFileName, uploadTempExtension))
            {
                return await LogErrorAndSendMessageFromError(HtmlUpdaterErrors.HtmlArchiveNotUploaded(archiveFileName),
                    cancellationToken);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            //ფაილური სისტემის შეცდომა: WebAgent-მა შეცდომა უნდა დააბრუნოს და არა 500
            return await LogErrorAndSendMessageFromException(ex, nameof(CreateAndUploadArchive), cancellationToken);
        }
        finally
        {
            File.Delete(archiveFileFullName);
        }

        await LogInfoAndSendMessage("Html archive {0} is uploaded", archiveFileName, cancellationToken);
        return new HtmlArchiveFileParameters(archiveFileName, prefix, archiveDateMask, archiveExtension);
    }
}
