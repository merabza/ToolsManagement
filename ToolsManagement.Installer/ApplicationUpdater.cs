using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.FileManagersMain;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;
using WebAgentContracts.WebAgentProjectsApiContracts.V1.Responses;

namespace ToolsManagement.Installer;

public sealed class ApplicationUpdater : ApplicationUpdaterBase
{
    private readonly string _appName;
    private readonly ApplicationUpdaterParameters _applicationUpdaterParameters;
    private readonly InstallerBase _installer;
    private readonly ILogger _logger;

    private ApplicationUpdater(string appName, ILogger logger,
        ApplicationUpdaterParameters applicationUpdaterParameters, InstallerBase serviceInstaller, bool useConsole,
        IMessagesDataManager? messagesDataManager, string? userName) : base(logger, useConsole, messagesDataManager,
        userName)
    {
        _appName = appName;
        _logger = logger;
        _applicationUpdaterParameters = applicationUpdaterParameters;
        _installer = serviceInstaller;
    }

    public static async ValueTask<Result<ApplicationUpdater>> Create(string appName, ILogger logger, bool useConsole,
        string programArchiveDateMask, string programArchiveExtension, string parametersFileDateMask,
        string parametersFileExtension, FileStorageData fileStorageForUpload, string? installerWorkFolder,
        string? filesUserName, string? filesUsersGroupName, string? serviceUserName, string? downloadTempExtension,
        string? installFolder, string? dotnetRunner, IMessagesDataManager? messagesDataManager, string? userName,
        Func<string, bool>? confirmEnableDisabledService, CancellationToken cancellationToken = default)
    {
        InstallerBase? serviceInstaller = await InstallerFactory.CreateInstaller(logger, useConsole, dotnetRunner,
            messagesDataManager, userName, cancellationToken);

        if (serviceInstaller == null)
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "Installer was Not Created", cancellationToken);
            }

            logger.LogError("Installer was Not Created");
            return ApplicationUpdaterErrors.InstallerWasNotCreated;
        }

        serviceInstaller.ConfirmEnableDisabledService = confirmEnableDisabledService;

        if (string.IsNullOrWhiteSpace(installerWorkFolder))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "installerWorkFolder is empty", cancellationToken);
            }

            logger.LogError("installerWorkFolder is empty");
            return ApplicationUpdaterErrors.InstallerWorkFolderIsEmpty;
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "filesUserName is empty", cancellationToken);
            }

            logger.LogError("filesUserName is empty");
            return ApplicationUpdaterErrors.FilesUserNameIsEmpty;
        }

        if (string.IsNullOrWhiteSpace(filesUsersGroupName))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "filesUsersGroupName is empty", cancellationToken);
            }

            logger.LogError("filesUsersGroupName is empty");
            return ApplicationUpdaterErrors.FilesUsersGroupNameIsEmpty;
        }

        if (string.IsNullOrWhiteSpace(serviceUserName))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "serviceUserName is empty", cancellationToken);
            }

            logger.LogError("serviceUserName is empty");
            return ApplicationUpdaterErrors.ServiceUserNameIsEmpty;
        }

        if (string.IsNullOrWhiteSpace(downloadTempExtension))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "downloadTempExtension is empty", cancellationToken);
            }

            logger.LogError("downloadTempExtension is empty");
            return ApplicationUpdaterErrors.DownloadTempExtensionIsEmpty;
        }

        if (string.IsNullOrWhiteSpace(installFolder))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "installFolder is empty", cancellationToken);
            }

            logger.LogError("installFolder is empty");
            return ApplicationUpdaterErrors.InstallFolderIsEmpty;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && string.IsNullOrWhiteSpace(dotnetRunner))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName,
                    "dotnetRunner is empty. This parameter required for this OS", cancellationToken);
            }

            logger.LogError("dotnetRunner is empty. This parameter required for this OS");
            return ApplicationUpdaterErrors.DotnetRunnerIsEmpty;
        }

        var applicationUpdaterParameters = new ApplicationUpdaterParameters(programArchiveExtension,
            fileStorageForUpload, parametersFileDateMask, parametersFileExtension, filesUserName, filesUsersGroupName,
            programArchiveDateMask, serviceUserName, downloadTempExtension, installerWorkFolder, installFolder);

        return new ApplicationUpdater(appName, logger, applicationUpdaterParameters, serviceInstaller, useConsole,
            messagesDataManager, userName);
    }

    public async Task<Result<ProgramInstallResult>> UpdateProgram(string projectName, string environmentName,
        string? spaEnvMode,
        bool forceInstall, CancellationToken cancellationToken = default)
    {
        await LogInfoAndSendMessage(
            "starting UpdateProgramWithParameters with parameters: projectName={0}, environmentName={1}, forceInstall={2}",
            projectName, environmentName, forceInstall, cancellationToken);

        if (projectName == _appName)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.CannotUpdateSelf, cancellationToken);
        }

        Result<string> downloadResult = await DownloadLatestArchive(projectName, spaEnvMode, cancellationToken);
        if (downloadResult.IsFailure)
        {
            return downloadResult.Error;
        }

        string archiveFileName = downloadResult.Value;

        string? installedVersion = forceInstall
            ? null
            : await GetAlreadyInstalledVersion(archiveFileName, projectName, environmentName, cancellationToken);
        if (installedVersion is not null)
        {
            return new ProgramInstallResult(installedVersion, true);
        }

        Result<string> installResult = await _installer.RunUpdateApplication(archiveFileName, projectName,
            environmentName, _applicationUpdaterParameters.FilesUserName,
            _applicationUpdaterParameters.FilesUsersGroupName, _applicationUpdaterParameters.InstallerWorkFolder,
            _applicationUpdaterParameters.InstallFolder, cancellationToken);
        return await InstalledResult(installResult, projectName, spaEnvMode, archiveFileName, cancellationToken);
    }

    public async Task<Result<ProgramInstallResult>> UpdateServiceWithParameters(string projectName,
        string environmentName,
        string serviceUserName, string? appSettingsFileName, string? serviceDescriptionSignature,
        string? projectDescription, IReadOnlyCollection<int> portsToOpen, string? spaEnvMode, bool forceInstall,
        CancellationToken cancellationToken = default)
    {
        await LogInfoAndSendMessage(
            "starting UpdateProgramWithParameters with parameters: projectName={0}, environmentName={1}, serviceUserName={2}, forceInstall={3}",
            projectName, environmentName, serviceUserName, forceInstall, cancellationToken);

        if (projectName == _appName)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.CannotUpdateSelf, cancellationToken);
        }

        Result<string> downloadResult = await DownloadLatestArchive(projectName, spaEnvMode, cancellationToken);
        if (downloadResult.IsFailure)
        {
            return downloadResult.Error;
        }

        string archiveFileName = downloadResult.Value;

        FileNameAndTextContent? appSettingsFile = null;
        string? appSettingsFileBody = null;

        if (!string.IsNullOrWhiteSpace(appSettingsFileName))
        {
            //მოვქაჩოთ ბოლო პარამეტრების ფაილი
            appSettingsFileBody = await GetParametersFileBody(projectName, environmentName,
                _applicationUpdaterParameters.ProgramExchangeFileStorage,
                _applicationUpdaterParameters.ParametersFileDateMask,
                _applicationUpdaterParameters.ParametersFileExtension, cancellationToken);
            if (appSettingsFileBody is null)
            {
                return await LogErrorAndSendMessageFromError(
                    InstallerErrors.CannotUpdateProject(projectName, environmentName), cancellationToken);
            }

            appSettingsFile = new FileNameAndTextContent(appSettingsFileName, appSettingsFileBody);
        }

        string? installedVersion = forceInstall
            ? null
            : await GetAlreadyInstalledVersion(archiveFileName, projectName, environmentName, cancellationToken);
        if (installedVersion is not null)
        {
            //პროგრამა უკვე ბოლო ვერსიაზეა, მაგრამ პარამეტრები შეიძლება შეიცვალა: ისინი განახლდება (RunUpdateSettings
            //თვითონ ადარებს ვერსიებს და ბოლო ვერსიას აღარ აყენებს)
            if (!string.IsNullOrWhiteSpace(appSettingsFileName) && appSettingsFileBody is not null)
            {
                Result updateSettingsResult = await _installer.RunUpdateSettings(projectName, environmentName,
                    appSettingsFileName, appSettingsFileBody, _applicationUpdaterParameters.FilesUserName,
                    _applicationUpdaterParameters.FilesUsersGroupName, _applicationUpdaterParameters.InstallFolder,
                    cancellationToken);
                if (updateSettingsResult.IsFailure)
                {
                    return updateSettingsResult.Error;
                }
            }

            return new ProgramInstallResult(installedVersion, true);
        }

        string resolvedServiceUserName = ResolveServiceUserName(serviceUserName);

        Result<string> installResult = await _installer.RunUpdateService(archiveFileName, projectName,
            environmentName, appSettingsFile, resolvedServiceUserName, _applicationUpdaterParameters.FilesUserName,
            _applicationUpdaterParameters.FilesUsersGroupName, _applicationUpdaterParameters.InstallerWorkFolder,
            _applicationUpdaterParameters.InstallFolder, serviceDescriptionSignature, projectDescription, portsToOpen,
            cancellationToken);
        return await InstalledResult(installResult, projectName, spaEnvMode, archiveFileName, cancellationToken);
    }

    //წარმატებული ინსტალაციის შემდეგ სამუშაო ფოლდერში მხოლოდ დაინსტალირებული არქივი რჩება
    private async Task<Result<ProgramInstallResult>> InstalledResult(Result<string> installResult,
        string projectName, string? spaEnvMode, string archiveFileName, CancellationToken cancellationToken)
    {
        if (installResult.IsFailure)
        {
            return installResult.Error;
        }

        await RemoveOlderLocalArchives(projectName, spaEnvMode, archiveFileName, cancellationToken);
        return new ProgramInstallResult(installResult.Value, false);
    }

    //გაცვლის ფაილსაცავში {ProjectName}-{Runtime}-[{SpaEnvMode}-] სახელით არსებული საინსტალაციო არქივებიდან ყველაზე
    //ახლის მოქაჩვა სამუშაო ფოლდერში; თუ ფაილი უკვე მოქაჩულია, მეორედ აღარ იქაჩება. ბრუნდება არქივის სახელი
    private async Task<Result<string>> DownloadLatestArchive(string projectName, string? spaEnvMode,
        CancellationToken cancellationToken)
    {
        FileManager? exchangeFileManager = FileManagersFactory.CreateFileManager(UseConsole, _logger,
            _applicationUpdaterParameters.InstallerWorkFolder,
            _applicationUpdaterParameters.ProgramExchangeFileStorage);

        if (exchangeFileManager is null)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ExchangeFileManagerIsNull, cancellationToken);
        }

        string prefix = ProgramArchiveName.GetPrefix(projectName, _installer.Runtime, spaEnvMode);
        string dateMask = _applicationUpdaterParameters.ProgramArchiveDateMask;
        string suffix = _applicationUpdaterParameters.ProgramArchiveExtension;

        await LogInfoAndSendMessage("Archive file parameters: prefix={0}, dateMask={1}, suffix={2}", prefix,
            dateMask, suffix, cancellationToken);

        BuFileInfo? lastFileInfo = exchangeFileManager.GetLastFileInfo(prefix, dateMask, suffix);
        if (lastFileInfo == null)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ProjectArchiveFilesNotFoundOnExchangeStorage,
                cancellationToken);
        }

        string localArchiveFileName =
            Path.Combine(_applicationUpdaterParameters.InstallerWorkFolder, lastFileInfo.FileName);
        //თუ ფაილი უკვე მოქაჩულია, მეორედ მისი მოქაჩვა საჭირო არ არის
        if (File.Exists(localArchiveFileName))
        {
            await LogInfoAndSendMessage("Archive {0} is already downloaded", lastFileInfo.FileName,
                cancellationToken);
            return lastFileInfo.FileName;
        }

        //მოვქაჩოთ არჩეული საინსტალაციო არქივი
        if (!exchangeFileManager.DownloadFile(lastFileInfo.FileName,
                _applicationUpdaterParameters.DownloadTempExtension))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ProjectArchiveFileWasNotDownloaded,
                cancellationToken);
        }

        return lastFileInfo.FileName;
    }

    //არქივის ვერსია, თუ ზუსტად ეს ვერსია უკვე დაინსტალირებულია; სხვა შემთხვევაში (განსხვავებული ვერსია, არ არის
    //დაინსტალირებული, ვერსია ვერ წაიკითხა) null და ინსტალაცია გრძელდება
    private async Task<string?> GetAlreadyInstalledVersion(string archiveFileName, string projectName,
        string environmentName, CancellationToken cancellationToken)
    {
        string? archiveVersion = ProgramVersionReader.ReadFromArchive(
            Path.Combine(_applicationUpdaterParameters.InstallerWorkFolder, archiveFileName), projectName,
            _applicationUpdaterParameters.InstallerWorkFolder);
        string? installedVersion = ProgramVersionReader.ReadInstalled(_applicationUpdaterParameters.InstallFolder,
            projectName, environmentName);

        await LogInfoAndSendMessage("Archive version is {0}, installed version is {1}", archiveVersion ?? "unknown",
            installedVersion ?? "none", cancellationToken);

        if (archiveVersion is null || !string.Equals(archiveVersion, installedVersion, StringComparison.Ordinal))
        {
            return null;
        }

        await LogWarningAndSendMessage("Version {0} is already installed, the installation is skipped",
            archiveVersion, cancellationToken);
        return archiveVersion;
    }

    //დაინსტალირებული არქივი სამუშაო ფოლდერში რჩება, რომ შემდეგ განახლებაზე მეორედ აღარ მოიქაჩოს; იმავე პროექტის
    //წინა არქივები იშლება
    private async Task RemoveOlderLocalArchives(string projectName, string? spaEnvMode, string keepFileName,
        CancellationToken cancellationToken)
    {
        string prefix = ProgramArchiveName.GetPrefix(projectName, _installer.Runtime, spaEnvMode);
        FileManager? workFileManager = FileManagersFactory.CreateFileManager(UseConsole, _logger,
            _applicationUpdaterParameters.InstallerWorkFolder);
        if (workFileManager is null)
        {
            return;
        }

        foreach (BuFileInfo file in workFileManager.GetFilesByMask(prefix,
                     _applicationUpdaterParameters.ProgramArchiveDateMask,
                     _applicationUpdaterParameters.ProgramArchiveExtension))
        {
            if (string.Equals(file.FileName, keepFileName, StringComparison.Ordinal))
            {
                continue;
            }

            await LogInfoAndSendMessage("Deleting old archive {0}...", file.FileName, cancellationToken);
            File.Delete(Path.Combine(_applicationUpdaterParameters.InstallerWorkFolder, file.FileName));
        }
    }

    private string ResolveServiceUserName(string? serviceUserName)
    {
        return string.IsNullOrWhiteSpace(serviceUserName)
            ? _applicationUpdaterParameters.ServiceUserName
            : serviceUserName;
    }
}
