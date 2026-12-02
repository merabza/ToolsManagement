using System;
using System.IO;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Errors;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//სერვისის ფოლდერი სრული ინსტალაციისას: ფოლდერების შემოწმება ინსტალაციის დაწყებამდე სრულდება, ხოლო ფოლდერის
//მფლობელის შეცვლის შეცდომისას სერვისი არ ეშვება
public sealed class InstallerBaseServiceFolderTests : IDisposable
{
    private const string ArchiveFileName = "TestApp-archive.zip";
    private const string EnvironmentName = "Prod";
    private const string FilesUserName = "merab";
    private const string ProjectName = "TestApp";
    private const string ServiceUserName = "root";

    private readonly string _installFolder;
    private readonly string _installWorkFolder;
    private readonly string _projectInstallFullPath;
    private readonly string _projectInstallFullPathWithEnv;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InstallerBaseServiceFolderTests");

    public InstallerBaseServiceFolderTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _projectInstallFullPath = Path.Combine(_installFolder, ProjectName);
        _projectInstallFullPathWithEnv = Path.Combine(_projectInstallFullPath, EnvironmentName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //დაუცველ ფოლდერებში ინსტალაცია არ იწყება: არქივი არ იშლება, დაინსტალირებული სერვისი არ ჩერდება და მისი
    //ფაილები ადგილზე რჩება
    [Fact]
    public async Task RunUpdateService_WhenServiceFoldersAreNotProtected_StopsBeforeTouchingInstalledService()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        string installedFileFullPath = Path.Combine(_projectInstallFullPathWithEnv, $"{ProjectName}.dll");
        await File.WriteAllTextAsync(installedFileFullPath, "installed");
        var installer = new FakeInstaller(true, true, FakeInstaller.CheckServiceFoldersAreProtectedStep);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            null, ServiceUserName, FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.Equal(FakeInstaller.StepFailedError(FakeInstaller.CheckServiceFoldersAreProtectedStep), result.Error);
        Assert.Equal($"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} root merab",
            Assert.Single(installer.Calls));
        Assert.True(File.Exists(Path.Combine(_installWorkFolder, ArchiveFileName)));
        Assert.Equal("installed", await File.ReadAllTextAsync(installedFileFullPath));
    }

    //ფოლდერის მფლობელი ვერ შეიცვალა: სერვისი არ რეგისტრირდება და არ ეშვება
    [Fact]
    public async Task RunUpdateService_WhenServiceFolderOwnerCanNotBeChanged_ReturnsErrorAndDoesNotStartService()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        var installer = new FakeInstaller(false, false, FakeInstaller.ChangeServiceFolderOwnerStep);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            null, ServiceUserName, FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.Equal(InstallerErrors.FolderOwnerCanNotBeChanged(_projectInstallFullPathWithEnv), result.Error);
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} root merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} root",
            $"ChangeServiceFolderOwner {_projectInstallFullPathWithEnv} root"
        ], installer.Calls);
    }

    //ლოგისა და მონაცემების ფოლდერების დაუცველი მშობლების დროს ინსტალაცია არ იწყება: არქივი არ იშლება,
    //დაინსტალირებული სერვისი არ ჩერდება და მისი ფაილები ადგილზე რჩება
    [Fact]
    public async Task RunUpdateService_WhenDataFoldersParentsAreNotProtected_StopsBeforeTouchingInstalledService()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        string installedFileFullPath = Path.Combine(_projectInstallFullPathWithEnv, $"{ProjectName}.dll");
        await File.WriteAllTextAsync(installedFileFullPath, "installed");
        var installer = new FakeInstaller(true, true, FakeInstaller.CheckServiceDataFoldersParentsAreProtectedStep);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            null, FilesUserName, FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.Equal(
            FakeInstaller.StepFailedError(FakeInstaller.CheckServiceDataFoldersParentsAreProtectedStep),
            result.Error);
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} merab merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} merab"
        ], installer.Calls);
        Assert.True(File.Exists(Path.Combine(_installWorkFolder, ArchiveFileName)));
        Assert.Equal("installed", await File.ReadAllTextAsync(installedFileFullPath));
    }
}
