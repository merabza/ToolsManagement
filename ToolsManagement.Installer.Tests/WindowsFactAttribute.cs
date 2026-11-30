using System;
using Xunit;

namespace ToolsManagement.Installer.Tests;

//ტესტი, რომელიც მხოლოდ Windows-ზე სრულდება; სხვა სისტემებზე ის გამოტოვებულია (Skipped)
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Windows only";
        }
    }
}
