using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ToolsManagement.Installer.ServiceInstaller;

//Linux: იმ სერვისის ფაილების დაცვა ფაილების მომხმარებლისგან (მაგ. merab), რომელიც სხვა მომხმარებლით (მაგ. root-ით)
//მუშაობს. თუ ფაილების მომხმარებელს ასეთი სერვისის ფაილების, არქივის ან ფოლდერის შეცვლა შეეძლება, ის სერვისში თავის
//კოდს ჩადებს და მას სერვისის მომხმარებლის უფლებებით გაუშვებს
internal static class LinuxServiceFilesProtection
{
    //stat-ის %f-ის (raw mode, თექვსმეტობითში) ფაილის ტიპის ბიტები
    private const int FileTypeMask = 0xF000;
    private const int DirectoryType = 0x4000;
    private const int SymbolicLinkType = 0xA000;

    //სერვისის ფაილებს ფაილების მომხმარებელი მხოლოდ მაშინ ფლობს, როცა სერვისიც მისით მუშაობს.
    //Linux-ის მომხმარებლის სახელებში დიდი და პატარა ასოები განსხვავდება
    public static bool FilesUserOwnsServiceFiles(string serviceUserName, string? filesUserName)
    {
        return string.Equals(serviceUserName, filesUserName, StringComparison.Ordinal);
    }

    //ფოლდერი root-ს გადაეცემა და ჯგუფს და სხვებს მასში ჩაწერის უფლება ერთმევათ: სერვისი ფაილებს კითხულობს და უშვებს,
    //შეცვლა კი მხოლოდ root-ს შეუძლია. chown -R (GNU, ნაგულისხმევად -P) და chmod -R ხის შიგნით symlink-ებს არ მიჰყვებიან
    public static IReadOnlyList<(string Program, string Arguments)> GetRootOnlyFolderCommands(string folderPath)
    {
        return [("chown", $"-R root:root \"{folderPath}\""), ("chmod", $"-R go-w \"{folderPath}\"")];
    }

    //ფოლდერის წაშლა მთელი შიგთავსით ისე, რომ ფაილების მომხმარებელმა წაშლა ფოლდერის გარეთ ვერ გადაამისამართოს.
    //GNU rm ხეს fts-ით გადის: ქვეფოლდერს მშობლის დესკრიპტორიდან O_NOFOLLOW-ით ხსნის, ჩანაწერს unlinkat-ით შლის, ამიტომ
    //symlink-ით ჩანაცვლებულ ქვეფოლდერს არ მიჰყვება. --one-file-system: სხვა ფაილურ სისტემაში (mount) არ შედის;
    //--: გზა ოფციად არ აღიქმება
    public static (string Program, string Arguments) GetDeleteFolderCommand(string folderPath)
    {
        return ("rm", $"-rf --one-file-system -- \"{folderPath}\"");
    }

    //ფოლდერი და მისი ყველა მშობელი "/"-მდე, ზემოდან ქვემოთ: /var/dotnet/App → /, /var, /var/dotnet, /var/dotnet/App
    public static List<string> GetFolderAndParents(string folderPath)
    {
        List<string> folders = ["/"];
        string folder = string.Empty;
        foreach (string name in folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = $"{folder}/{name}";
            folders.Add(folder);
        }

        return folders;
    }

    //stat-ის არგუმენტები: ყოველ ფოლდერზე ერთი სტრიქონი "<მფლობელის uid> <raw mode>". რიცხვები ენის პარამეტრებზე
    //(locale) არ არის დამოკიდებული, ხოლო symlink-ს stat არ მიჰყვება და თვითონ მას აღწერს
    public static string GetStatArguments(IEnumerable<string> folders)
    {
        return $"-c \"%u %f\" {string.Join(' ', folders.Select(folder => $"\"{folder}\""))}";
    }

    //stat-ის გამოტანის შეფასება: პირველი ფოლდერი, რომელიც დაცული არ არის, მიზეზთან ერთად; null — ყველა დაცულია.
    //othersMustEnter: ფოლდერში შესვლა (x) სხვებსაც უნდა შეეძლოთ
    public static string? FindUnprotectedFolder(IReadOnlyList<string> folders, string statOutput,
        bool othersMustEnter = false)
    {
        string[] lines = statOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != folders.Count)
        {
            return $"stat returned {lines.Length} line(s) for {folders.Count} folders";
        }

        for (int i = 0; i < folders.Count; i++)
        {
            string? reason = GetUnprotectedFolderReason(lines[i], othersMustEnter);
            if (reason is not null)
            {
                return $"{folders[i]} {reason}";
            }
        }

        return null;
    }

    //stat-ის ერთი სტრიქონი "<uid> <raw mode>". null ნიშნავს, რომ ეს ნამდვილი ფოლდერია (არა symlink), root-ს ეკუთვნის
    //და ჯგუფს და სხვებს მასში ჩაწერა არ შეუძლიათ, ხოლო თუ othersMustEnter, სხვებს მასში შესვლა (x) შეუძლიათ
    public static string? GetUnprotectedFolderReason(string statLine, bool othersMustEnter = false)
    {
        if (!TryParseStatLine(statLine, out string owner, out int rawMode))
        {
            return $"has unexpected stat output '{statLine}'";
        }

        int fileType = rawMode & FileTypeMask;
        if (fileType == SymbolicLinkType)
        {
            return "is a symbolic link";
        }

        if (fileType != DirectoryType)
        {
            return "is not a folder";
        }

        if (owner != "0")
        {
            return $"is owned by uid {owner}, not by root";
        }

        if (((UnixFileMode)rawMode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != UnixFileMode.None)
        {
            return "is writable by group or others";
        }

        if (othersMustEnter && ((UnixFileMode)rawMode & UnixFileMode.OtherExecute) == UnixFileMode.None)
        {
            return "can not be entered by others";
        }

        return null;
    }

    //stat-ის ერთი სტრიქონი "<uid> <raw mode>" ნამდვილ ფოლდერს აღწერს (არა symlink-ს და არა ფაილს)
    public static bool IsRealFolder(string statLine)
    {
        return TryParseStatLine(statLine, out _, out int rawMode) && (rawMode & FileTypeMask) == DirectoryType;
    }

    private static bool TryParseStatLine(string statLine, out string owner, out int rawMode)
    {
        string[] parts = statLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        owner = parts.Length > 0 ? parts[0] : string.Empty;
        rawMode = 0;
        return parts.Length == 2 && parts[0].All(char.IsAsciiDigit) && int.TryParse(parts[1],
            NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rawMode);
    }
}
