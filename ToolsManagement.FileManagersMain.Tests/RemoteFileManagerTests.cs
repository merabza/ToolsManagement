using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ConnectionTools.ConnectTools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SystemToolsShared;

namespace ToolsManagement.FileManagersMain.Tests;

public sealed class RemoteFileManagerTests : IDisposable
{
    private const string ServerRoot = "ftp://host/root";

    private readonly Mock<CTools> _cTools;

    private readonly string _localDir =
        Path.Combine(Path.GetTempPath(), "RemoteFileManagerTests", Guid.NewGuid().ToString("N"));

    private readonly RecordingLogger _logger = new();

    public RemoteFileManagerTests()
    {
        Directory.CreateDirectory(_localDir);
        ConnectToolParameters parameters = ConnectToolParameters.Create(ServerRoot, "user", "pass")!;
        //Calls that a test does not set up fall back to the neutral CTools defaults (empty lists, false, null)
        _cTools = new Mock<CTools>(parameters, NullLogger.Instance, false) { CallBase = true };
        _cTools.SetupGet(cTools => cTools.DirectorySeparatorChar).Returns('/');
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_localDir, true);
        }
        catch (IOException)
        {
            //The temporary folder may still be in use; the operating system cleans it up
        }
    }

    private RemoteFileManager CreateFileManager(bool withLocalPath = true)
    {
        return new RemoteFileManager(_cTools.Object, ServerRoot, false, _logger, withLocalPath ? _localDir : null);
    }

    //Simulates a successful download: the connection tools write the temporary file into the local folder
    private void SetupDownload(string? remoteAfterRootPath, string fileName, string folder, string tempFileName)
    {
        _cTools.Setup(cTools => cTools.DownloadFile(remoteAfterRootPath, fileName, folder, tempFileName))
            .Callback(() =>
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, tempFileName), "downloaded");
            })
            .Returns(true);
    }

    [Fact]
    public void DirectorySeparatorChar_ComesFromConnectionTools()
    {
        // Act & Assert
        Assert.Equal('/', CreateFileManager().DirectorySeparatorChar);
    }

    [Fact]
    public void Listings_DelegateWithoutErrorLogging()
    {
        // Arrange
        List<MyFileInfo> files = [new("a.txt", 5)];
        _cTools.Setup(cTools => cTools.GetFilesWithInfo("dir", "*.txt", false, false)).Returns(files);
        _cTools.Setup(cTools => cTools.GetFiles("dir", "*.txt", false, false)).Returns(["a.txt"]);
        _cTools.Setup(cTools => cTools.GetSubdirectories("dir", "*", false, false)).Returns(["sub"]);
        RemoteFileManager fileManager = CreateFileManager();

        // Act & Assert
        Assert.Same(files, fileManager.GetFilesWithInfo("dir", "*.txt"));
        Assert.Equal("a.txt", Assert.Single(fileManager.GetFileNames("dir", "*.txt")));
        Assert.Equal("sub", Assert.Single(fileManager.GetFolderNames("dir", "*")));
    }

    [Fact]
    public void GetDirectoryEntries_DelegatesToConnectionTools()
    {
        // Arrange
        var entries = new DirectoryEntries(["sub"], [new MyFileInfo("a.txt", 5)]);
        _cTools.Setup(cTools => cTools.GetDirectoryEntries("dir")).Returns(entries);

        // Act & Assert
        Assert.Same(entries, CreateFileManager().GetDirectoryEntries("dir"));
    }

    [Fact]
    public void UploadFile_UploadsUnderTempNameAndRenames()
    {
        // Arrange
        string localFile = Path.Combine(_localDir, "a.txt");
        _cTools.Setup(cTools => cTools.UploadFile(localFile, null, "a.txt.tmp", It.IsAny<bool>())).Returns(true);
        _cTools.Setup(cTools => cTools.Rename(null, "a.txt.tmp", "a.txt")).Returns(true);

        // Act
        bool result = CreateFileManager().UploadFile("a.txt", "tmp");

        // Assert
        Assert.True(result);
        Assert.True(_logger.Contains(LogLevel.Information,
            $"Uploading file from {localFile} to Root Path with temp name a.txt.tmp and FinishName a.txt"));
    }

    [Fact]
    public void UploadFile_WhenRenameFails_ReturnsFalseAndLogsError()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.UploadFile(It.IsAny<string>(), null, "a.txt.tmp", It.IsAny<bool>()))
            .Returns(true);

        // Act
        bool result = CreateFileManager().UploadFile("a.txt", "tmp");

        // Assert
        Assert.False(result);
        Assert.True(_logger.Contains(LogLevel.Error, "Upload file finished with errors"));
    }

    [Fact]
    public void UploadFile_WhenUploadFails_DoesNotRename()
    {
        // Act
        bool result = CreateFileManager().UploadFile("a.txt", "tmp");

        // Assert
        Assert.False(result);
        _cTools.Verify(cTools => cTools.Rename(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
    }

    [Fact]
    public void UploadFileWithPaths_UsesLocalAndRemoteFolders()
    {
        // Arrange
        string localFile = Path.Combine(_localDir, "sub", "a.txt");
        _cTools.Setup(cTools => cTools.UploadFile(localFile, "remote", "b.txt.tmp", It.IsAny<bool>())).Returns(true);
        _cTools.Setup(cTools => cTools.Rename("remote", "b.txt.tmp", "b.txt")).Returns(true);

        // Act
        bool result = CreateFileManager().UploadFile("sub", "a.txt", "remote", "b.txt", "tmp");

        // Assert
        Assert.True(result);
        Assert.True(_logger.Contains(LogLevel.Information, "to remote with temp name b.txt.tmp"));
    }

    [Fact]
    public void UploadFileWithPaths_WithoutLocalSubfolder_UsesLocalRoot()
    {
        // Arrange
        string localFile = Path.Combine(_localDir, "a.txt");
        _cTools.Setup(cTools => cTools.UploadFile(localFile, null, "b.txt.tmp", It.IsAny<bool>())).Returns(true);
        _cTools.Setup(cTools => cTools.Rename(null, "b.txt.tmp", "b.txt")).Returns(true);

        // Act
        bool result = CreateFileManager().UploadFile(null, "a.txt", null, "b.txt", "tmp");

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void UploadAndDownload_WithoutLocalPath_Throw()
    {
        // Arrange
        RemoteFileManager fileManager = CreateFileManager(false);

        // Act & Assert
        Assert.Equal("UploadFile: LocalPatch is null",
            Assert.Throws<Exception>(() => fileManager.UploadFile("a.txt", "tmp")).Message);
        Assert.Equal("UploadFile: LocalPatch is null",
            Assert.Throws<Exception>(() => fileManager.UploadFile(null, "a.txt", null, "b.txt", "tmp")).Message);
        Assert.Equal("DownloadFile: LocalPatch is null",
            Assert.Throws<Exception>(() => fileManager.DownloadFile("a.txt", "tmp")).Message);
        Assert.Equal("DownloadFile: LocalPatch is null",
            Assert.Throws<Exception>(() => fileManager.DownloadFile(null, "a.txt", null, "b.txt", "tmp")).Message);
    }

    [Fact]
    public void DownloadFileWithPaths_DownloadsUnderTempNameAndRenamesToFileName()
    {
        // Arrange
        string folder = Path.Combine(_localDir, "sub");
        SetupDownload("remote", "a.txt", folder, "b.txt.tmp");

        // Act
        bool result = CreateFileManager().DownloadFile("remote", "a.txt", "sub", "b.txt", "tmp");

        // Assert
        Assert.True(result);
        Assert.Equal("downloaded", File.ReadAllText(Path.Combine(folder, "a.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "b.txt.tmp")));
    }

    [Fact]
    public void DownloadFileWithPaths_WithoutLocalSubfolder_UsesLocalRoot()
    {
        // Arrange
        SetupDownload(null, "a.txt", _localDir, "a.txt.tmp");

        // Act
        bool result = CreateFileManager().DownloadFile(null, "a.txt", null, "a.txt", "tmp");

        // Assert
        Assert.True(result);
        Assert.True(File.Exists(Path.Combine(_localDir, "a.txt")));
    }

    [Fact]
    public void DownloadFileWithPaths_WhenDownloadFails_ReturnsFalseAndLogsError()
    {
        // Act
        bool result = CreateFileManager().DownloadFile("remote", "a.txt", null, "a.txt", "tmp");

        // Assert
        Assert.False(result);
        Assert.True(_logger.Contains(LogLevel.Error,
            "DownloadFile file finished with errors: " + Path.Combine(_localDir, "a.txt")));
    }

    [Fact]
    public void DownloadFile_MapsRemoteSubfolderToLocalFolder()
    {
        // Arrange
        string folder = Path.Combine(_localDir, "a", "b");
        SetupDownload("a/b", "f.txt", folder, "f.txt.tmp");

        // Act
        bool result = CreateFileManager().DownloadFile("f.txt", "tmp", "a/b");

        // Assert
        Assert.True(result);
        Assert.True(File.Exists(Path.Combine(folder, "f.txt")));
    }

    [Fact]
    public void DownloadFile_AtRoot_DownloadsIntoLocalRoot()
    {
        // Arrange
        SetupDownload(null, "f.txt", _localDir, "f.txt.tmp");

        // Act
        bool result = CreateFileManager().DownloadFile("f.txt", "tmp");

        // Assert
        Assert.True(result);
        Assert.True(File.Exists(Path.Combine(_localDir, "f.txt")));
    }

    [Fact]
    public void DownloadFile_WhenDownloadFails_ReturnsFalseAndLogsError()
    {
        // Act
        bool result = CreateFileManager().DownloadFile("f.txt", "tmp");

        // Assert
        Assert.False(result);
        Assert.True(_logger.Contains(LogLevel.Error, "DownloadFile file finished with errors"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UploadContentToTextFile_ReturnsConnectionToolsResult(bool uploaded)
    {
        // Arrange
        _cTools.Setup(cTools => cTools.UploadContentToTextFile("text", null, "p.json")).Returns(uploaded);

        // Act
        bool result = CreateFileManager().UploadContentToTextFile("text", "p.json");

        // Assert
        Assert.Equal(uploaded, result);
        Assert.True(_logger.Contains(LogLevel.Information, $"Uploading Parameters content to {ServerRoot} in p.json"));
        Assert.Equal(!uploaded, _logger.Contains(LogLevel.Error, "Upload file content finished with errors"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UploadContentToTextFileAsync_ReturnsConnectionToolsResult(bool uploaded)
    {
        // Arrange
        _cTools.Setup(cTools =>
                cTools.UploadContentToTextFileAsync("text", null, "p.json", It.IsAny<CancellationToken>()))
            .ReturnsAsync(uploaded);

        // Act
        bool result = await CreateFileManager().UploadContentToTextFileAsync("text", "p.json", CancellationToken.None);

        // Assert
        Assert.Equal(uploaded, result);
        Assert.True(_logger.Contains(LogLevel.Information, $"Uploading Parameters content to {ServerRoot} in p.json"));
        Assert.Equal(!uploaded, _logger.Contains(LogLevel.Error, "Upload file content finished with errors"));
    }

    [Fact]
    public void GetTextFileContent_ReadsFromServerRoot()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetTextFileContent(null, "p.json")).Returns("{}");

        // Act
        string? content = CreateFileManager().GetTextFileContent("p.json");

        // Assert
        Assert.Equal("{}", content);
        Assert.True(_logger.Contains(LogLevel.Information, $"Downloading text file p.json content from {ServerRoot}"));
    }

    [Fact]
    public void SimpleOperations_DelegateToConnectionTools()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.Rename("dir", "a.txt", "b.txt")).Returns(true);
        _cTools.Setup(cTools => cTools.Rename("dir", "old", "new")).Returns(true);
        _cTools.Setup(cTools => cTools.Delete("dir", "a.txt")).Returns(true);
        _cTools.Setup(cTools => cTools.CheckConnection()).Returns(true);
        _cTools.Setup(cTools => cTools.FileExists(null, "a.txt")).Returns(true);
        _cTools.Setup(cTools => cTools.FileExists("dir", "b.txt")).Returns(true);
        _cTools.Setup(cTools => cTools.DirectoryExists("dir", "sub")).Returns(true);
        RemoteFileManager fileManager = CreateFileManager();

        // Act & Assert
        Assert.True(fileManager.RenameFile("dir", "a.txt", "b.txt"));
        Assert.True(fileManager.RenameFolder("dir", "old", "new"));
        Assert.True(fileManager.DeleteFile("dir", "a.txt"));
        Assert.True(fileManager.CheckConnection());
        Assert.True(fileManager.ContainsFile("a.txt"));
        Assert.True(fileManager.FileExists("dir", "b.txt"));
        Assert.True(fileManager.DirectoryExists("dir", "sub"));
        Assert.False(fileManager.FileExists("dir", "missing.txt"));
    }

    [Fact]
    public void GetOneFileWithInfo_FindsFileByName()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetFilesWithInfo("dir", null, true, false))
            .Returns([new MyFileInfo("a.txt", 5), new MyFileInfo("b.txt", 6)]);
        RemoteFileManager fileManager = CreateFileManager();

        // Act & Assert
        Assert.Equal(6, fileManager.GetOneFileWithInfo("dir", "b.txt")?.FileLength);
        Assert.Null(fileManager.GetOneFileWithInfo("dir", "c.txt"));
    }

    [Fact]
    public void CreateDirectory_ReportsWhetherDirectoryNowExists()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.DirectoryExists("root", "new")).Returns(true);

        // Act
        bool result = CreateFileManager().CreateDirectory("root", "new");

        // Assert
        Assert.True(result);
        _cTools.Verify(cTools => cTools.CreateDirectory("root", "new"), Times.Once);
    }

    [Fact]
    public void CreateFolderIfNotExists_ExistingFolder_DoesNotCreate()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.DirectoryExists(null, "new")).Returns(true);

        // Act
        bool result = CreateFileManager().CreateFolderIfNotExists("new");

        // Assert
        Assert.True(result);
        _cTools.Verify(cTools => cTools.CreateDirectory(It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void CreateFolderIfNotExists_MissingFolder_CreatesIt()
    {
        // Arrange
        _cTools.SetupSequence(cTools => cTools.DirectoryExists(null, "new")).Returns(false).Returns(true)
            .Returns(true);

        // Act
        bool result = CreateFileManager().CreateFolderIfNotExists("new");

        // Assert
        Assert.True(result);
        _cTools.Verify(cTools => cTools.CreateDirectory(null, "new"), Times.Once);
    }

    [Fact]
    public void DeleteDirectory_NotRecursive_DeletesOnlyTheDirectory()
    {
        // Act
        bool result = CreateFileManager().DeleteDirectory(null, "dir");

        // Assert
        Assert.True(result);
        _cTools.Verify(cTools => cTools.DeleteDirectory(null, "dir"), Times.Once);
        _cTools.Verify(cTools => cTools.GetSubdirectories(It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public void DeleteDirectory_StillExistingAfterDelete_ReturnsFalse()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.DirectoryExists(null, "dir")).Returns(true);

        // Act & Assert
        Assert.False(CreateFileManager().DeleteDirectory(null, "dir"));
    }

    [Fact]
    public void DeleteDirectory_Recursive_DeletesContentDepthFirst()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetSubdirectories("root/dir", null, false, false)).Returns(["child"]);
        _cTools.Setup(cTools => cTools.GetFiles("root/dir/child", null, false, false)).Returns(["x.txt"]);
        _cTools.Setup(cTools => cTools.GetFiles("root/dir", null, false, false)).Returns(["a.txt"]);
        _cTools.Setup(cTools => cTools.Delete(It.IsAny<string?>(), It.IsAny<string>())).Returns(true);

        // Act
        bool result = CreateFileManager().DeleteDirectory("root", "dir", true);

        // Assert
        Assert.True(result);
        _cTools.Verify(cTools => cTools.Delete("root/dir/child", "x.txt"), Times.Once);
        _cTools.Verify(cTools => cTools.Delete("root/dir", "a.txt"), Times.Once);
        _cTools.Verify(cTools => cTools.DeleteDirectory("root/dir", "child"), Times.Once);
        _cTools.Verify(cTools => cTools.DeleteDirectory("root", "dir"), Times.Once);
    }

    [Fact]
    public void DeleteDirectory_RecursiveWithUndeletableFile_StopsAndReturnsFalse()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetFiles("dir", null, false, false)).Returns(["a.txt"]);

        // Act
        bool result = CreateFileManager().DeleteDirectory(null, "dir", true);

        // Assert
        Assert.False(result);
        _cTools.Verify(cTools => cTools.DeleteDirectory(It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void DeleteDirectory_RecursiveWithUndeletableSubfolder_StopsAndReturnsFalse()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetSubdirectories("dir", null, false, false)).Returns(["child"]);
        _cTools.Setup(cTools => cTools.DirectoryExists("dir", "child")).Returns(true);

        // Act
        bool result = CreateFileManager().DeleteDirectory(null, "dir", true);

        // Assert
        Assert.False(result);
        _cTools.Verify(cTools => cTools.DeleteDirectory(null, "dir"), Times.Never);
    }

    [Fact]
    public void RemoveRedundantFiles_DeletesOldFilesOnServerRoot()
    {
        // Arrange
        _cTools.Setup(cTools => cTools.GetFiles(null, "db_????????.bak", false, false))
            .Returns(["db_20200101.bak", "db_20200102.bak"]);
        var smartSchema = new SmartSchema
        {
            LastPreserveCount = 1,
            Details = [new SmartSchemaDetail { PeriodType = EPeriodType.Day, PreserveCount = 1 }]
        };

        // Act
        CreateFileManager().RemoveRedundantFiles("db_", "yyyyMMdd", ".bak", smartSchema);

        // Assert
        _cTools.Verify(cTools => cTools.Delete(null, "db_20200101.bak"), Times.Once);
        _cTools.Verify(cTools => cTools.Delete(null, "db_20200102.bak"), Times.Never);
    }

    [Fact]
    public void Create_WithoutCredentials_ReturnsNull()
    {
        // Arrange
        var fileStorageData = new FileStorageData { FileStoragePath = ServerRoot };

        // Act
        RemoteFileManager? fileManager = RemoteFileManager.Create(fileStorageData, false, _logger, _localDir);

        // Assert
        Assert.Null(fileManager);
        Assert.True(_logger.Contains(LogLevel.Error, $"Can not create connection parameters to server {ServerRoot}"));
    }

    [Fact]
    public void Create_UnsupportedScheme_ReturnsNull()
    {
        // Arrange
        var fileStorageData = new FileStorageData
        {
            FileStoragePath = "sftp://host/root", UserName = "user", Password = "pass"
        };

        // Act
        RemoteFileManager? fileManager = RemoteFileManager.Create(fileStorageData, false, _logger, _localDir);

        // Assert
        Assert.Null(fileManager);
        Assert.True(_logger.Contains(LogLevel.Error, "Can not create connection to server sftp://host/root"));
    }
}
