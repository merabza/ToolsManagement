using System;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests;

//ტესტი, რომელიც მხოლოდ Windows-ზე და ადმინისტრატორის უფლებების გარეშე სრულდება: ადმინისტრატორით გაშვებისას ის
//სერვისებსა და firewall-ს მართლა შეცვლიდა, ამიტომ გამოტოვებულია (Skipped)
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class NonAdminWindowsFactAttribute : FactAttribute
{
    public NonAdminWindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Windows only";
        }
        else if (AdministratorRights.IsRunningAsAdministrator())
        {
            Skip = "Runs only without administrator rights";
        }
    }
}
