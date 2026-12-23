using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.Installer.Errors;

namespace ToolsManagement.Installer.ServiceInstaller;

public sealed class WindowsServiceInstaller : InstallerBase
{
    private readonly string? _projectDescription;
    private readonly string? _serviceDescriptionSignature;
    private readonly IWindowsServiceSystem _system;

    public WindowsServiceInstaller(bool useConsole, ILogger logger, IMessagesDataManager? messagesDataManager,
        string? userName) : this(useConsole, logger, messagesDataManager, userName,
        new WindowsServiceSystem(useConsole, logger))
    {
    }

    //ტესტები Windows-ის ოპერაციებს (SCM, firewall, რეესტრი, PowerShell) აქ ჩანაცვლებულს გადასცემენ
    // ReSharper disable once ConvertToPrimaryConstructor
    internal WindowsServiceInstaller(bool useConsole, ILogger logger, IMessagesDataManager? messagesDataManager,
        string? userName, IWindowsServiceSystem system) : base(useConsole, logger, "win-x64", messagesDataManager,
        userName)
    {
        _system = system;
        _serviceDescriptionSignature = null;
        _projectDescription = null;
    }

    //რამდენ ხანს ველოდებით სერვისის პროცესების დასრულებას ფოლდერის წაშლამდე; ტესტები მას ამოკლებენ
    internal TimeSpan ProcessExitTimeout { get; init; } = TimeSpan.FromSeconds(60);

    //Windows Defender Firewall-ის შემავალი წესი "{serviceEnvName} port {port}"; არსებული წესი თავიდან არ ემატება
    protected override async ValueTask<Result> OpenPort(string serviceEnvName, int port,
        CancellationToken cancellationToken = default)
    {
        string ruleName = $"{serviceEnvName} port {port}";

        if (_system.FirewallRuleExists(ruleName))
        {
            return Result.Success();
        }

        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FirewallRuleRequiresAdminRights(ruleName),
                cancellationToken);
        }

        return _system.AddFirewallRule(ruleName, port);
    }

    //SCM სერვისს Stopped-ად მაშინ აცხადებს, როცა პროცესი ჯერ კიდევ სრულდება და მისი ფაილები (მაგ. clrjit.dll) ჯერ
    //კიდევ დაკავებულია, ამიტომ ფოლდერის წაშლამდე დაველოდოთ {projectName}.exe-ს პროცესების დასრულებას
    protected override async ValueTask WaitForProcessesToExit(string projectName, string installFolderPath,
        CancellationToken cancellationToken = default)
    {
        List<Process> processes = InstalledFolderProcesses.Find(projectName, installFolderPath);
        try
        {
            if (processes.Count == 0)
            {
                return;
            }

            await LogInfoAndSendMessage("Waiting for {0} process(es) of {1} to exit...", processes.Count,
                projectName, cancellationToken);

            List<int> notExited =
                await InstalledFolderProcesses.WaitForExit(processes, ProcessExitTimeout, cancellationToken);
            if (notExited.Count == 0)
            {
                await LogInfoAndSendMessage("Processes of {0} exited", projectName, cancellationToken);
                return;
            }

            //წაშლა მაინც ვცადოთ: შეიძლება ეს პროცესი სხვა გარემოსი იყოს, რომლის გზის წაკითხვა ვერ მოხერხდა
            await LogWarningAndSendMessage("Processes {0} of {1} did not exit in time",
                string.Join(", ", notExited), projectName, cancellationToken);
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    protected override bool IsServiceExists(string serviceEnvName)
    {
        return _system.GetServiceStatus(serviceEnvName) is not null;
    }

    protected override bool IsServiceRunning(string serviceEnvName)
    {
        ServiceControllerStatus? status = _system.GetServiceStatus(serviceEnvName);
        return status is not null && !IsStoppedOrStopPending(status);
    }

    //გამორთულ (Disabled) სერვისს Windows არ უშვებს
    protected override bool IsServiceDisabled(string serviceEnvName)
    {
        return _system.IsServiceDisabled(serviceEnvName);
    }

    //გაშვების ტიპი ისეთივე ხდება, როგორითაც RegisterService ახალ სერვისს არეგისტრირებს
    protected override async ValueTask<Result> EnableService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "enabled"), cancellationToken);
        }

        await LogInfoAndSendMessage("Enabling the {0} service...", serviceEnvName, cancellationToken);

        return await InvokePowerShellAndCheckErrors("Set-Service",
        [
            new KeyValuePair<string, string>("Name", serviceEnvName),
            new KeyValuePair<string, string>("StartupType", "Automatic")
        ], nameof(EnableService), nameof(InstallerErrors.ServiceCanNotBeEnabled), cancellationToken);
    }

    //გაშვებულ სერვისს არ ვშლით. დაურეგისტრირებელი სერვისის წაშლას Remove-Service თვითონ უარყოფს
    protected override async ValueTask<Result> RemoveService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        ServiceControllerStatus? status = _system.GetServiceStatus(serviceEnvName);
        if (status is not null && !IsStoppedOrStopPending(status))
        {
            return InstallerErrors.ServiceIsRunningAndCanNotBeRemoved(serviceEnvName);
        }

        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "removed"), cancellationToken);
        }

        return await InvokePowerShellAndCheckErrors("Remove-Service", [new KeyValuePair<string, string>("Name",
            serviceEnvName)], nameof(RemoveService), nameof(InstallerErrors.ServiceCanNotBeRemoved), cancellationToken);
    }

    protected override async ValueTask<Result> StopService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        if (IsStoppedOrStopPending(_system.GetServiceStatus(serviceEnvName)))
        {
            return Result.Success();
        }

        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "stopped"), cancellationToken);
        }

        await LogInfoAndSendMessage("Stopping the {0} service...", serviceEnvName, cancellationToken);

        ServiceControllerStatus status = _system.StopService(serviceEnvName);

        await LogInfoAndSendMessage("The {0} service status is now set to {1}", serviceEnvName, status,
            cancellationToken);

