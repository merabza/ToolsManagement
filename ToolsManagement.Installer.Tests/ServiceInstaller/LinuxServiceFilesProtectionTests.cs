using System.Collections.Generic;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

public sealed class LinuxServiceFilesProtectionTests
{
    [Theory]
    [InlineData("merab", "merab", true)]
    [InlineData("root", "merab", false)]
    //Linux-ის მომხმარებლის სახელებში დიდი და პატარა ასოები განსხვავდება
    [InlineData("Merab", "merab", false)]
    [InlineData("svc", null, false)]
    public void FilesUserOwnsServiceFiles_ReturnsTrueOnlyForFilesUser(string serviceUserName, string? filesUserName,
        bool expected)
    {
        // Act
        bool filesUserOwnsServiceFiles =
            LinuxServiceFilesProtection.FilesUserOwnsServiceFiles(serviceUserName, filesUserName);

        // Assert
        Assert.Equal(expected, filesUserOwnsServiceFiles);
    }

    [Fact]
    public void GetRootOnlyFolderCommands_GivesFolderToRootAndTakesWriteAccessFromGroupAndOthers()
    {
        // Act
        IReadOnlyList<(string Program, string Arguments)> commands =
            LinuxServiceFilesProtection.GetRootOnlyFolderCommands("/var/dotnet/WebAgent/Prod");

        // Assert
        Assert.Equal([
            ("chown", "-R root:root \"/var/dotnet/WebAgent/Prod\""), ("chmod", "-R go-w \"/var/dotnet/WebAgent/Prod\"")
        ], commands);
    }

    //GNU rm: -r მთელი შიგთავსით, -f არარსებული ფაილი შეცდომა არ არის, --one-file-system სხვა mount-ში არ შედის,
    //-- გზა ოფციად არ აღიქმება
    [Fact]
    public void GetDeleteFolderCommand_DeletesFolderWithGnuRmWithoutLeavingItsFileSystem()
    {
        // Act
        (string Program, string Arguments) command =
            LinuxServiceFilesProtection.GetDeleteFolderCommand("/var/dotnet/WebAgent/Prod");

        // Assert
        Assert.Equal(("rm", "-rf --one-file-system -- \"/var/dotnet/WebAgent/Prod\""), command);
    }

    [Theory]
    [InlineData("/home/merab/WebAgentData/InstallerWork", "/", "/home", "/home/merab", "/home/merab/WebAgentData",
        "/home/merab/WebAgentData/InstallerWork")]
    [InlineData("/var/dotnet/", "/", "/var", "/var/dotnet")]
    [InlineData("/", "/")]
    public void GetFolderAndParents_ReturnsFolderAndAllItsParentsFromRootDown(string folderPath,
        params string[] expectedFolders)
    {
        // Act
        List<string> folders = LinuxServiceFilesProtection.GetFolderAndParents(folderPath);

        // Assert
        Assert.Equal(expectedFolders, folders);
    }

    //%u და %f რიცხვებია და ენის პარამეტრებზე არ არის დამოკიდებული; -L არ არის, ამიტომ symlink-ს stat თვითონ აღწერს
    [Fact]
    public void GetStatArguments_DescribesEveryFolderItselfWithNumbers()
    {
        // Act
        string arguments = LinuxServiceFilesProtection.GetStatArguments(["/", "/var/dotnet"]);

        // Assert
        Assert.Equal("-c \"%u %f\" \"/\" \"/var/dotnet\"", arguments);
    }

    [Theory]
    //drwxr-xr-x root
    [InlineData("0 41ed")]
    //drwx------ root
    [InlineData("0 41c0")]
    //drwxr-xr-t root
    [InlineData("0 43ed")]
    public void GetUnprotectedFolderReason_RootFolderWithoutWriteAccessOfGroupAndOthers_ReturnsNull(string statLine)
    {
        // Act
        string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine);

