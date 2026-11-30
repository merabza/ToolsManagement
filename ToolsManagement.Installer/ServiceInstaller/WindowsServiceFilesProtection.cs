using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ToolsManagement.Installer.ServiceInstaller;

//Windows: დაინსტალირებული ფაილების უფლებები. Windows-ის სერვისი LocalSystem-ით მუშაობს (New-Service credentials-ის
//გარეშე) და არასდროს ფაილების მომხმარებლით (მაგ. merab). ამიტომ, Linux-ის root-ის სერვისის მსგავსად, ფაილების
//მომხმარებელი სერვისის ფაილებზე ინსტალერისგან არაფერს იღებს: სხვაგვარად ის სერვისში თავის კოდს ჩადებდა და მას
//LocalSystem-ის უფლებებით გაუშვებდა. წაკითხვის, ჩაწერისა და გაშვების უფლებას ის მხოლოდ იმ პროგრამაზე იღებს, რომელიც
//სერვისი არ არის
[SupportedOSPlatform("windows")]
internal static class WindowsServiceFilesProtection
{
    //წაკითხვა, ჩაწერა და გაშვება, წაშლისა და უფლებების შეცვლის გარეშე
    private const FileSystemRights FilesUserRights =
        FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.ReadAndExecute;

    //ფოლდერის წესს მისი ქვეფოლდერები და ფაილებიც იღებენ. უფლებების ჩაწერისას Windows ფოლდერის მემკვიდრეობით
    //უფლებებსაც თავიდან ითვლის მისი ახლანდელი მშობლიდან (იხ. InheritRightsFromParentFolder)
    public static void GrantFilesUserAccessToFolder(string folderPath, string filesUserName)
    {
        var folder = new DirectoryInfo(folderPath);
        DirectorySecurity security = folder.GetAccessControl();
        security.SetAccessRule(new FileSystemAccessRule(new NTAccount(filesUserName), FilesUserRights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        folder.SetAccessControl(security);
    }

    //ფაილის წესს მემკვიდრეობის დროშები არ აქვს: FileSecurity მათ არ იღებს
    public static void GrantFilesUserAccessToFile(string filePath, string filesUserName)
    {
        var file = new FileInfo(filePath);
        FileSecurity security = file.GetAccessControl();
        security.SetAccessRule(new FileSystemAccessRule(new NTAccount(filesUserName), FilesUserRights,
            AccessControlType.Allow));
        file.SetAccessControl(security);
    }

    //ფოლდერისა და მისი შიგთავსის მემკვიდრეობითი უფლებები თავიდან ითვლება ფოლდერის ახლანდელი მშობლიდან. ცხადი წესები
    //და დაცული ფაილები (მაგ. პარამეტრების ფაილი) უცვლელი რჩება. Directory.Move ფოლდერს სამუშაო ფოლდერიდან მიღებულ
    //უფლებებს უნარჩუნებს, ხოლო უფლებების ჩაწერისას Windows მათ მშობლიდან ხელახლა იღებს
    public static void InheritRightsFromParentFolder(string folderPath)
    {
        var folder = new DirectoryInfo(folderPath);
        DirectorySecurity security = folder.GetAccessControl();
        //უცვლელ უფლებებს SetAccessControl არ წერს, მემკვიდრეობის ჩართვა კი მათ შეცვლილად აღნიშნავს
        security.SetAccessRuleProtection(false, false);
        folder.SetAccessControl(security);
    }
}
