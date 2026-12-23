using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.Installer.ServiceInstaller;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ინსტალერი სისტემური ბრძანებების გარეშე: იმახსოვრებს, რა გამოიძახა InstallerBase-მა და რა თანმიმდევრობით.
//failingStep-ში დასახელებული ნაბიჯი შეცდომას (StepFailedError) აბრუნებს, DeleteFolderRecursively კი IOException-ს ისვრის
internal sealed class FakeInstaller : InstallerBase
{
    public const string CheckServiceFoldersAreProtectedStep = nameof(CheckServiceFoldersAreProtected);

    public const string CheckServiceDataFoldersParentsAreProtectedStep =
        nameof(CheckServiceDataFoldersParentsAreProtected);

    public const string DeleteFolderRecursivelyStep = nameof(DeleteFolderRecursively);
    public const string WaitForProcessesToExitStep = nameof(WaitForProcessesToExit);
    public const string ChangeServiceFolderOwnerStep = nameof(ChangeServiceFolderOwner);
    public const string ChangeUpdatedSettingsFileOwnerStep = nameof(ChangeUpdatedSettingsFileOwner);
    public const string ChangeSettingsFileOwnerToServiceUserStep = nameof(ChangeSettingsFileOwnerToServiceUser);

    private readonly string? _failingStep;
    private bool _serviceExists;
    private bool _serviceIsRunning;

    // ReSharper disable once ConvertToPrimaryConstructor
    public FakeInstaller(bool serviceExists, bool serviceIsRunning, string? failingStep = null,
        IMessagesDataManager? messagesDataManager = null) : base(false, NullLogger.Instance, "linux-x64",
        messagesDataManager, null)
    {
        _serviceExists = serviceExists;
        _serviceIsRunning = serviceIsRunning;
        _failingStep = failingStep;
    }

    //დამატებით ჩავარდნილი ნაბიჯები (StopService, StartService, RegisterService, RemoveService, OpenPort,
    //IsServiceRegisteredProperly)
    public HashSet<string> FailingSteps { get; } = [];

    //IsServiceDisabled-ის შედეგი
    public bool ServiceIsDisabled { get; set; }

    //IsServiceRegisteredProperly-ის შედეგი
    public bool RegisteredProperly { get; init; } = true;

    //StopService წარმატებას აბრუნებს, მაგრამ სერვისი გაშვებულად რჩება
    public bool StopLeavesServiceRunning { get; init; }

    //DeleteFolderRecursively ამდენ პირველ გამოძახებაზე IOException-ს ისვრის
    public int DeleteFailuresBeforeSuccess { get; set; }

    public List<string> Calls { get; } = [];

    //KillProcessByPid-ის გამოძახებები ცალკე: "{projectName} {installFolderPath}"
    public List<string> KilledProcesses { get; } = [];

    public static Error StepFailedError(string step)
    {
        return Error.Problem($"Test{step}Failed", $"{step} failed");
    }

    protected override ValueTask<Result<bool>> IsServiceRegisteredProperly(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        Calls.Add("IsServiceRegisteredProperly");
        return ValueTask.FromResult(FailingSteps.Contains("IsServiceRegisteredProperly")
            ? Result.Failure<bool>(StepFailedError("IsServiceRegisteredProperly"))
            : Result.Success(RegisteredProperly));
    }

    protected override ValueTask<Result> ChangeOneFileOwner(string filePath, string? filesUserName,
        string? filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        Calls.Add($"ChangeOneFileOwner {filePath} {filesUserName}:{filesUsersGroupName}");
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> ChangeFolderOwner(string folderPath, string filesUserName,
        string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        Calls.Add($"ChangeFolderOwner {folderPath} {filesUserName}:{filesUsersGroupName}");
        return ValueTask.FromResult(Fails("ChangeFolderOwner", out Result failure) ? failure : Result.Success());
    }

    protected override ValueTask<Result> CheckServiceFoldersAreProtected(string installWorkFolder,
        string projectInstallFolder, string serviceUserName, string filesUserName,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Record(CheckServiceFoldersAreProtectedStep,
            $"{installWorkFolder} {projectInstallFolder} {serviceUserName} {filesUserName}"));
    }

