using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის ინსტალერის უფლებები ნამდვილ ფოლდერებზე. ფაილების მომხმარებლის მაგივრად LOCAL SERVICE-ია, რომელიც ყველა
//Windows-ზე არსებობს; სამუშაო ფოლდერი კი შიგთავსს NETWORK SERVICE-ის უფლებას ამემკვიდრებს
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceFilesProtectionTests : IDisposable
{
    private const string AppSettingsFileName = "appsettings.json";
    private const string ProgramFileName = "TestApp.dll";
    private const string ProgramFolderName = "TestApp";
    private const string SubFolderName = "runtimes";
    private const string SubFolderFileName = "native.dll";

    //წაკითხვა, ჩაწერა და გაშვება; Synchronize-ს Windows ნებართვის ყოველ წესს უმატებს
    private const FileSystemRights FilesUserRights =
        FileSystemRights.Write | FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;

    private readonly SecurityIdentifier _filesUserSid = new(WellKnownSidType.LocalServiceSid, null);
    private readonly string _installFolder;
    private readonly SecurityIdentifier _workFolderUserSid = new(WellKnownSidType.NetworkServiceSid, null);
    private readonly string _workFolder;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WindowsServiceFilesProtectionTests");

    public WindowsServiceFilesProtectionTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _workFolder = Path.Combine(_root.FullName, "Work");
        Directory.CreateDirectory(_installFolder);
        Directory.CreateDirectory(_workFolder);
    }

    private string FilesUserName => _filesUserSid.Translate(typeof(NTAccount)).Value;

    public void Dispose()
    {
        _root.Delete(true);
    }

    //პროგრამის ფოლდერს ფაილების მომხმარებელი ცხადი წესით იღებს, მის ქვეფოლდერებსა და ფაილებს კი მემკვიდრეობით
    [WindowsFact]
    public void GrantFilesUserAccessToFolder_GivesReadWriteAndExecuteOnFolderAndItsContent()
    {
        // Arrange
        string folderPath = CreateProgramFolder(_installFolder);

        // Act
        WindowsServiceFilesProtection.GrantFilesUserAccessToFolder(folderPath, FilesUserName);

        // Assert
        FileSystemAccessRule folderRule = Assert.Single(GetRules(new DirectoryInfo(folderPath), _filesUserSid));
        Assert.Equal(
            (FilesUserRights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow, false),
            (folderRule.FileSystemRights, folderRule.InheritanceFlags, folderRule.PropagationFlags,
                folderRule.AccessControlType, folderRule.IsInherited));
        FileSystemAccessRule subFolderFileRule = Assert.Single(GetRules(
            new FileInfo(Path.Combine(folderPath, SubFolderName, SubFolderFileName)), _filesUserSid));
        Assert.Equal((FilesUserRights, AccessControlType.Allow, true),
            (subFolderFileRule.FileSystemRights, subFolderFileRule.AccessControlType, subFolderFileRule.IsInherited));
    }

    //Directory.Move ფოლდერს სამუშაო ფოლდერიდან მიღებულ უფლებებს უნარჩუნებს; წესის დამატების შემდეგ ფოლდერი და მისი
    //შიგთავსი მემკვიდრეობით უფლებებს უკვე საინსტალაციო ფოლდერიდან იღებს
    [WindowsFact]
    public void GrantFilesUserAccessToFolder_ReplacesRightsInheritedFromWorkFolder()
    {
        // Arrange
        string folderPath = MoveProgramFolderFromWorkFolder();

        // Act
        WindowsServiceFilesProtection.GrantFilesUserAccessToFolder(folderPath, FilesUserName);

        // Assert
        Assert.Empty(GetRules(new DirectoryInfo(folderPath), _workFolderUserSid));
        Assert.Empty(GetRules(new FileInfo(Path.Combine(folderPath, ProgramFileName)), _workFolderUserSid));
    }

    //ფაილის წესს მემკვიდრეობის დროშები არ აქვს: FileSecurity მათ არ იღებს
    [WindowsFact]
    public void GrantFilesUserAccessToFile_GivesReadWriteAndExecuteWithoutInheritanceFlags()
    {
        // Arrange
        string filePath = Path.Combine(_installFolder, ProgramFileName);
        File.WriteAllText(filePath, "program");

        // Act
        WindowsServiceFilesProtection.GrantFilesUserAccessToFile(filePath, FilesUserName);

        // Assert
        FileSystemAccessRule rule = Assert.Single(GetRules(new FileInfo(filePath), _filesUserSid));
        Assert.Equal((FilesUserRights, InheritanceFlags.None, AccessControlType.Allow, false),
            (rule.FileSystemRights, rule.InheritanceFlags, rule.AccessControlType, rule.IsInherited));
    }

    //სერვისის ფოლდერი: სამუშაო ფოლდერიდან მიღებული უფლებები ქრება და ცხად წესს არავინ იღებს
    [WindowsFact]
    public void InheritRightsFromParentFolder_DropsRightsInheritedFromWorkFolderAndGivesNoExplicitRights()
    {
        // Arrange
        string folderPath = MoveProgramFolderFromWorkFolder();

        // Act
        WindowsServiceFilesProtection.InheritRightsFromParentFolder(folderPath);

        // Assert
        DirectorySecurity security = new DirectoryInfo(folderPath).GetAccessControl();
        Assert.False(security.AreAccessRulesProtected);
        Assert.All(security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            rule => Assert.True(rule.IsInherited));
        Assert.Empty(GetRules(new DirectoryInfo(folderPath), _workFolderUserSid));
        Assert.Empty(GetRules(new FileInfo(Path.Combine(folderPath, SubFolderName, SubFolderFileName)),
            _workFolderUserSid));
    }

    //სრული ინსტალაციისას პარამეტრების ფაილი ფოლდერის უფლებების გადათვლამდე იწერება: ის ისევ მხოლოდ SYSTEM-ისა და
    //Administrators-ისაა
    [WindowsFact]
    public void InheritRightsFromParentFolder_KeepsSettingsFileReadableOnlyBySystemAndAdministrators()
    {
        // Arrange
        string folderPath = MoveProgramFolderFromWorkFolder();
        string appSettingsFilePath = Path.Combine(folderPath, AppSettingsFileName);
        OwnerOnlyTextFile.Write(appSettingsFilePath, "{}");

        // Act
        WindowsServiceFilesProtection.InheritRightsFromParentFolder(folderPath);

        // Assert
        OwnerOnlyFile.AssertIsOwnerOnly(appSettingsFilePath);
    }

    //გაშლილი არქივის მსგავსი ფოლდერი: პროგრამის ფაილი და ქვეფოლდერი ფაილით
    private static string CreateProgramFolder(string parentFolderPath)
    {
        string folderPath = Path.Combine(parentFolderPath, ProgramFolderName);
        Directory.CreateDirectory(Path.Combine(folderPath, SubFolderName));
        File.WriteAllText(Path.Combine(folderPath, ProgramFileName), "program");
        File.WriteAllText(Path.Combine(folderPath, SubFolderName, SubFolderFileName), "native");
        return folderPath;
    }

    //სამუშაო ფოლდერში გაშლილი პროგრამა საინსტალაციო ფოლდერში გადადის, როგორც ინსტალერში. Directory.Move მას
    //სამუშაო ფოლდერიდან მიღებულ უფლებებს უნარჩუნებს
    private string MoveProgramFolderFromWorkFolder()
    {
        var workFolder = new DirectoryInfo(_workFolder);
        DirectorySecurity workFolderSecurity = workFolder.GetAccessControl();
        workFolderSecurity.AddAccessRule(new FileSystemAccessRule(_workFolderUserSid, FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        workFolder.SetAccessControl(workFolderSecurity);
        string extractedFolderPath = CreateProgramFolder(_workFolder);
        string folderPath = Path.Combine(_installFolder, ProgramFolderName);

        Directory.Move(extractedFolderPath, folderPath);

        Assert.NotEmpty(GetRules(new FileInfo(Path.Combine(folderPath, ProgramFileName)), _workFolderUserSid));
        return folderPath;
    }

    private static List<FileSystemAccessRule> GetRules(FileSystemInfo fileSystemInfo, SecurityIdentifier sid)
    {
        FileSystemSecurity security = fileSystemInfo switch
        {
            DirectoryInfo directoryInfo => directoryInfo.GetAccessControl(),
            FileInfo fileInfo => fileInfo.GetAccessControl(),
            _ => throw new ArgumentOutOfRangeException(nameof(fileSystemInfo))
        };
        return security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Where(rule => rule.IdentityReference.Equals(sid)).ToList();
    }
}
