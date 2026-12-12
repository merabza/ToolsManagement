using System;
using System.Security.Principal;

namespace ToolsManagement.Installer.ServiceInstaller;

public static class AdministratorRights
{
    //სერვისის რეგისტრაცია, გაშვება, გაჩერება, წაშლა, firewall-ის წესის დამატება და სერვისის ფოლდერის უფლებების
    //შეცვლა Windows-ზე ადმინისტრატორის უფლებებს მოითხოვს, სტატუსის წაკითხვა კი არა. ფაილსა და ფოლდერზე უფლებების
    //მიცემა მის მფლობელს ადმინისტრატორის გარეშეც შეუძლია, ამიტომ იქ არ მოწმდება. Linux-ის ინსტალერი systemctl-ს,
    //chown-ს და nft-ს sudo-ს გარეშე უშვებს, ამიტომ იქ პროცესი root-ით უნდა მუშაობდეს
    public static bool IsRunningAsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Environment.IsPrivilegedProcess;
        }

        // ReSharper disable once using
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
