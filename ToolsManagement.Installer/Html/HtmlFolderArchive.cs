using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ToolsManagement.Installer.Html;

//html ფოლდერის შიგთავსის zip არქივი იმავე ჩანაწერებით, რასაც ZipFile.CreateFromDirectory (includeBaseDirectory:
//false) ქმნის: ფაილები და ცარიელი ფოლდერები შეფარდებითი სახელით და "/" გამყოფით. ოღონდ პირველი დონის სერვერის მიერ
//შექმნილი ფოლდერები (HtmlFolderMirror.ServerGeneratedFolderNames) არქივში არ იდება
public static class HtmlFolderArchive
{
    public static async Task Create(string sourceFolder, string archiveFileFullName,
        CancellationToken cancellationToken = default)
    {
        var source = new DirectoryInfo(sourceFolder);
        IEnumerable<(FileSystemInfo Item, string RelativePath)> items = source
            .EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Select(x => (Item: x, RelativePath: Path.GetRelativePath(source.FullName, x.FullName))).Where(x =>
                !HtmlFolderMirror.IsServerGenerated(x.RelativePath.Split(Path.DirectorySeparatorChar)[0]));

        await using ZipArchive archive =
            await ZipFile.OpenAsync(archiveFileFullName, ZipArchiveMode.Create, cancellationToken);
        foreach ((FileSystemInfo item, string relativePath) in items)
        {
            string entryName = relativePath.Replace(Path.DirectorySeparatorChar, '/');
            if (item is FileInfo)
            {
                await archive.CreateEntryFromFileAsync(item.FullName, entryName, CompressionLevel.Optimal,
                    cancellationToken);
            }
            else if (!Directory.EnumerateFileSystemEntries(item.FullName).Any())
            {
                //ცარიელ ფოლდერს zip-ში "/"-ით დამთავრებული ჩანაწერი აღნიშნავს
                archive.CreateEntry(entryName + "/");
            }
        }
    }
}