        // Assert
        Assert.Null(reason);
    }

    [Theory]
    //drwxr-x--- merab, მაგალითად /home/merab
    [InlineData("1000 41e8", "is owned by uid 1000, not by root")]
    //drwxrwxr-x root
    [InlineData("0 41fd", "is writable by group or others")]
    //drwxr-xrwx root
    [InlineData("0 41ef", "is writable by group or others")]
    //drwxrwxrwt root, მაგალითად /tmp
    [InlineData("0 43ff", "is writable by group or others")]
    //lrwxrwxrwx root
    [InlineData("0 a1ff", "is a symbolic link")]
    //-rw-r--r-- root
    [InlineData("0 81a4", "is not a folder")]
    public void GetUnprotectedFolderReason_UnprotectedFolder_ReturnsReason(string statLine, string expectedReason)
    {
        // Act
        string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine);

        // Assert
        Assert.Equal(expectedReason, reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0 41ed directory")]
    [InlineData("root 41ed")]
    [InlineData("-1 41ed")]
    [InlineData("0 drwx")]
    public void GetUnprotectedFolderReason_UnexpectedLine_ReturnsReason(string statLine)
    {
        // Act
        string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine);

        // Assert
        Assert.Equal($"has unexpected stat output '{statLine}'", reason);
    }

    [Theory]
    //drwxr-x--- merab:adm, მაგალითად riga-ს ძველი /var/log/AppGanmartebaGe
    [InlineData("1000 41e8", true)]
    //drwxr-xr-x root
    [InlineData("0 41ed", true)]
    //lrwxrwxrwx
    [InlineData("1000 a1ff", false)]
    //-rw-r--r--
    [InlineData("1000 81a4", false)]
    [InlineData("", false)]
    [InlineData("root 41ed", false)]
    [InlineData("0 drwx", false)]
    public void IsRealFolder_ReturnsTrueOnlyForFolder(string statLine, bool expected)
    {
        // Act
        bool isRealFolder = LinuxServiceFilesProtection.IsRealFolder(statLine);

        // Assert
        Assert.Equal(expected, isRealFolder);
    }

    [Fact]
    public void FindUnprotectedFolder_AllFoldersProtected_ReturnsNull()
    {
        // Act
        string? unprotectedFolder =
            LinuxServiceFilesProtection.FindUnprotectedFolder(["/", "/var", "/var/lib"], "0 41ed\r\n0 41ed\r\n0 41c0\r\n");

        // Assert
        Assert.Null(unprotectedFolder);
    }

    //სამუშაო ფოლდერი ფაილების მომხმარებლის საშინაო ფოლდერშია: მისი მფლობელი merab-ია, ამიტომ მას შეუძლია
    //WebAgentData-ს სახელის შეცვლა და მის ადგილას თავისი ფოლდერის ჩადება
    [Fact]
    public void FindUnprotectedFolder_WorkFolderInFilesUserHome_ReturnsFilesUserHome()
    {
        // Act
        string? unprotectedFolder = LinuxServiceFilesProtection.FindUnprotectedFolder(
            ["/", "/home", "/home/merab", "/home/merab/WebAgentData", "/home/merab/WebAgentData/InstallerWork"],
            "0 41ed\n0 41ed\n1000 41e8\n0 41ed\n0 41ed\n");

        // Assert
        Assert.Equal("/home/merab is owned by uid 1000, not by root", unprotectedFolder);
    }

    [Fact]
    public void FindUnprotectedFolder_StatReturnedFewerLines_ReturnsReason()
    {
        // Act
        string? unprotectedFolder = LinuxServiceFilesProtection.FindUnprotectedFolder(["/", "/var"], "0 41ed\n");

        // Assert
        Assert.Equal("stat returned 1 line(s) for 2 folders", unprotectedFolder);
    }

    [Theory]
    //drwxr-xr-x root, ასეთ მშობელს systemd ქმნის
    [InlineData("0 41ed")]
    //drwx--x--x root
    [InlineData("0 41c9")]
    public void GetUnprotectedFolderReason_OthersMustEnterRootFolderThatOthersCanEnter_ReturnsNull(string statLine)
    {
        // Act
        string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine, true);

        // Assert
        Assert.Null(reason);
    }

    [Theory]
    //drwxr-x--- root
    [InlineData("0 41e8", "can not be entered by others")]
    //drwx------ root
    [InlineData("0 41c0", "can not be entered by others")]
    //drwxr-x--- merab, ხელით შექმნილი /var/log/<App>: ჯერ მფლობელი მოწმდება
    [InlineData("1000 41e8", "is owned by uid 1000, not by root")]
    //drwxrwxr-x root
    [InlineData("0 41fd", "is writable by group or others")]
    public void GetUnprotectedFolderReason_OthersMustEnterUnfitFolder_ReturnsReason(string statLine,
        string expectedReason)
    {
        // Act
        string? reason = LinuxServiceFilesProtection.GetUnprotectedFolderReason(statLine, true);

        // Assert
        Assert.Equal(expectedReason, reason);
    }

    //guria-ს /var/lib/BaGetter root-ს რომ გადაეცეს, 700-ით კი დარჩეს, merab-ის სერვისი თავის ფოლდერს ვერ მიწვდება
    [Fact]
    public void FindUnprotectedFolder_OthersMustEnter_ReturnsFolderThatOthersCanNotEnter()
    {
        // Act
        string? unprotectedFolder = LinuxServiceFilesProtection.FindUnprotectedFolder(
            ["/var/log/BaGetter", "/var/lib/BaGetter"], "0 41ed\n0 41c0\n", true);

        // Assert
        Assert.Equal("/var/lib/BaGetter can not be entered by others", unprotectedFolder);
    }
}
