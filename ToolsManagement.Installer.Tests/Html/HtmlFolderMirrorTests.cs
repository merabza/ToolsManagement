using System;
using System.IO;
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
        Write(_destination, "stats/awstats.html", "s");

        // Act
        HtmlFolderMirror.Mirror(_source, _destination);

        // Assert
        Assert.False(File.Exists(Path.Combine(_destination, "old.html")));
        Assert.False(File.Exists(Path.Combine(_destination, "images", "b.png")));
        Assert.False(Directory.Exists(Path.Combine(_destination, "stats")));
        Assert.True(File.Exists(Path.Combine(_destination, "images", "a.png")));
        Assert.True(Directory.Exists(_destination));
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
}
