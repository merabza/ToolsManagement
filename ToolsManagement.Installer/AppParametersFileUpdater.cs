using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;

namespace ToolsManagement.Installer;

public sealed class AppParametersFileUpdater : ApplicationUpdaterBase
{
    private readonly string _appName;
    private readonly AppParametersFileUpdaterParameters _applicationUpdaterParameters;
    private readonly InstallerBase _serviceInstaller;

    private AppParametersFileUpdater(string appName, ILogger logger, bool useConsole,
        AppParametersFileUpdaterParameters applicationUpdaterParameters, InstallerBase serviceInstaller,
        IMessagesDataManager? messagesDataManager, string? userName) : base(logger, useConsole, messagesDataManager,
        userName)
    {
        _appName = appName;
        _applicationUpdaterParameters = applicationUpdaterParameters;
        _serviceInstaller = serviceInstaller;
    }

    public static async ValueTask<AppParametersFileUpdater?> Create(string appName, ILogger logger, bool useConsole,
        string parametersFileDateMask, string parametersFileExtension, FileStorageData fileStorageForUpload,
        string? filesUserName, string? filesUsersGroupName, string? installFolder, string? dotnetRunner,
        IMessagesDataManager? messagesDataManager, string? userName, Func<string, bool>? confirmEnableDisabledService,
        CancellationToken cancellationToken = default)
    {
        if (messagesDataManager is not null)
        {
            await messagesDataManager.SendMessage(userName, "creating AppParametersFileUpdater", cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(installFolder))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "installFolder is empty", cancellationToken);
            }

            logger.LogError("installFolder is empty");
            return null;
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "filesUserName is empty", cancellationToken);
            }

            logger.LogError("filesUserName is empty");
            return null;
        }

        if (string.IsNullOrWhiteSpace(filesUsersGroupName))
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "filesUsersGroupName is empty", cancellationToken);
            }

            logger.LogError("filesUsersGroupName is empty");
            return null;
        }

        InstallerBase? serviceInstaller = await InstallerFactory.CreateInstaller(logger, useConsole, dotnetRunner,
            messagesDataManager, userName, cancellationToken);

        if (serviceInstaller == null)
        {
            if (messagesDataManager is not null)
            {
                await messagesDataManager.SendMessage(userName, "Installer does Not Created", cancellationToken);
            }

            logger.LogError("Installer does Not Created");
            return null;
        }

        serviceInstaller.ConfirmEnableDisabledService = confirmEnableDisabledService;

        var applicationUpdaterParameters = new AppParametersFileUpdaterParameters(fileStorageForUpload,
            parametersFileDateMask, parametersFileExtension, filesUserName, filesUsersGroupName, installFolder);

        return new AppParametersFileUpdater(appName, logger, useConsole, applicationUpdaterParameters, serviceInstaller,
            messagesDataManager, userName);
    }

    public async Task<Result> UpdateParameters(string projectName, string environmentName, string appSettingsFileName,
        CancellationToken cancellationToken = default)
    {
        if (projectName == _appName)
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.CannotUpdateSelf, cancellationToken);
        }

        //მოვქაჩოთ ბოლო პარამეტრების ფაილი
        string? appSettingsFileBody = await GetParametersFileBody(projectName, environmentName,
            _applicationUpdaterParameters.ProgramExchangeFileStorage,
            _applicationUpdaterParameters.ParametersFileDateMask, _applicationUpdaterParameters.ParametersFileExtension,
            cancellationToken);
        if (appSettingsFileBody == null)
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.CannotUpdateProject(projectName, environmentName), cancellationToken);
        }

        return await _serviceInstaller.RunUpdateSettings(projectName, environmentName, appSettingsFileName,
            appSettingsFileBody, _applicationUpdaterParameters.FilesUserName,
            _applicationUpdaterParameters.FilesUsersGroupName, _applicationUpdaterParameters.InstallFolder,
            cancellationToken);
    }
}
