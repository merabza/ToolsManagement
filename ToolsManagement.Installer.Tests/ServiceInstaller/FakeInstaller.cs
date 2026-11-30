using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.ServiceInstaller;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ინსტალერი სისტემური ბრძანებების გარეშე: იმახსოვრებს, რა გამოიძახა InstallerBase-მა და რა თანმიმდევრობით
internal sealed class FakeInstaller : InstallerBase
{
    private readonly bool _settingsFileOwnerCanBeChanged;
    private bool _serviceExists;
    private bool _serviceIsRunning;

    // ReSharper disable once ConvertToPrimaryConstructor
    public FakeInstaller(bool serviceExists, bool serviceIsRunning, bool settingsFileOwnerCanBeChanged = true) : base(
        false, NullLogger.Instance, "linux-x64", null, null)
    {
        _serviceExists = serviceExists;
        _serviceIsRunning = serviceIsRunning;
        _settingsFileOwnerCanBeChanged = settingsFileOwnerCanBeChanged;
    }

    public List<string> Calls { get; } = [];

    protected override ValueTask<Result<bool>> IsServiceRegisteredProperly(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        Calls.Add("IsServiceRegisteredProperly");
        return ValueTask.FromResult(Result.Success(true));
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
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> ChangeSettingsFileOwnerToServiceUser(string filePath,
        string serviceEnvName, string? serviceUserName, CancellationToken cancellationToken = default)
    {
        Calls.Add($"ChangeSettingsFileOwnerToServiceUser {filePath} {serviceEnvName} {serviceUserName ?? "(null)"}");
        return ValueTask.FromResult(_settingsFileOwnerCanBeChanged
            ? Result.Success()
            : Result.Failure(Error.Problem("TestChownFailed", "chown failed")));
    }

    protected override ValueTask<Result> RemoveService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("RemoveService");
        _serviceExists = false;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> StopService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("StopService");
        _serviceIsRunning = false;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> StartService(string serviceEnvName,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("StartService");
        _serviceIsRunning = true;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> RegisterService(string projectName, string serviceEnvName,
        string serviceUserName, string installFolderPath, string? serviceDescriptionSignature,
        string? projectDescription, CancellationToken cancellationToken = default)
    {
        Calls.Add($"RegisterService {serviceUserName}");
        _serviceExists = true;
        return ValueTask.FromResult(Result.Success());
    }

    protected override ValueTask<Result> OpenPort(string serviceEnvName, int port,
        CancellationToken cancellationToken = default)
    {
        Calls.Add($"OpenPort {port}");
        return ValueTask.FromResult(Result.Success());
    }

    protected override bool IsServiceExists(string serviceEnvName)
    {
        return _serviceExists;
    }

    protected override bool IsServiceRunning(string serviceEnvName)
    {
        return _serviceIsRunning;
    }
}