#pragma warning disable CA1416 // Validate platform compatibility
        if (status != ServiceControllerStatus.Stopped)
#pragma warning restore CA1416 // Validate platform compatibility
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ServiceIsNotStopped(serviceEnvName),
                cancellationToken);
        }

        return Result.Success();
    }

    protected override async ValueTask<Result> StartService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        ServiceControllerStatus? currentStatus = _system.GetServiceStatus(serviceEnvName);
        if (currentStatus is not null && !IsStoppedOrStopPending(currentStatus))
        {
            return Result.Success();
        }

        if (IsServiceDisabled(serviceEnvName))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ServiceIsDisabled(serviceEnvName),
                cancellationToken);
        }

        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "started"), cancellationToken);
        }

        await LogInfoAndSendMessage("Starting the {0} service...", serviceEnvName, cancellationToken);

        ServiceControllerStatus status = _system.StartService(serviceEnvName);

        await LogInfoAndSendMessage("The {0} service status is now set to {1}", serviceEnvName, status,
            cancellationToken);

#pragma warning disable CA1416 // Validate platform compatibility
        if (status != ServiceControllerStatus.Running)
#pragma warning restore CA1416 // Validate platform compatibility
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ServiceCanNotBeStarted(serviceEnvName),
                cancellationToken);
        }

        return Result.Success();
    }

    private static bool IsStoppedOrStopPending(ServiceControllerStatus? status)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        return status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending;
#pragma warning restore CA1416 // Validate platform compatibility
    }

    //ფაილების მომხმარებელი ფაილზე წაკითხვის, ჩაწერისა და გაშვების უფლებას იღებს
    protected override async ValueTask<Result> ChangeOneFileOwner(string filePath, string? filesUserName,
        string? filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FileNameIsEmpty, cancellationToken);
        }

        if (!File.Exists(filePath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FileIsNotExists(filePath), cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            await LogWarningAndSendMessage("user name is empty. rights not changed", cancellationToken);
            return Result.Success();
        }

#pragma warning disable CA1416 // Validate platform compatibility
        WindowsServiceFilesProtection.GrantFilesUserAccessToFile(filePath, filesUserName);
#pragma warning restore CA1416 // Validate platform compatibility
        return Result.Success();
    }

    //ფაილების მომხმარებელი ფოლდერსა და მის შიგთავსზე წაკითხვის, ჩაწერისა და გაშვების უფლებას იღებს. ასე ხდება იმ
    //პროგრამის ფოლდერზე, რომელიც სერვისი არ არის; სერვისის ფოლდერი იხ. ChangeServiceFolderOwner-ში
    protected override async ValueTask<Result> ChangeFolderOwner(string folderPath, string filesUserName,
        string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderNameIsEmpty, cancellationToken);
        }

        if (!Directory.Exists(folderPath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderIsNotExists(folderPath),
                cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            await LogWarningAndSendMessage("user name is empty. rights not changed", cancellationToken);
            return Result.Success();
        }

#pragma warning disable CA1416 // Validate platform compatibility
        WindowsServiceFilesProtection.GrantFilesUserAccessToFolder(folderPath, filesUserName);
#pragma warning restore CA1416 // Validate platform compatibility
        return Result.Success();
    }

    //Windows-ის სერვისი LocalSystem-ით მუშაობს და არასდროს ფაილების მომხმარებლით. ამიტომ, Linux-ის root-ის სერვისის
    //მსგავსად, ფაილების მომხმარებელი სერვისის ფოლდერზე არაფერს იღებს: ფოლდერს მხოლოდ საინსტალაციო ფოლდერიდან
    //მემკვიდრეობით მიღებული უფლებები აქვს
    protected override async ValueTask<Result> ChangeServiceFolderOwner(string folderPath, string serviceUserName,
        string filesUserName, string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderRightsRequireAdminRights(folderPath),
                cancellationToken);
        }

        await LogInfoAndSendMessage("Service runs as LocalSystem, so files user {0} gets no rights on folder {1}",
            filesUserName, folderPath, cancellationToken);
