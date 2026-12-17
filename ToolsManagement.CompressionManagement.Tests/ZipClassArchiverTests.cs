using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace ToolsManagement.CompressionManagement.Tests;

public sealed class ZipClassArchiverTests : IDisposable
{
    private readonly RecordingLogger _logger = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ZipClassArchiverTests");

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Fact]
    public void SourcesToArchive_ArchivesAFolderUnderItsOwnName()
    {
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        CreateFile(CreateFolder("Photos", "Visit"), "b.jpg", "B");

        Dictionary<string, string> entries = Archive([photos], []);

        Assert.Equal(new Dictionary<string, string> { ["Photos/a.jpg"] = "A", ["Photos/Visit/b.jpg"] = "B" },
            entries);
    }

    [Fact]
    public void SourcesToArchive_ArchivesASingleFileUnderItsName()
    {
        string backup = CreateFile(CreateFolder("Backups"), "db.bak", "D");

        Dictionary<string, string> entries = Archive([backup], []);

        Assert.Equal(new Dictionary<string, string> { ["db.bak"] = "D" }, entries);
    }

    [Fact]
    public void SourcesToArchive_ReadsAFileLongerThanItsBufferWhole()
    {
        string content = string.Join(',', Enumerable.Range(0, 40000));
        CreateFile(CreateFolder("Photos"), "big.jpg", content);

        Dictionary<string, string> entries = Archive([Path.Combine(_root.FullName, "Photos")], []);

        Assert.Equal(content, entries["Photos/big.jpg"]);
    }

    [Fact]
    public void SourcesToArchive_LeavesOutExcludedFiles()
    {
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        CreateFile(photos, "a.tmp", "T");

        Dictionary<string, string> entries = Archive([photos], ["*.tmp"]);

        Assert.Equal("Photos/a.jpg", Assert.Single(entries).Key);
    }

    [Fact]
    public void SourcesToArchive_GoesOnWhenASourceDoesNotExist()
    {
        bool archived = TryArchive([Path.Combine(_root.FullName, "Missing")], [],
            out Dictionary<string, string> entries);

        Assert.True(archived);
        Assert.Empty(entries);
    }

    [LinuxFact]
    public void SourcesToArchive_DoesNotFollowALinkToAFile()
    {
        string secret = CreateFile(_root.FullName, "secret.txt", "S");
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        File.CreateSymbolicLink(Path.Combine(photos, "b.jpg"), secret);

        Dictionary<string, string> entries = Archive([photos], []);

        Assert.Equal("Photos/a.jpg", Assert.Single(entries).Key);
        Assert.True(_logger.Contains(LogLevel.Warning, "b.jpg skipped"));
    }

    [LinuxFact]
    public void SourcesToArchive_DoesNotFollowALinkToAFolder()
    {
        string secrets = CreateFolder("Secrets");
        CreateFile(secrets, "secret.txt", "S");
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        Directory.CreateSymbolicLink(Path.Combine(photos, "Visit"), secrets);

        Dictionary<string, string> entries = Archive([photos], []);

        Assert.Equal("Photos/a.jpg", Assert.Single(entries).Key);
        Assert.True(_logger.Contains(LogLevel.Warning, "Visit skipped"));
    }

    [LinuxFact]
    public async Task SourcesToArchive_SkipsAFifoWithoutWaitingForAWriter()
    {
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        Run("mkfifo", Path.Combine(photos, "pipe"));

        //a TimeoutException fails the test if the archiver waits for a writer of the FIFO
        Dictionary<string, string> entries =
            await Task.Run(() => Archive([photos], [])).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("Photos/a.jpg", Assert.Single(entries).Key);
        Assert.True(_logger.Contains(LogLevel.Warning, "pipe skipped"));
    }

    [LinuxFact]
    public void SourcesToArchive_SkipsASocket()
    {
        string photos = CreateFolder("Photos");
        CreateFile(photos, "a.jpg", "A");
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(photos, "socket")));

        Dictionary<string, string> entries = Archive([photos], []);

        Assert.Equal("Photos/a.jpg", Assert.Single(entries).Key);
        Assert.True(_logger.Contains(LogLevel.Warning, "socket skipped"));
    }

    [LinuxFact]
    public void SourcesToArchive_RefusesASourceThatIsALink()
    {
        string secrets = CreateFolder("Secrets");
        CreateFile(secrets, "secret.txt", "S");
        string photos = Path.Combine(_root.FullName, "Photos");
        Directory.CreateSymbolicLink(photos, secrets);

        bool archived = TryArchive([photos], [], out Dictionary<string, string> entries);

        Assert.False(archived);
        Assert.Empty(entries);
        Assert.True(_logger.Contains(LogLevel.Error, "Photos is a symbolic link"));
    }

    [LinuxFact]
    public void SourcesToArchive_RefusesASourceBehindALinkedFolder()
    {
        CreateFile(CreateFolder("Secrets", "Photos"), "secret.txt", "S");
        string data = Path.Combine(_root.FullName, "Data");
        Directory.CreateSymbolicLink(data, Path.Combine(_root.FullName, "Secrets"));

        bool archived = TryArchive([Path.Combine(data, "Photos")], [], out Dictionary<string, string> entries);

        Assert.False(archived);
        Assert.Empty(entries);
        Assert.True(_logger.Contains(LogLevel.Error, "Data is a symbolic link"));
    }

    private Dictionary<string, string> Archive(string[] sources, string[] excludes)
    {
        Assert.True(TryArchive(sources, excludes, out Dictionary<string, string> entries));
        return entries;
    }

    private bool TryArchive(string[] sources, string[] excludes, out Dictionary<string, string> entries)
    {
        string archiveFileName = Path.Combine(_root.FullName, Guid.NewGuid().ToString("N") + ".zip");
        bool archived =
            new ZipClassArchiver(_logger, false, ".zip").SourcesToArchive(sources, archiveFileName, excludes);

        using ZipArchive archive = ZipFile.OpenRead(archiveFileName);
        entries = archive.Entries.ToDictionary(entry => entry.FullName.Replace('\\', '/'), ReadText);
        return archived;
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private string CreateFolder(params string[] names)
    {
        return Directory.CreateDirectory(Path.Combine([_root.FullName, .. names])).FullName;
    }

    private static string CreateFile(string folder, string name, string content)
    {
        string fileName = Path.Combine(folder, name);
        File.WriteAllText(fileName, content);
        return fileName;
    }

    private static void Run(string program, string argument)
    {
        using Process process = Process.Start(new ProcessStartInfo(program) { ArgumentList = { argument } })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
