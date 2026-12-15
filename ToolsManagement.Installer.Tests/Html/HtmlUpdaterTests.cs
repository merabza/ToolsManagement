using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Html;
using Xunit;

namespace ToolsManagement.Installer.Tests.Html;

public sealed class HtmlUpdaterTests : IDisposable
{
    private const string DateMask = "yyyyMMddHHmmss";
    private readonly string _deployFolder;
    private readonly string _exchangeFolder;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("HtmlUpdaterTests");
    private readonly string _workFolder;

    public HtmlUpdaterTests()
    {
        _exchangeFolder = Directory.CreateDirectory(Path.Combine(_root.FullName, "exchange")).FullName;
        _workFolder = Path.Combine(_root.FullName, "work");
        _deployFolder = Directory.CreateDirectory(Path.Combine(_root.FullName, "public_html")).FullName;
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Fact]
    public void GetArchivePrefix_ReturnsServerEnvironmentProjectHtml()
    {
        Assert.Equal("riga-Prod-CorporaGe-html-", HtmlUpdater.GetArchivePrefix("riga", "Prod", "CorporaGe"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("public_html")]
    public void CheckDeployFolder_EmptyOrRelative_ReturnsError(string? folder)
    {
        Assert.NotNull(HtmlUpdater.CheckDeployFolder(folder));
    }

    [Fact]
    public void CheckDeployFolder_FileSystemRoot_ReturnsError()
    {
        Assert.NotNull(HtmlUpdater.CheckDeployFolder(Path.GetPathRoot(_root.FullName)));
    }

    [Fact]
    public void CheckDeployFolder_DotDotSegment_ReturnsError()
    {
        Assert.NotNull(HtmlUpdater.CheckDeployFolder(Path.Combine(_deployFolder, "..", "public_html")));
    }

    [Fact]
    public void CheckDeployFolder_MissingFolder_ReturnsError()
    {
        Assert.NotNull(HtmlUpdater.CheckDeployFolder(Path.Combine(_root.FullName, "missing")));
    }

    [Fact]
    public void CheckDeployFolder_ExistingFullPath_ReturnsNull()
    {
        Assert.Null(HtmlUpdater.CheckDeployFolder(_deployFolder));
    }

    //ყველაზე ახალი არქივი იშლება deploy ფოლდერში სარკით; არქივი და გაშლილი ფოლდერი სამუშაო ფოლდერში აღარ რჩება
    [Fact]
    public async Task UpdateHtml_TakesNewestArchiveAndMirrorsIt()
    {
        // Arrange
        string prefix = HtmlUpdater.GetArchivePrefix(Environment.MachineName, "Prod", "CorporaGe");
        CreateArchive($"{prefix}20261201000000.zip", "old");
        CreateArchive($"{prefix}20261203000000.zip", "new");
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "extra.html"), "extra");

        // Act
        Result result = await CreateUpdater().UpdateHtml("CorporaGe", "Prod", _deployFolder, DateMask, ".zip");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "index.html")));
        Assert.False(File.Exists(Path.Combine(_deployFolder, "extra.html")));
        Assert.Empty(Directory.GetFileSystemEntries(_workFolder));
    }

    //the server's stats and awstats (Virtualmin's visitor statistics) are neither deleted nor overwritten, even by a
    //stale copy in the archive
    [Fact]
    public async Task UpdateHtml_LeavesServerGeneratedFoldersUntouched()
    {
        // Arrange
        string prefix = HtmlUpdater.GetArchivePrefix(Environment.MachineName, "Prod", "CorporaGe");
        CreateArchive($"{prefix}20261203000000.zip", ("index.html", "new"), ("stats/webalizer.hist", "stale"),
            ("stats/usage.html", "stale"));
        Write(_deployFolder, "stats/.htaccess", "auth");
        Write(_deployFolder, "stats/webalizer.hist", "server");
        Write(_deployFolder, "awstats/index.html", "awstats");

        // Act
        Result result = await CreateUpdater().UpdateHtml("CorporaGe", "Prod", _deployFolder, DateMask, ".zip");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "index.html")));
        Assert.Equal([".htaccess", "webalizer.hist"],
            Directory.GetFileSystemEntries(Path.Combine(_deployFolder, "stats")).Select(Path.GetFileName)
                .Order(StringComparer.Ordinal));
        Assert.Equal("auth", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "stats", ".htaccess")));
        Assert.Equal("server", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "stats", "webalizer.hist")));
        Assert.Equal("awstats", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "awstats", "index.html")));
    }

    [Fact]
    public async Task UpdateHtml_NoArchive_FailsAndKeepsFiles()
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "index.html"), "current");

        // Act
        Result result = await CreateUpdater().UpdateHtml("CorporaGe", "Prod", _deployFolder, DateMask, ".zip");

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("current", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "index.html")));
    }

    //a damaged archive is an error, not an exception, and the site stays as it was
    [Fact]
    public async Task UpdateHtml_DamagedArchive_FailsAndKeepsFiles()
    {
        // Arrange
        string prefix = HtmlUpdater.GetArchivePrefix(Environment.MachineName, "Prod", "CorporaGe");
        await File.WriteAllTextAsync(Path.Combine(_exchangeFolder, $"{prefix}20261203000000.zip"), "not a zip");
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "index.html"), "current");

        // Act
        Result result = await CreateUpdater().UpdateHtml("CorporaGe", "Prod", _deployFolder, DateMask, ".zip");

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("current", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "index.html")));
        Assert.Empty(Directory.GetFileSystemEntries(_workFolder));
    }

    [Fact]
    public async Task UpdateHtml_WrongDeployFolder_Fails()
    {
        Result result = await CreateUpdater().UpdateHtml("CorporaGe", "Prod", "public_html", DateMask, ".zip");

        Assert.True(result.IsFailure);
    }

    private HtmlUpdater CreateUpdater()
    {
        return new HtmlUpdater(NullLogger.Instance, false, new FileStorageData { FileStoragePath = _exchangeFolder },
            _workFolder, ".down!", null, null);
    }

    private void CreateArchive(string fileName, string indexContent)
    {
        CreateArchive(fileName, ("index.html", indexContent));
    }

    private void CreateArchive(string fileName, params (string RelativePath, string Content)[] files)
    {
        string content = Directory
            .CreateDirectory(Path.Combine(_root.FullName, "content-" + Path.GetFileNameWithoutExtension(fileName)))
            .FullName;
        foreach ((string relativePath, string fileContent) in files)
        {
            Write(content, relativePath, fileContent);
        }

        ZipFile.CreateFromDirectory(content, Path.Combine(_exchangeFolder, fileName));
    }

    private static void Write(string folder, string relativePath, string content)
    {
        string path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
