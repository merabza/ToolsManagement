using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ToolsManagement.Installer.ServiceInstaller;
using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ინსტალაციის ფოლდერიდან გაშვებული პროცესები ნამდვილ პროცესზე: სისტემის ფოლდერის ping.exe, რომელიც 30 წამს მუშაობს
[Collection(PingProcessesCollection.Name)]
public sealed class InstalledFolderProcessesTests : IDisposable
{
    private const string ProcessName = "ping";

    private readonly Process? _process;

    public InstalledFolderProcessesTests()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add("30");
        startInfo.ArgumentList.Add("127.0.0.1");
        _process = Process.Start(startInfo);
    }

    public void Dispose()
    {
        if (_process is null)
        {
            return;
        }

        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
    }

    [WindowsFact]
    public void Find_ReturnsProcessStartedFromTheFolder()
    {
        // Act
        List<Process> found = InstalledFolderProcesses.Find(ProcessName, Environment.SystemDirectory + @"\");

        // Assert
        try
        {
            Assert.Contains(found, p => p.Id == _process!.Id);
        }
        finally
        {
            found.ForEach(p => p.Dispose());
        }
    }

    //სხვა ფოლდერიდან (მაგ. სხვა გარემოს ინსტალაციიდან) გაშვებული ამავე სახელის პროცესი არ ითვლება
    [WindowsFact]
    public void Find_SkipsProcessStartedFromAnotherFolder()
    {
        // Act
        List<Process> found = InstalledFolderProcesses.Find(ProcessName,
            Path.Combine(Path.GetTempPath(), "InstalledFolderProcessesTests"));

        // Assert
        try
        {
            Assert.DoesNotContain(found, p => p.Id == _process!.Id);
        }
        finally
        {
            found.ForEach(p => p.Dispose());
        }
    }

    [WindowsFact]
    public async Task WaitForExit_WhenProcessDoesNotExitInTime_ReturnsItsId()
    {
        // Act
        List<int> notExited = await InstalledFolderProcesses.WaitForExit([_process!],
            TimeSpan.FromMilliseconds(200));

        // Assert
        Assert.Equal([_process!.Id], notExited);
    }

    [WindowsFact]
    public async Task WaitForExit_WhenProcessExits_ReturnsNothing()
    {
        // Arrange
        _process!.Kill();

        // Act
        List<int> notExited = await InstalledFolderProcesses.WaitForExit([_process], TimeSpan.FromSeconds(30));

        // Assert
        Assert.Empty(notExited);
        Assert.True(_process.HasExited);
    }

    //პროცესი აღარ არსებობს (InvalidOperationException): ის არ ითვლება
    [WindowsFact]
    public void IsStartedFromFolder_WhenThereIsNoProcess_ReturnsFalse()
    {
        // Arrange
        using var process = new Process();

        // Act
        bool result = InstalledFolderProcesses.IsStartedFromFolder(process, Environment.SystemDirectory + @"\");

        // Assert
        Assert.False(result);
    }

    //დაცული სისტემური პროცესის (csrss) გზის წაკითხვა აკრძალულია: ის ითვლება, რადგან შეიძლება სწორედ ის იყოს
    [WindowsFact]
    public void Find_WhenProcessPathCanNotBeRead_CountsTheProcess()
    {
        // Act
        List<Process> found = InstalledFolderProcesses.Find("csrss",
            Path.Combine(Path.GetTempPath(), "InstalledFolderProcessesTests"));

        // Assert
        try
        {
            Assert.NotEmpty(found);
        }
        finally
        {
            found.ForEach(p => p.Dispose());
        }
    }

    //სხვა ფოლდერის პროცესები ფოლდერის წაშლას არ აბრკოლებს, ამიტომ მათ არ ველოდებით
    [WindowsFact]
    public void Find_FolderPrefixDoesNotMatchSiblingFolderWithLongerName()
    {
        // Act
        List<Process> found = InstalledFolderProcesses.Find(ProcessName,
            Environment.SystemDirectory.TrimEnd('\\')[..^1]);

        // Assert
        try
        {
            Assert.DoesNotContain(found, p => p.Id == _process!.Id);
        }
        finally
        {
            found.ForEach(p => p.Dispose());
        }
    }
}
