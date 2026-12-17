using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using SystemTools.BackgroundTasks;
using SystemTools.SystemToolsShared;

namespace ToolsManagement.CompressionManagement;

public sealed class ZipClassArchiver : Archiver
{
    private readonly ILogger _logger;

    // ReSharper disable once ConvertToPrimaryConstructor
    public ZipClassArchiver(ILogger logger, bool useConsole, string fileExtension) : base(useConsole, fileExtension)
    {
        _logger = logger;
    }

    public override bool SourcesToArchive(string[] sources, string archiveFileName, string[] excludes,
        ProcessManager? processManager = null)
    {
        if (processManager is not null && processManager.CheckCancellation())
        {
            return false;
        }

        //დავადგინოთ გვაქვს თუ არა გამორიცხვები გამოყენებული.
        //დავადგინოთ ყველა ფაილების ჯამური სიგრძე (რომელიც უნდა შევიდეს არქივში)
        if (UseConsole)
        {
            Console.WriteLine($"Creating archive file {archiveFileName}");
        }

        // ReSharper disable once using
        // ReSharper disable once DisposableConstructor
        using var zipToOpen = new FileStream(archiveFileName, FileMode.CreateNew);
        // ReSharper disable once using
        // ReSharper disable once DisposableConstructor
        using var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Create);
        foreach (string source in sources)
        {
            if (processManager is not null && processManager.CheckCancellation())
            {
                return false;
            }

            string? startPath = Path.GetDirectoryName(source);
            if (startPath is null)
            {
                _logger.LogError("startPath is null");
                continue;
            }

            if (OperatingSystem.IsLinux())
            {
                if (!ArchiveSourceWithoutLinks(startPath, source, archive, excludes, processManager))
                {
                    return false;
                }

                continue;
            }

            if (Directory.Exists(source))
            {
                // This path is a directory
                var sourceDir = new DirectoryInfo(source);
                if (!ArchiveDirectory(startPath, sourceDir, archive, excludes))
                {
                    return false;
                }
            }
            else if (File.Exists(source))
            {
                // This path is a file
                var sourceFile = new FileInfo(source);
                if (!ArchiveFile(startPath, sourceFile, archive, excludes))
                {
                    return false;
                }
            }
            else
            {
                LogSourceNotFound(source);
            }
        }

