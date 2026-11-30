using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;

namespace ToolsManagement.Installer.Tests;

//პარამეტრების ფაილი, რომლის წაკითხვა მხოლოდ სერვისს შეუძლია (OwnerOnlyTextFile)
internal static class OwnerOnlyFile
{
    //Linux-ზე ფაილი მხოლოდ მფლობელს უნდა შეეძლოს წაკითხვა და ჩაწერა (600). Windows-ზე ის ფოლდერიდან მემკვიდრეობის
    //გარეშეა და სრული უფლება მხოლოდ SYSTEM-სა (სერვისი) და Administrators-ს (ინსტალერი) აქვს
    public static void AssertIsOwnerOnly(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            AssertSystemAndAdministratorsOnly(filePath);
            return;
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(filePath));
    }

    //Windows-ზე ტესტი ჩვეულებრივი მომხმარებლით შეიძლება მუშაობდეს, რომელიც ამ ფაილს ვერ წაიკითხავს. ფაილი ტესტის
    //პროცესმა შექმნა და მისი მფლობელია, მფლობელს კი უფლებების შეცვლა ყოველთვის შეუძლია: ის წაკითხვის უფლებას თავს
    //აძლევს. ამის შემდეგ ფაილის უფლებები აღარ მოწმდება
    public static void AllowCurrentUserToRead(string filePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using WindowsIdentity currentUser = WindowsIdentity.GetCurrent();
        var file = new FileInfo(filePath);
        FileSecurity security = file.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(currentUser.User!, FileSystemRights.Read,
            AccessControlType.Allow));
        file.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void AssertSystemAndAdministratorsOnly(string filePath)
    {
        FileSecurity security = new FileInfo(filePath).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(
            new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid }
                .Select(sidType => (new SecurityIdentifier(sidType, null).Value, FileSystemRights.FullControl,
                    AccessControlType.Allow, false)).OrderBy(rule => rule.Value, StringComparer.Ordinal),
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Select(rule => (rule.IdentityReference.Value, rule.FileSystemRights, rule.AccessControlType,
                    rule.IsInherited)).OrderBy(rule => rule.Value, StringComparer.Ordinal));
    }
}
