using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ToolsManagement.Installer.Html;

//destination ფოლდერი source ფოლდერის ზუსტ სარკედ იქცევა: source-ის ფაილები გადაიწერება, ხოლო destination-ის
//ელემენტები, რომლებიც source-ში არ არის, იშლება. destination ფოლდერი თვითონ რჩება (მას მფლობელი და უფლებები აქვს).
//გამონაკლისია პირველი დონის სერვერის მიერ შექმნილი ფოლდერები (ServerGeneratedFolderNames): destination-ში ისინი არც
//იშლება და არც გადაიწერება, source-იდან კი არ აიღება.
//symlink არასოდეს არ იფოლება: ზედმეტი symlink მხოლოდ თვითონ იშლება და არა ის, რაზეც მიუთითებს
public static class HtmlFolderMirror
{
    private static readonly StringComparer FileNameComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    //Virtualmin-ი საიტის public_html-ში თვითონ წერს: webalizer-ი სტატისტიკას stats-ში (Basic Auth-ის .htaccess-ით და
    //webalizer.hist, webalizer.current მდგომარეობის ფაილებით), awstats-ი awstats-ში. Update Html-ი მათ სერვერზე არ
    //შლის და არ გადაწერს, Download Html-ი ლოკალურ ასლს არ ეხება, html-ის არქივებში კი ისინი არ იდება
    internal static IReadOnlyList<string> ServerGeneratedFolderNames { get; } = ["stats", "awstats"];

    public static void Mirror(string sourceFolder, string destinationFolder)
    {
        var source = new DirectoryInfo(sourceFolder);
        var destination = new DirectoryInfo(destinationFolder);
        MirrorFolder(source, destination, true);
    }

    //topLevelName: html ფოლდერის პირველი დონის ელემენტის სახელი
    internal static bool IsServerGenerated(string topLevelName)
    {
        return ServerGeneratedFolderNames.Contains(topLevelName, FileNameComparer);
    }

    private static void MirrorFolder(DirectoryInfo source, DirectoryInfo destination, bool isTopLevel)
    {
        Dictionary<string, FileSystemInfo> sourceItems =
            GetMirroredItems(source, isTopLevel).ToDictionary(x => x.Name, FileNameComparer);

        foreach (FileSystemInfo item in GetMirroredItems(destination, isTopLevel).ToList())
        {
            bool keep = sourceItems.TryGetValue(item.Name, out FileSystemInfo? sourceItem) && item.LinkTarget is null &&
                        IsDirectory(item) == IsDirectory(sourceItem);
            if (!keep)
            {
                Delete(item);
            }
        }

        foreach (FileSystemInfo item in sourceItems.Values)
        {
            string target = Path.Combine(destination.FullName, item.Name);
            if (item is DirectoryInfo sourceSubFolder)
            {
                MirrorFolder(sourceSubFolder, Directory.CreateDirectory(target), false);
            }
            else
            {
                ((FileInfo)item).CopyTo(target, true);
            }
        }
    }

    //პირველ დონეზე სერვერის მიერ შექმნილი ფოლდერები სარკეში არ მონაწილეობს
    private static IEnumerable<FileSystemInfo> GetMirroredItems(DirectoryInfo folder, bool isTopLevel)
    {
        return folder.EnumerateFileSystemInfos().Where(x => !isTopLevel || !IsServerGenerated(x.Name));
    }

    private static bool IsDirectory(FileSystemInfo item)
    {
        return (item.Attributes & FileAttributes.Directory) != 0;
    }

    private static void Delete(FileSystemInfo item)
    {
        if (item is DirectoryInfo folder && item.LinkTarget is null)
        {
            folder.Delete(true);
            return;
        }

        //ფაილი ან symlink (ფოლდერზე მიმთითებელიც): იშლება მხოლოდ თვითონ
        item.Delete();
    }
}
