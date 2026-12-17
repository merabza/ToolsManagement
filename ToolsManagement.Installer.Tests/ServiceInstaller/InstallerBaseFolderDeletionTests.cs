using System;
using System.IO;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ინსტალერი ძველ ფოლდერებს (სამუშაო ფოლდერში წინა ინსტალაციის ნარჩენს და დაინსტალირებულ ფოლდერს)
//DeleteFolderRecursively-ით შლის. Linux-ის ინსტალერში ის GNU rm-ია, რადგან ამ ფოლდერებში ფაილების მომხმარებელს
//ჩაწერა შეუძლია
public sealed class InstallerBaseFolderDeletionTests : IDisposable
{
    private const string ArchiveFileName = "TestApp-archive.zip";
    private const string EnvironmentName = "Prod";
    private const string FilesUserName = "merab";
    private const string ProjectName = "TestApp";

    private readonly string _extractedFilesFolder;
    private readonly string _installFolder;
    private readonly string _installWorkFolder;
    private readonly string _projectInstallFullPath;
    private readonly string _projectInstallFullPathWithEnv;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InstallerBaseFolderDeletionTests");

    public InstallerBaseFolderDeletionTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _extractedFilesFolder = Path.Combine(_installWorkFolder, "TestApp-archive");
        _projectInstallFullPath = Path.Combine(_installFolder, ProjectName);
        _projectInstallFullPathWithEnv = Path.Combine(_projectInstallFullPath, EnvironmentName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //წინა ინსტალაციის ნარჩენი სამუშაო ფოლდერში სერვისის გაჩერებამდე იშლება, დაინსტალირებული ფოლდერი კი გაჩერების
    //შემდეგ და მფლობელის შეცვლამდე
    [Fact]
    public async Task RunUpdateService_DeletesOldFoldersThroughDeleteFolderRecursively()
    {
        // Arrange
        CreateOldFolders();
        var installer = new FakeInstaller(true, true);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            null, FilesUserName, FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} merab merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} merab",
            $"DeleteFolderRecursively {_extractedFilesFolder}", "StopService",
            $"WaitForProcessesToExit {ProjectName} {_projectInstallFullPathWithEnv}",
            $"DeleteFolderRecursively {_projectInstallFullPathWithEnv}",
            $"ChangeServiceFolderOwner {_projectInstallFullPathWithEnv} merab",
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab", "IsServiceRegisteredProperly",
            "StartService"
        ], installer.Calls);
        AssertOnlyNewFilesAreInstalled();
    }

    [Fact]
    public async Task RunUpdateApplication_DeletesOldFoldersThroughDeleteFolderRecursively()
    {
        // Arrange
        CreateOldFolders();
        var installer = new FakeInstaller(false, false);

        // Act
        Result<string> result = await installer.RunUpdateApplication(ArchiveFileName, ProjectName, EnvironmentName,
            FilesUserName, FilesUserName, _installWorkFolder, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"DeleteFolderRecursively {_extractedFilesFolder}",
            $"DeleteFolderRecursively {_projectInstallFullPathWithEnv}",
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab"
        ], installer.Calls);
        AssertOnlyNewFilesAreInstalled();
    }

    //ფოლდერი სერვისის გაჩერებისა და წაშლის შემდეგ იშლება; პროექტის სხვა გარემოს ფოლდერი ადგილზე რჩება
    [Fact]
    public async Task RemoveProjectAndService_DeletesInstalledFolderThroughDeleteFolderRecursively()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        string otherEnvironmentFolder = Path.Combine(_projectInstallFullPath, "Test");
        Directory.CreateDirectory(otherEnvironmentFolder);
        var installer = new FakeInstaller(true, true);

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, isService: true,
            _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(["StopService", "RemoveService", $"DeleteFolderRecursively {_projectInstallFullPathWithEnv}"],
            installer.Calls);
        Assert.False(Directory.Exists(_projectInstallFullPathWithEnv));
        Assert.True(Directory.Exists(otherEnvironmentFolder));
    }

    //ძველი ფოლდერი ვერ წაიშალა: ინსტალაცია ჩერდება, სანამ გაშვებულ სერვისს შეეხება
    [Fact]
    public async Task RunUpdateService_WhenOldExtractedFilesCanNotBeDeleted_ThrowsBeforeTouchingInstalledService()
    {
        // Arrange
        CreateOldFolders();
        var installer = new FakeInstaller(true, true, FakeInstaller.DeleteFolderRecursivelyStep);

        // Act
        IOException exception = await Assert.ThrowsAsync<IOException>(() => installer.RunUpdateService(
            ArchiveFileName, ProjectName, EnvironmentName, null, FilesUserName, FilesUserName, FilesUserName,
            _installWorkFolder, _installFolder, null, null, []).AsTask());

        // Assert
        Assert.Equal("DeleteFolderRecursively failed", exception.Message);
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} merab merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} merab",
            $"DeleteFolderRecursively {_extractedFilesFolder}"
        ], installer.Calls);
        Assert.True(File.Exists(Path.Combine(_installWorkFolder, ArchiveFileName)));
        Assert.Equal("installed",
            await File.ReadAllTextAsync(Path.Combine(_projectInstallFullPathWithEnv, "old.txt")));
    }

    //ახალი არქივი, წინა ინსტალაციის ნარჩენი სამუშაო ფოლდერში და დაინსტალირებული ფოლდერი ძველი ფაილით
    private void CreateOldFolders()
    {
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(Path.Combine(_extractedFilesFolder, "old"));
        File.WriteAllText(Path.Combine(_extractedFilesFolder, "old", "stale.txt"), "stale");
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        File.WriteAllText(Path.Combine(_projectInstallFullPathWithEnv, "old.txt"), "installed");
    }

    //დაინსტალირებულია ახალი არქივი, ხოლო ძველი ფაილი და წინა ინსტალაციის ნარჩენი წაშლილია
    private void AssertOnlyNewFilesAreInstalled()
    {
        Assert.True(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, $"{ProjectName}.dll")));
        Assert.False(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, "old.txt")));
        Assert.False(Directory.Exists(Path.Combine(_projectInstallFullPathWithEnv, "old")));
    }
}
