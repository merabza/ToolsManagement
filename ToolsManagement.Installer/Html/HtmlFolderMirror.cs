using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ToolsManagement.Installer.Html;

//destination ფოლდერი source ფოლდერის ზუსტ სარკედ იქცევა: source-ის ფაილები გადაიწერება, ხოლო destination-ის
//ელემენტები, რომლებიც source-ში არ არის, იშლება. destination ფოლდერი თვითონ რჩება (მას მფლობელი და უფლებები აქვს).
//symlink არასოდეს არ იფოლება: ზედმეტი symlink მხოლოდ თვითონ იშლება და არა ის, რაზეც მიუთითებს
public static class HtmlFolderMirror
{
    public static void Mirror(string sourceFolder, string destinationFolder)
    {
        var source = new DirectoryInfo(sourceFolder);
        var destination = new DirectoryInfo(destinationFolder);
        MirrorFolder(source, destination);
    }

    private static void MirrorFolder(DirectoryInfo source, DirectoryInfo destination)
    {
        StringComparer comparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Dictionary<string, FileSystemInfo> sourceItems =
            source.EnumerateFileSystemInfos().ToDictionary(x => x.Name, comparer);

        foreach (FileSystemInfo item in destination.EnumerateFileSystemInfos().ToList())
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
                MirrorFolder(sourceSubFolder, Directory.CreateDirectory(target));
            }
            else
            {
                ((FileInfo)item).CopyTo(target, true);
            }
        }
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
