using System;
using System.IO;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

public sealed class LinuxServiceInstallerTests
{
    private const string DotnetRunner = "/usr/bin/dotnet";

    //ისეთივე unit, როგორსაც LinuxServiceInstaller სერვისის რეგისტრაციისას წერს
    private static readonly string GeneratedServiceFileText = LinuxServiceInstaller.CreateServiceFileText("TestApp",
        "TestAppTest", "/var/dotnet/TestApp/Test", "merab", DotnetRunner, null, null);

    //root-ის სერვისის unit უცვლელია (ფოლდერებს root თვითონ ქმნის), ამიტომ არსებული unit-ები ხელახლა არ რეგისტრირდება
    [Fact]
    public void CreateServiceFileText_ServiceRunningAsRoot_DoesNotNameLogAndDataFolders()
    {
        // Arrange
        string mainDllFileName = Path.Combine("/var/dotnet/WebAgent/Prod", "WebAgent.dll");

        // Act
        string serviceFileText = LinuxServiceInstaller.CreateServiceFileText("WebAgent", "WebAgentProd",
            "/var/dotnet/WebAgent/Prod", "root", DotnetRunner, "signature", "description");

        // Assert
        Assert.Equal($"""
                      [Unit]
                      Description=WebAgentProd service signature description

                      [Service]
                      WorkingDirectory=/var/dotnet/WebAgent/Prod
                      ExecStart=/usr/bin/dotnet {mainDllFileName}
                      Restart=always
                      # Restart service after 10 seconds if the dotnet service crashes:
                      RestartSec=10
                      KillSignal=SIGINT
                      SyslogIdentifier=WebAgentProd
                      User=root
                      Environment=ASPNETCORE_ENVIRONMENT=Production
                      Environment=DOTNET_PRINT_TELEMETRY_MESSAGE=false

                      [Install]
                      WantedBy=multi-user.target

                      """.ReplaceLineEndings("\n"), serviceFileText.ReplaceLineEndings("\n"));
    }

    //root-ით რომ არ მუშაობს, სერვისის ლოგისა და მონაცემების ფოლდერებს systemd ქმნის: სტრიქონები User=-ის შემდეგაა
    [Fact]
    public void CreateServiceFileText_ServiceNotRunningAsRoot_LetsSystemdCreateLogAndDataFolders()
    {
        // Act
        string[] lines = LinuxServiceInstaller.CreateServiceFileText("SupportToolsServer", "SupportToolsServerProd",
            "/var/dotnet/SupportToolsServer/Prod", "merab", DotnetRunner, null, null).ReplaceLineEndings("\n")
            .Split('\n');

        // Assert
        int userLineIndex = Array.IndexOf(lines, "User=merab");
        Assert.Equal([
            "User=merab", "LogsDirectory=SupportToolsServer/Prod", "LogsDirectoryMode=0750",
            "StateDirectory=SupportToolsServer/Prod", "StateDirectoryMode=0700",
            "Environment=ASPNETCORE_ENVIRONMENT=Production"
        ], lines[userLineIndex..(userLineIndex + 6)]);
    }

    [Fact]
    public void GetServiceUserName_GeneratedServiceFile_ReturnsItsUser()
    {
        // Act
        string userName = LinuxServiceInstaller.GetServiceUserName(GeneratedServiceFileText);

        // Assert
        Assert.Equal("merab", userName);
    }

    [Theory]
    [InlineData("[Service]\r\nUser=root\r\nGroup=adm\r\n", "root")]
    [InlineData("[Service]\n    User= svc \n", "svc")]
    //systemd-ის მსგავსად მოქმედებს ბოლო ჩანაწერი
    [InlineData("[Service]\nUser=first\nUser=second\n", "second")]
    public void GetServiceUserName_ServiceFileWithUser_ReturnsUser(string serviceFileText, string expectedUserName)
    {
        // Act
        string userName = LinuxServiceInstaller.GetServiceUserName(serviceFileText);

        // Assert
        Assert.Equal(expectedUserName, userName);
    }

    //User=-ის გარეშე systemd სერვისს root-ით უშვებს
    [Theory]
    [InlineData("[Service]\nExecStart=/usr/bin/dotnet /var/dotnet/TestApp/Test/TestApp.dll\n")]
    [InlineData("[Service]\nUser=\n")]
    [InlineData("[Service]\n#User=merab\n")]
    //ცარიელი ბოლო ჩანაწერი systemd-ში მომხმარებელს აუქმებს
    [InlineData("[Service]\nUser=merab\nUser=\n")]
    public void GetServiceUserName_ServiceFileWithoutUser_ReturnsRoot(string serviceFileText)
    {
        // Act
        string userName = LinuxServiceInstaller.GetServiceUserName(serviceFileText);

        // Assert
        Assert.Equal("root", userName);
    }
}
