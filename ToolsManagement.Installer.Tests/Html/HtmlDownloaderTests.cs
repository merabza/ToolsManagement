using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using ParametersManagement.LibFileParameters.Models;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Html;
using WebAgentContracts.WebAgentProjectsApiContracts.V1.Responses;
using Xunit;

namespace ToolsManagement.Installer.Tests.Html;

public sealed class HtmlDownloaderTests : IDisposable
{
    private const string DateMask = "yyyyMMddHHmmss";
    private readonly string _deployFolder;
    private readonly string _exchangeFolder;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("HtmlDownloaderTests");
    private readonly string _workFolder;

    public HtmlDownloaderTests()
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
    public void GetDownloadArchivePrefix_ReturnsServerEnvironmentProjectHtmlDownload()
    {
        Assert.Equal("riga-Prod-CorporaGe-htmldownload-",
            HtmlDownloader.GetDownloadArchivePrefix("riga", "Prod", "CorporaGe"));
    }

    //Update Html takes the newest "-html-" archive, so a downloaded archive must never match its prefix
    [Fact]
    public void GetDownloadArchivePrefix_DoesNotStartWithTheUpdatePrefix()
    {
        Assert.False(HtmlDownloader.GetDownloadArchivePrefix("riga", "Prod", "CorporaGe")
            .StartsWith(HtmlUpdater.GetArchivePrefix("riga", "Prod", "CorporaGe"), StringComparison.Ordinal));
    }

    [Fact]
    public void GetLocalBackupPrefix_ReturnsMachineProjectHtmlLocal()
    {
        Assert.Equal("PAZISI-CorporaGe-htmllocal-", HtmlDownloader.GetLocalBackupPrefix("PAZISI", "CorporaGe"));
    }

    [Fact]
    public async Task CreateAndUploadArchive_UploadsTheFolderContentAndReturnsItsName()
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_deployFolder, "images"));
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "index.html"), "site");
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "images", "logo.png"), "png");

        // Act
        Result<HtmlArchiveFileParameters> result = await CreateDownloader()
            .CreateAndUploadArchive("CorporaGe", "Prod", _deployFolder, DateMask, ".zip", ".up!");

        // Assert
        Assert.True(result.IsSuccess);
        string prefix = HtmlDownloader.GetDownloadArchivePrefix(Environment.MachineName, "Prod", "CorporaGe");
        Assert.Equal(prefix, result.Value.Prefix);
        Assert.Equal(DateMask, result.Value.DateMask);
        Assert.Equal(".zip", result.Value.Suffix);
        Assert.StartsWith(prefix, result.Value.Name, StringComparison.Ordinal);
        Assert.EndsWith(".zip", result.Value.Name, StringComparison.Ordinal);
        string archive = Path.Combine(_exchangeFolder, result.Value.Name);
        Assert.Equal([archive], Directory.GetFiles(_exchangeFolder));
        await using (ZipArchive zip = await ZipFile.OpenReadAsync(archive))
        {
            Assert.Equal(["images/logo.png", "index.html"],
                zip.Entries.Select(x => x.FullName.Replace('\\', '/')).Order(StringComparer.Ordinal));
        }

        Assert.Empty(Directory.GetFileSystemEntries(_workFolder));
        Assert.Equal("site", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "index.html")));
    }

    //the server's stats and awstats (Virtualmin's visitor statistics) stay on the server: not archived, not changed
    [Fact]
    public async Task CreateAndUploadArchive_LeavesServerGeneratedFoldersOut()
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "index.html"), "site");
        Directory.CreateDirectory(Path.Combine(_deployFolder, "stats"));
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "stats", "webalizer.hist"), "hist");
        Directory.CreateDirectory(Path.Combine(_deployFolder, "awstats"));
        await File.WriteAllTextAsync(Path.Combine(_deployFolder, "awstats", "index.html"), "awstats");

        // Act
        Result<HtmlArchiveFileParameters> result = await CreateDownloader()
            .CreateAndUploadArchive("CorporaGe", "Prod", _deployFolder, DateMask, ".zip", ".up!");

        // Assert
        Assert.True(result.IsSuccess);
        await using (ZipArchive zip = await ZipFile.OpenReadAsync(Path.Combine(_exchangeFolder, result.Value.Name)))
        {
            Assert.Equal(["index.html"], zip.Entries.Select(x => x.FullName));
        }

        Assert.Equal("hist", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "stats", "webalizer.hist")));
        Assert.Equal("awstats", await File.ReadAllTextAsync(Path.Combine(_deployFolder, "awstats", "index.html")));
    }

    [Fact]
    public async Task CreateAndUploadArchive_WrongDeployFolder_FailsAndUploadsNothing()
    {
        Result<HtmlArchiveFileParameters> result = await CreateDownloader()
            .CreateAndUploadArchive("CorporaGe", "Prod", Path.Combine(_root.FullName, "missing"), DateMask, ".zip",
                ".up!");

        Assert.True(result.IsFailure);
        Assert.Empty(Directory.GetFiles(_exchangeFolder));
    }

    private HtmlDownloader CreateDownloader()
    {
        return new HtmlDownloader(NullLogger.Instance, false, new FileStorageData { FileStoragePath = _exchangeFolder },
            _workFolder, null, null);
    }
}
