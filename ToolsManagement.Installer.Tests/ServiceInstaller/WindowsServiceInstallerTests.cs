using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის ინსტალერი ნამდვილ ფოლდერებზე. პროგრამის (არა სერვისის) ინსტალაცია სერვისებს არ ეხება, ამიტომ ის ტესტშიც
//სრულდება. ფაილების მომხმარებლის მაგივრად LOCAL SERVICE-ია, რომელიც ყველა Windows-ზე არსებობს
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceInstallerTests : IDisposable
{
    private const string ArchiveFileName = "TestApp-archive.zip";
    private const string EnvironmentName = "Prod";
    private const string ProjectName = "TestApp";

    private readonly SecurityIdentifier _filesUserSid = new(WellKnownSidType.LocalServiceSid, null);
    private readonly string _installFolder;
    private readonly string _installWorkFolder;
    private readonly string _projectInstallFullPath;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WindowsServiceInstallerTests");

    public WindowsServiceInstallerTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _projectInstallFullPath = Path.Combine(_installFolder, ProjectName, EnvironmentName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    [WindowsFact]
    public async Task RunUpdateApplication_GivesFilesUserReadWriteAndExecuteOnProgramFolder()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        string filesUserName = _filesUserSid.Translate(typeof(NTAccount)).Value;
        var installer = new WindowsServiceInstaller(false, NullLogger.Instance, null, null);

        // Act
        Result<string> result = await installer.RunUpdateApplication(ArchiveFileName, ProjectName, EnvironmentName,
            filesUserName, filesUserName, _installWorkFolder, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        FileSystemAccessRule rule = Assert.Single(GetProgramFolderRules(), r => r.IdentityReference.Equals(_filesUserSid));
        Assert.Equal(
            (FileSystemRights.Write | FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, AccessControlType.Allow, false),
            (rule.FileSystemRights, rule.InheritanceFlags, rule.AccessControlType, rule.IsInherited));
    }

    //ცარიელი ფაილების მომხმარებლის ნაცვლად უფლებებს აღარ იღებს LOCAL SERVICE (არც სხვა ვინმე)
    [WindowsFact]
    public async Task RunUpdateApplication_WithEmptyFilesUserName_GivesNoExplicitRightsOnProgramFolder()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        var installer = new WindowsServiceInstaller(false, NullLogger.Instance, null, null);

        // Act
        Result<string> result = await installer.RunUpdateApplication(ArchiveFileName, ProjectName, EnvironmentName,
            string.Empty, string.Empty, _installWorkFolder, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.All(GetProgramFolderRules(), rule => Assert.True(rule.IsInherited));
        Assert.DoesNotContain(GetProgramFolderRules(), rule => rule.IdentityReference.Equals(_filesUserSid));
    }

    private FileSystemAccessRule[] GetProgramFolderRules()
    {
        return new DirectoryInfo(_projectInstallFullPath).GetAccessControl()
            .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
    }
}
