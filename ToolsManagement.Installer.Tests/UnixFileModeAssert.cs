using System;
using System.IO;
using Xunit;

namespace ToolsManagement.Installer.Tests;

internal static class UnixFileModeAssert
{
    //Linux-ზე ფაილი მხოლოდ მფლობელს უნდა შეეძლოს წაკითხვა და ჩაწერა (600).
    //Windows-ზე Unix-ის mode არ არსებობს, ამიტომ იქ ეს შემოწმება არ სრულდება
    public static void OwnerOnlyOnUnix(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(filePath));
    }
}
