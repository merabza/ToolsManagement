using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//პარამეტრების ფაილის ჩაწერა ინსტალაციის ორივე გზაზე: ფაილი მხოლოდ მფლობელისთვისაა (Linux-ზე 600) და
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
    private readonly string _projectInstallFullPathWithEnv;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InstallerBaseSettingsFileTests");

    public InstallerBaseSettingsFileTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _projectInstallFullPathWithEnv = Path.Combine(_installFolder, ProjectName, EnvironmentName);
        _appSettingsFileFullPath = Path.Combine(_projectInstallFullPathWithEnv, AppSettingsFileName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Fact]
    public async Task RunUpdateSettings_WritesOwnerOnlyFileAndGivesItToServiceUserAfterFilesUser()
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
        Assert.Equal(newAppSettings, await File.ReadAllTextAsync(_appSettingsFileFullPath));
        UnixFileModeAssert.OwnerOnlyOnUnix(_appSettingsFileFullPath);
        //მომხმარებელი განახლების მოთხოვნაში არ მოდის, ამიტომ ინსტალერი მას თვითონ ადგენს (null)
        Assert.Equal([
            "StopService", $"ChangeOneFileOwner {_appSettingsFileFullPath} merab:merab",
            $"ChangeSettingsFileOwnerToServiceUser {_appSettingsFileFullPath} {ServiceEnvName} (null)", "StartService"
        ], installer.Calls);
    }

    //სერვისი ფაილს ვერ წაიკითხავს, ამიტომ განახლება შეცდომით მთავრდება და სერვისი არ ეშვება
    [Fact]
    public async Task RunUpdateSettings_WhenSettingsFileOwnerCanNotBeChanged_ReturnsErrorAndDoesNotStartService()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        var installer = new FakeInstaller(true, true, false);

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
        CreateProgramArchive();
        string newAppSettings = CreateAppSettings("2");
        var installer = new FakeInstaller(false, false);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName,
            new FileNameAndTextContent(AppSettingsFileName, newAppSettings), "svcuser", FilesUserName, FilesUserName,
            _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(newAppSettings, await File.ReadAllTextAsync(_appSettingsFileFullPath));
        UnixFileModeAssert.OwnerOnlyOnUnix(_appSettingsFileFullPath);
        Assert.Equal([
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab",
            $"ChangeSettingsFileOwnerToServiceUser {_appSettingsFileFullPath} {ServiceEnvName} svcuser",
            "RegisterService svcuser", "StartService"
        ], installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WithoutSettingsFile_DoesNotChangeSettingsFileOwner()
    {
        // Arrange
        CreateProgramArchive();
        var installer = new FakeInstaller(false, false);

        // Act
        Result<string> result = await installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName, null,
            "svcuser", FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("{}", await File.ReadAllTextAsync(_appSettingsFileFullPath));
        Assert.Equal([
            $"ChangeFolderOwner {_projectInstallFullPathWithEnv} merab:merab", "RegisterService svcuser", "StartService"
        ], installer.Calls);
    }

    private static string CreateAppSettings(string appSettingsVersion)
    {
        return $$"""{"VersionInfo":{"AppSettingsVersion":"{{appSettingsVersion}}"},"Secret":"value"}""";
    }

    //პროგრამის არქივი, როგორსაც ინსტალერი სამუშაო ფოლდერში იღებს: მთავარი dll (ვერსიის დასადგენად ნებისმიერი
    //ნამდვილი assembly გამოდგება) და publish-ის appsettings.json
    private void CreateProgramArchive()
    {
        Directory.CreateDirectory(_installWorkFolder);
        using ZipArchive archive = ZipFile.Open(Path.Combine(_installWorkFolder, ArchiveFileName),
            ZipArchiveMode.Create);
        archive.CreateEntryFromFile(typeof(InstallerBase).Assembly.Location, $"{ProjectName}.dll");
        ZipArchiveEntry appSettingsEntry = archive.CreateEntry(AppSettingsFileName);
        using var writer = new StreamWriter(appSettingsEntry.Open());
        writer.Write("{}");
    }
}
