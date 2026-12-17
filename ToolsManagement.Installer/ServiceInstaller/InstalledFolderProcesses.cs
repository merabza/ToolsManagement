using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ToolsManagement.Installer.ServiceInstaller;

//ინსტალაციის ფოლდერიდან გაშვებული პროცესები: მათი პოვნა სახელით და ლოდინი, სანამ დასრულდება
internal static class InstalledFolderProcesses
{
    //პროცესები სახელით processName, რომელთა გამშვები ფაილი folderPath-შია. პროცესი, რომლის გზის წაკითხვა ვერ მოხერხდა
    //(წვდომა აკრძალულია), სიაშივე რჩება: შეიძლება სწორედ ის იყოს, ლოდინი კი დროით შეზღუდულია
    public static List<Process> Find(string processName, string folderPath)
    {
        string folderPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath)) +
                              Path.DirectorySeparatorChar;

        List<Process> found = [];
        foreach (Process process in Process.GetProcessesByName(processName))
        {
            if (IsStartedFromFolder(process, folderPrefix))
            {
                found.Add(process);
            }
            else
            {
                process.Dispose();
            }
        }

        return found;
    }

    //ელოდება პროცესების დასრულებას არაუმეტეს timeout-ისა; აბრუნებს იმ პროცესების იდენტიფიკატორებს, რომლებიც ვერ დასრულდა
    public static async Task<List<int>> WaitForExit(IEnumerable<Process> processes, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        // ReSharper disable once using
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        List<int> notExited = [];
        foreach (Process process in processes)
        {
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                notExited.Add(process.Id);
            }
        }

        return notExited;
    }

    internal static bool IsStartedFromFolder(Process process, string folderPrefix)
    {
        try
        {
            string? fileName = process.MainModule?.FileName;
            return fileName is null || fileName.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Win32Exception)
        {
            //გზის წაკითხვა ვერ მოხერხდა
            return true;
        }
        catch (InvalidOperationException)
        {
            //პროცესი უკვე დასრულდა
            return false;
        }
    }
}
