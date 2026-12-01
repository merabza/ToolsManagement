using System.Collections.Generic;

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
}
