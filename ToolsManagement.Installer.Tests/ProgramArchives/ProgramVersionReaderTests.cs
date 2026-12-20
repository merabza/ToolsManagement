using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace ToolsManagement.Installer.Tests.ProgramArchives;

//xunit-ის DLL ასრულებს პროგრამის მთავარი DLL-ის როლს
public sealed class ProgramVersionReaderTests : IDisposable
{
    private const string ProjectName = "MyApp";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ProgramVersionReaderTests");

    private static string AssemblyFile => typeof(FactAttribute).Assembly.Location;

    private static string ExpectedVersion => AssemblyName.GetAssemblyName(AssemblyFile).Version!.ToString();

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Fact]
    public async Task ReadFromArchive_WhenTheMainDllIsInTheArchive_ReturnsItsVersionAndLeavesNoTempFile()
    {
        // Arrange
        string archive = await CreateArchive($"{ProjectName}.dll", AssemblyFile);

        // Act
        string? result = ProgramVersionReader.ReadFromArchive(archive, ProjectName, _root.FullName);

        // Assert
        Assert.Equal(ExpectedVersion, result);
        Assert.Equal([archive], Directory.GetFiles(_root.FullName));
    }

    [Fact]
    public async Task ReadFromArchive_WhenTheMainDllIsMissing_ReturnsNull()
    {
        // Arrange
        string archive = await CreateArchive("Other.dll", AssemblyFile);

        // Act
        string? result = ProgramVersionReader.ReadFromArchive(archive, ProjectName, _root.FullName);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task ReadFromArchive_WhenTheDllIsNotAnAssembly_ReturnsNull()
    {
        // Arrange
        string notAnAssembly = Path.Combine(_root.FullName, "text.txt");
        await File.WriteAllTextAsync(notAnAssembly, "not an assembly");
        string archive = await CreateArchive($"{ProjectName}.dll", notAnAssembly);

        // Act
        string? result = ProgramVersionReader.ReadFromArchive(archive, ProjectName, _root.FullName);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void ReadFromArchive_WhenTheArchiveIsMissing_ReturnsNull()
    {
        // Act
        string? result = ProgramVersionReader.ReadFromArchive(Path.Combine(_root.FullName, "missing.zip"),
            ProjectName, _root.FullName);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void ReadInstalled_WhenTheMainDllIsInstalled_ReturnsItsVersion()
    {
        // Arrange
        string folder = Path.Combine(_root.FullName, ProjectName, "Prod");
        Directory.CreateDirectory(folder);
        File.Copy(AssemblyFile, Path.Combine(folder, $"{ProjectName}.dll"));

        // Act
        string? result = ProgramVersionReader.ReadInstalled(_root.FullName, ProjectName, "Prod");

        // Assert
        Assert.Equal(ExpectedVersion, result);
    }

    [Fact]
    public void ReadInstalled_WhenNothingIsInstalled_ReturnsNull()
    {
        // Act
        string? result = ProgramVersionReader.ReadInstalled(_root.FullName, ProjectName, "Prod");

        // Assert
        Assert.Null(result);
    }

    private async Task<string> CreateArchive(string entryName, string sourceFile)
    {
        string archiveFile = Path.Combine(_root.FullName, "package.zip");
        await using ZipArchive archive = await ZipFile.OpenAsync(archiveFile, ZipArchiveMode.Create);
        await archive.CreateEntryFromFileAsync(sourceFile, entryName);
        return archiveFile;
    }
}
