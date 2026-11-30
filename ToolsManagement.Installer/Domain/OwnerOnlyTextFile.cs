using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ToolsManagement.Installer.Domain;

//ტექსტური ფაილის ჩაწერა ისე, რომ Linux-ზე მისი წაკითხვა მხოლოდ მფლობელს შეეძლოს (mode 600), Windows-ზე კი მხოლოდ
//SYSTEM-ს (სერვისი LocalSystem-ით მუშაობს) და Administrators-ს (ინსტალერი), ფოლდერიდან მემკვიდრეობის გარეშე.
//ფაილი თავიდანვე ამ უფლებებით იქმნება, ამიტომ სხვებისთვის წამითაც არ არის ხელმისაწვდომი.
//არსებული ფაილის უფლებებს ხელახლა ჩაწერა არ ცვლის, ამიტომ ის ჯერ იშლება, ახალი კი CreateNew-ით იქმნება:
//თუ წაშლასა და შექმნას შორის ვინმემ ფაილი ან symlink ჩადო, ჩაწერა შეცდომით დასრულდება.
internal static class OwnerOnlyTextFile
{
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const int BufferSize = 4096;

    public static void Write(string filePath, string content)
    {
        File.Delete(filePath);

        using FileStream stream = CreateNew(filePath);
        //StreamWriter-ის ნაგულისხმევი კოდირება UTF-8-ია BOM-ის გარეშე, როგორც File.WriteAllText-ისა
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }

    private static FileStream CreateNew(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            return FileSystemAclExtensions.Create(new FileInfo(filePath), FileMode.CreateNew, FileSystemRights.Write,
                FileShare.Read, BufferSize, FileOptions.None, CreateSystemAndAdministratorsOnlySecurity());
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerReadWrite
        };
        return new FileStream(filePath, options);
    }

    //Windows-ის უფლებები: ფოლდერიდან მემკვიდრეობის გარეშე, სრული უფლება მხოლოდ SYSTEM-სა და Administrators-ს
    [SupportedOSPlatform("windows")]
    private static FileSecurity CreateSystemAndAdministratorsOnlySecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl,
            AccessControlType.Allow));
        return security;
    }
}
