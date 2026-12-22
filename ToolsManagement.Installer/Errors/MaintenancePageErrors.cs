using SystemTools.SharedKernel;

namespace ToolsManagement.Installer.Errors;

public static class MaintenancePageErrors
{
    public static Error WrongSiteDomain(string? siteDomain)
    {
        return Error.Problem(nameof(WrongSiteDomain), $"Site domain {siteDomain} is not a valid domain name");
    }

    public static readonly Error PageIsEmpty = Error.Problem(nameof(PageIsEmpty), "Maintenance page is empty");

    public static readonly Error OnlyLinuxIsSupported = Error.Problem(nameof(OnlyLinuxIsSupported),
        "Maintenance page can be switched only on a Linux server with nginx");

    public static Error NginxConfigNotFound(string configFileName)
    {
        return Error.Problem(nameof(NginxConfigNotFound), $"nginx config file {configFileName} is not found");
    }

    public static Error NginxConfigIsNotSupported(string configFileName)
    {
        return Error.Problem(nameof(NginxConfigIsNotSupported),
            $"nginx config file {configFileName} must have exactly one server block with a server_name line");
    }

    public static Error NginxRejectedConfig(string configFileName)
    {
        return Error.Problem(nameof(NginxRejectedConfig),
            $"nginx rejected the changed config, {configFileName} is restored");
    }

    public static Error NginxNotReloaded(string configFileName)
    {
        return Error.Problem(nameof(NginxNotReloaded), $"nginx is not reloaded, {configFileName} is restored");
    }
}
