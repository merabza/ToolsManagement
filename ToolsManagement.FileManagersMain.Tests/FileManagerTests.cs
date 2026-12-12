using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ConnectionTools.ConnectTools;
using Microsoft.Extensions.Logging;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SystemToolsShared;

namespace ToolsManagement.FileManagersMain.Tests;

public sealed class FileManagerTests : IDisposable
{
    //A failure that is not retried returns well within this; a retried one takes several seconds
    private static readonly TimeSpan RetryFreeLimit = TimeSpan.FromSeconds(3);

    private readonly RecordingLogger _logger = new();

    private readonly string _tempDir =
        Path.Combine(Path.GetTempPath(), "FileManagersMainTests", Guid.NewGuid().ToString("N"));

    public FileManagerTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch (IOException)
        {
            //The temporary folder may still be in use; the operating system cleans it up
        }
    }

    private string CreateTempFile(string name, string content = "data")
    {
        string path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<bool> WaitUntil(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(10);
        }

        return condition();
    }

    private static string CaptureConsole(Func<bool> action, out bool result)
    {
        TextWriter original = Console.Out;
        // ReSharper disable once using
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        Console.SetOut(writer);
        try
        {
            result = action();
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString();
    }

    [Fact]
    public void BaseQueries_ReturnEmptyResults()
    {
        // Arrange
        var fileManager = new PlainFileManager(_logger);

        // Act & Assert
        Assert.Equal(Path.DirectorySeparatorChar, fileManager.DirectorySeparatorChar);
        Assert.Empty(fileManager.GetFilesWithInfo("dir", "*.txt"));
        Assert.Empty(fileManager.GetFileNames("dir", "*.txt"));
        Assert.Empty(fileManager.GetFolderNames("dir", "*"));
        Assert.Null(fileManager.GetTextFileContent("a.txt"));
        Assert.Null(fileManager.GetOneFileWithInfo("dir", "a.txt"));
        DirectoryEntries entries = fileManager.GetDirectoryEntries("dir");
        Assert.Empty(entries.FolderNames);
        Assert.Empty(entries.Files);
    }

    [Fact]
    public void BaseOperations_ReportFailure()
    {
        // Arrange
        var fileManager = new PlainFileManager(_logger);

        // Act & Assert
        Assert.False(fileManager.CallDeleteFile("a.txt"));
        Assert.False(fileManager.DeleteFile("dir", "a.txt"));
        Assert.False(fileManager.UploadFile("a.txt", "tmp"));
        Assert.False(fileManager.UploadFile("local", "a.txt", "dir", "b.txt", "tmp"));
        Assert.False(fileManager.UploadContentToTextFile("text", "a.txt"));
        Assert.False(fileManager.DownloadFile("a.txt", "tmp", "dir"));
        Assert.False(fileManager.DownloadFile("dir", "a.txt", "local", "b.txt", "tmp"));
        Assert.False(fileManager.RenameFile("dir", "a.txt", "b.txt"));
        Assert.False(fileManager.RenameFolder("dir", "a", "b"));
        Assert.False(fileManager.CallCreateDirectory("dir"));
        Assert.False(fileManager.CreateDirectory("root", "dir"));
        Assert.False(fileManager.CreateFolderIfNotExists("dir"));
        Assert.False(fileManager.DeleteDirectory("root", "dir", true));
        Assert.False(fileManager.DeleteDirectory("root", true));
        Assert.False(fileManager.CallDirectoryExists("dir"));
        Assert.False(fileManager.DirectoryExists("root", "dir"));
        Assert.False(fileManager.FileExists("root", "a.txt"));
    }

    [Fact]
    public async Task UploadContentToTextFileAsync_ByDefault_ReturnsFalse()
    {
        // Arrange
        var fileManager = new PlainFileManager(_logger);

        // Act
        bool result = await fileManager.UploadContentToTextFileAsync("text", "a.txt", CancellationToken.None);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void GetPath_IsNotImplemented()
    {
        // Arrange
        var fileManager = new PlainFileManager(_logger);

        // Act & Assert
        Assert.Throws<NotImplementedException>(() => fileManager.GetPath("dir", "a.txt"));
    }

    [Fact]
    public void GetDirectoryEntries_ByDefault_CombinesFolderAndFileListingsWithoutMask()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FolderNames.Add("sub");
        fileManager.Files.Add(new MyFileInfo("a.txt", 5));

        // Act
        DirectoryEntries entries = fileManager.GetDirectoryEntries("dir");

        // Assert
        Assert.Equal("sub", Assert.Single(entries.FolderNames));
        Assert.Equal(5, Assert.Single(entries.Files).FileLength);
        string[] expectedCalls = ["folders:dir:", "infos:dir:"];
        Assert.Equal(expectedCalls, fileManager.Calls);
    }

    [Theory]
    [InlineData("a", "b", "a/b")]
    [InlineData("a/", "b", "a/b")]
    [InlineData(null, "b", "b")]
    [InlineData("a", null, "a")]
    public void PathCombine_JoinsWithStorageSeparator(string? path1, string? path2, string expected)
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        string result = fileManager.PathCombine(path1, path2);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void PathCombine_BothPathsNull_Throws()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act & Assert
        var exception = Assert.Throws<Exception>(() => fileManager.PathCombine(null, null));
        Assert.Equal("Both paths are null in PathCombine", exception.Message);
    }

    [Fact]
    public void GetFilesByMask_WithPrefixDateMaskAndSuffix_ParsesOnlyMatchingFiles()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.AddRange(["db_20240102.bak", "db_20240105.bak", "other.bak", "db_20240106.zip"]);

        // Act
        List<BuFileInfo> files = fileManager.GetFilesByMask("db_", "yyyyMMdd", ".bak");

        // Assert
        Assert.Equal(["db_20240102.bak", "db_20240105.bak"], files.Select(file => file.FileName));
        Assert.Equal(new DateTime(2024, 1, 5, 0, 0, 0, DateTimeKind.Unspecified), files[1].FileDateTime);
        Assert.Equal("files::db_????????.bak", Assert.Single(fileManager.Calls));
    }

    [Fact]
    public void GetFilesByMask_DateMaskUnderscores_StayInSearchPattern()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        fileManager.GetFilesByMask("db_", "yyyyMMdd_HHmm", ".bak");

        // Assert
        Assert.Equal("files::db_????????_????.bak", Assert.Single(fileManager.Calls));
    }

    [Fact]
    public void GetLastFileInfo_ReturnsNewestMatchingFile()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.AddRange(["db_20240105.bak", "db_20240107.bak", "db_20240102.bak"]);

        // Act
        BuFileInfo? lastFile = fileManager.GetLastFileInfo("db_", "yyyyMMdd", ".bak");

        // Assert
        Assert.Equal("db_20240107.bak", lastFile?.FileName);
    }

    [Theory]
    [InlineData(true, "db_20240102030405.bak")]
    [InlineData(false, "db_20240102030405")]
    public void GetFilesByMask_WithMaskManager_UsesManagerMaskAndDates(bool isOriginal, string originalName)
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.Add("db_20240102030405.bak");
        var maskManager = new MaskManager("db", "yyyyMMddHHmmss");

        // Act
        BuFileInfo[] files = fileManager.GetFilesByMask(7, maskManager, "bak", isOriginal);

        // Assert
        BuFileInfo file = Assert.Single(files);
        Assert.Equal(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), file.FileDateTime);
        Assert.Equal(7, file.FileManagerId);
        Assert.Equal(originalName, file.OriginalFileName);
        Assert.Equal("files::" + maskManager.GetFullMask("bak"), Assert.Single(fileManager.Calls));
    }

    [Fact]
    public void RemoveRedundantFiles_WithoutSchema_LogsWarningAndDeletesNothing()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.Add("db_20200101.bak");

        // Act
        fileManager.RemoveRedundantFiles("db_", "yyyyMMdd", ".bak", null);

        // Assert
        Assert.Empty(fileManager.DeletedFiles);
        Assert.True(_logger.Contains(LogLevel.Warning, "Invalid Smart Schema Cannot Delete old file."));
    }

    [Fact]
    public void RemoveRedundantFiles_WithSchema_DeletesFilesTheSchemaDoesNotPreserve()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.AddRange(["db_20200103.bak", "db_20200101.bak", "db_20200102.bak"]);
        var smartSchema = new SmartSchema
        {
            LastPreserveCount = 1,
            Details = [new SmartSchemaDetail { PeriodType = EPeriodType.Day, PreserveCount = 1 }]
        };

        // Act
        fileManager.RemoveRedundantFiles("db_", "yyyyMMdd", ".bak", smartSchema);

        // Assert
        string[] expectedDeleted = ["db_20200101.bak", "db_20200102.bak"];
        Assert.Equal(expectedDeleted, fileManager.DeletedFiles);
        Assert.True(_logger.Contains(LogLevel.Information, "Deleted old file db_20200101.bak."));
    }

    [Fact]
    public void ContainsFile_ChecksLocalFileSystem()
    {
        // Arrange
        var fileManager = new PlainFileManager(_logger);
        string existing = CreateTempFile("a.txt");

        // Act & Assert
        Assert.True(fileManager.ContainsFile(existing));
        Assert.False(fileManager.ContainsFile(Path.Combine(_tempDir, "missing.txt")));
    }

    [Fact]
    public void CopyFile_CopiesToNewFile()
    {
        // Arrange
        string source = CreateTempFile("a.txt", "copy me");
        string destination = Path.Combine(_tempDir, "b.txt");

        // Act
        bool result = PlainFileManager.CallCopyFile(source, destination, _logger);

        // Assert
        Assert.True(result);
        Assert.Equal("copy me", File.ReadAllText(destination));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void CopyFile_ExistingDestination_FailsAtOnceAndLogsError()
    {
        // Arrange
        string source = CreateTempFile("a.txt");
        string destination = CreateTempFile("b.txt", "keep");

        // Act
        var stopwatch = Stopwatch.StartNew();
        bool result = PlainFileManager.CallCopyFile(source, destination, _logger);
        stopwatch.Stop();

        // Assert: only a missing folder is retried, other errors fail immediately
        Assert.False(result);
        Assert.Equal("keep", File.ReadAllText(destination));
        Assert.True(_logger.ContainsException<IOException>());
        Assert.True(stopwatch.Elapsed < RetryFreeLimit);
    }

    [Fact]
    public async Task CopyFile_DestinationFolderAppearsBeforeRetry_Succeeds()
    {
        // Arrange
        string source = CreateTempFile("a.txt", "late");
        string folder = Path.Combine(_tempDir, "later");
        string destination = Path.Combine(folder, "b.txt");

        // Act: the first attempt fails, the folder is created before the retry
        Task<bool> copy = Task.Run(() => PlainFileManager.CallCopyFile(source, destination, _logger));
        Assert.True(await WaitUntil(() => _logger.Contains(LogLevel.Error, "File copy Failed. currentAttempt: ")));
        Directory.CreateDirectory(folder);
        bool result = await copy.WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        Assert.True(result);
        Assert.Equal("late", await File.ReadAllTextAsync(destination));
        Assert.True(_logger.ContainsException<DirectoryNotFoundException>());
    }

    [Fact]
    public async Task StaticDeleteFile_FolderAppearsBeforeRetry_Succeeds()
    {
        // Arrange
        string folder = Path.Combine(_tempDir, "later");
        string file = Path.Combine(folder, "a.txt");

        // Act
        Task<bool> delete = Task.Run(() => PlainFileManager.CallStaticDeleteFile(file, _logger));
        Assert.True(await WaitUntil(() => _logger.Contains(LogLevel.Error, "File delete Failed. currentAttempt: ")));
        Directory.CreateDirectory(folder);
        bool result = await delete.WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        Assert.True(result);
        Assert.True(_logger.ContainsException<DirectoryNotFoundException>());
    }

    [Fact]
    public async Task RenameFile_DestinationFolderAppearsBeforeRetry_Succeeds()
    {
        // Arrange
        string source = CreateTempFile("a.txt", "late");
        string folder = Path.Combine(_tempDir, "later");
        string destination = Path.Combine(folder, "b.txt");

        // Act
        Task<bool> rename = Task.Run(() => PlainFileManager.CallRenameFile(source, destination, _logger));
        Assert.True(await WaitUntil(() => _logger.Contains(LogLevel.Error, "File move Failed. currentAttempt: ")));
        Directory.CreateDirectory(folder);
        bool result = await rename.WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        Assert.True(result);
        Assert.Equal("late", await File.ReadAllTextAsync(destination));
        Assert.True(_logger.ContainsException<DirectoryNotFoundException>());
    }

    [Fact]
    public void StaticDeleteFile_RemovesFile()
    {
        // Arrange
        string file = CreateTempFile("a.txt");

        // Act
        bool result = PlainFileManager.CallStaticDeleteFile(file, _logger);

        // Assert
        Assert.True(result);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void StaticDeleteFile_LockedFile_ReturnsFalse()
    {
        // Arrange
        string file = CreateTempFile("a.txt");

        // Act
        bool result;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = PlainFileManager.CallStaticDeleteFile(file, _logger);
        }

        // Assert
        Assert.False(result);
        Assert.True(File.Exists(file));
        Assert.True(_logger.ContainsException<IOException>());
    }

    [Fact]
    public void RenameFile_MovesFile()
    {
        // Arrange
        string source = CreateTempFile("a.txt", "move me");
        string destination = Path.Combine(_tempDir, "b.txt");

        // Act
        bool result = PlainFileManager.CallRenameFile(source, destination, _logger);

        // Assert
        Assert.True(result);
        Assert.False(File.Exists(source));
        Assert.Equal("move me", File.ReadAllText(destination));
    }

    [Fact]
    public void RenameFile_ExistingDestination_FailsAtOnceAndLogsError()
    {
        // Arrange
        string source = CreateTempFile("a.txt");
        string destination = CreateTempFile("b.txt");

        // Act
        var stopwatch = Stopwatch.StartNew();
        bool result = PlainFileManager.CallRenameFile(source, destination, _logger);
        stopwatch.Stop();

        // Assert
        Assert.False(result);
        Assert.True(File.Exists(source));
        Assert.True(_logger.ContainsException<IOException>());
        Assert.True(stopwatch.Elapsed < RetryFreeLimit);
    }

    [Fact]
    public void RenameFolder_MovesFolder()
    {
        // Arrange
        string source = Directory.CreateDirectory(Path.Combine(_tempDir, "from")).FullName;
        string destination = Path.Combine(_tempDir, "to");

        // Act
        bool result = PlainFileManager.CallRenameFolder(source, destination, _logger);

        // Assert
        Assert.True(result);
        Assert.False(Directory.Exists(source));
        Assert.True(Directory.Exists(destination));
    }

    [Fact]
    public void RenameFolder_MissingSource_ReturnsFalse()
    {
        // Act
        bool result = PlainFileManager.CallRenameFolder(Path.Combine(_tempDir, "missing"),
            Path.Combine(_tempDir, "to"), _logger);

        // Assert
        Assert.False(result);
        Assert.True(_logger.ContainsException<DirectoryNotFoundException>());
    }

    [Fact]
    public void CareCreateDirectory_ExistingFolder_StopsWithWarning()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.ExistingDirectories.Add("new");

        // Act
        string output = CaptureConsole(() => fileManager.CareCreateDirectory("new"), out bool result);

        // Assert
        Assert.False(result);
        Assert.Contains("Care Create Directory new", output, StringComparison.Ordinal);
        Assert.True(_logger.Contains(LogLevel.Warning, "Folder with name new already exists. Process Stopped"));
        Assert.DoesNotContain("create:new", fileManager.Calls);
    }

    [Fact]
    public void CareCreateDirectory_CreationFails_StopsWithWarning()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger) { CreateDirectoryResult = false };

        // Act
        string output = CaptureConsole(() => fileManager.CareCreateDirectory("new"), out bool result);

        // Assert
        Assert.False(result);
        Assert.Contains("Directory new does not exists", output, StringComparison.Ordinal);
        Assert.True(_logger.Contains(LogLevel.Warning, "Folder with name new cannot created. Process Stopped"));
    }

    [Fact]
    public void CareCreateDirectory_NewFolder_IsCreated()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        string output = CaptureConsole(() => fileManager.CareCreateDirectory("new"), out bool result);

        // Assert
        Assert.True(result);
        Assert.Contains("create:new", fileManager.Calls);
        Assert.Contains("Directory new Created", output, StringComparison.Ordinal);
    }

    [Fact]
    public void CareCreateDirectoryInFolder_ExistingFolderAllowed_ReturnsTrue()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.ExistingDirectories.Add("root/new");

        // Act
        string output = CaptureConsole(() => fileManager.CareCreateDirectory("root", "new", true), out bool result);

        // Assert
        Assert.True(result);
        Assert.Contains("Care Create Directory new in root", output, StringComparison.Ordinal);
        Assert.DoesNotContain("create:root:new", fileManager.Calls);
    }

    [Fact]
    public void CareCreateDirectoryInFolder_ExistingFolderNotAllowed_StopsWithWarning()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.ExistingDirectories.Add("root/new");

        // Act
        CaptureConsole(() => fileManager.CareCreateDirectory("root", "new", false), out bool result);

        // Assert
        Assert.False(result);
        Assert.True(_logger.Contains(LogLevel.Warning, "Folder with name new already exists. Process Stopped"));
    }

    [Fact]
    public void CareCreateDirectoryInFolder_CreationFails_StopsWithWarning()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger) { CreateDirectoryResult = false };

        // Act
        CaptureConsole(() => fileManager.CareCreateDirectory("root", "new", false), out bool result);

        // Assert
        Assert.False(result);
        Assert.True(_logger.Contains(LogLevel.Warning, "Folder with name new cannot created. Process Stopped"));
    }

    [Fact]
    public void CareCreateDirectoryInFolder_NewFolder_IsCreated()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        string output = CaptureConsole(() => fileManager.CareCreateDirectory("root", "new", false), out bool result);

        // Assert
        Assert.True(result);
        Assert.Contains("create:root:new", fileManager.Calls);
        Assert.Contains("Directory new Created", output, StringComparison.Ordinal);
    }

    [Fact]
    public void IsFolderEmpty_WithoutFilesAndFolders_ReturnsTrue()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        bool inFolder = fileManager.IsFolderEmpty("root", "sub");
        bool atPath = fileManager.IsFolderEmpty("root/sub");

        // Assert
        Assert.True(inFolder);
        Assert.True(atPath);
        string[] expectedCalls = ["files:root/sub:", "folders:root/sub:", "files:root/sub:", "folders:root/sub:"];
        Assert.Equal(expectedCalls, fileManager.Calls);
    }

    [Fact]
    public void IsFolderEmpty_WithoutParentPath_UsesFolderName()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);

        // Act
        bool result = fileManager.IsFolderEmpty(null, "sub");

        // Assert
        Assert.True(result);
        Assert.Equal("files:sub:", fileManager.Calls[0]);
    }

    [Fact]
    public void IsFolderEmpty_WithFile_ReturnsFalse()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FileNames.Add("a.txt");

        // Act & Assert
        Assert.False(fileManager.IsFolderEmpty("root", "sub"));
        Assert.False(fileManager.IsFolderEmpty("root/sub"));
    }

    [Fact]
    public void IsFolderEmpty_WithSubfolder_ReturnsFalse()
    {
        // Arrange
        var fileManager = new ScriptedFileManager(_logger);
        fileManager.FolderNames.Add("child");

        // Act & Assert
        Assert.False(fileManager.IsFolderEmpty("root", "sub"));
        Assert.False(fileManager.IsFolderEmpty("root/sub"));
    }
}
