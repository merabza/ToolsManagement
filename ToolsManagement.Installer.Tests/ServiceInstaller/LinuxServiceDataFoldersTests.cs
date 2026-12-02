using System.Collections.Generic;
using System.IO;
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

    //მხოლოდ თვითონ მშობელი (-R არა), symlink-ს არ მიჰყვება, 755 როგორც systemd-ის შექმნილი
    [Fact]
    public void GetRootOnlyParentFolderCommands_GivesOnlyFolderItselfToRootWith755()
    {
        // Act
        IReadOnlyList<(string Program, string Arguments)> commands =
            LinuxServiceDataFolders.GetRootOnlyParentFolderCommands("/var/log/AppGanmartebaGe");

        // Assert
        Assert.Equal([
            ("chown", "-h root:root \"/var/log/AppGanmartebaGe\""), ("chmod", "755 \"/var/log/AppGanmartebaGe\"")
        ], commands);
    }

    [Fact]
    public void GetEnvFolder_ReturnsEnvironmentFolderInParent()
    {
        // Act
        string envFolder = LinuxServiceDataFolders.GetEnvFolder("/var/log/AppGanmartebaGe", "Prod");

        // Assert
        Assert.Equal("/var/log/AppGanmartebaGe/Prod", envFolder);
    }

    [Theory]
    [InlineData(FileAttributes.Directory, false)]
    [InlineData(FileAttributes.Directory | FileAttributes.ReadOnly, false)]
    //symlink, მათ შორის ფოლდერზე მიმთითებელი
    [InlineData(FileAttributes.Directory | FileAttributes.ReparsePoint, true)]
    [InlineData(FileAttributes.ReparsePoint, true)]
    //ფაილი
    [InlineData(FileAttributes.Normal, true)]
    [InlineData(FileAttributes.Archive, true)]
    public void MustBeRemoved_ReturnsFalseOnlyForRealFolder(FileAttributes attributes, bool expected)
    {
        // Act
        bool mustBeRemoved = LinuxServiceDataFolders.MustBeRemoved(attributes);

        // Assert
        Assert.Equal(expected, mustBeRemoved);
    }

    //rm symlink-ს არ მიჰყვება; -f: არარსებული შეცდომა არ არის; --: გზა ოფციად არ აღიქმება
    [Fact]
    public void GetRemoveEntryCommand_RemovesEntryWithoutFollowingIt()
    {
        // Act
        (string Program, string Arguments) command =
            LinuxServiceDataFolders.GetRemoveEntryCommand("/var/log/AppGanmartebaGe/Prod");

        // Assert
        Assert.Equal(("rm", "-f -- \"/var/log/AppGanmartebaGe/Prod\""), command);
    }
}
