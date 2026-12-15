using System;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.FileManagersMain;
using ToolsManagement.Installer.Errors;

namespace ToolsManagement.Installer.Html;

//Update Html: გაცვლის ფაილსაცავიდან ყველაზე ახალი {hostName}-{env}-{project}-html-{date}{ext} არქივი ჩამოიტვირთება,
//სამუშაო ფოლდერში იშლება და htmlDeployFolder-ში სრული სარკით გადადის (არქივში არმყოფი ფაილები იშლება). სერვერის მიერ
//შექმნილ stats და awstats ფოლდერებს სარკე არ ეხება: არც შლის, არც გადაწერს (HtmlFolderMirror).
//Linux-ზე ახალ ფაილებს htmlDeployFolder-ის მფლობელი და ჯგუფი ენიჭებათ (მაგ. Virtualmin-ის დომენის მომხმარებელი)
public sealed partial class HtmlUpdater : MessageLogger
{
    public const string ArchiveKind = "html";
    private static readonly char[] PathSeparators = ['/', '\\'];

    private readonly string _downloadTempExtension;
    private readonly FileStorageData _exchangeFileStorage;
    private readonly string _installerWorkFolder;
    private readonly ILogger _logger;

    // ReSharper disable once ConvertToPrimaryConstructor
    public HtmlUpdater(ILogger logger, bool useConsole, FileStorageData exchangeFileStorage, string installerWorkFolder,
        string downloadTempExtension, IMessagesDataManager? messagesDataManager, string? userName) : base(logger,
        messagesDataManager, userName, useConsole)
    {
        _logger = logger;
        _exchangeFileStorage = exchangeFileStorage;
        _installerWorkFolder = installerWorkFolder;
        _downloadTempExtension = downloadTempExtension;
    }

    //არქივის სახელის დასაწყისი; SupportTools-ის Update Html იმავე წესით არქმევს ატვირთულ არქივს
    public static string GetArchivePrefix(string serverName, string environmentName, string projectName)
    {
        return $"{serverName}-{environmentName}-{projectName}-{ArchiveKind}-";
    }

    //დასაშვებია მხოლოდ არსებული, სრული (absolute) გზა, რომელიც ფაილური სისტემის ძირი არ არის და ".." არ აქვს
    public static string? CheckDeployFolder(string? htmlDeployFolder)
    {
        if (string.IsNullOrWhiteSpace(htmlDeployFolder))
        {
            return "Html deploy folder is not specified";
        }

        if (!Path.IsPathFullyQualified(htmlDeployFolder))
        {
            return $"Html deploy folder {htmlDeployFolder} is not a full path";
        }

        if (htmlDeployFolder.Split(PathSeparators).Contains(".."))
        {
            return $"Html deploy folder {htmlDeployFolder} must not contain ..";
        }

        string fullPath = Path.GetFullPath(htmlDeployFolder);
        if (Path.GetPathRoot(fullPath) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(fullPath),
                Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
        {
            return $"Html deploy folder {htmlDeployFolder} is the root of the file system";
        }

        return Directory.Exists(fullPath) ? null : $"Html deploy folder {htmlDeployFolder} does not exist";
    }

    public async ValueTask<Result> UpdateHtml(string projectName, string environmentName, string htmlDeployFolder,
        string archiveDateMask, string archiveExtension, CancellationToken cancellationToken = default)
    {
        await LogInfoAndSendMessage("starting UpdateHtml: projectName={0}, environmentName={1}, htmlDeployFolder={2}",
            projectName, environmentName, htmlDeployFolder, cancellationToken);

        string? deployFolderError = CheckDeployFolder(htmlDeployFolder);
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

        string prefix = GetArchivePrefix(Environment.MachineName, environmentName, projectName);
        BuFileInfo? lastFileInfo = exchangeFileManager.GetLastFileInfo(prefix, archiveDateMask, archiveExtension);
        if (lastFileInfo is null)
        {
            return await LogErrorAndSendMessageFromError(HtmlUpdaterErrors.HtmlArchiveNotFound(prefix),
                cancellationToken);
        }

        string archiveFileFullName = Path.Combine(checkedWorkFolder, lastFileInfo.FileName);
        if (!File.Exists(archiveFileFullName) &&
            !exchangeFileManager.DownloadFile(lastFileInfo.FileName, _downloadTempExtension))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ProjectArchiveFileWasNotDownloaded,
                cancellationToken);
        }

        string extractedFolder =
            Path.Combine(checkedWorkFolder, Path.GetFileNameWithoutExtension(lastFileInfo.FileName));
        try
        {
            if (Directory.Exists(extractedFolder))
            {
                Directory.Delete(extractedFolder, true);
            }

            //ჯერ სამუშაო ფოლდერში იშლება, რომ დაზიანებულმა არქივმა საიტი ნახევრად განახლებული არ დატოვოს
            await ZipFile.ExtractToDirectoryAsync(archiveFileFullName, extractedFolder, cancellationToken);
            await LogInfoAndSendMessage("Html files are extracted to {0}", extractedFolder, cancellationToken);

            string? owner = null;
            if (!OperatingSystem.IsWindows())
            {
                Result<string> ownerResult = GetFolderOwner(htmlDeployFolder);
                if (ownerResult.IsFailure)
                {
                    return await LogErrorAndSendMessageFromError(ownerResult.Error, cancellationToken);
                }

                owner = ownerResult.Value;
            }

            HtmlFolderMirror.Mirror(extractedFolder, htmlDeployFolder);
            await LogInfoAndSendMessage("Html files are copied to {0}", htmlDeployFolder, cancellationToken);

            if (owner is not null)
            {
                //chown -R ხის შიგნით symlink-ებს არ მიჰყვება
                Result chownResult = StShared.RunProcess(UseConsole, _logger, "chown",
                    $"-R {owner} \"{htmlDeployFolder}\"");
                if (chownResult.IsFailure)
                {
                    return await LogErrorAndSendMessageFromError(
                        InstallerErrors.FolderOwnerCanNotBeChanged(htmlDeployFolder), cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            //დაზიანებული არქივი (InvalidDataException) ან ფაილური სისტემის შეცდომა: WebAgent-მა შეცდომა უნდა
            //დააბრუნოს და არა 500
            return await LogErrorAndSendMessageFromException(ex, nameof(UpdateHtml), cancellationToken);
        }
        finally
        {
            if (Directory.Exists(extractedFolder))
            {
                Directory.Delete(extractedFolder, true);
            }

            File.Delete(archiveFileFullName);
        }

        await LogInfoAndSendMessage("Html of {0}/{1} is updated", projectName, environmentName, cancellationToken);
        return Result.Success();
    }

    //"uid:gid" რიცხვებით, რომ სახელების ამოხსნაზე არ ვიყოთ დამოკიდებული
    private Result<string> GetFolderOwner(string folder)
    {
        Result<(string, int)> result =
            StShared.RunProcessWithOutput(UseConsole, _logger, "stat", $"-c %u:%g \"{folder}\"", [], false);
        if (result.IsFailure)
        {
            return result.Error;
        }

        string owner = result.Value.Item1.Trim();
        return OwnerRegex().IsMatch(owner) ? owner : HtmlUpdaterErrors.FolderOwnerIsNotKnown(folder);
    }

    [GeneratedRegex(@"^\d+:\d+\z")]
    private static partial Regex OwnerRegex();
}
