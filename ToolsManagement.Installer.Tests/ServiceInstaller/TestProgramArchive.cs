using System.IO;
using System.IO.Compression;
using ToolsManagement.Installer.ServiceInstaller;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//პროგრამის არქივი, როგორსაც ინსტალერი სამუშაო ფოლდერში იღებს: მთავარი dll (ვერსიის დასადგენად ნებისმიერი
//ნამდვილი assembly გამოდგება) და publish-ის appsettings.json შიგთავსით "{}"
internal static class TestProgramArchive
{
    public static void Create(string installWorkFolder, string archiveFileName, string projectName)
    {
        Directory.CreateDirectory(installWorkFolder);
        using ZipArchive archive = ZipFile.Open(Path.Combine(installWorkFolder, archiveFileName),
            ZipArchiveMode.Create);
        archive.CreateEntryFromFile(typeof(InstallerBase).Assembly.Location, $"{projectName}.dll");
        ZipArchiveEntry appSettingsEntry = archive.CreateEntry("appsettings.json");
        using var writer = new StreamWriter(appSettingsEntry.Open());
        writer.Write("{}");
    }
}
