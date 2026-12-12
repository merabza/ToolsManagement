using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.Installer.Errors;

namespace ToolsManagement.Installer.ServiceInstaller;

public sealed class LinuxServiceInstaller : InstallerBase
{
    private const string NftablesConfFileName = "/etc/nftables.conf";
    private const string RootUserName = "root";
    private const string WebminTable = "webmin_profile_hosting";
    private const string WebminTcpPortsSet = "profile_hosting_tcp_ports";
    private readonly string _dotnetRunner;
    private readonly ILogger _logger;

    public LinuxServiceInstaller(bool useConsole, ILogger logger, string dotnetRunner,
        IMessagesDataManager? messagesDataManager, string? userName) : base(useConsole, logger, "linux-x64",
        messagesDataManager, userName)
    {
        _logger = logger;
        _dotnetRunner = dotnetRunner;
    }

    public LinuxServiceInstaller(bool useConsole, ILogger logger, IMessagesDataManager? messagesDataManager,
        string? userName) : base(useConsole, logger, "linux-x64", messagesDataManager, userName)
    {
        _logger = logger;
        _dotnetRunner = string.Empty;
    }

    //პორტი იხსნება firewalld-ში, თუ ის მუშაობს; თუ არა, Webmin-ის (Virtualmin-ის) nftables-ის ცხრილის tcp პორტების
    //სიმრავლეში (ამ ცხრილის input chain-ს policy drop აქვს, ამიტომ სხვა ცხრილის accept წესი პორტს ვერ ხსნის); თუ არც
    //ის არის, nftables-ის inet filter input chain-ის წესით. nftables-ის ცვლილება /etc/nftables.conf-შიც ჩაიწერება, რომ
    //გადატვირთვის შემდეგაც დარჩეს
    protected override async ValueTask<Result> OpenPort(string serviceEnvName, int port,
        CancellationToken cancellationToken = default)
    {
        //nft-ის სიმრავლისა და წესების წაკითხვაც root-ს მოითხოვს, ამიტომ შემოწმება თავშივეა
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.FirewallRuleRequiresAdminRights($"{serviceEnvName} port {port}"), cancellationToken);
        }

        //firewall-cmd --state: 0 მუშაობს, 252 არ მუშაობს
        if (IsCommandAvailable("firewall-cmd") && ExitsWithZero("firewall-cmd", "--state", [252]))
        {
            Result addPortResult =
                StShared.RunProcess(UseConsole, _logger, "firewall-cmd", $"--permanent --add-port={port}/tcp");
            return addPortResult.IsFailure
                ? addPortResult
                : StShared.RunProcess(UseConsole, _logger, "firewall-cmd", "--reload");
        }

        if (!IsCommandAvailable("nft"))
        {
            return InstallerErrors.FirewallIsNotFound;
        }

        //nft list set / get element: 1 ნიშნავს, რომ სიმრავლე ან ელემენტი არ არის
        string portElement = $"{{ {port} }}";
        if (ExitsWithZero("nft", $"list set inet {WebminTable} {WebminTcpPortsSet}", [1]))
        {
            //სიმრავლეში უკვე არსებული პორტი (შესაძლოა დიაპაზონის ნაწილი) ფაილს არ ეხება
            if (ExitsWithZero("nft", $"get element inet {WebminTable} {WebminTcpPortsSet} {portElement}", [1]))
            {
                await LogInfoAndSendMessage("Port {0} is already open in nftables set {1}", port, WebminTcpPortsSet,
                    cancellationToken);
                return Result.Success();
            }

            Result addElementResult = StShared.RunProcess(UseConsole, _logger, "nft",
                $"add element inet {WebminTable} {WebminTcpPortsSet} {portElement}");
            if (addElementResult.IsFailure)
            {
                return addElementResult;
            }

            await AddPortToWebminSetInNftablesConf(port, cancellationToken);
            return Result.Success();
        }

        string rule = $"add rule inet filter input tcp dport {port} accept";
        string conf = File.Exists(NftablesConfFileName)
            ? await File.ReadAllTextAsync(NftablesConfFileName, cancellationToken)
            : string.Empty;
        if (conf.Contains(rule, StringComparison.Ordinal))
        {
            return Result.Success();
        }

        Result addRuleResult = StShared.RunProcess(UseConsole, _logger, "nft", rule);
        if (addRuleResult.IsFailure)
        {
            return addRuleResult;
        }

        await File.AppendAllTextAsync(NftablesConfFileName, $"{rule}\n", cancellationToken);
        return Result.Success();
    }

    //პორტი /etc/nftables.conf-ში Webmin-ის სიმრავლის elements-ის სიის ბოლოს
    private async ValueTask AddPortToWebminSetInNftablesConf(int port, CancellationToken cancellationToken)
    {
        string conf = File.Exists(NftablesConfFileName)
            ? await File.ReadAllTextAsync(NftablesConfFileName, cancellationToken)
            : string.Empty;
        string? newConf = NftablesConf.AddPortToSetElements(conf, WebminTcpPortsSet, port);
        if (newConf is null)
        {
            await LogWarningAndSendMessage(
                $"Port {port} is open now, but {NftablesConfFileName} has no elements of set {WebminTcpPortsSet}: add the port there by hand",
                cancellationToken);
            return;
        }

        if (!ReferenceEquals(newConf, conf))
        {
            await File.WriteAllTextAsync(NftablesConfFileName, newConf, cancellationToken);
        }
    }

    private bool ExitsWithZero(string programFileName, string arguments, int[] allowExitCodes)
    {
        Result<(string, int)> result = StShared.RunProcessWithOutput(UseConsole, _logger, programFileName,
            arguments, allowExitCodes, false);
        return result.IsSuccess && result.Value.Item2 == 0;
    }

    private static bool IsCommandAvailable(string commandName)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        return path is not null && Array.Exists(path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
            folder => File.Exists(Path.Combine(folder, commandName)));
    }

    protected override bool IsServiceExists(string serviceEnvName)
    {
        string serviceConfigFileName = GetServiceConfigFileName(serviceEnvName);
        return File.Exists(serviceConfigFileName);
    }

    private static string GetServiceConfigFileName(string serviceEnvName)
    {
        const string systemFolderFullName = "/etc/systemd/system";
        string serviceFileName = $"{serviceEnvName}.service";
        string serviceConfigFileName = Path.Combine(systemFolderFullName, serviceFileName);
        return serviceConfigFileName;
    }

    protected override bool IsServiceRunning(string serviceEnvName)
    {
        //is-active აბრუნებს 0-ს active მდგომარეობისას, 3-ს — გაჩერებულის/არარსებულის.
        //3 დასაშვებ კოდად ითვლება, რომ გაჩერებულმა სერვისმა (ნორმალური შემთხვევა) error-ლოგი არ გამოიწვიოს.
        Result<(string, int)> result = StShared.RunProcessWithOutput(UseConsole, _logger, "systemctl",
            $"--no-ask-password --quiet is-active {serviceEnvName}", [3]);
        return result.IsSuccess && result.Value.Item2 == 0;
    }

    protected override async ValueTask<Result> RemoveService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "removed"), cancellationToken);
        }

        string serviceConfigFileName = GetServiceConfigFileName(serviceEnvName);

        Result disableProcessResult = StShared.RunProcess(UseConsole, _logger, "systemctl",
            $"--no-ask-password --no-block --quiet disable {serviceEnvName}", [1]);

        if (disableProcessResult.IsFailure)
        {
            return await Task.FromResult(Result.CreateValidationError([
                .. disableProcessResult.Error.ToErrorArray(), InstallerErrors.TheServiceWasNotRemoved
            ]));
        }

        File.Delete(serviceConfigFileName);

        return Result.Success();
    }

    protected override async ValueTask<Result> StopService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "stopped"), cancellationToken);
        }

        //--no-block განზრახ მოშორებულია: stop უნდა იყოს სინქრონული, რომ systemd დაელოდოს
        //უნიტის სრულ გაჩერებას (საჭიროების შემთხვევაში მოკვლას TimeoutStopSec-ის შემდეგ),
        //თორემ ძველი პროცესი კვლავ იკავებს TCP პორტს და განახლება ჩაიშლება.
        Result stopProcessResult = StShared.RunProcess(UseConsole, _logger, "systemctl",
            $"--no-ask-password --quiet stop {serviceEnvName}");

        if (stopProcessResult.IsFailure)
        {
            return await Task.FromResult(Result.CreateValidationError([
                .. stopProcessResult.Error.ToErrorArray(), InstallerErrors.TheServiceWasNotStopped
            ]));
        }

        return Result.Success();
    }

    //ძველი (შესაძლოა ობოლი) პროცესის PID-ის დადგენა მთავარი dll-ის გზით და მისი მოკვლა PID-ით.
    protected override async ValueTask<Result> KillProcessByPid(string serviceEnvName, string projectName,
        string installFolderPath, CancellationToken cancellationToken = default)
    {
        //გაშვებული პროცესის ამოცნობა ხდება მთავარი dll-ის სრული გზით — ეს მუშაობს მაშინაც,
        //როცა systemd-ს პროცესი აღარ აკონტროლებს (ობოლი პროცესი წინა გაუმართავი განახლებიდან).
        string mainDllFileName = Path.Combine(installFolderPath, $"{projectName}.dll");

        //pgrep -f პოულობს პროცესებს, რომელთა ბრძანების ხაზი შეიცავს ამ გზას, და აბრუნებს PID-ებს.
        //pgrep აბრუნებს 1-ს, თუ ვერცერთი პროცესი ვერ მოიძებნა — ეს ნორმალური (უშეცდომო) შემთხვევაა.
        Result<(string, int)> pgrepResult =
            StShared.RunProcessWithOutput(UseConsole, _logger, "pgrep", $"-f \"{mainDllFileName}\"", [1]);
        if (pgrepResult.IsFailure)
        {
            //pgrep ვერ შესრულდა (მაგ. დაყენებული არ არის) — გავაფრთხილოთ და გავაგრძელოთ.
            await LogWarningAndSendMessage("Cannot determine running process PID for {0}", mainDllFileName,
                cancellationToken);
            return Result.Success();
        }

        (string pgrepOutput, _) = pgrepResult.Value;

        string[] pidStrings =
            pgrepOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pidStrings.Length == 0)
        {
            await LogInfoAndSendMessage("No running process found for {0}", mainDllFileName, cancellationToken);
            return Result.Success();
        }

        //სერვისის პროცესი სხვა მომხმარებლით მუშაობს და მისი მოკვლა root-ს მოითხოვს
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "stopped"), cancellationToken);
        }

        foreach (string pidString in pidStrings)
        {
            if (!int.TryParse(pidString, CultureInfo.InvariantCulture, out int processId) || processId <= 0)
            {
                continue;
            }

            await LogInfoAndSendMessage("Killing process with PID {0} for {1}", processId, mainDllFileName,
                cancellationToken);

            //ვკლავთ კონკრეტული PID-ის მიხედვით SIGKILL-ით. თუ პროცესი უკვე აღარ არსებობს,
            //kill აბრუნებს 1-ს — ამ შემთხვევას დასაშვებად ვთვლით.
            Result killResult = StShared.RunProcess(UseConsole, _logger, "kill", $"-9 {processId}", [1]);
            if (killResult.IsFailure)
            {
                return await LogErrorAndSendMessageFromError(
                    LinuxServiceInstallerErrors.ProcessCanNotBeKilled(processId), cancellationToken);
            }
        }

        return Result.Success();
    }

    protected override async ValueTask<Result> StartService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "started"), cancellationToken);
        }

        Result startProcessResult = StShared.RunProcess(UseConsole, _logger, "systemctl",
            $"--no-ask-password --no-block --quiet start {serviceEnvName}");

        if (startProcessResult.IsFailure)
        {
            return await Task.FromResult(Result.CreateValidationError([
                .. startProcessResult.Error.ToErrorArray(), InstallerErrors.TheServiceWasNotStarted
            ]));
        }

        return Result.Success();
    }

    protected override async ValueTask<Result<bool>> IsServiceRegisteredProperly(string projectName,
        string serviceEnvName, string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        string serviceConfigFileName = GetServiceConfigFileName(serviceEnvName);

        Result<string> generateServiceFileTextResult = await GenerateServiceFileText(projectName, serviceEnvName,
            installFolderPath, serviceUserName, _dotnetRunner, serviceDescriptionSignature, projectDescription,
            cancellationToken);

        if (generateServiceFileTextResult.IsFailure)
        {
            return generateServiceFileTextResult.Error;
        }

        string serviceFileText = generateServiceFileTextResult.Value;

        string existingServiceFileText = await File.ReadAllTextAsync(serviceConfigFileName, cancellationToken);

        return serviceFileText == existingServiceFileText;
    }

    private async ValueTask<Result<string>> GenerateServiceFileText(string projectName, string serviceDescription,
        string installFolderPath, string serviceUserName, string dotnetRunner, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        Result<string> checkedDotnetRunnerResult = CheckDotnetRunner(dotnetRunner);
        if (checkedDotnetRunnerResult.IsFailure)
        {
            ValidationError error = Result.CreateValidationError([
                .. checkedDotnetRunnerResult.Error.ToErrorArray(), LinuxServiceInstallerErrors.DotnetLocationIsNotFound
            ]);

            return await LogErrorAndSendMessageFromError(error, cancellationToken);
        }

        return CreateServiceFileText(projectName, serviceDescription, installFolderPath, serviceUserName,
            checkedDotnetRunnerResult.Value, serviceDescriptionSignature, projectDescription);
    }

    //systemd unit-ის ტექსტი. თუ სერვისი root-ით არ მუშაობს, მის ლოგისა და მონაცემების ფოლდერებს (<Project>/<Env>
    //ფოლდერები /var/log-სა და /var/lib-ში) systemd ყოველ გაშვებაზე ქმნის და სერვისის მომხმარებელს გადასცემს
    //(LogsDirectory=, StateDirectory=), რადგან ამ მომხმარებელს მათი შექმნა არ შეუძლია. root-ის სერვისის unit უცვლელია:
    //root ფოლდერებს თვითონ ქმნის
    internal static string CreateServiceFileText(string projectName, string serviceEnvName, string installFolderPath,
        string serviceUserName, string dotnetRunner, string? serviceDescriptionSignature, string? projectDescription)
    {
        string mainDllFileName = Path.Combine(installFolderPath, $"{projectName}.dll");
        string syslogIdentifier = serviceEnvName.Replace(".", string.Empty);
        string dataFolders = string.Empty;
        if (LinuxServiceDataFolders.AreCreatedBySystemd(serviceUserName))
        {
            string folderName = LinuxServiceDataFolders.GetFolderName(projectName, serviceEnvName);
            dataFolders = $"""
                           LogsDirectory={folderName}
                           LogsDirectoryMode=0750
                           StateDirectory={folderName}
                           StateDirectoryMode=0700

                           """;
        }

        return $"""
                [Unit]
                Description={serviceEnvName} service {serviceDescriptionSignature ?? string.Empty} {projectDescription ?? string.Empty}

                [Service]
                WorkingDirectory={installFolderPath}
                ExecStart={dotnetRunner} {mainDllFileName}
                Restart=always
                # Restart service after 10 seconds if the dotnet service crashes:
                RestartSec=10
                KillSignal=SIGINT
                SyslogIdentifier={syslogIdentifier}
                User={serviceUserName}
                {dataFolders}Environment=ASPNETCORE_ENVIRONMENT=Production
                Environment=DOTNET_PRINT_TELEMETRY_MESSAGE=false

                [Install]
                WantedBy=multi-user.target

                """;
    }

    protected override async ValueTask<Result> RegisterService(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(
                InstallerErrors.ServiceActionRequiresAdminRights(serviceEnvName, "registered"), cancellationToken);
        }

        string serviceConfigFileName = GetServiceConfigFileName(serviceEnvName);

        Result<string> generateServiceFileTextResult = await GenerateServiceFileText(projectName, serviceEnvName,
            installFolderPath, serviceUserName, _dotnetRunner, serviceDescriptionSignature, projectDescription,
            cancellationToken);
        if (generateServiceFileTextResult.IsFailure)
        {
            return generateServiceFileTextResult.Error;
        }

        string serviceFileText = generateServiceFileTextResult.Value;

        await LogInfoAndSendMessage("Create service file {0}", serviceConfigFileName, cancellationToken);
        await File.WriteAllTextAsync(serviceConfigFileName, serviceFileText, cancellationToken);

        await LogInfoAndSendMessage("Enable service {0}", serviceEnvName, cancellationToken);
        Result processResult = StShared.RunProcess(UseConsole, _logger, "systemctl",
            $"--no-ask-password --no-block --quiet enable {serviceEnvName}");

        if (processResult.IsFailure)
        {
            return await LogErrorAndSendMessageFromError(
                LinuxServiceInstallerErrors.ServiceCanNotBeEnabled(serviceEnvName), cancellationToken);
        }

        if (IsServiceExists(serviceEnvName))
        {
            return Result.Success();
        }

        return await LogErrorAndSendMessageFromError(LinuxServiceInstallerErrors.ServiceIsNotEnabled(serviceEnvName),
            cancellationToken);
    }

    private Result<string> CheckDotnetRunner(string? dotnetRunner)
    {
        if (!string.IsNullOrWhiteSpace(dotnetRunner) && File.Exists(dotnetRunner))
        {
            return dotnetRunner;
        }

        Result<(string, int)> runProcessWithOutputResult =
            StShared.RunProcessWithOutput(UseConsole, _logger, "which", "dotnet");
        if (runProcessWithOutputResult.IsFailure)
        {
            return Result.CreateValidationError([
                .. runProcessWithOutputResult.Error.ToErrorArray(), LinuxServiceInstallerErrors.WhichDotnetError
            ]);
        }

        string newDotnetRunner = runProcessWithOutputResult.Value.Item1.Trim('\0', ' ', '\t', '\r', '\n');
        if (!string.IsNullOrWhiteSpace(newDotnetRunner) && File.Exists(newDotnetRunner))
        {
            return newDotnetRunner;
        }

        return LinuxServiceInstallerErrors.DotnetDetectError;
    }

    protected override async ValueTask<Result> ChangeOneFileOwner(string filePath, string? filesUserName,
        string? filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FileNameIsEmpty, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            await LogWarningAndSendMessage("user name is empty. owner not changed", cancellationToken);
            return Result.Success();
        }

        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FileRightsRequireAdminRights(filePath),
                cancellationToken);
        }

        if (File.Exists(filePath))
        {
            //-h: თუ ფაილი symlink-ით შეიცვალა, შეიცვლება თვითონ symlink-ის მფლობელი და არა იმ ფაილისა, რომელზეც ის მიუთითებს
            return StShared.RunProcess(UseConsole, _logger, "chown",
                $"-h {filesUserName}{(string.IsNullOrWhiteSpace(filesUsersGroupName) ? string.Empty : $":{filesUsersGroupName}")} \"{filePath}\"");
        }

        return await LogErrorAndSendMessageFromError(InstallerErrors.FileIsNotExists(filePath), cancellationToken);
    }

    //პარამეტრების ფაილი (mode 600) გადაეცემა სერვისის მომხმარებელს, ანუ იმას, ვინც systemd unit-ის User=-შია
    protected override async ValueTask<Result> ChangeSettingsFileOwnerToServiceUser(string filePath,
        string serviceUserName, CancellationToken cancellationToken = default)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FileRightsRequireAdminRights(filePath),
                cancellationToken);
        }

        await LogInfoAndSendMessage("Change owner of settings file {0} to service user {1}", filePath, serviceUserName,
            cancellationToken);
        //-h: თუ ფაილი symlink-ით შეიცვალა, შეიცვლება თვითონ symlink-ის მფლობელი და არა იმ ფაილისა, რომელზეც ის მიუთითებს
        return StShared.RunProcess(UseConsole, _logger, "chown", $"-h {serviceUserName} \"{filePath}\"");
    }

    //პარამეტრების განახლება: ფაილი (mode 600) პირდაპირ სერვისის მომხმარებელს (unit-ის User=-ს) გადაეცემა. ფაილების
    //მომხმარებელი მას მხოლოდ მაშინ იღებს, როცა სერვისიც მისით მუშაობს: სხვა (მაგ. root-ის) სერვისის ფაილი მას წამითაც არ
    //უნდა ეკუთვნოდეს, თორემ ფაილს ჩასაწერად გახსნიდა და გახსნილს დაიტოვებდა
    protected override async ValueTask<Result> ChangeUpdatedSettingsFileOwner(string filePath, string serviceEnvName,
        string? filesUserName, string? filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        string serviceConfigFileName = GetServiceConfigFileName(serviceEnvName);
        if (!File.Exists(serviceConfigFileName))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.ServiceIsNotExists(serviceEnvName),
                cancellationToken);
        }

        string serviceUserName =
            GetServiceUserName(await File.ReadAllTextAsync(serviceConfigFileName, cancellationToken));
        if (LinuxServiceFilesProtection.FilesUserOwnsServiceFiles(serviceUserName, filesUserName))
        {
            return await ChangeOneFileOwner(filePath, filesUserName, filesUsersGroupName, cancellationToken);
        }

        return await ChangeSettingsFileOwnerToServiceUser(filePath, serviceUserName, cancellationToken);
    }

    //systemd unit-ის ტექსტიდან User=-ის მნიშვნელობა; systemd-ის მსგავსად მოქმედებს ბოლო ჩანაწერი. თუ User= არ არის
    //(ან ბოლო ჩანაწერი ცარიელია), systemd სერვისს root-ით უშვებს
    internal static string GetServiceUserName(string serviceFileText)
    {
        const string userKey = "User=";
        string? userName = null;
        foreach (string line in serviceFileText.Split('\n'))
        {
            string trimmedLine = line.Trim();
            if (trimmedLine.StartsWith(userKey, StringComparison.Ordinal))
            {
                userName = trimmedLine[userKey.Length..].Trim();
            }
        }

        return string.IsNullOrWhiteSpace(userName) ? RootUserName : userName;
    }

    //სერვისის ფოლდერს ფაილების მომხმარებელი მხოლოდ მაშინ იღებს, როცა სერვისიც მისით მუშაობს. სხვა (მაგ. root-ის)
    //სერვისის ფოლდერი root-ს ეკუთვნის და მასში ჩაწერა მხოლოდ root-ს შეუძლია, რომ ფაილების მომხმარებელმა ვერ
    //ჩაანაცვლოს ის, რასაც ეს სერვისი უშვებს
    protected override async ValueTask<Result> ChangeServiceFolderOwner(string folderPath, string serviceUserName,
        string filesUserName, string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (LinuxServiceFilesProtection.FilesUserOwnsServiceFiles(serviceUserName, filesUserName))
        {
            return await ChangeFolderOwner(folderPath, filesUserName, filesUsersGroupName, cancellationToken);
        }

        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderRightsRequireAdminRights(folderPath),
                cancellationToken);
        }

        await LogInfoAndSendMessage("Service user {0} is not files user {1}, so folder {2} is given to root",
            serviceUserName, filesUserName, folderPath, cancellationToken);
        foreach ((string program, string arguments) in
                 LinuxServiceFilesProtection.GetRootOnlyFolderCommands(folderPath))
        {
            Result result = StShared.RunProcess(UseConsole, _logger, program, arguments);
            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }

    //თუ სერვისი ფაილების მომხმარებლით არ მუშაობს (მაგ. root-ით), სამუშაო ფოლდერი, პროექტის ფოლდერი და მათი ყველა
    //მშობელი უნდა იყოს ნამდვილი ფოლდერი (არა symlink), root-ს უნდა ეკუთვნოდეს და ჯგუფს და სხვებს მასში ჩაწერა არ უნდა
    //შეეძლოთ. სხვაგვარად ფაილების მომხმარებელი არქივს, გაშლილ ფაილებს ან ფოლდერს ჩაანაცვლებდა და სერვისში თავის კოდს
    //ჩადებდა. ინსტალერი ამ ფოლდერებს თვითონ არ ასწორებს: სამუშაო ფოლდერი და /var/dotnet კონფიგურაციის ნაწილია
    protected override async ValueTask<Result> CheckServiceFoldersAreProtected(string installWorkFolder,
        string projectInstallFolder, string serviceUserName, string filesUserName,
        CancellationToken cancellationToken = default)
    {
        if (LinuxServiceFilesProtection.FilesUserOwnsServiceFiles(serviceUserName, filesUserName))
        {
            return Result.Success();
        }

        List<string> folders = LinuxServiceFilesProtection.GetFolderAndParents(installWorkFolder)
            .Union(LinuxServiceFilesProtection.GetFolderAndParents(projectInstallFolder), StringComparer.Ordinal)
            .ToList();
        Result<(string, int)> statResult = StShared.RunProcessWithOutput(UseConsole, _logger, "stat",
            LinuxServiceFilesProtection.GetStatArguments(folders));
        if (statResult.IsFailure)
        {
            Error error = await LogErrorAndSendMessageFromError(LinuxServiceInstallerErrors.FoldersCanNotBeChecked,
                cancellationToken);
            return Result.CreateValidationError([.. statResult.Error.ToErrorArray(), error]);
        }

        string? unprotectedFolder = LinuxServiceFilesProtection.FindUnprotectedFolder(folders, statResult.Value.Item1);
        if (unprotectedFolder is not null)
        {
            return await LogErrorAndSendMessageFromError(
                LinuxServiceInstallerErrors.FolderIsNotProtected(unprotectedFolder), cancellationToken);
        }

        await LogInfoAndSendMessage("Only root can change the folders of service user {0}", serviceUserName,
            cancellationToken);
        return Result.Success();
    }

    //LogsDirectory=-სა და StateDirectory=-ს systemd root-ით ასრულებს: <Env> ფოლდერის ადგილას მდგარ symlink-ს მიჰყვება და
    //მის სამიზნეს რეკურსიულად სერვისის მომხმარებელს გადასცემს. ამიტომ, თუ ამ ფოლდერებს systemd ქმნის, მათი მშობლები
    //(/var/log/<Project>, /var/lib/<Project>) ნამდვილი ფოლდერები უნდა იყოს, root-ს უნდა ეკუთვნოდეს და ჯგუფსა და სხვებს მათში
    //ჩაწერა არ უნდა შეეძლოთ. სხვაგვარად სერვისის მომხმარებელი <Env>-ს symlink-ით ჩაანაცვლებდა და root-ის ნებისმიერ ფოლდერს
    //დაისაკუთრებდა. მათში შესვლა სხვებსაც უნდა შეეძლოთ, თორემ სერვისი თავის ფოლდერს ვერ მიწვდება. არარსებულ მშობელს
    //systemd თვითონ ქმნის 755 root:root-ით. ნამდვილ ფოლდერს, რომელიც ამ პირობებს არ აკმაყოფილებს (მაგ. ძველი ინსტალაციის
    //merab-ის ფოლდერი), ინსტალერი თვითონ ასწორებს (იხ. GiveDataFolderParentToRoot). symlink-ს ან ფაილს არ ეხება: ის
    //შემთხვევით არ ჩნდება, ამიტომ ინსტალაცია ჩერდება
    protected override async ValueTask<Result> CheckServiceDataFoldersParentsAreProtected(string projectName,
        string environmentName, string serviceUserName, CancellationToken cancellationToken = default)
    {
        if (!LinuxServiceDataFolders.AreCreatedBySystemd(serviceUserName))
        {
            return Result.Success();
        }

        List<string> folders = LinuxServiceDataFolders.GetParentFolders(projectName)
            .Where(folder => Directory.Exists(folder) || File.Exists(folder)).ToList();
        foreach (string folder in folders)
        {
            Result<string> statLineResult = await GetDataFolderParentStatLine(folder, cancellationToken);
            if (statLineResult.IsFailure)
            {
                return statLineResult.Error;
            }

            string statLine = statLineResult.Value;
            string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine, true);
            if (reason is null)
            {
                continue;
            }

            if (!LinuxServiceFilesProtection.IsRealFolder(statLine))
            {
                return await LogErrorAndSendMessageFromError(
                    LinuxServiceInstallerErrors.DataFolderParentIsNotProtected($"{folder} {reason}"),
                    cancellationToken);
            }

            Result giveResult = await GiveDataFolderParentToRoot(folder, environmentName, reason, cancellationToken);
            if (giveResult.IsFailure)
            {
                return giveResult;
            }
        }

        return Result.Success();
    }

    private async ValueTask<Result<string>> GetDataFolderParentStatLine(string folder,
        CancellationToken cancellationToken)
    {
        Result<(string, int)> statResult = StShared.RunProcessWithOutput(UseConsole, _logger, "stat",
            LinuxServiceFilesProtection.GetStatArguments([folder]));
        if (statResult.IsSuccess)
        {
            return statResult.Value.Item1.Trim();
        }

        Error error = await LogErrorAndSendMessageFromError(
            LinuxServiceInstallerErrors.DataFoldersParentsCanNotBeChecked, cancellationToken);
        return Result.CreateValidationError([.. statResult.Error.ToErrorArray(), error]);
    }

    //მშობელი ფოლდერი root:root 755 ხდება, როგორსაც systemd ქმნის. ამის შემდეგ მასში სერვისის მომხმარებელი ვეღარაფერს
    //ცვლის, ხოლო თვითონ ფოლდერს ვერ ჩაანაცვლებს, რადგან /var/log და /var/lib root-ს ეკუთვნის. მანამდე კი მას <Env>-ის
    //ადგილას symlink-ის ჩადება შეეძლო, ამიტომ ასეთი ჩანაწერი (ან ფაილი) იშლება და <Env>-ს systemd ხელახლა ქმნის.
    //ნამდვილ <Env> ფოლდერს და ძველ ლოგებს არ ვეხებით. ბოლოს მშობელი თავიდან მოწმდება
    private async ValueTask<Result> GiveDataFolderParentToRoot(string folder, string environmentName, string reason,
        CancellationToken cancellationToken)
    {
        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderRightsRequireAdminRights(folder),
                cancellationToken);
        }

        await LogInfoAndSendMessage("{0} {1}, so it is given to root (root:root 755)", folder, reason,
            cancellationToken);
        foreach ((string program, string arguments) in LinuxServiceDataFolders.GetRootOnlyParentFolderCommands(folder))
        {
            if (StShared.RunProcess(UseConsole, _logger, program, arguments).IsFailure)
            {
                return await LogErrorAndSendMessageFromError(
                    LinuxServiceInstallerErrors.DataFolderParentCanNotBeProtected(folder), cancellationToken);
            }
        }

        var enumerationOptions = new EnumerationOptions
        {
            MatchCasing = MatchCasing.CaseSensitive,
            MatchType = MatchType.Simple,
            RecurseSubdirectories = false,
            AttributesToSkip = 0
        };
        FileSystemInfo? envEntry = new DirectoryInfo(folder)
            .EnumerateFileSystemInfos(environmentName, enumerationOptions)
            .FirstOrDefault(entry => entry.Name == environmentName);
        if (envEntry is not null && LinuxServiceDataFolders.MustBeRemoved(envEntry.Attributes))
        {
            string envFolder = LinuxServiceDataFolders.GetEnvFolder(folder, environmentName);
            await LogInfoAndSendMessage("{0} is not a real folder, so it is removed", envFolder, cancellationToken);
            (string program, string arguments) = LinuxServiceDataFolders.GetRemoveEntryCommand(envFolder);
            if (StShared.RunProcess(UseConsole, _logger, program, arguments).IsFailure)
            {
                return await LogErrorAndSendMessageFromError(
                    LinuxServiceInstallerErrors.DataFolderParentCanNotBeProtected(folder), cancellationToken);
            }
        }

        Result<string> statLineResult = await GetDataFolderParentStatLine(folder, cancellationToken);
        if (statLineResult.IsFailure)
        {
            return statLineResult.Error;
        }

        string? reasonAfter = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLineResult.Value, true);
        if (reasonAfter is null)
        {
            return Result.Success();
        }

        return await LogErrorAndSendMessageFromError(
            LinuxServiceInstallerErrors.DataFolderParentIsNotProtected($"{folder} {reasonAfter}"), cancellationToken);
    }

    //ძველი ფოლდერი შეიძლება ფაილების მომხმარებელს (merab) ეკუთვნოდეს, ინსტალერი კი root-ით მუშაობს. Directory.Delete
    //ქვეფოლდერში გზით შედის, ამიტომ ამ მომხმარებელს შეუძლია წაშლის დროს ქვეფოლდერი symlink-ით ჩაანაცვლოს და root-ს
    //სხვა ფოლდერის (მაგ. /etc) შიგთავსი წააშლევინოს. GNU rm ჩანაცვლებულ symlink-ს არ მიჰყვება (იხ. GetDeleteFolderCommand)
    protected override void DeleteFolderRecursively(string folderPath)
    {
        (string program, string arguments) = LinuxServiceFilesProtection.GetDeleteFolderCommand(folderPath);
        Result result = StShared.RunProcess(UseConsole, _logger, program, arguments);
        if (result.IsFailure)
        {
            throw new IOException($"Folder {folderPath} could not be deleted");
        }
    }

    protected override async ValueTask<Result> ChangeFolderOwner(string folderPath, string filesUserName,
        string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderNameIsEmpty, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(filesUserName))
        {
            await LogWarningAndSendMessage("user name is empty. owner not changed", cancellationToken);
            return Result.Success();
        }

        if (!AdministratorRights.IsRunningAsAdministrator())
        {
            return await LogErrorAndSendMessageFromError(InstallerErrors.FolderRightsRequireAdminRights(folderPath),
                cancellationToken);
        }

        if (Directory.Exists(folderPath))
        {
            return StShared.RunProcess(UseConsole, _logger, "chown",
                $"-R {filesUserName}{(string.IsNullOrWhiteSpace(filesUsersGroupName) ? string.Empty : $":{filesUsersGroupName}")} {folderPath}");
        }

        return await LogErrorAndSendMessageFromError(InstallerErrors.FolderOwnerCanNotBeChanged(folderPath),
            cancellationToken);
    }
}
