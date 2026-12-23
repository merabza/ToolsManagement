using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.ServiceProcess;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;

namespace ToolsManagement.Installer.ServiceInstaller;

//IWindowsServiceSystem-ის ნამდვილი რეალიზაცია: ServiceController, netsh, რეესტრი და PowerShell
internal sealed class WindowsServiceSystem : IWindowsServiceSystem
{
    private readonly ILogger _logger;
    private readonly bool _useConsole;

    // ReSharper disable once ConvertToPrimaryConstructor
    public WindowsServiceSystem(bool useConsole, ILogger logger)
    {
        _useConsole = useConsole;
        _logger = logger;
    }

    public bool IsRunningAsAdministrator()
    {
        return AdministratorRights.IsRunningAsAdministrator();
    }

    public ServiceControllerStatus? GetServiceStatus(string serviceName)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        ServiceController[] services = ServiceController.GetServices();
        try
        {
            return services.FirstOrDefault(s => s.ServiceName == serviceName)?.Status;
        }
        finally
        {
            foreach (ServiceController service in services)
            {
                service.Dispose();
            }
        }
#pragma warning restore CA1416 // Validate platform compatibility
    }

    //HKEY_LOCAL_MACHINE\System\CurrentControlSet\Services\{serviceName}-ის Start
    public bool IsServiceDisabled(string serviceName)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        // ReSharper disable once using
        using RegistryKey? regKey =
            Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\services\{serviceName}");
        return regKey?.GetValue("Start") is (int)ServiceStartMode.Disabled;
#pragma warning restore CA1416 // Validate platform compatibility
    }

    public ServiceControllerStatus StopService(string serviceName)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        // ReSharper disable once using
        // ReSharper disable once DisposableConstructor
        using var sc = new ServiceController(serviceName);
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped);
        sc.Refresh();
        return sc.Status;
#pragma warning restore CA1416 // Validate platform compatibility
    }

    public ServiceControllerStatus StartService(string serviceName)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        // ReSharper disable once using
        // ReSharper disable once DisposableConstructor
        using var sc = new ServiceController(serviceName);
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running);
        sc.Refresh();
        return sc.Status;
#pragma warning restore CA1416 // Validate platform compatibility
    }

    //show rule: 1 ნიშნავს, რომ ასეთი წესი არ არის
    public bool FirewallRuleExists(string ruleName)
    {
        Result<(string, int)> showRuleResult = StShared.RunProcessWithOutput(_useConsole, _logger, "netsh",
            $"advfirewall firewall show rule name=\"{ruleName}\"", [1], false);
        return showRuleResult.IsSuccess && showRuleResult.Value.Item2 == 0;
    }

    public Result AddFirewallRule(string ruleName, int port)
    {
        return StShared.RunProcess(_useConsole, _logger, "netsh",
            $"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port}");
    }

    //HKEY_LOCAL_MACHINE\System\CurrentControlSet\Services\{serviceName}-ის ImagePath და Description
    public (string? ImagePath, string? Description) GetServiceRegistration(string serviceName)
    {
#pragma warning disable CA1416 // Validate platform compatibility
        // ReSharper disable once using
        using RegistryKey? regKey =
            Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\services\{serviceName}");
        return (regKey?.GetValue("ImagePath")?.ToString(), regKey?.GetValue("Description")?.ToString());
#pragma warning restore CA1416 // Validate platform compatibility
    }

    public async Task<PowerShellCommandResult> RunPowerShellCommand(string command,
        IReadOnlyList<KeyValuePair<string, string>> parameters)
    {
        // ReSharper disable once using
        using var ps = PowerShell.Create();
        ps.AddCommand(command);
        foreach ((string name, string value) in parameters)
        {
            ps.AddParameter(name, value);
        }

        try
        {
            await ps.InvokeAsync();
        }
        catch (Exception ex)
        {
            //ტერმინირებადი შეცდომა (მაგალითად, ადმინისტრატორის უფლებების უქონლობა)
            return new PowerShellCommandResult(ex, []);
        }

        //არატერმინირებადი შეცდომები გროვდება Error ნაკადში
        return new PowerShellCommandResult(null, [.. ps.Streams.Error.Select(e => e.ToString())]);
    }
}
