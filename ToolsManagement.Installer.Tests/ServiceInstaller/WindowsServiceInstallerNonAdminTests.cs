using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//Windows-ის ინსტალერის ნაბიჯები ნამდვილ სისტემაზე ადმინისტრატორის უფლებების გარეშე: ფაილებისა და ფოლდერების
//უფლებები და სერვისის პროცესების დასრულების ლოდინი. ადმინისტრატორით გაშვებისას ტესტები გამოტოვებულია. სერვისების,
//firewall-ის, რეესტრისა და PowerShell-ის ლოგიკა იხ. WindowsServiceInstallerServiceTests-ში
[SupportedOSPlatform("windows")]
[Collection(PingProcessesCollection.Name)]
public sealed class WindowsServiceInstallerNonAdminTests : IDisposable
{
    private static readonly SecurityIdentifier FilesUserSid = new(WellKnownSidType.LocalServiceSid, null);

    private readonly WindowsServiceInstaller _installer;
    private readonly RecordingMessagesDataManager _messages = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WindowsServiceInstallerNonAdminTests");

    public WindowsServiceInstallerNonAdminTests()
    {
        _installer = new WindowsServiceInstaller(false, NullLogger.Instance, _messages, null)
        {
            ProcessExitTimeout = TimeSpan.FromMilliseconds(300)
        };
    }

    public void Dispose()
    {
        _root.Delete(true);
    }













    [NonAdminWindowsFact]
    public async Task ChangeOneFileOwner_ChecksTheFileAndTheUserName()
    {
        // Arrange
        string filePath = Path.Combine(_root.FullName, "a.txt");
        await File.WriteAllTextAsync(filePath, "a");

        // Act
        Result empty = await InvokeAsync("ChangeOneFileOwner", " ", "merab", "merab", CancellationToken.None);
        Result missing = await InvokeAsync("ChangeOneFileOwner", filePath + "x", "merab", "merab",
            CancellationToken.None);
        Result noUser = await InvokeAsync("ChangeOneFileOwner", filePath, " ", "merab", CancellationToken.None);
        Result granted = await InvokeAsync("ChangeOneFileOwner", filePath, FilesUserName(), null,
            CancellationToken.None);

        // Assert
        Assert.Equal(InstallerErrors.FileNameIsEmpty, empty.Error);
        Assert.Equal(InstallerErrors.FileIsNotExists(filePath + "x"), missing.Error);
        Assert.True(noUser.IsSuccess);
        Assert.True(granted.IsSuccess);
        Assert.Equal([
            InstallerErrors.FileNameIsEmpty.Description, InstallerErrors.FileIsNotExists(filePath + "x").Description,
            "user name is empty. rights not changed"
        ], _messages.Messages);
        Assert.Contains(new FileInfo(filePath).GetAccessControl()
                .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            r => r.IdentityReference.Equals(FilesUserSid));
    }

    [NonAdminWindowsFact]
    public async Task ChangeFolderOwner_ChecksTheFolderAndTheUserName()
    {
        // Arrange
        string folderPath = Path.Combine(_root.FullName, "f");
        Directory.CreateDirectory(folderPath);

        // Act
        Result empty = await InvokeAsync("ChangeFolderOwner", " ", "merab", "merab", CancellationToken.None);
        Result missing = await InvokeAsync("ChangeFolderOwner", folderPath + "x", "merab", "merab",
            CancellationToken.None);
        Result noUser = await InvokeAsync("ChangeFolderOwner", folderPath, " ", "merab", CancellationToken.None);
        Result granted = await InvokeAsync("ChangeFolderOwner", folderPath, FilesUserName(), "merab",
            CancellationToken.None);

        // Assert
        Assert.Equal(InstallerErrors.FolderNameIsEmpty, empty.Error);
        Assert.Equal(InstallerErrors.FolderIsNotExists(folderPath + "x"), missing.Error);
        Assert.True(noUser.IsSuccess);
        Assert.True(granted.IsSuccess);
        Assert.Equal([
            InstallerErrors.FolderNameIsEmpty.Description,
            InstallerErrors.FolderIsNotExists(folderPath + "x").Description, "user name is empty. rights not changed"
        ], _messages.Messages);
        Assert.Contains(new DirectoryInfo(folderPath).GetAccessControl()
                .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            r => r.IdentityReference.Equals(FilesUserSid));
    }

    [NonAdminWindowsFact]
    public async Task WaitForProcessesToExit_WhenNoProcessRunsFromTheFolder_ReturnsAtOnce()
    {
        // Act
        await InvokeVoidAsync("NoSuchProcess_WindowsServiceInstallerNonAdminTests", _root.FullName);

        // Assert
        Assert.Empty(_messages.Messages);
    }

    [NonAdminWindowsFact]
    public async Task WaitForProcessesToExit_WhenProcessExits_ReportsIt()
    {
        // Arrange
        using Process process = StartPing(1);

        // Act
        var installer = new WindowsServiceInstaller(false, NullLogger.Instance, _messages, null)
        {
            ProcessExitTimeout = TimeSpan.FromSeconds(30)
        };
        await InvokeVoidAsync(installer, "ping", Environment.SystemDirectory);

        // Assert
        Assert.True(process.HasExited);
        Assert.Equal(["Waiting for 1 process(es) of ping to exit...", "Processes of ping exited"],
            _messages.Messages);
    }

    //პროცესი დროზე არ დასრულდა: გაფრთხილება და წაშლის ცდები მაინც გრძელდება
    [NonAdminWindowsFact]
    public async Task WaitForProcessesToExit_WhenProcessDoesNotExitInTime_Warns()
    {
        // Arrange
        using Process first = StartPing(30);
        using Process second = StartPing(30);

        try
        {
            // Act
            await InvokeVoidAsync("ping", Environment.SystemDirectory);

            // Assert
            Assert.Equal(2, _messages.Messages.Count);
            Assert.Equal("Waiting for 2 process(es) of ping to exit...", _messages.Messages[0]);
            Assert.True(
                _messages.Messages[1] == $"Processes {first.Id}, {second.Id} of ping did not exit in time" ||
                _messages.Messages[1] == $"Processes {second.Id}, {first.Id} of ping did not exit in time",
                _messages.Messages[1]);
        }
        finally
        {
            first.Kill();
            second.Kill();
            await first.WaitForExitAsync();
            await second.WaitForExitAsync();
        }
    }


    private static string FilesUserName()
    {
        return FilesUserSid.Translate(typeof(NTAccount)).Value;
    }

    private static Process StartPing(int count)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("127.0.0.1");
        return Process.Start(startInfo)!;
    }



    private async Task<Result> InvokeAsync(string methodName, params object?[] arguments)
    {
        return await (ValueTask<Result>)GetMethod(methodName).Invoke(_installer, arguments)!;
    }


    private Task InvokeVoidAsync(string projectName, string folderPath)
    {
        return InvokeVoidAsync(_installer, projectName, folderPath);
    }

    private static async Task InvokeVoidAsync(WindowsServiceInstaller installer, string projectName,
        string folderPath)
    {
        await (ValueTask)GetMethod("WaitForProcessesToExit").Invoke(installer,
            [projectName, folderPath, CancellationToken.None])!;
    }

    private static MethodInfo GetMethod(string methodName)
    {
        return typeof(WindowsServiceInstaller).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }
}
