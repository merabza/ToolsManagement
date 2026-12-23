using System.Collections.Generic;
using System.ServiceProcess;
using System.Threading.Tasks;
using SystemTools.SharedKernel;

namespace ToolsManagement.Installer.ServiceInstaller;

//Windows-ის ის ოპერაციები, რომლებსაც სერვისის ინსტალერი იყენებს: SCM, firewall, რეესტრი და PowerShell. ცალკეა, რომ
//ინსტალერის ლოგიკა ტესტებმა ადმინისტრატორის უფლებებისა და სისტემის შეცვლის გარეშე შეამოწმონ
internal interface IWindowsServiceSystem
{
    bool IsRunningAsAdministrator();

    //სერვისის მდგომარეობა; null, თუ ასეთი სერვისი დარეგისტრირებული არ არის
    ServiceControllerStatus? GetServiceStatus(string serviceName);

    //true, თუ სერვისის გაშვების ტიპი Disabled-ია (ასეთ სერვისს Windows არ უშვებს); false, თუ სერვისი არ არსებობს
    bool IsServiceDisabled(string serviceName);

    //აჩერებს სერვისს, ელოდება გაჩერებას და აბრუნებს მის ახალ მდგომარეობას
    ServiceControllerStatus StopService(string serviceName);

    //უშვებს სერვისს, ელოდება გაშვებას და აბრუნებს მის ახალ მდგომარეობას
    ServiceControllerStatus StartService(string serviceName);

    bool FirewallRuleExists(string ruleName);

    Result AddFirewallRule(string ruleName, int port);

    //რეესტრში დარეგისტრირებული სერვისის გამშვები ფაილი და აღწერა
    (string? ImagePath, string? Description) GetServiceRegistration(string serviceName);

    //PowerShell-ის ერთი ბრძანება პარამეტრებით
    Task<PowerShellCommandResult> RunPowerShellCommand(string command,
        IReadOnlyList<KeyValuePair<string, string>> parameters);
}
