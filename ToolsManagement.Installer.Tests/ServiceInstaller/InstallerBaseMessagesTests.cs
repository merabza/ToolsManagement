using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Domain;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//InstallerBase-ის ყველა საჯარო მეთოდის გზები: რა შეტყობინებებს აგზავნის, რა თანმიმდევრობით და რა შედეგით მთავრდება
public sealed class InstallerBaseMessagesTests : IDisposable
{
    private const string AppSettingsFileName = "appsettings.json";
    private const string ArchiveFileName = "TestApp-archive.zip";
    private const string EnvironmentName = "Prod";
    private const string FilesUserName = "merab";
    private const string ProjectName = "TestApp";
    private const string ServiceEnvName = "TestAppProd";

    private readonly string _appSettingsFileFullPath;
    private readonly string _archiveFileFullName;
    private readonly string _extractedFilesFolder;
    private readonly string _installFolder;
    private readonly string _installWorkFolder;
    private readonly RecordingMessagesDataManager _messages = new();
    private readonly string _projectInstallFullPathWithEnv;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InstallerBaseMessagesTests");

    public InstallerBaseMessagesTests()
    {
        _installFolder = Path.Combine(_root.FullName, "Install");
        _installWorkFolder = Path.Combine(_root.FullName, "Work");
        _extractedFilesFolder = Path.Combine(_installWorkFolder, "TestApp-archive");
        _archiveFileFullName = Path.Combine(_installWorkFolder, ArchiveFileName);
        _projectInstallFullPathWithEnv = Path.Combine(_installFolder, ProjectName, EnvironmentName);
        _appSettingsFileFullPath = Path.Combine(_projectInstallFullPathWithEnv, AppSettingsFileName);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    // ---------- RunUpdateService ----------

    [Fact]
    public async Task RunUpdateService_WhenRunningServiceIsUpdated_ReportsEveryStepAndReturnsVersion()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result<string> result = await RunUpdateService(installer, [5000, 5001]);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(typeof(InstallerBase).Assembly.GetName().Version!.ToString(), result.Value);
        Assert.Equal([
            .. ExtractionMessages(), $"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is running",
            $"Try to stop Service {ServiceEnvName}",
            "Please be patient, the process may take a few seconds, maybe even a minute...",
            $"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is running",
            $"Folder {_projectInstallFullPathWithEnv} already exists",
            $"Try to delete folder {_projectInstallFullPathWithEnv} 1...",
            $"Folder {_projectInstallFullPathWithEnv} 1 deleted successfully", .. InstallMessages(),
            $"Because service {ProjectName}/{ServiceEnvName} is exists, Check if Service registered properly",
            $"Open port 5000 for service {ServiceEnvName}...", $"Open port 5001 for service {ServiceEnvName}...",
            $"Service {ServiceEnvName} is not running"
        ], _messages.Messages);
        //არქივი სამუშაო ფოლდერში რჩება, რომ შემდეგ განახლებაზე მეორედ აღარ მოიქაჩოს
        Assert.True(File.Exists(_archiveFileFullName));
        Assert.Equal(["OpenPort 5000", "OpenPort 5001", "StartService"], installer.Calls[^3..]);
    }

