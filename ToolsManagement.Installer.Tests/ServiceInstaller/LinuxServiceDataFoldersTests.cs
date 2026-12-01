using System.Collections.Generic;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

public sealed class LinuxServiceDataFoldersTests
{
    [Theory]
    [InlineData("merab", true)]
    [InlineData("svcuser", true)]
    //root თავის ფოლდერებს თვითონ ქმნის; ცარიელი User= root-ს ნიშნავს
    [InlineData("root", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void AreCreatedBySystemd_ReturnsTrueOnlyForServiceNotRunningAsRoot(string? serviceUserName, bool expected)
    {
        // Act
        bool areCreatedBySystemd = LinuxServiceDataFolders.AreCreatedBySystemd(serviceUserName);

        // Assert
        Assert.Equal(expected, areCreatedBySystemd);
    }

    //სერვისის სახელი <Project><Env>-ია
    [Theory]
    [InlineData("SupportToolsServer", "SupportToolsServerProd", "SupportToolsServer/Prod")]
    [InlineData("AppGrammarGe", "AppGrammarGeDev", "AppGrammarGe/Dev")]
    public void GetFolderName_ReturnsProjectAndEnvironment(string projectName, string serviceEnvName,
        string expectedFolderName)
    {
        // Act
        string folderName = LinuxServiceDataFolders.GetFolderName(projectName, serviceEnvName);

        // Assert
        Assert.Equal(expectedFolderName, folderName);
    }

    [Fact]
    public void GetParentFolders_ReturnsProjectFoldersInLogAndStateFolders()
    {
        // Act
        IReadOnlyList<string> folders = LinuxServiceDataFolders.GetParentFolders("BaGetter");

        // Assert
        Assert.Equal(["/var/log/BaGetter", "/var/lib/BaGetter"], folders);
    }
}
