using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using ToolsManagement.Installer.Html;
using Xunit;

namespace ToolsManagement.Installer.Tests.Html;

public sealed class HtmlFolderArchiveTests : IDisposable
{
    private readonly string _folder;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("HtmlFolderArchiveTests");

    public HtmlFolderArchiveTests()
    {
        _folder = Directory.CreateDirectory(Path.Combine(_root.FullName, "public_html")).FullName;
        Write("index.html", "site");
        Write("images/logo.png", "logo");
        Directory.CreateDirectory(Path.Combine(_folder, "empty"));
        Write("ComingSoon/stats/usage.html", "nested");
        Write("stats/.htaccess", "auth");
        Write("stats/webalizer.hist", "hist");
        Write("awstats/index.html", "awstats");
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //the top-level stats and awstats are left out; a stats folder deeper down and empty folders are archived
    [Fact]
    public async Task Create_LeavesOutTheTopLevelServerGeneratedFolders()
    {
        // Arrange
        string archive = Path.Combine(_root.FullName, "html.zip");

        // Act
        await HtmlFolderArchive.Create(_folder, archive);

        // Assert
        Assert.Equal(["ComingSoon/stats/usage.html", "empty/", "images/logo.png", "index.html"],
            await ReadEntries(archive, x => x.FullName));
        await using (ZipArchive zip = await ZipFile.OpenReadAsync(archive))
        {
            await using Stream stream = await zip.GetEntry("index.html")!.OpenAsync();
            using var reader = new StreamReader(stream);
            Assert.Equal("site", await reader.ReadToEndAsync());
        }

        Assert.True(File.Exists(Path.Combine(_folder, "stats", "webalizer.hist")));
    }

    //every other entry is the one that ZipFile.CreateFromDirectory, used before, writes: name and content length
    [Fact]
    public async Task Create_WritesTheEntriesOfCreateFromDirectoryForTheRest()
    {
        // Arrange
        string archive = Path.Combine(_root.FullName, "html.zip");
        string reference = Path.Combine(_root.FullName, "reference.zip");
        await ZipFile.CreateFromDirectoryAsync(_folder, reference, CompressionLevel.Optimal, false);

        // Act
        await HtmlFolderArchive.Create(_folder, archive);

        // Assert
        List<string> expected = [.. (await ReadEntries(reference, Describe)).Where(x =>
            !x.StartsWith("stats/", StringComparison.Ordinal) && !x.StartsWith("awstats/", StringComparison.Ordinal))];
        Assert.Equal(expected, await ReadEntries(archive, Describe));
    }

    //a folder that holds only the server-generated folders gives a valid empty archive
    [Fact]
    public async Task Create_OnlyServerGeneratedFolders_CreatesAnEmptyArchive()
    {
        // Arrange
        string folder = Directory.CreateDirectory(Path.Combine(_root.FullName, "only")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "stats"));
        await File.WriteAllTextAsync(Path.Combine(folder, "stats", "webalizer.hist"), "hist");
        string archive = Path.Combine(_root.FullName, "only.zip");

        // Act
        await HtmlFolderArchive.Create(folder, archive);

        // Assert
        Assert.Empty(await ReadEntries(archive, x => x.FullName));
    }

    private static string Describe(ZipArchiveEntry entry)
    {
        return $"{entry.FullName} {entry.Length}";
    }

    private static async Task<List<string>> ReadEntries(string archive, Func<ZipArchiveEntry, string> describe)
    {
        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive);
        return [.. zip.Entries.Select(describe).Order(StringComparer.Ordinal)];
    }

    private void Write(string relativePath, string content)
    {
        string path = Path.Combine(_folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