        return true;
    }

    public async Task<bool> ArchiveToPathAsync(string archiveFileName, string path)
    {
        // ReSharper disable once using
        await using ZipArchive archive = await ZipFile.OpenReadAsync(archiveFileName);
        IEnumerable<ZipArchiveEntry> result =
            archive.Entries.Where(currentEntry => !string.IsNullOrWhiteSpace(currentEntry.FullName));

        foreach (ZipArchiveEntry entry in result)
        {
            string[] fileNameParts = entry.FullName.Split('/');
            string curPath = path;
            var curDirectory = new DirectoryInfo(curPath);
            for (int i = 0; i < fileNameParts.Length - 1; i++)
            {
                curPath = Path.Combine(curDirectory.FullName, fileNameParts[i]);
                curDirectory = Directory.CreateDirectory(curPath);
            }

            string fileName = fileNameParts[^1];
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                await entry.ExtractToFileAsync(Path.Combine(curDirectory.FullName, fileName));
            }
        }

        return true;
    }

    private bool ArchiveDirectory(string startPath, DirectoryInfo sourceDir, ZipArchive archive, string[] excludes,
        ProcessManager? processManager = null)
    {
        if (processManager is not null && processManager.CheckCancellation())
        {
            return false;
        }

        if (NeedExclude(sourceDir.FullName, excludes))
        {
            return true;
        }

        return sourceDir.GetDirectories().All(dir => ArchiveDirectory(startPath, dir, archive, excludes)) &&
               sourceDir.GetFiles().All(file => ArchiveFile(startPath, file, archive, excludes));
    }

    private static bool NeedExclude(string name, string[] excludes)
    {
        bool haveExclude = excludes is { Length: > 0 };

        return haveExclude && excludes.Any(name.FitsMask);
    }

    private bool ArchiveFile(string startPath, FileInfo file, ZipArchive archive, string[] excludes,
        ProcessManager? processManager = null)
    {
        if (processManager is not null && processManager.CheckCancellation())
        {
            return false;
        }

        if (NeedExclude(file.FullName, excludes))
        {
            return true;
        }

        string entryName = Path.GetRelativePath(startPath, file.FullName);

        ZipArchiveEntry fileEntry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        // ReSharper disable once using
        using FileStream inFile = file.OpenRead();
        // ReSharper disable once using
        using Stream entryStream = fileEntry.Open();

        //ნაწილ-ნაწილ ვარიანტი
        byte[] buffer = new byte[2048]; // read in chunks of 2KB
        try
        {
            int bytesRead;
            while ((bytesRead = inFile.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (processManager is not null && processManager.CheckCancellation())
                {
                    return false;
                }

                entryStream.Write(buffer, 0, bytesRead);
            }

            return true;
        }
        catch (Exception e)
        {
            StShared.WriteException(e, UseConsole, _logger);
        }
        finally
        {
            inFile.Close();
            entryStream.Close();
        }

        return false;
    }

    private void LogSourceNotFound(string source)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("{Source} is not a valid file or directory.", source);
        }
    }

    //Linux: წყარო და მისი გზის ყველა ფოლდერი სიმბოლური ბმულის გაუყოლებლად იხსნება, ფოლდერიდან კი არქივში მხოლოდ
    //ჩვეულებრივი ფაილები ხვდება; ბმული, FIFO, სოკეტი და მოწყობილობა გაფრთხილებით გამოიტოვება. ასე root-ად გაშვებული
    //პროგრამა სხვისი ფოლდერის არქივირებისას ვერც მასში ჩადებული ბმულით სხვა ფაილს წაიკითხავს, ვერც ბმულით ჩანაცვლებულ
    //ფოლდერს გაჰყვება და ვერც FIFO-ზე გაიჭედება
    [SupportedOSPlatform("linux")]
    private bool ArchiveSourceWithoutLinks(string startPath, string source, ZipArchive archive, string[] excludes,
        ProcessManager? processManager)
    {
        string fullSource = Path.GetFullPath(source);
        string[] names = fullSource.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            StShared.WriteErrorLine($"{Printable(fullSource)} cannot be archived", UseConsole, _logger);
            return false;
        }

        using SafeFileHandle? parentFolder = OpenParentFolderWithoutLinks(names, out bool missing);
        if (parentFolder is null)
        {
            if (missing)
            {
                LogSourceNotFound(source);
            }

            return missing;
        }

        using SafeFileHandle? entry = OpenEntry(parentFolder, names[^1], out EEntryKind kind, out int error);
        switch (kind)
        {
            case EEntryKind.Folder:
                return ArchiveFolderWithoutLinks(startPath, entry!, new DirectoryInfo(source).FullName, archive,
                    excludes, processManager);
            case EEntryKind.File:
                return NeedExclude(fullSource, excludes) ||
                       ArchiveOpenedFile(startPath, entry!, fullSource, archive, processManager);
            case EEntryKind.Missing:
                LogSourceNotFound(source);
                return true;
            case EEntryKind.Link:
                StShared.WriteErrorLine($"{Printable(fullSource)} is a symbolic link, which is not followed",
                    UseConsole, _logger);
                return false;
            case EEntryKind.Other:
                StShared.WriteErrorLine($"{Printable(fullSource)} is neither a folder nor a regular file",
                    UseConsole, _logger);
                return false;
            default:
                return CannotOpen(fullSource, error);
        }
    }

    //წყაროს შემცველი ფოლდერი, ძირიდან ფოლდერ-ფოლდერ: გზაზე არც ერთი სიმბოლური ბმული არ უნდა იყოს
    [SupportedOSPlatform("linux")]
    private SafeFileHandle? OpenParentFolderWithoutLinks(string[] names, out bool missing)
    {
        missing = false;
        string path = "/";
        SafeFileHandle? folder = null;
        try
        {
            folder = NativeMethods.OpenRoot(out int error);
            foreach (string name in names[..^1])
            {
                if (folder is null)
                {
                    break;
                }

                path = Path.Join(path, name);
                SafeFileHandle outerFolder = folder;
                folder = null;
                try
                {
                    folder = NativeMethods.OpenPathOnly(outerFolder, name, out error);
                }
                finally
                {
                    outerFolder.Dispose();
                }

                if (folder is not null && !IsFolder(folder, path))
                {
                    return null;
                }
            }

            if (folder is null)
            {
                missing = error == NativeMethods.ErrorNoEntry;
                if (!missing)
                {
                    CannotOpen(path, error);
                }

                return null;
            }

            SafeFileHandle parentFolder = folder;
            folder = null;
            return parentFolder;
        }
        finally
        {
            folder?.Dispose();
        }
    }

    [SupportedOSPlatform("linux")]
    private bool IsFolder(SafeFileHandle folder, string path)
    {
        if (!NativeMethods.TryGetFileType(folder, out int fileType, out int error))
        {
            return CannotOpen(path, error);
        }

        if (fileType == NativeMethods.TypeFolder)
        {
            return true;
        }

        StShared.WriteErrorLine(
            fileType == NativeMethods.TypeSymbolicLink
                ? $"{Printable(path)} is a symbolic link, which is not followed"
                : $"{Printable(path)} is not a folder", UseConsole, _logger);
        return false;
    }

    //ფოლდერის ელემენტი წასაკითხად: ბმულზე O_NOFOLLOW ELOOP-ს აბრუნებს, სოკეტზე ENXIO, FIFO კი O_NONBLOCK-ით
    //მომლოდინის გარეშე იხსნება და ტიპით გამოირიცხება
    [SupportedOSPlatform("linux")]
    private static SafeFileHandle? OpenEntry(SafeFileHandle folder, string name, out EEntryKind kind, out int error)
    {
        SafeFileHandle? entry = null;
        try
        {
            entry = NativeMethods.OpenForReading(folder, name, out error);
            if (entry is null)
            {
                kind = error switch
                {
                    NativeMethods.ErrorNoEntry => EEntryKind.Missing,
                    NativeMethods.ErrorTooManyLinks => EEntryKind.Link,
                    NativeMethods.ErrorNoDevice => EEntryKind.Other,
                    _ => EEntryKind.Failed
                };
                return null;
            }

            if (!NativeMethods.TryGetFileType(entry, out int fileType, out error))
            {
                kind = EEntryKind.Failed;
                return null;
            }

            kind = fileType switch
            {
                NativeMethods.TypeFolder => EEntryKind.Folder,
                NativeMethods.TypeRegularFile => EEntryKind.File,
                _ => EEntryKind.Other
            };
            if (kind == EEntryKind.Other)
            {
                return null;
            }

            SafeFileHandle opened = entry;
            entry = null;
            return opened;
        }
        finally
        {
            entry?.Dispose();
        }
    }

    [SupportedOSPlatform("linux")]
    private bool ArchiveFolderWithoutLinks(string startPath, SafeFileHandle folder, string folderPath,
        ZipArchive archive, string[] excludes, ProcessManager? processManager)
    {
        if (processManager is not null && processManager.CheckCancellation())
        {
            return false;
        }

        if (NeedExclude(folderPath, excludes))
        {
            return true;
        }

        //სახელები ფოლდერის გზით ჩამოითვლება, ოღონდ თითოეული უკვე გახსნილი ფოლდერიდან იხსნება (openat): ფოლდერი გზაზე
        //მერე სხვა რამით რომც ჩაანაცვლონ, იქაური ფაილები მაინც არ წაიკითხება
        string[] names =
        [
            .. Directory.EnumerateFileSystemEntries(folderPath).Select(Path.GetFileName).OfType<string>()
                .Order(StringComparer.Ordinal)
        ];
        return names.All(name =>
            ArchiveFolderEntry(startPath, folder, name, Path.Join(folderPath, name), archive, excludes,
                processManager));
    }

    [SupportedOSPlatform("linux")]
    private bool ArchiveFolderEntry(string startPath, SafeFileHandle folder, string name, string path,
        ZipArchive archive, string[] excludes, ProcessManager? processManager)
    {
        if (processManager is not null && processManager.CheckCancellation())
        {
            return false;
        }

        // ReSharper disable once using
        using SafeFileHandle? entry = OpenEntry(folder, name, out EEntryKind kind, out int error);
        return kind switch
        {
            EEntryKind.Folder => ArchiveFolderWithoutLinks(startPath, entry!, path, archive, excludes, processManager),
            EEntryKind.File => NeedExclude(path, excludes) ||
                               ArchiveOpenedFile(startPath, entry!, path, archive, processManager),
            EEntryKind.Missing => true,
            EEntryKind.Link => NeedExclude(path, excludes) ||
                               Skip(path, "it is a symbolic link, which is not followed"),
            EEntryKind.Other => NeedExclude(path, excludes) ||
                                Skip(path, "it is not a regular file (a FIFO, socket or device)"),
            _ => CannotOpen(path, error)
        };
    }

    //უკვე გახსნილი ჩვეულებრივი ფაილის შიგთავსი არქივში
    [SupportedOSPlatform("linux")]
    private bool ArchiveOpenedFile(string startPath, SafeFileHandle file, string path, ZipArchive archive,
        ProcessManager? processManager)
    {
        ZipArchiveEntry fileEntry =
            archive.CreateEntry(Path.GetRelativePath(startPath, path), CompressionLevel.Optimal);
        // ReSharper disable once using
        using Stream entryStream = fileEntry.Open();
        byte[] buffer = new byte[81920];
        try
        {
            long offset = 0;
            int bytesRead;
            while ((bytesRead = RandomAccess.Read(file, buffer, offset)) > 0)
            {
                if (processManager is not null && processManager.CheckCancellation())
                {
                    return false;
                }

                entryStream.Write(buffer, 0, bytesRead);
                offset += bytesRead;
            }

            return true;
        }
        catch (Exception e)
        {
            StShared.WriteException(e, UseConsole, _logger);
            return false;
        }
    }

    private bool Skip(string path, string reason)
    {
        StShared.WriteWarningLine($"{Printable(path)} skipped: {reason}", UseConsole, _logger);
        return true;
    }

    private bool CannotOpen(string path, int error)
    {
        StShared.WriteErrorLine($"{Printable(path)} cannot be opened: {Marshal.GetPInvokeErrorMessage(error)}",
            UseConsole, _logger);
        return false;
    }

    //ჟურნალში ფაილის სახელი საკონტროლო სიმბოლოების გარეშე, რომ სახელით ჟურნალის ყალბი სტრიქონი ვერ ჩაწერონ
    private static string Printable(string path)
    {
        return string.Concat(path.Select(c => char.IsControl(c) ? '?' : c));
    }

    private enum EEntryKind
    {
        Missing,
        Folder,
        File,
        Link,
        Other,
        Failed
    }
}
