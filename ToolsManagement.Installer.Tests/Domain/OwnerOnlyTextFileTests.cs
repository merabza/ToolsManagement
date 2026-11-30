using System;
using System.IO;
using System.Text;
using ToolsManagement.Installer.Domain;
using Xunit;

namespace ToolsManagement.Installer.Tests.Domain;

public sealed class OwnerOnlyTextFileTests : IDisposable
{
    private readonly string _filePath;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("OwnerOnlyTextFileTests");

    public OwnerOnlyTextFileTests()
    {
        _filePath = Path.Combine(_root.FullName, "appsettings.json");
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    //შიგთავსი იწერება UTF-8-ით BOM-ის გარეშე, როგორც ადრე File.WriteAllText წერდა
    [Fact]
    public void Write_NewFile_WritesContentInUtf8WithoutBom()
    {
        // Arrange
        const string content = """{"Key":"მნიშვნელობა"}""";

        // Act
        OwnerOnlyTextFile.Write(_filePath, content);

        // Assert
        OwnerOnlyFile.AllowCurrentUserToRead(_filePath);
        Assert.Equal(Encoding.UTF8.GetBytes(content), File.ReadAllBytes(_filePath));
    }

    //Windows-ზე მფლობელის მაგივრად ფაილს მხოლოდ SYSTEM და Administrators კითხულობენ
    [Fact]
    public void Write_NewFile_OnlyOwnerCanReadIt()
    {
        // Act
        OwnerOnlyTextFile.Write(_filePath, "{}");

        // Assert
        OwnerOnlyFile.AssertIsOwnerOnly(_filePath);
    }

    //არქივიდან ამოღებული ფაილი ყველასთვის წაკითხვადია და ახალზე გრძელია: ის მთლიანად უნდა ჩანაცვლდეს
    [Fact]
    public void Write_ExistingFileReadableByEveryone_ReplacesItWithOwnerOnlyFile()
    {
        // Arrange
        File.WriteAllText(_filePath, """{"Old":"longer than the new content"}""");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_filePath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        // Act
        OwnerOnlyTextFile.Write(_filePath, """{"New":1}""");

        // Assert
        OwnerOnlyFile.AssertIsOwnerOnly(_filePath);
        OwnerOnlyFile.AllowCurrentUserToRead(_filePath);
        Assert.Equal("""{"New":1}""", File.ReadAllText(_filePath));
    }
}
