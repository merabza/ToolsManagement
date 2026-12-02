using System;
using System.IO;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.Errors;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//პარამეტრების ფაილის ჩაწერა ინსტალაციის ორივე გზაზე: ფაილი მხოლოდ მფლობელისთვისაა (Linux-ზე 600, Windows-ზე მხოლოდ
//SYSTEM-ისა და Administrators-ისთვის) და
//ფოლდერის/ფაილის მფლობელის შეცვლის შემდეგ სერვისის მომხმარებელს გადაეცემა
public sealed class InstallerBaseSettingsFileTests : IDisposable
{
    private const string AppSettingsFileName = "appsettings.json";
    private const string ArchiveFileName = "TestApp-archive.zip";
    private const string EnvironmentName = "Test";
    private const string FilesUserName = "merab";
    private const string ProjectName = "TestApp";
    private const string ServiceEnvName = "TestAppTest";

    private readonly string _appSettingsFileFullPath;
    private readonly string _installFolder;
    private readonly string _installWorkFolder;
    private readonly string _projectInstallFullPath;
    private readonly string _projectInstallFullPathWithEnv;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InstallerBaseSettingsFileTests");

    public InstallerBaseSettingsFileTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _projectInstallFullPath = Path.Combine(_installFolder, ProjectName);
        _projectInstallFullPathWithEnv = Path.Combine(_projectInstallFullPath, EnvironmentName);
        _appSettingsFileFullPath = Path.Combine(_projectInstallFullPathWithEnv, AppSettingsFileName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //მომხმარებელი განახლების მოთხოვნაში არ მოდის: მფლობელს ერთი ნაბიჯი ცვლის, რომელიც Linux-ზე მას დარეგისტრირებული
    //სერვისიდან ადგენს, ნაგულისხმევად (Windows) კი ფაილს აღარავის აძლევს: ის შექმნისთანავე მხოლოდ SYSTEM-ისა და
    //Administrators-ისაა
    [Fact]
    public async Task RunUpdateSettings_WritesOwnerOnlyFileAndChangesItsOwnerBeforeStartingService()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        await File.WriteAllTextAsync(_appSettingsFileFullPath, CreateAppSettings("1"));
        string newAppSettings = CreateAppSettings("2");
        var installer = new FakeInstaller(true, true);

        // Act
        Result result = await installer.RunUpdateSettings(ProjectName, EnvironmentName, AppSettingsFileName,
            newAppSettings, FilesUserName, FilesUserName, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        OwnerOnlyFile.AssertIsOwnerOnly(_appSettingsFileFullPath);
        OwnerOnlyFile.AllowCurrentUserToRead(_appSettingsFileFullPath);
        Assert.Equal(newAppSettings, await File.ReadAllTextAsync(_appSettingsFileFullPath));
        Assert.Equal([
            "StopService", $"ChangeUpdatedSettingsFileOwner {_appSettingsFileFullPath} {ServiceEnvName}",
            "StartService"
        ], installer.Calls);
    }

    //სერვისი ფაილს ვერ წაიკითხავს, ამიტომ განახლება შეცდომით მთავრდება და სერვისი არ ეშვება
    [Fact]
    public async Task RunUpdateSettings_WhenSettingsFileOwnerCanNotBeChanged_ReturnsErrorAndDoesNotStartService()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        var installer = new FakeInstaller(true, true, FakeInstaller.ChangeUpdatedSettingsFileOwnerStep);

        // Act
        Result result = await installer.RunUpdateSettings(ProjectName, EnvironmentName, AppSettingsFileName,
            CreateAppSettings("2"), FilesUserName, FilesUserName, _installFolder);

        // Assert
        Assert.Equal(InstallerErrors.FileOwnerCanNotBeChanged(_appSettingsFileFullPath), result.Error);
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    //არქივში არსებული appsettings.json ჩანაცვლდება, ფაილი კი სერვისის მომხმარებელს გადაეცემა ფოლდერის
    //მფლობელის შეცვლის შემდეგ, რომ chown -R-მა ის აღარ შეცვალოს
    [Fact]
    public async Task RunUpdateService_WritesOwnerOnlyFileAndGivesItToServiceUserAfterFolderOwner()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        string newAppSettings = CreateAppSettings("2");
        var installer = new FakeInstaller(false, false);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            new FileNameAndTextContent(AppSettingsFileName, newAppSettings), "svcuser", FilesUserName, FilesUserName,
            _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.True(result.IsSuccess);
        OwnerOnlyFile.AssertIsOwnerOnly(_appSettingsFileFullPath);
        OwnerOnlyFile.AllowCurrentUserToRead(_appSettingsFileFullPath);
        Assert.Equal(newAppSettings, await File.ReadAllTextAsync(_appSettingsFileFullPath));
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} svcuser merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} svcuser",
            $"ChangeServiceFolderOwner {_projectInstallFullPathWithEnv} svcuser",
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab",
            $"ChangeSettingsFileOwnerToServiceUser {_appSettingsFileFullPath} svcuser", "RegisterService svcuser",
            "StartService"
        ], installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WithoutSettingsFile_DoesNotChangeSettingsFileOwner()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        var installer = new FakeInstaller(false, false);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName, null,
            "svcuser", FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("{}", await File.ReadAllTextAsync(_appSettingsFileFullPath));
        Assert.Equal([
            $"CheckServiceFoldersAreProtected {_installWorkFolder} {_projectInstallFullPath} svcuser merab",
            $"CheckServiceDataFoldersParentsAreProtected {ProjectName} {EnvironmentName} svcuser",
            $"ChangeServiceFolderOwner {_projectInstallFullPathWithEnv} svcuser",
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab", "RegisterService svcuser",
            "StartService"
        ], installer.Calls);
    }

    private static string CreateAppSettings(string appSettingsVersion)
    {
        return $$"""{"VersionInfo":{"AppSettingsVersion":"{{appSettingsVersion}}"},"Secret":"value"}""";
    }
}
