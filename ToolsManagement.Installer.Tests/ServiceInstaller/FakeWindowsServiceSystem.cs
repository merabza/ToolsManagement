using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.ServiceInstaller;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის ოპერაციები სისტემის შეცვლის გარეშე: სერვისები ლექსიკონშია, დანარჩენი შედეგები ტესტი აწყობს.
//Calls იმახსოვრებს ცვლილების მცდელობებს (გაჩერება, გაშვება, firewall-ის წესი, PowerShell-ის ბრძანება)
[SupportedOSPlatform("windows")]
internal sealed class FakeWindowsServiceSystem : IWindowsServiceSystem
{
    public bool IsAdministrator { get; set; }
    public Dictionary<string, ServiceControllerStatus> Services { get; } = [];
    public HashSet<string> DisabledServices { get; } = [];
    public ServiceControllerStatus StatusAfterStop { get; set; } = ServiceControllerStatus.Stopped;
    public ServiceControllerStatus StatusAfterStart { get; set; } = ServiceControllerStatus.Running;
    public HashSet<string> FirewallRules { get; } = [];
    public Result AddFirewallRuleResult { get; set; } = Result.Success();
    public (string? ImagePath, string? Description) Registration { get; set; }
    public PowerShellCommandResult PowerShellResult { get; set; } = new(null, []);

    //New-Service-ის წარმატებისას სერვისი მართლა ჩნდება
    public bool NewServiceRegistersService { get; set; } = true;

    public List<string> Calls { get; } = [];

    public bool IsRunningAsAdministrator()
    {
        return IsAdministrator;
    }

    public ServiceControllerStatus? GetServiceStatus(string serviceName)
    {
        return Services.TryGetValue(serviceName, out ServiceControllerStatus status) ? status : null;
    }

    public bool IsServiceDisabled(string serviceName)
    {
        return DisabledServices.Contains(serviceName);
    }

    public ServiceControllerStatus StopService(string serviceName)
    {
        Calls.Add($"StopService {serviceName}");
        Services[serviceName] = StatusAfterStop;
        return StatusAfterStop;
    }

    public ServiceControllerStatus StartService(string serviceName)
    {
        Calls.Add($"StartService {serviceName}");
        Services[serviceName] = StatusAfterStart;
        return StatusAfterStart;
    }

    public bool FirewallRuleExists(string ruleName)
    {
        return FirewallRules.Contains(ruleName);
    }

    public Result AddFirewallRule(string ruleName, int port)
    {
        Calls.Add($"AddFirewallRule {ruleName} {port}");
        return AddFirewallRuleResult;
    }

    public (string? ImagePath, string? Description) GetServiceRegistration(string serviceName)
    {
        return Registration;
    }

    public Task<PowerShellCommandResult> RunPowerShellCommand(string command,
        IReadOnlyList<KeyValuePair<string, string>> parameters)
    {
        Calls.Add($"{command} {string.Join("; ", parameters.Select(p => $"{p.Key}={p.Value}"))}");
        if (command == "New-Service" && NewServiceRegistersService && PowerShellResult.Exception is null &&
            PowerShellResult.Errors.Count == 0)
        {
            Services[parameters[0].Value] = ServiceControllerStatus.Stopped;
        }

        return Task.FromResult(PowerShellResult);
    }
}