    //ფოლდერი პირველ ცდაზე ვერ წაიშალა (პროცესი ჯერ ისევ იკავებს ფაილს): შეცდომა უბრალო ტექსტად გამოდის და მეორე ცდა
    //წარმატებულია
    [Fact]
    public async Task RunUpdateService_WhenFolderIsDeletedOnSecondTry_WarnsWithPlainTextAndContinues()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false);
        installer.DeleteFailuresBeforeSuccess = 1;

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            .. ExtractionMessages(), $"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is not running",
            $"Folder {_projectInstallFullPathWithEnv} already exists",
            $"Try to delete folder {_projectInstallFullPathWithEnv} 1...",
            $"Folder {_projectInstallFullPathWithEnv} could not deleted on try 1",
            "Files could not be deleted: Access to the path 'clrjit.dll' is denied.", "waiting for 3 seconds...",
            $"Try to delete folder {_projectInstallFullPathWithEnv} 2...",
            $"Folder {_projectInstallFullPathWithEnv} 2 deleted successfully", .. InstallMessages(),
            $"Because service {ProjectName}/{ServiceEnvName} is exists, Check if Service registered properly",
            $"Service {ServiceEnvName} is not running"
        ], _messages.Messages);
    }

    [Fact]
    public async Task RunUpdateService_WhenFolderCanNotBeDeleted_TriesTenTimesAndReturnsError()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false);
        installer.DeleteFailuresBeforeSuccess = 100;

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.FolderCanNotBeDeleted(_projectInstallFullPathWithEnv), result.Error);
        List<string> expected =
        [
            .. ExtractionMessages(), $"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is not running",
            $"Folder {_projectInstallFullPathWithEnv} already exists"
        ];
        for (int i = 1; i <= 10; i++)
        {
            expected.Add($"Try to delete folder {_projectInstallFullPathWithEnv} {i}...");
            expected.Add($"Folder {_projectInstallFullPathWithEnv} could not deleted on try {i}");
            expected.Add("Files could not be deleted: Access to the path 'clrjit.dll' is denied.");
            expected.Add("waiting for 3 seconds...");
        }

        expected.Add(InstallerErrors.FolderCanNotBeDeleted(_projectInstallFullPathWithEnv).Description);
        Assert.Equal(expected, _messages.Messages);
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    //ახალი სერვისი: ძველი ფოლდერი არ არის, სერვისი რეგისტრირდება და ეშვება
    [Fact]
    public async Task RunUpdateService_WhenServiceDoesNotExist_RegistersAndStartsIt()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            .. ExtractionMessages(), $"Service {ServiceEnvName} is not exists", .. InstallMessages(),
            $"registering service {ServiceEnvName}...", $"Service {ServiceEnvName} is not running"
        ], _messages.Messages);
        Assert.Equal([$"RegisterService {FilesUserName}", "StartService"], installer.Calls[^2..]);
        Assert.DoesNotContain("IsServiceRegisteredProperly", installer.Calls);
    }

    //წინა ინსტალაციის ნარჩენი სამუშაო ფოლდერში ჯერ იშლება
    [Fact]
    public async Task RunUpdateService_WhenExtractedFolderExists_DeletesItFirst()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(_extractedFilesFolder);
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal($"Delete Existing Project files in {_extractedFilesFolder}", _messages.Messages[1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceIsNotRegisteredProperly_RemovesAndRegistersItAgain()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false, registeredProperly: false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Because service {ProjectName}/{ServiceEnvName} is exists, Check if Service registered properly",
            $"Service {ProjectName}/{ServiceEnvName} registration is not properly, so will be removed",
            $"registering service {ServiceEnvName}...", $"Service {ServiceEnvName} is not running"
        ], _messages.Messages[^4..]);
        Assert.Equal(["IsServiceRegisteredProperly", "RemoveService", $"RegisterService {FilesUserName}", "StartService"],
            installer.Calls[^4..]);
    }

    [Fact]
    public async Task RunUpdateService_WhenRunningServiceCanNotBeStopped_ReturnsErrorBeforeDeletingFolder()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, true, "StopService");

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsNotStopped(ServiceEnvName), result.Error);
        Assert.Equal([
            InstallerErrors.ServiceCanNotBeStopped(ServiceEnvName).Description,
            InstallerErrors.ServiceIsNotStopped(ServiceEnvName).Description
        ], _messages.Messages[^2..]);
        Assert.True(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, "old.txt")));
    }

    //უარისას ან როცა კითხვა შეუძლებელია, განახლება სერვისის გაჩერებამდე და ფაილების წაშლამდე ჩერდება
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunUpdateService_WhenServiceIsDisabledWithoutConsent_ReturnsErrorBeforeTouchingTheService(
        bool canAsk)
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, true);
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = canAsk ? _ => false : null;

        // Act
        Result<string> result = await RunUpdateService(installer, [5000]);

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsDisabled(ServiceEnvName), result.Error);
        Assert.DoesNotContain("StopService", installer.Calls);
        Assert.DoesNotContain("EnableService", installer.Calls);
        Assert.Empty(installer.KilledProcesses);
        Assert.False(Directory.Exists(_extractedFilesFolder));
        Assert.True(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, "old.txt")));
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceIsDisabledAndUserAgrees_EnablesItAfterTheUpdateAndStartsIt()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        var questions = new List<string>();
        FakeInstaller installer = CreateInstaller(true, false);
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = question =>
        {
            questions.Add(question);
            return true;
        };

        // Act
        Result<string> result = await RunUpdateService(installer, [5000]);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Service {ServiceEnvName} is disabled. Continue, and enable and start it after the update?"
        ], questions);
        Assert.Equal(["OpenPort 5000", "EnableService", "StartService"], installer.Calls[^3..]);
        Assert.False(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, "old.txt")));
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceCanNotBeEnabled_ReturnsErrorWithoutStarting()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false, "EnableService");
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = _ => true;

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(FakeInstaller.StepFailedError("EnableService"), result.Error);
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceIsNotDisabled_DoesNotAsk()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        bool asked = false;
        FakeInstaller installer = CreateInstaller(true, true);
        installer.ConfirmEnableDisabledService = _ => asked = true;

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(asked);
        Assert.DoesNotContain("EnableService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceFolderOwnerCanNotBeChanged_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, FakeInstaller.ChangeServiceFolderOwnerStep);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.FolderOwnerCanNotBeChanged(_projectInstallFullPathWithEnv), result.Error);
        Assert.Equal(InstallerErrors.FolderOwnerCanNotBeChanged(_projectInstallFullPathWithEnv).Description,
            _messages.Messages[^1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenSettingsFileOwnerCanNotBeChanged_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, FakeInstaller.ChangeSettingsFileOwnerToServiceUserStep);

        // Act
        Result<string> result = await RunUpdateService(installer, [], CreateSettingsFile("2"));

        // Assert
        Assert.Equal(InstallerErrors.FileOwnerCanNotBeChanged(_appSettingsFileFullPath), result.Error);
        Assert.Equal(InstallerErrors.FileOwnerCanNotBeChanged(_appSettingsFileFullPath).Description,
            _messages.Messages[^1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenRegistrationCheckFails_ReturnsBothErrors()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false, "IsServiceRegisteredProperly");

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(
            [FakeInstaller.StepFailedError("IsServiceRegisteredProperly"), InstallerErrors.IsServiceRegisteredProperlyError],
            Assert.IsType<ValidationError>(result.Error).Errors);
        Assert.DoesNotContain("RemoveService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WhenImproperServiceCanNotBeRemoved_ReturnsRemoveError()
    {
        // Arrange
        CreateArchiveAndInstalledFolder();
        FakeInstaller installer = CreateInstaller(true, false, "RemoveService", registeredProperly: false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(FakeInstaller.StepFailedError("RemoveService"), result.Error);
        Assert.Equal("RemoveService", installer.Calls[^1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceCanNotBeRegistered_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, "RegisterService");

        // Act
        Result<string> result = await RunUpdateService(installer, [5000]);

        // Assert
        Assert.Equal(InstallerErrors.CannotRegisterService(ServiceEnvName), result.Error);
        Assert.Equal(InstallerErrors.CannotRegisterService(ServiceEnvName).Description, _messages.Messages[^1]);
        Assert.Equal($"RegisterService {FilesUserName}", installer.Calls[^1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenPortCanNotBeOpened_ReturnsErrorWithoutStartingService()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, "OpenPort");

        // Act
        Result<string> result = await RunUpdateService(installer, [5000, 5001]);

        // Assert
        Assert.Equal(InstallerErrors.PortCanNotBeOpened(5000, ServiceEnvName), result.Error);
        Assert.Equal([
            $"Open port 5000 for service {ServiceEnvName}...",
            InstallerErrors.PortCanNotBeOpened(5000, ServiceEnvName).Description
        ], _messages.Messages[^2..]);
        Assert.Equal("OpenPort 5000", installer.Calls[^1]);
    }

    [Fact]
    public async Task RunUpdateService_WhenServiceCanNotBeStarted_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, "StartService");

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStarted(ServiceEnvName), result.Error);
        Assert.Equal([
            InstallerErrors.ServiceCanNotBeStarted(ServiceEnvName).Description,
            InstallerErrors.ServiceCanNotBeStarted(ServiceEnvName).Description
        ], _messages.Messages[^2..]);
    }

    //სამუშაო ფოლდერი ვერ იქმნება (მის ადგილას ფაილია)
    [Fact]
    public async Task RunUpdateService_WhenWorkFolderCanNotBeCreated_ReturnsError()
    {
        // Arrange
        Directory.CreateDirectory(_root.FullName);
        await File.WriteAllTextAsync(_installWorkFolder, "file");
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.InstallerWorkFolderDoesNotCreated(_installWorkFolder), result.Error);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task RunUpdateService_WhenProjectInstallFolderCanNotBeCreated_ReturnsError()
    {
        // Arrange
        Directory.CreateDirectory(_installFolder);
        string projectInstallFullPath = Path.Combine(_installFolder, ProjectName);
        await File.WriteAllTextAsync(projectInstallFullPath, "file");
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateService(installer, []);

        // Assert
        Assert.Equal(InstallerErrors.InstallerInstallFolderDoesNotCreated(projectInstallFullPath), result.Error);
        Assert.Empty(installer.Calls);
    }

    // ---------- RunUpdateApplication ----------

    [Fact]
    public async Task RunUpdateApplication_ReportsEveryStepAndReturnsVersion()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(_extractedFilesFolder);
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Delete Existing Project files in {_extractedFilesFolder}",
            $"Project files is extracted to {_extractedFilesFolder}",
            $"Installer project install folder is {_projectInstallFullPathWithEnv}",
            $"Folder {_projectInstallFullPathWithEnv} already exists",
            $"Try to delete folder {_projectInstallFullPathWithEnv} 1...",
            $"Folder {_projectInstallFullPathWithEnv} deleted successfully",
            $"Install {ProjectName} files to {_projectInstallFullPathWithEnv}...",
            $"Install {ProjectName} files to {_projectInstallFullPathWithEnv}..."
        ], _messages.Messages);
        //არქივი სამუშაო ფოლდერში რჩება, რომ შემდეგ განახლებაზე მეორედ აღარ მოიქაჩოს
        Assert.True(File.Exists(_archiveFileFullName));
        Assert.True(File.Exists(Path.Combine(_projectInstallFullPathWithEnv, $"{ProjectName}.dll")));
    }

    [Fact]
    public async Task RunUpdateApplication_WhenFolderIsDeletedOnSecondTry_WarnsAndContinues()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false);
        installer.DeleteFailuresBeforeSuccess = 1;

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Try to delete folder {_projectInstallFullPathWithEnv} 1...",
            $"Folder {_projectInstallFullPathWithEnv} could not deleted on try 1", "waiting for 3 seconds...",
            $"Try to delete folder {_projectInstallFullPathWithEnv} 2...",
            $"Folder {_projectInstallFullPathWithEnv} deleted successfully"
        ], _messages.Messages[3..8]);
    }

    [Fact]
    public async Task RunUpdateApplication_WhenFolderCanNotBeDeleted_TriesTenTimesAndReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false);
        installer.DeleteFailuresBeforeSuccess = 100;

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.Equal(InstallerErrors.FolderCanNotBeDeleted(_projectInstallFullPathWithEnv), result.Error);
        Assert.Equal(10, _messages.Messages.FindAll(m => m.StartsWith("Try to delete folder", StringComparison.Ordinal))
            .Count);
        Assert.Equal(InstallerErrors.FolderCanNotBeDeleted(_projectInstallFullPathWithEnv).Description,
            _messages.Messages[^1]);
    }

    [Fact]
    public async Task RunUpdateApplication_WhenFolderOwnerCanNotBeChanged_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        FakeInstaller installer = CreateInstaller(false, false, "ChangeFolderOwner");

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.Equal(InstallerErrors.FolderOwnerCanNotBeChanged(_projectInstallFullPathWithEnv), result.Error);
        Assert.Equal(InstallerErrors.FolderOwnerCanNotBeChanged(_projectInstallFullPathWithEnv).Description,
            _messages.Messages[^1]);
    }

    [Fact]
    public async Task RunUpdateApplication_WhenWorkFolderCanNotBeCreated_ReturnsError()
    {
        // Arrange
        await File.WriteAllTextAsync(_installWorkFolder, "file");
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.Equal(InstallerErrors.InstallerWorkFolderDoesNotCreated(_installWorkFolder), result.Error);
    }

    [Fact]
    public async Task RunUpdateApplication_WhenProjectInstallFolderCanNotBeCreated_ReturnsError()
    {
        // Arrange
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        await File.WriteAllTextAsync(_installFolder, "file");
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result<string> result = await RunUpdateApplication(installer);

        // Assert
        Assert.Equal(InstallerErrors.InstallerFolderIsNotExists(_installFolder), result.Error);
    }

    // ---------- RunUpdateSettings ----------

    [Fact]
    public async Task RunUpdateSettings_WhenRunningServiceGetsNewVersion_ReportsEveryStep()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            .. CheckBeforeStartUpdateMessages(), $"Service {ServiceEnvName} is exists",
            $"Service {ServiceEnvName} is running", $"Service {ServiceEnvName} is exists",
            $"Try to stop Service {ServiceEnvName}", $"File {_appSettingsFileFullPath} is exists",
            $"Try to delete File {_appSettingsFileFullPath} 1...",
            $"File {_appSettingsFileFullPath} deleted successfully", $"Service {ServiceEnvName} is not running"
        ], _messages.Messages);
        Assert.Equal(["StopService", $"ChangeUpdatedSettingsFileOwner {_appSettingsFileFullPath} {ServiceEnvName}",
            "StartService"], installer.Calls);
        //SupportTools#35: after the stop, every process still running from the main dll is stopped too
        Assert.Equal([$"{ProjectName} {_projectInstallFullPathWithEnv}"], installer.KilledProcesses);
    }

    //SupportTools#35: a process that systemd does not control (snap's dotnet, an orphan) survives the stop, keeps the
    //old settings and the port; the settings file is not replaced while it cannot be stopped
    [Fact]
    public async Task RunUpdateSettings_WhenTheProcessCanNotBeKilled_ReturnsTheErrorAndKeepsTheSettings()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, true, "KillProcessByPid");

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(CreateAppSettings("1"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceIsDisabledAndUserAgrees_EnablesItAfterTheUpdateAndStartsIt()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, false);
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = _ => true;

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(["EnableService", "StartService"], installer.Calls[^2..]);
        OwnerOnlyFile.AllowCurrentUserToRead(_appSettingsFileFullPath);
        Assert.Equal(CreateAppSettings("2"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceCanNotBeEnabled_ReturnsErrorWithoutStarting()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, false, "EnableService");
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = _ => true;

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(FakeInstaller.StepFailedError("EnableService"), result.Error);
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceIsDisabledWithoutConsent_ReturnsErrorAndKeepsTheSettings()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, true);
        installer.ServiceIsDisabled = true;
        installer.ConfirmEnableDisabledService = _ => false;

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsDisabled(ServiceEnvName), result.Error);
        Assert.Empty(installer.Calls);
        Assert.Equal(CreateAppSettings("1"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    [Fact]
    public async Task RunUpdateSettings_WhenVersionIsAlreadyInstalled_DoesNothing()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("1") + " ");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            .. CheckBeforeStartUpdateMessages(), "Parameters file is already in latest version and not needs update"
        ], _messages.Messages);
        Assert.Empty(installer.Calls);
        Assert.Equal(CreateAppSettings("1"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    //ცარიელი ან ცარიელი სიმბოლოების ვერსია ვერსიად არ ითვლება, ამიტომ ფაილი ახლდება
    [Theory]
    [InlineData("", "")]
    [InlineData(" ", " ")]
    [InlineData("1", "")]
    [InlineData("1", " ")]
    [InlineData("", "1")]
    [InlineData(" ", "1")]
    public async Task RunUpdateSettings_WhenAVersionIsEmpty_UpdatesTheFile(string newVersion, string installedVersion)
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings(installedVersion));
        FakeInstaller installer = CreateInstaller(true, false);
        string newAppSettings = CreateAppSettings(newVersion) + "\n";

        // Act
        Result result = await RunUpdateSettings(installer, newAppSettings);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Contains("StartService", installer.Calls);
        OwnerOnlyFile.AllowCurrentUserToRead(_appSettingsFileFullPath);
        Assert.Equal(newAppSettings, await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    [Fact]
    public async Task RunUpdateSettings_WhenSettingsFileIsMissing_WritesItWithoutDeleting()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        FakeInstaller installer = CreateInstaller(true, false);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(_messages.Messages, m => m.StartsWith("File ", StringComparison.Ordinal));
        Assert.True(File.Exists(_appSettingsFileFullPath));
    }

    [Fact]
    public async Task RunUpdateSettings_WhenInstallFolderIsMissing_ReturnsError()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.InstallerFolderIsNotExists(_installFolder), result.Error);
        Assert.Equal([InstallerErrors.InstallerFolderIsNotExists(_installFolder).Description], _messages.Messages);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenProjectFolderIsMissing_ReturnsError()
    {
        // Arrange
        Directory.CreateDirectory(_installFolder);
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.ProjectInstallerFolderIsNotExists(ProjectName), result.Error);
        Assert.Equal([
            $"Installer install folder is {_installFolder}",
            InstallerErrors.ProjectInstallerFolderIsNotExists(ProjectName).Description
        ], _messages.Messages);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceDoesNotExist_ReturnsError()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsNotExists(ServiceEnvName), result.Error);
        Assert.Equal([
            .. CheckBeforeStartUpdateMessages(), InstallerErrors.ServiceIsNotExists(ServiceEnvName).Description,
            InstallerErrors.ServiceIsNotExists(ServiceEnvName).Description
        ], _messages.Messages);
        Assert.Equal(CreateAppSettings("1"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceCanNotBeStopped_ReturnsStopError()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, true, "StopService");

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStopped(ServiceEnvName), result.Error);
        Assert.Equal(CreateAppSettings("1"), await File.ReadAllTextAsync(_appSettingsFileFullPath));
    }

    //ფაილი სხვა პროცესს უჭირავს: 10 ცდა, შემდეგ შეცდომა
    [WindowsFact]
    public async Task RunUpdateSettings_WhenFileCanNotBeDeleted_TriesTenTimesAndReturnsError()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, false);
        Result result;

        // Act
        await using (new FileStream(_appSettingsFileFullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = await RunUpdateSettings(installer, CreateAppSettings("2"));
        }

        // Assert
        Assert.Equal(InstallerErrors.FileCanNotBeDeleted(_appSettingsFileFullPath), result.Error);
        List<string> expected =
        [
            .. CheckBeforeStartUpdateMessages(), $"Service {ServiceEnvName} is exists",
            $"Service {ServiceEnvName} is not running", $"Service {ServiceEnvName} is exists",
            $"Try to stop Service {ServiceEnvName}", $"File {_appSettingsFileFullPath} is exists"
        ];
        for (int i = 1; i <= 10; i++)
        {
            expected.Add($"Try to delete File {_appSettingsFileFullPath} {i}...");
            expected.Add($"File {_appSettingsFileFullPath} could not deleted on try {i}");
            expected.Add("waiting for 3 seconds...");
        }

        expected.Add(InstallerErrors.FileCanNotBeDeleted(_appSettingsFileFullPath).Description);
        Assert.Equal(expected, _messages.Messages);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenFileOwnerCanNotBeChanged_ReturnsErrorWithoutStartingService()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, false, FakeInstaller.ChangeUpdatedSettingsFileOwnerStep);

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.FileOwnerCanNotBeChanged(_appSettingsFileFullPath), result.Error);
        Assert.DoesNotContain("StartService", installer.Calls);
    }

    [Fact]
    public async Task RunUpdateSettings_WhenServiceCanNotBeStarted_ReturnsErrorWithProjectName()
    {
        // Arrange
        await CreateInstalledSettings(CreateAppSettings("1"));
        FakeInstaller installer = CreateInstaller(true, false, "StartService");

        // Act
        Result result = await RunUpdateSettings(installer, CreateAppSettings("2"));

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStarted(ProjectName), result.Error);
        Assert.Equal([
            InstallerErrors.ServiceCanNotBeStarted(ServiceEnvName).Description,
            InstallerErrors.ServiceCanNotBeStarted(ProjectName).Description
        ], _messages.Messages[^2..]);
    }

    // ---------- Stop / Start ----------

    [Fact]
    public async Task Stop_WhenServiceDoesNotExist_ReturnsError()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result result = await installer.Stop(ProjectName, EnvironmentName);

        // Assert
        Assert.Equal(InstallerErrors.ServiceIsNotExists(ServiceEnvName), result.Error);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Stop_WhenServiceIsNotRunning_SucceedsWithoutStopping()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, false);

        // Act
        Result result = await installer.Stop(ProjectName, EnvironmentName);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is not running"],
            _messages.Messages);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Stop_WhenServiceIsRunning_StopsIt()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await installer.Stop(ProjectName, EnvironmentName);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Service {ServiceEnvName} is exists", $"Service {ServiceEnvName} is running"],
            _messages.Messages);
        Assert.Equal(["StopService"], installer.Calls);
    }

    [Fact]
    public async Task Stop_WhenStopServiceFails_ReturnsError()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, true, "StopService");

        // Act
        Result result = await installer.Stop(ProjectName, EnvironmentName);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStopped(ServiceEnvName), result.Error);
    }

    [Fact]
    public async Task Start_WhenServiceIsRunning_SucceedsWithoutStarting()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await installer.Start(ProjectName, EnvironmentName);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Service {ServiceEnvName} is running"], _messages.Messages);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Start_WhenServiceIsNotRunning_StartsIt()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, false);

        // Act
        Result result = await installer.Start(ProjectName, EnvironmentName);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Service {ServiceEnvName} is not running"], _messages.Messages);
        Assert.Equal(["StartService"], installer.Calls);
    }

    [Fact]
    public async Task Start_WhenStartServiceFails_ReturnsError()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, false, "StartService");

        // Act
        Result result = await installer.Start(ProjectName, EnvironmentName);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStarted(ServiceEnvName), result.Error);
    }

    // ---------- RemoveProjectAndService / RemoveProject ----------

    [Fact]
    public async Task RemoveProjectAndService_WhenNotAService_RemovesOnlyTheProject()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, false, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Remove project {ProjectName} started...", $"Deleting files {ProjectName}..."],
            _messages.Messages);
        Assert.Equal([$"DeleteFolderRecursively {_projectInstallFullPathWithEnv}"], installer.Calls);
        Assert.False(Directory.Exists(_projectInstallFullPathWithEnv));
    }

    [Fact]
    public async Task RemoveProjectAndService_WhenServiceIsRunning_StopsRemovesAndDeletes()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        FakeInstaller installer = CreateInstaller(true, true);

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, true, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Remove service {ServiceEnvName} started...", $"Service {ServiceEnvName} is exists",
            $"Service {ServiceEnvName} is running", $"Service {ServiceEnvName} is exists",
            $"Service {ServiceEnvName} is running", $"Remove project {ProjectName} started...",
            $"Deleting files {ProjectName}..."
        ], _messages.Messages);
    }

    [Fact]
    public async Task RemoveProjectAndService_WhenServiceIsNotRunning_RemovesWithoutStopping()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, false);

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, true, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([
            $"Remove service {ServiceEnvName} started...", $"Service {ServiceEnvName} is exists",
            $"Service {ServiceEnvName} is not running", $"Remove project {ProjectName} started...",
            $"Deleting files {ProjectName}..."
        ], _messages.Messages);
        Assert.Equal(["RemoveService"], installer.Calls);
    }

    [Fact]
    public async Task RemoveProjectAndService_WhenServiceDoesNotExist_StillTriesToRemoveIt()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, true, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal([$"Remove service {ServiceEnvName} started...", $"Service {ServiceEnvName} is not exists"],
            _messages.Messages[..2]);
        Assert.Equal(["RemoveService"], installer.Calls);
    }

    [Fact]
    public async Task RemoveProjectAndService_WhenServiceCanNotBeStopped_ReturnsError()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(true, true, "StopService");

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, true, _installFolder);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeStopped(ServiceEnvName), result.Error);
        Assert.Equal(["StopService"], installer.Calls);
    }

    [Fact]
    public async Task RemoveProjectAndService_WhenServiceCanNotBeRemoved_ReturnsError()
    {
        // Arrange
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        FakeInstaller installer = CreateInstaller(true, false, "RemoveService");

        // Act
        Result result = await installer.RemoveProjectAndService(ProjectName, EnvironmentName, true, _installFolder);

        // Assert
        Assert.Equal(InstallerErrors.ServiceCanNotBeRemoved(ServiceEnvName), result.Error);
        Assert.True(Directory.Exists(_projectInstallFullPathWithEnv));
    }

    [Fact]
    public async Task RemoveProject_WhenFolderIsMissing_Succeeds()
    {
        // Arrange
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result result = await installer.RemoveProject(ProjectName, EnvironmentName, _installFolder);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(installer.Calls);
        Assert.True(Directory.Exists(_installFolder));
    }

    [Fact]
    public async Task RemoveProject_WhenInstallFolderCanNotBeCreated_ReturnsError()
    {
        // Arrange
        await File.WriteAllTextAsync(_installFolder, "file");
        FakeInstaller installer = CreateInstaller(false, false);

        // Act
        Result result = await installer.RemoveProject(ProjectName, EnvironmentName, _installFolder);

        // Assert
        Assert.Equal(InstallerErrors.InstallerFolderIsNotExists(_installFolder), result.Error);
        Assert.Equal([
            $"Remove project {ProjectName} started...",
            InstallerErrors.InstallerFolderIsNotExists(_installFolder).Description
        ], _messages.Messages);
    }

    // ---------- helpers ----------

    private FakeInstaller CreateInstaller(bool serviceExists, bool serviceIsRunning, string? failingStep = null,
        bool registeredProperly = true)
    {
        var installer = new FakeInstaller(serviceExists, serviceIsRunning, failingStep, _messages)
        {
            DeleteRetryDelay = TimeSpan.Zero, RegisteredProperly = registeredProperly
        };
        if (failingStep is not null)
        {
            installer.FailingSteps.Add(failingStep);
        }

        return installer;
    }

    private ValueTask<Result<string>> RunUpdateService(FakeInstaller installer, IReadOnlyCollection<int> ports,
        FileNameAndTextContent? appSettingsFile = null)
    {
        return installer.RunUpdateService(ArchiveFileName, ProjectName, EnvironmentName, appSettingsFile,
            FilesUserName, FilesUserName, FilesUserName, _installWorkFolder, _installFolder, null, null, ports);
    }

    private ValueTask<Result<string>> RunUpdateApplication(FakeInstaller installer)
    {
        return installer.RunUpdateApplication(ArchiveFileName, ProjectName, EnvironmentName, FilesUserName,
            FilesUserName, _installWorkFolder, _installFolder);
    }

    private ValueTask<Result> RunUpdateSettings(FakeInstaller installer, string appSettingsFileBody)
    {
        return installer.RunUpdateSettings(ProjectName, EnvironmentName, AppSettingsFileName, appSettingsFileBody,
            FilesUserName, FilesUserName, _installFolder);
    }

    private void CreateArchiveAndInstalledFolder()
    {
        TestProgramArchive.Create(_installWorkFolder, ArchiveFileName, ProjectName);
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        File.WriteAllText(Path.Combine(_projectInstallFullPathWithEnv, "old.txt"), "installed");
    }

    private async Task CreateInstalledSettings(string body)
    {
        Directory.CreateDirectory(_projectInstallFullPathWithEnv);
        await File.WriteAllTextAsync(_appSettingsFileFullPath, body);
    }

    private static FileNameAndTextContent CreateSettingsFile(string version)
    {
        return new FileNameAndTextContent(AppSettingsFileName, CreateAppSettings(version));
    }

    private static string CreateAppSettings(string version)
    {
        return $$$"""{"VersionInfo":{"AppSettingsVersion":"{{{version}}}"}}""";
    }

    private List<string> CheckBeforeStartUpdateMessages()
    {
        return
        [
            $"Installer install folder is {_installFolder}",
            $"Project install folder is {_projectInstallFullPathWithEnv}"
        ];
    }

    private List<string> ExtractionMessages()
    {
        return
        [
            $"Installer project install folder is {_projectInstallFullPathWithEnv}",
            $"Project files is extracted to {_extractedFilesFolder}"
        ];
    }

    private List<string> InstallMessages()
    {
        return
        [
            $"Install {ProjectName} files to {_projectInstallFullPathWithEnv}...",
            $"Move Files from {_extractedFilesFolder} to {_projectInstallFullPathWithEnv}...",
            $"WriteAllTextToPath {_projectInstallFullPathWithEnv}...",
            $"Change Owner for Path {_projectInstallFullPathWithEnv} for service user {FilesUserName} (files user {FilesUserName}, group {FilesUserName})"
        ];
    }
}
