using System;

namespace ToolsManagement.CompressionManagement.Tests;

//A fact that runs on Linux only: symbolic links, FIFOs and sockets as the Linux code of the archiver meets them
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip = "Linux only";
        }
    }
}
