using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared.Errors;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის სერვისის ინსტალერის ლოგიკა ჩანაცვლებულ Windows-ის ოპერაციებზე (FakeWindowsServiceSystem): ადმინისტრატორის
//უფლებები, სერვისის მდგომარეობები, firewall-ის წესი, რეესტრი და PowerShell-ის შედეგები სისტემის შეცვლის გარეშე
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceInstallerServiceTests : IDisposable
{
    private const string ProjectName = "TestApp";
    private const string ServiceName = "TestAppProd";

    private readonly WindowsServiceInstaller _installer;
    private readonly RecordingMessagesDataManager _messages = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WindowsServiceInstallerServiceTests");
    private readonly FakeWindowsServiceSystem _system = new();

    public WindowsServiceInstallerServiceTests()
    {
        _installer = new WindowsServiceInstaller(false, NullLogger.Instance, _messages, null, _system);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    // ---------- OpenPort ----------

    [Fact]
    public async Task OpenPort_WhenRuleExists_DoesNothing()
    {
        // Arrange
        _system.FirewallRules.Add($"{ServiceName} port 5000");

        // Act
        Result result = await InvokeAsync("OpenPort", ServiceName, 5000, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(_system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task OpenPort_WhenRuleIsMissingAndNoAdminRights_ReturnsError()
    {
        // Act
        Result result = await InvokeAsync("OpenPort", ServiceName, 5000, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.FirewallRuleRequiresAdminRights($"{ServiceName} port 5000"), result);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public async Task OpenPort_WhenRuleIsMissing_AddsItAndReturnsItsResult()
    {
        // Arrange
        _system.IsAdministrator = true;
        Error addError = Error.Problem("AddFailed", "add failed");
        _system.AddFirewallRuleResult = Result.Failure(addError);

        // Act
        Result result = await InvokeAsync("OpenPort", ServiceName, 5000, CancellationToken.None);

        // Assert
        Assert.Equal(addError, result.Error);
        Assert.Equal([$"AddFirewallRule {ServiceName} port 5000 5000"], _system.Calls);
    }

    // ---------- IsServiceExists / IsServiceRunning ----------

    [Fact]
    public void IsServiceExists_ReturnsWhetherTheServiceIsRegistered()
    {
        // Arrange
        _system.Services[ServiceName] = ServiceControllerStatus.Stopped;

        // Act / Assert
        Assert.True(Invoke<bool>("IsServiceExists", ServiceName));
        Assert.False(Invoke<bool>("IsServiceExists", "Other"));
    }

    [Theory]
    [InlineData(ServiceControllerStatus.Running, true)]
    [InlineData(ServiceControllerStatus.Paused, true)]
    [InlineData(ServiceControllerStatus.StartPending, true)]
    [InlineData(ServiceControllerStatus.Stopped, false)]
    [InlineData(ServiceControllerStatus.StopPending, false)]
    public void IsServiceRunning_ReturnsFalseOnlyForAStoppedOrStoppingService(ServiceControllerStatus status,
        bool expected)
    {
        // Arrange
        _system.Services[ServiceName] = status;

        // Act
        bool result = Invoke<bool>("IsServiceRunning", ServiceName);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void IsServiceRunning_WhenServiceIsMissing_ReturnsFalse()
    {
        // Act / Assert
        Assert.False(Invoke<bool>("IsServiceRunning", ServiceName));
    }

    // ---------- RemoveService ----------

    [Fact]
    public async Task RemoveService_WhenServiceIsRunning_ReturnsErrorWithoutRemoving()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.Services[ServiceName] = ServiceControllerStatus.Running;

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsRunningAndCanNotBeRemoved(ServiceName), result.Error);
        Assert.Empty(_system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task RemoveService_WithoutAdminRights_ReturnsError()
    {
        // Arrange
        _system.Services[ServiceName] = ServiceControllerStatus.Stopped;

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.ServiceActionRequiresAdminRights(ServiceName, "removed"), result);
        Assert.Empty(_system.Calls);
    }

    //გაჩერებული, გაჩერების პროცესში მყოფი ან დაურეგისტრირებელი სერვისის წაშლა Remove-Service-ს გადაეცემა
    [Theory]
    [InlineData(ServiceControllerStatus.Stopped)]
    [InlineData(ServiceControllerStatus.StopPending)]
    [InlineData(null)]
    public async Task RemoveService_WhenServiceIsNotRunning_RemovesItWithPowerShell(ServiceControllerStatus? status)
    {
        // Arrange
        _system.IsAdministrator = true;
        if (status is not null)
        {
            _system.Services[ServiceName] = status.Value;
        }

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Remove-Service Name={ServiceName}"], _system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task RemoveService_WhenPowerShellThrows_ReturnsTheExceptionError()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.PowerShellResult = new PowerShellCommandResult(new InvalidOperationException("access denied"), []);

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        Error expected = SystemToolsErrors.ErrorCaught("RemoveService", "access denied");
        Assert.Equal(expected, result.Error);
        Assert.Equal([expected.Description], _messages.Messages);
    }

    [Fact]
    public async Task RemoveService_WhenPowerShellWritesOneError_ReturnsIt()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.PowerShellResult = new PowerShellCommandResult(null, ["cannot remove"]);

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(Error.Problem(nameof(InstallerErrors.ServiceCanNotBeRemoved), "cannot remove"), result.Error);
        Assert.Equal(["cannot remove"], _messages.Messages);
    }

    [Fact]
    public async Task RemoveService_WhenPowerShellWritesSeveralErrors_ReturnsAllOfThem()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.PowerShellResult = new PowerShellCommandResult(null, ["first", "second"]);

        // Act
        Result result = await InvokeAsync("RemoveService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(
        [
            Error.Problem(nameof(InstallerErrors.ServiceCanNotBeRemoved), "first"),
            Error.Problem(nameof(InstallerErrors.ServiceCanNotBeRemoved), "second")
        ], Assert.IsType<ValidationError>(result.Error).Errors);
        Assert.Equal(["first", "second"], _messages.Messages);
    }

    // ---------- StopService ----------

    [Theory]
    [InlineData(ServiceControllerStatus.Stopped)]
    [InlineData(ServiceControllerStatus.StopPending)]
    public async Task StopService_WhenServiceIsStoppedOrStopping_DoesNothing(ServiceControllerStatus status)
    {
        // Arrange
        _system.Services[ServiceName] = status;

        // Act
        Result result = await InvokeAsync("StopService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(_system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task StopService_WithoutAdminRights_ReturnsError()
    {
        // Arrange
        _system.Services[ServiceName] = ServiceControllerStatus.Running;

        // Act
        Result result = await InvokeAsync("StopService", ServiceName, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.ServiceActionRequiresAdminRights(ServiceName, "stopped"), result);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public async Task StopService_WhenServiceIsRunning_StopsItAndReportsTheNewStatus()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.Services[ServiceName] = ServiceControllerStatus.Running;

        // Act
        Result result = await InvokeAsync("StopService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"StopService {ServiceName}"], _system.Calls);
        Assert.Equal([
            $"Stopping the {ServiceName} service...", $"The {ServiceName} service status is now set to Stopped"
        ], _messages.Messages);
    }

    [Fact]
    public async Task StopService_WhenServiceDoesNotStop_ReturnsError()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.Services[ServiceName] = ServiceControllerStatus.Running;
        _system.StatusAfterStop = ServiceControllerStatus.StopPending;

        // Act
        Result result = await InvokeAsync("StopService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsNotStopped(ServiceName), result.Error);
        Assert.Equal([
            $"Stopping the {ServiceName} service...", $"The {ServiceName} service status is now set to StopPending",
            InstallerErrors.ServiceIsNotStopped(ServiceName).Description
        ], _messages.Messages);
    }

    // ---------- EnableService ----------

    [Fact]
    public async Task EnableService_WithoutAdminRights_ReturnsError()
    {
        // Act
        Result result = await InvokeAsync("EnableService", ServiceName, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.ServiceActionRequiresAdminRights(ServiceName, "enabled"), result);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public async Task EnableService_SetsAutomaticStartupType()
    {
        // Arrange
        _system.IsAdministrator = true;

        // Act
        Result result = await InvokeAsync("EnableService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Set-Service Name={ServiceName}; StartupType=Automatic"], _system.Calls);
        Assert.Equal([$"Enabling the {ServiceName} service..."], _messages.Messages);
    }

    [Fact]
    public async Task EnableService_WhenPowerShellWritesAnError_ReturnsIt()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.PowerShellResult = new PowerShellCommandResult(null, ["cannot enable"]);

        // Act
        Result result = await InvokeAsync("EnableService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(Error.Problem(nameof(InstallerErrors.ServiceCanNotBeEnabled), "cannot enable"), result.Error);
    }

    // ---------- StartService ----------

    [Theory]
    [InlineData(ServiceControllerStatus.Running)]
    [InlineData(ServiceControllerStatus.Paused)]
    public async Task StartService_WhenServiceIsNotStopped_DoesNothing(ServiceControllerStatus status)
    {
        // Arrange
        _system.Services[ServiceName] = status;

        // Act
        Result result = await InvokeAsync("StartService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(_system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task StartService_WhenServiceIsDisabled_ReturnsErrorWithoutStarting()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.Services[ServiceName] = ServiceControllerStatus.Stopped;
        _system.DisabledServices.Add(ServiceName);

        // Act
        Result result = await InvokeAsync("StartService", ServiceName, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.ServiceIsDisabled(ServiceName), result);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public async Task StartService_WithoutAdminRights_ReturnsError()
    {
        // Arrange
        _system.Services[ServiceName] = ServiceControllerStatus.Stopped;

        // Act
        Result result = await InvokeAsync("StartService", ServiceName, CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.ServiceActionRequiresAdminRights(ServiceName, "started"), result);
        Assert.Empty(_system.Calls);
    }

    //გაჩერებული, გაჩერების პროცესში მყოფი ან (ჯერ) უცნობი სერვისი ეშვება
    [Theory]
    [InlineData(ServiceControllerStatus.Stopped)]
    [InlineData(ServiceControllerStatus.StopPending)]
    [InlineData(null)]
    public async Task StartService_WhenServiceIsNotRunning_StartsItAndReportsTheNewStatus(
        ServiceControllerStatus? status)
    {
        // Arrange
        _system.IsAdministrator = true;
        if (status is not null)
        {
            _system.Services[ServiceName] = status.Value;
        }

        // Act
        Result result = await InvokeAsync("StartService", ServiceName, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"StartService {ServiceName}"], _system.Calls);
        Assert.Equal([
            $"Starting the {ServiceName} service...", $"The {ServiceName} service status is now set to Running"
        ], _messages.Messages);
    }

    [Fact]
    public async Task StartService_WhenServiceDoesNotStart_ReturnsError()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.Services[ServiceName] = ServiceControllerStatus.Stopped;
        _system.StatusAfterStart = ServiceControllerStatus.StartPending;

        // Act
        Result result = await InvokeAsync("StartService", ServiceName, CancellationToken.None);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStarted(ServiceName), result.Error);
        Assert.Equal(InstallerErrors.ServiceCanNotBeStarted(ServiceName).Description, _messages.Messages[^1]);
    }

    // ---------- ChangeServiceFolderOwner ----------

    [Fact]
    public async Task ChangeServiceFolderOwner_WithoutAdminRights_ReturnsError()
    {
        // Act
        Result result = await InvokeAsync("ChangeServiceFolderOwner", _root.FullName, "svc", "merab", "merab",
            CancellationToken.None);

        // Assert
        AssertError(InstallerErrors.FolderRightsRequireAdminRights(_root.FullName), result);
    }

    //მემკვიდრეობა გამორთული ფოლდერი მშობლის უფლებებს თავიდან იღებს (ნამდვილი ACL, ამიტომ მხოლოდ Windows-ზე)
    [WindowsFact]
    public async Task ChangeServiceFolderOwner_WithAdminRights_InheritsRightsFromParentFolder()
    {
        // Arrange
        _system.IsAdministrator = true;
        string folderPath = Path.Combine(_root.FullName, "Service");
        Directory.CreateDirectory(folderPath);
#pragma warning disable CA1416 // Validate platform compatibility
        var folder = new DirectoryInfo(folderPath);
        DirectorySecurity security = folder.GetAccessControl();
        security.SetAccessRuleProtection(true, true);
        folder.SetAccessControl(security);
        Assert.Empty(InheritedRules(folderPath));

        // Act
        Result result = await InvokeAsync("ChangeServiceFolderOwner", folderPath, "svc", "merab", "merab",
            CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Service runs as LocalSystem, so files user merab gets no rights on folder {folderPath}"],
            _messages.Messages);
        Assert.NotEmpty(InheritedRules(folderPath));
#pragma warning restore CA1416 // Validate platform compatibility
    }

    // ---------- IsServiceRegisteredProperly ----------

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task IsServiceRegisteredProperly_ComparesProgramAndDescription(bool sameProgram,
        bool sameDescription, bool expected)
    {
        // Arrange
        string exeFilePath = Path.Combine(_root.FullName, $"{ProjectName}.exe");
        _system.Registration = (sameProgram ? exeFilePath : exeFilePath + "x",
            sameDescription ? $"{ServiceName} service  " : $"{ServiceName} service");

        // Act
        Result<bool> result = await InvokeRegisteredProperlyAsync();

        // Assert
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IsServiceRegisteredProperly_WhenAValueIsMissing_ReturnsFalse(bool imagePathIsMissing)
    {
        // Arrange
        string exeFilePath = Path.Combine(_root.FullName, $"{ProjectName}.exe");
        _system.Registration = imagePathIsMissing ? (null, $"{ServiceName} service  ") : (exeFilePath, null);

        // Act
        Result<bool> result = await InvokeRegisteredProperlyAsync();

        // Assert
        Assert.False(result.Value);
    }

    // ---------- RegisterService ----------

    [Fact]
    public async Task RegisterService_WithoutAdminRights_ReturnsError()
    {
        // Act
        Result result = await InvokeRegisterAsync();

        // Assert
        AssertError(InstallerErrors.ServiceActionRequiresAdminRights(ServiceName, "registered"), result);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public async Task RegisterService_CreatesAnAutomaticServiceOfTheProgram()
    {
        // Arrange
        _system.IsAdministrator = true;

        // Act
        Result result = await InvokeRegisterAsync();

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(
        [
            $"New-Service Name={ServiceName}; Description={ServiceName} service  ; " +
            $"BinaryPathName={Path.Combine(_root.FullName, $"{ProjectName}.exe")}; StartupType=Automatic"
        ], _system.Calls);
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task RegisterService_WhenPowerShellFails_ReturnsItsError()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.PowerShellResult = new PowerShellCommandResult(null, ["exists already"]);

        // Act
        Result result = await InvokeRegisterAsync();

        // Assert
        Assert.Equal(Error.Problem(nameof(InstallerErrors.CannotRegisterService), "exists already"), result.Error);
        Assert.Equal(["exists already"], _messages.Messages);
    }

    [Fact]
    public async Task RegisterService_WhenServiceDoesNotAppear_ReturnsError()
    {
        // Arrange
        _system.IsAdministrator = true;
        _system.NewServiceRegistersService = false;

        // Act
        Result result = await InvokeRegisterAsync();

        // Assert
        AssertError(InstallerErrors.ServiceIsNotExists(ServiceName), result);
    }

    // ---------- helpers ----------

    [SupportedOSPlatform("windows")]
    private static AuthorizationRuleCollection InheritedRules(string folderPath)
    {
        return new DirectoryInfo(folderPath).GetAccessControl()
            .GetAccessRules(false, true, typeof(SecurityIdentifier));
    }

    private void AssertError(Error expected, Result result)
    {
        Assert.Equal(expected, result.Error);
        Assert.Equal([expected.Description], _messages.Messages);
    }

    private Task<Result> InvokeRegisterAsync()
    {
        return InvokeAsync("RegisterService", ProjectName, ServiceName, "svc", _root.FullName, null, null,
            CancellationToken.None);
    }

    private async Task<Result<bool>> InvokeRegisteredProperlyAsync()
    {
        return await (ValueTask<Result<bool>>)GetMethod("IsServiceRegisteredProperly").Invoke(_installer,
            [ProjectName, ServiceName, "svc", _root.FullName, null, null, CancellationToken.None])!;
    }

    private T Invoke<T>(string methodName, params object?[] arguments)
    {
        return (T)GetMethod(methodName).Invoke(_installer, arguments)!;
    }

    private async Task<Result> InvokeAsync(string methodName, params object?[] arguments)
    {
        return await (ValueTask<Result>)GetMethod(methodName).Invoke(_installer, arguments)!;
    }

    private static MethodInfo GetMethod(string methodName)
    {
        return typeof(WindowsServiceInstaller).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }
}
