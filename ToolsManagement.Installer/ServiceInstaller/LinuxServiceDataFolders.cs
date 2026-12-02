using System.Collections.Generic;
using System.IO;

namespace ToolsManagement.Installer.ServiceInstaller;

//Linux: სერვისის ლოგისა და მონაცემების ფოლდერები, რომლებსაც systemd ქმნის (unit-ის LogsDirectory= და StateDirectory=),
//ანუ /var/log/<Project>/<Env> და /var/lib/<Project>/<Env>. systemd მათ ყოველ გაშვებაზე ქმნის და სერვისის მომხმარებელს
//გადასცემს, არარსებულ მშობლებს (/var/log/<Project>, /var/lib/<Project>) კი 755 root:root-ით ქმნის
internal static class LinuxServiceDataFolders
{
    private const string RootUserName = "root";
    private const string LogsFolder = "/var/log";
    private const string StateFolder = "/var/lib";

    //ფოლდერებს systemd მხოლოდ იმ სერვისს უქმნის, რომელიც root-ით არ მუშაობს (ცარიელი User= root-ს ნიშნავს): მის
    //მომხმარებელს /var/log-სა და /var/lib-ში ფოლდერის შექმნა არ შეუძლია. root თავის ფოლდერებს თვითონ ქმნის
    public static bool AreCreatedBySystemd(string? serviceUserName)
    {
        return !string.IsNullOrWhiteSpace(serviceUserName) && serviceUserName != RootUserName;
    }

    //ფოლდერის სახელი /var/log-სა და /var/lib-ში: <Project>/<Env>. სერვისის სახელი <Project><Env>-ია
    public static string GetFolderName(string projectName, string serviceEnvName)
    {
        return $"{projectName}/{serviceEnvName[projectName.Length..]}";
    }

    //ფოლდერების მშობლები. თუ ისინი არ არსებობს, systemd მათ ქმნის, არსებულს კი არ ეხება
    public static IReadOnlyList<string> GetParentFolders(string projectName)
    {
        return [$"{LogsFolder}/{projectName}", $"{StateFolder}/{projectName}"];
    }

    //მშობელი ფოლდერის ის მდგომარეობა, რომელსაც systemd ქმნის: root:root 755. მხოლოდ თვითონ ფოლდერი (-R არა), რადგან
    //<Env> ფოლდერს და მის შიგთავსს systemd ყოველ გაშვებაზე სერვისის მომხმარებელს გადასცემს. chown -h symlink-ს არ მიჰყვება
    public static IReadOnlyList<(string Program, string Arguments)> GetRootOnlyParentFolderCommands(
        string parentFolder)
    {
        return [("chown", $"-h root:root \"{parentFolder}\""), ("chmod", $"755 \"{parentFolder}\"")];
    }

    //<Env> ფოლდერი მშობელში: /var/log/<Project>/<Env>
    public static string GetEnvFolder(string parentFolder, string environmentName)
    {
        return $"{parentFolder}/{environmentName}";
    }

    //<Env>-ის ადგილას მდგარი ჩანაწერი, რომელიც ნამდვილი ფოლდერი არ არის (symlink ან ფაილი), უნდა წაიშალოს: systemd
    //symlink-ს მიჰყვება და მის სამიზნეს სერვისის მომხმარებელს გადასცემს
    public static bool MustBeRemoved(FileAttributes attributes)
    {
        return (attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0;
    }

    //ჩანაწერის წაშლა: rm symlink-ს არ მიჰყვება და თვითონ მას შლის; --: გზა ოფციად არ აღიქმება
    public static (string Program, string Arguments) GetRemoveEntryCommand(string path)
    {
        return ("rm", $"-f -- \"{path}\"");
    }
}
