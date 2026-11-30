using System;
using System.IO;

namespace ToolsManagement.Installer.Domain;

//ტექსტური ფაილის ჩაწერა ისე, რომ Linux-ზე მისი წაკითხვა მხოლოდ მფლობელს შეეძლოს (mode 600).
//ფაილი თავიდანვე 600-ით იქმნება, ამიტომ სხვებისთვის წამითაც არ არის ხელმისაწვდომი.
//არსებული ფაილის mode-ს ხელახლა ჩაწერა არ ცვლის, ამიტომ ის ჯერ იშლება, ახალი კი CreateNew-ით იქმნება:
//თუ წაშლასა და შექმნას შორის ვინმემ ფაილი ან symlink ჩადო, ჩაწერა შეცდომით დასრულდება.
//Windows-ზე ფაილის უფლებები არ იცვლება.
internal static class OwnerOnlyTextFile
{
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void Write(string filePath, string content)
    {
        File.Delete(filePath);

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerReadWrite;
        }

        using var stream = new FileStream(filePath, options);
        //StreamWriter-ის ნაგულისხმევი კოდირება UTF-8-ია BOM-ის გარეშე, როგორც File.WriteAllText-ისა
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }
}
