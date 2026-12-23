using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის ნამდვილი ოპერაციები ადმინისტრატორის უფლებების გარეშე: სტატუსისა და რეესტრის წაკითხვა, firewall-ის წესის
//შემოწმება, PowerShell-ის ბრძანება და უარი სისტემის შეცვლაზე. ადმინისტრატორით გაშვებისას ტესტები გამოტოვებულია,
//რადგან EventLog სერვისს და firewall-ს მართლა შეცვლიდნენ. EventLog ყველა Windows-ზე არსებობს და გაშვებულია
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceSystemTests
{
    private const string MissingName = "NoSuchService_WindowsServiceSystemTests";
    private const string RunningServiceName = "EventLog";

    private readonly WindowsServiceSystem _system = new(false, NullLogger.Instance);

    [NonAdminWindowsFact]
    public void IsRunningAsAdministrator_ReturnsFalseWithoutAdminRights()
    {
        // Act / Assert
        Assert.False(_system.IsRunningAsAdministrator());
    }

    [NonAdminWindowsFact]
    public void GetServiceStatus_ReturnsTheStatusOrNullForAMissingService()
    {
        // Act / Assert
        Assert.Equal(ServiceControllerStatus.Running, _system.GetServiceStatus(RunningServiceName));
        Assert.Null(_system.GetServiceStatus(MissingName));
    }

    //გამორთული სერვისი ყველა Windows-ზე არის, მაგრამ სახელი განსხვავდება, ამიტომ პირველივე ნაპოვნი მოწმდება
    [NonAdminWindowsFact]
    public void IsServiceDisabled_ReturnsTrueOnlyForADisabledService()
    {
        // Arrange
        string disabledServiceName = ServiceController.GetServices()
            .First(s => s.StartType == ServiceStartMode.Disabled).ServiceName;

        // Act / Assert
        Assert.True(_system.IsServiceDisabled(disabledServiceName));
        Assert.False(_system.IsServiceDisabled(RunningServiceName));
        Assert.False(_system.IsServiceDisabled(MissingName));
    }

    [NonAdminWindowsFact]
    public void StopService_WithoutAdminRights_Throws()
    {
        // Act / Assert
        Assert.Throws<InvalidOperationException>(() => _system.StopService(RunningServiceName));
        Assert.Equal(ServiceControllerStatus.Running, _system.GetServiceStatus(RunningServiceName));
    }

    [NonAdminWindowsFact]
    public void StartService_WhenServiceIsRunning_Throws()
    {
        // Act / Assert
        Assert.Throws<InvalidOperationException>(() => _system.StartService(RunningServiceName));
    }

    [NonAdminWindowsFact]
    public void FirewallRuleExists_WhenRuleIsMissing_ReturnsFalse()
    {
        // Act / Assert
        Assert.False(_system.FirewallRuleExists(MissingName));
    }

    //წესის დამატება ადმინისტრატორს მოითხოვს, ამიტომ netsh შეცდომით მთავრდება
    [NonAdminWindowsFact]
    public void AddFirewallRule_WithoutAdminRights_Fails()
    {
        // Act
        Result result = _system.AddFirewallRule(MissingName, 65001);

        // Assert
        Assert.True(result.IsFailure);
        Assert.False(_system.FirewallRuleExists(MissingName));
    }

    [NonAdminWindowsFact]
    public void GetServiceRegistration_ReadsProgramAndDescriptionFromRegistry()
    {
        // Act
        (string? imagePath, string? description) = _system.GetServiceRegistration(RunningServiceName);
        (string? missingImagePath, string? missingDescription) = _system.GetServiceRegistration(MissingName);

        // Assert
        Assert.Contains("svchost", imagePath, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.Null(missingImagePath);
        Assert.Null(missingDescription);
    }



    [NonAdminWindowsFact]
    public async Task RunPowerShellCommand_ReturnsTheErrorStreamWithParameters()
    {
        // Act
        PowerShellCommandResult result = await _system.RunPowerShellCommand("Write-Error",
            [new KeyValuePair<string, string>("Message", "boom")]);

        // Assert
        Assert.Null(result.Exception);
        Assert.Equal(["boom"], result.Errors);
    }

    [NonAdminWindowsFact]
    public async Task RunPowerShellCommand_WhenCommandSucceeds_ReturnsNoErrors()
    {
        // Act
        PowerShellCommandResult result = await _system.RunPowerShellCommand("Get-Date", []);

        // Assert
        Assert.Null(result.Exception);
        Assert.Empty(result.Errors);
    }

    [NonAdminWindowsFact]
    public async Task RunPowerShellCommand_WhenCommandIsUnknown_ReturnsTheException()
    {
        // Act
        PowerShellCommandResult result = await _system.RunPowerShellCommand(MissingName, []);

        // Assert
        Assert.IsType<CommandNotFoundException>(result.Exception);
        Assert.Empty(result.Errors);
    }
}
