using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ToolsManagement.Installer.Html;
using Xunit;

namespace ToolsManagement.Installer.Tests.Html;

public sealed class HtmlFolderMirrorTests : IDisposable
{
    private readonly string _destination;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("HtmlFolderMirrorTests");
    private readonly string _source;

    public HtmlFolderMirrorTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_root.FullName, "source")).FullName;
        _destination = Directory.CreateDirectory(Path.Combine(_root.FullName, "public_html")).FullName;
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //ახალი და შეცვლილი ფაილები გადაიწერება, ქვეფოლდერებიც
    [Fact]
    public void Mirror_CopiesNewAndChangedFiles()
    {
        // Arrange
        Write(_source, "index.html", "new");
        Write(_source, @"images/logo.png", "logo");
        Write(_destination, "index.html", "old");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.Equal("new", Read(_destination, "index.html"));
        Assert.Equal("logo", Read(_destination, "images/logo.png"));
    }

    //სრული სარკე: destination-ის ფაილები და ფოლდერები, რომლებიც source-ში არ არის, იშლება
    [Fact]
    public void Mirror_DeletesItemsMissingInSource()
    {
        // Arrange
        Write(_source, "index.html", "x");
        Write(_source, "images/a.png", "a");
        Write(_destination, "old.html", "old");
        Write(_destination, "images/b.png", "b");
        Write(_destination, "archive/page.html", "p");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.False(File.Exists(Path.Combine(_destination, "old.html")));
        Assert.False(File.Exists(Path.Combine(_destination, "images", "b.png")));
        Assert.False(Directory.Exists(Path.Combine(_destination, "archive")));
        Assert.True(File.Exists(Path.Combine(_destination, "images", "a.png")));
        Assert.True(Directory.Exists(_destination));
    }

    //Virtualmin-ის stats და awstats: source-ში არმყოფი არ იშლება, source-ის ძველი ასლი კი არც გადაწერს და არც ემატება
    [Theory]
    [InlineData("stats", false)]
    [InlineData("stats", true)]
    [InlineData("awstats", false)]
    [InlineData("awstats", true)]
    public void Mirror_LeavesServerGeneratedFolderUntouched(string folderName, bool sourceHasStaleCopy)
    {
        // Arrange
        Write(_source, "index.html", "x");
        if (sourceHasStaleCopy)
        {
            Write(_source, $"{folderName}/webalizer.hist", "stale");
            Write(_source, $"{folderName}/usage.html", "stale");
        }

        Write(_destination, $"{folderName}/.htaccess", "auth");
        Write(_destination, $"{folderName}/webalizer.hist", "server");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.Equal([".htaccess", "webalizer.hist"], ListNames(Path.Combine(_destination, folderName)));
        Assert.Equal("auth", Read(_destination, $"{folderName}/.htaccess"));
        Assert.Equal("server", Read(_destination, $"{folderName}/webalizer.hist"));
        Assert.Equal("x", Read(_destination, "index.html"));
    }

    //Download Html with a WebAgent that still sends stats: a clone without stats does not get the server's copy
    [Fact]
    public void Mirror_DoesNotTakeServerGeneratedFoldersFromSource()
    {
        // Arrange
        Write(_source, "index.html", "x");
        Write(_source, "stats/webalizer.hist", "server");
        Write(_source, "awstats/index.html", "server");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.Equal(["index.html"], ListNames(_destination));
    }

    //only the top-level names are left alone; a stats folder deeper down is mirrored as any other folder
    [Fact]
    public void Mirror_MirrorsServerGeneratedNamesBelowTheTopLevel()
    {
        // Arrange
        Write(_source, "ComingSoon/index.html", "x");
        Write(_source, "docs/awstats/index.html", "new");
        Write(_destination, "ComingSoon/stats/webalizer.hist", "old");
        Write(_destination, "docs/awstats/index.html", "old");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.False(Directory.Exists(Path.Combine(_destination, "ComingSoon", "stats")));
        Assert.Equal("new", Read(_destination, "docs/awstats/index.html"));
    }

    //ერთი სახელი, სხვა სახე: ფაილი ფოლდერით იცვლება და პირიქით
    [Fact]
    public void Mirror_ReplacesFileWithFolderAndFolderWithFile()
    {
        // Arrange
        Write(_source, "docs/readme.txt", "r");
        Write(_source, "about", "file");
        Write(_destination, "docs", "file");
        Write(_destination, "about/index.html", "i");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.Equal("r", Read(_destination, "docs/readme.txt"));
        Assert.Equal("file", Read(_destination, "about"));
    }

    //ზედმეტი symlink იშლება მხოლოდ თვითონ, ის ფოლდერი, რომელზეც მიუთითებს, რჩება
    [Fact]
    public void Mirror_DeletesOnlyTheLinkOfAnExtraSymlink()
    {
        // Arrange
        string outside = Directory.CreateDirectory(Path.Combine(_root.FullName, "outside")).FullName;
        Write(outside, "keep.txt", "k");
        Write(_source, "index.html", "x");
        string link = Path.Combine(_destination, "linked");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (IOException)
        {
            //Windows-ზე symlink-ს Developer Mode ან ადმინისტრატორი სჭირდება
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.False(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
    }

    private static void Write(string folder, string relativePath, string content)
    {
        string path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Read(string folder, string relativePath)
    {
        return File.ReadAllText(Path.Combine(folder, relativePath));
    }

    private static IEnumerable<string?> ListNames(string folder)
    {
        return Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal);
    }
}