#pragma warning disable CA1416 // Validate platform compatibility
        WindowsServiceFilesProtection.InheritRightsFromParentFolder(folderPath);
#pragma warning restore CA1416 // Validate platform compatibility
        return Result.Success();
    }

    protected override async ValueTask<Result<bool>> IsServiceRegisteredProperly(string projectName,
        string serviceEnvName, string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        string exeFilePath = Path.Combine(installFolderPath, $"{projectName}.exe");
        string mustBeDescription =
            $"{serviceEnvName} service {_serviceDescriptionSignature ?? string.Empty} {_projectDescription ?? string.Empty}";
        //დარეგისტრირებული სერვისის გამშვები ფაილი და აღწერა რეესტრიდან
        //(HKEY_LOCAL_MACHINE\System\CurrentControlSet\Services\{serviceEnvName}-ის ImagePath და Description)
        (string? imagePath, string? description) = _system.GetServiceRegistration(serviceEnvName);

        bool toReturn = imagePath is not null && imagePath == exeFilePath && description is not null &&
                        description == mustBeDescription;
        return await Task.FromResult(toReturn);
    }

    protected override async ValueTask<Result> RegisterService(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        if (!_system.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "registered"), cancellationToken);
        }

        string exeFilePath = Path.Combine(installFolderPath, $"{projectName}.exe");
        Result invokeResult = await InvokePowerShellAndCheckErrors("New-Service",
        [
            new KeyValuePair<string, string>("Name", serviceEnvName),
            new KeyValuePair<string, string>("Description",
                $"{serviceEnvName} service {_serviceDescriptionSignature ?? string.Empty} {_projectDescription ?? string.Empty}"),
            new KeyValuePair<string, string>("BinaryPathName", exeFilePath),
            new KeyValuePair<string, string>("StartupType", "Automatic")
        ], nameof(RegisterService), nameof(InstallerErrors.CannotRegisterService), cancellationToken);
        if (invokeResult.IsFailure)
        {
            return invokeResult;
        }

        if (IsServiceExists(serviceEnvName))
        {
            return Result.Success();
        }

        return await LogErrorAndSendMessageFromError(InstallerErrors.ServiceIsNotExists(serviceEnvName),
            cancellationToken);
    }

    //PowerShell-ის ბრძანების გაშვება და შეცდომების გაანალიზება.
    //ტერმინირებად (exception) და არატერმინირებად (Error ნაკადი) შეცდომებს გამოვიტანთ მომხმარებლისთვის და ვაბრუნებთ Error-ებად.
    private async ValueTask<Result> InvokePowerShellAndCheckErrors(string command,
        IReadOnlyList<KeyValuePair<string, string>> parameters, string methodName, string streamErrorCode,
        CancellationToken cancellationToken = default)
    {
        PowerShellCommandResult commandResult = await _system.RunPowerShellCommand(command, parameters);
        if (commandResult.Exception is not null)
        {
            //PowerShell-ის ტერმინირებადი შეცდომა (მაგალითად, ადმინისტრატორის უფლებების უქონლობა) — გამოვიტანოთ მისი ტექსტი მომხმარებლისთვის
            return await LogErrorAndSendMessageFromException(commandResult.Exception, methodName, cancellationToken);
        }

        //PowerShell-ის არატერმინირებადი შეცდომები გროვდება Error ნაკადში — გამოვიტანოთ ისინი მომხმარებლისთვის
        if (commandResult.Errors.Count <= 0)
        {
            return Result.Success();
        }

        var errors = new List<Error>();
        foreach (string errorRecord in commandResult.Errors)
        {
            errors.Add(await LogErrorAndSendMessageFromError(streamErrorCode, errorRecord, cancellationToken));
        }

        return errors.Count == 1 ? errors[0] : Result.CreateValidationError([.. errors]);
    }
}