    protected override ValueTask<Result> CheckServiceDataFoldersParentsAreProtected(string projectName,
        string environmentName, string serviceUserName, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Record(CheckServiceDataFoldersParentsAreProtectedStep,
            $"{projectName} {environmentName} {serviceUserName}"));
    }

    //ჩანაწერის შემდეგ საბაზო მეთოდიც სრულდება, რომ ტესტებმა ნაგულისხმევი ქცევაც შეამოწმონ
    protected override async ValueTask<Result> ChangeServiceFolderOwner(string folderPath, string serviceUserName,
        string filesUserName, string filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        Result result = Record(ChangeServiceFolderOwnerStep, $"{folderPath} {serviceUserName}");
        return result.IsFailure
            ? result
            : await base.ChangeServiceFolderOwner(folderPath, serviceUserName, filesUserName, filesUsersGroupName,
                cancellationToken);
    }

    //ჩანაწერის შემდეგ საბაზო მეთოდიც სრულდება, რომ ტესტებმა ნაგულისხმევი (Windows-ის) ქცევაც შეამოწმონ
    protected override async ValueTask<Result> ChangeUpdatedSettingsFileOwner(string filePath, string serviceEnvName,
        string? filesUserName, string? filesUsersGroupName, CancellationToken cancellationToken = default)
    {
        Result result = Record(ChangeUpdatedSettingsFileOwnerStep, $"{filePath} {serviceEnvName}");
        return result.IsFailure
            ? result
            : await base.ChangeUpdatedSettingsFileOwner(filePath, serviceEnvName, filesUserName, filesUsersGroupName,
                cancellationToken);
    }

    protected override ValueTask<Result> ChangeSettingsFileOwnerToServiceUser(string filePath, string serviceUserName,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Record(ChangeSettingsFileOwnerToServiceUserStep,
            $"{filePath} {serviceUserName}"));
    }

    //ჩანაწერის შემდეგ საბაზო მეთოდი (Directory.Delete) ფოლდერს მართლა შლის, რომ ინსტალაცია გაგრძელდეს და ტესტებმა
    //ნაგულისხმევი (Windows-ის) ქცევაც შეამოწმონ. შეცდომისას, Directory.Delete-ის მსგავსად, გამონაკლისს ისვრის
    protected override void DeleteFolderRecursively(string folderPath)
    {
        if (Record(DeleteFolderRecursivelyStep, folderPath).IsFailure)
        {
            throw new IOException($"{DeleteFolderRecursivelyStep} failed");
        }

        if (DeleteFailuresBeforeSuccess > 0)
        {
            DeleteFailuresBeforeSuccess--;
            throw new UnauthorizedAccessException("Access to the path 'clrjit.dll' is denied.");
        }

        base.DeleteFolderRecursively(folderPath);
    }

    protected override ValueTask WaitForProcessesToExit(string projectName, string installFolderPath,
        CancellationToken cancellationToken = default)
    {
        Calls.Add($"{WaitForProcessesToExitStep} {projectName} {installFolderPath}");
        return ValueTask.CompletedTask;
    }

    protected override ValueTask<Result> KillProcessByPid(string serviceEnvName, string projectName,
        string installFolderPath, CancellationToken cancellationToken = default)
    {
        KilledProcesses.Add($"{projectName} {installFolderPath}");
        return ValueTask.FromResult(Fails("KillProcessByPid", out Result failure) ? failure : Result.Success());
    }

    protected override bool IsServiceDisabled(string serviceEnvName)
    {
        return ServiceIsDisabled;
    }

    protected override ValueTask<Result> EnableService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("EnableService");
        return ValueTask.FromResult(Fails("EnableService", out Result failure) ? failure : Result.Success());
    }

    protected override ValueTask<Result> RemoveService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("RemoveService");
        if (Fails("RemoveService", out Result failure))
        {
            return ValueTask.FromResult(failure);
        }

        _serviceExists = false;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> StopService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("StopService");
        if (Fails("StopService", out Result failure))
        {
            return ValueTask.FromResult(failure);
        }

        _serviceIsRunning = StopLeavesServiceRunning;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> StartService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("StartService");
        if (Fails("StartService", out Result failure))
        {
            return ValueTask.FromResult(failure);
        }

        _serviceIsRunning = true;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> RegisterService(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        Calls.Add($"RegisterService {serviceUserName}");
        if (Fails("RegisterService", out Result failure))
        {
            return ValueTask.FromResult(failure);
        }

        _serviceExists = true;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> OpenPort(string serviceEnvName, int port,
        CancellationToken cancellationToken = default)
    {
        Calls.Add($"OpenPort {port}");
        return ValueTask.FromResult(Fails("OpenPort", out Result failure) ? failure : Result.Success());
    }

    protected override bool IsServiceExists(string serviceEnvName)
    {
        return _serviceExists;
    }

    protected override bool IsServiceRunning(string serviceEnvName)
    {
        return _serviceIsRunning;
    }

    private bool Fails(string step, out Result failure)
    {
        failure = Result.Failure(StepFailedError(step));
        return FailingSteps.Contains(step);
    }

    private Result Record(string step, string arguments)
    {
        Calls.Add($"{step} {arguments}");
        return step == _failingStep ? Result.Failure(StepFailedError(step)) : Result.Success();
    }
}
