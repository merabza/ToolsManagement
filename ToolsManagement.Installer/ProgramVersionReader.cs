using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace ToolsManagement.Installer;

//პროგრამის მთავარი DLL-ის ({ProjectName}.dll) ვერსიის წაკითხვა საინსტალაციო არქივიდან და დაინსტალირებული
//ფოლდერიდან ({InstallFolder}/{ProjectName}/{EnvironmentName}); null, როცა ფაილი არ არის ან ვერ იკითხება
public static class ProgramVersionReader
{
    public static string? ReadFromArchive(string archiveFileFullName, string projectName, string tempFolder)
    {
        string tempFileFullName = Path.Combine(tempFolder, $"{Guid.NewGuid():N}.dll");
        try
        {
            using (ZipArchive archive = ZipFile.OpenRead(archiveFileFullName))
            {
                ZipArchiveEntry? entry = archive.GetEntry($"{projectName}.dll");
                if (entry is null)
                {
                    return null;
                }

                entry.ExtractToFile(tempFileFullName);
            }

            return AssemblyName.GetAssemblyName(tempFileFullName).Version?.ToString();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or BadImageFormatException
                                      or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            File.Delete(tempFileFullName);
        }
    }

    public static string? ReadInstalled(string installFolder, string projectName, string environmentName)
    {
        string dllFileFullName = Path.Combine(installFolder, projectName, environmentName, $"{projectName}.dll");
        if (!File.Exists(dllFileFullName))
        {
            return null;
        }

        try
        {
            return AssemblyName.GetAssemblyName(dllFileFullName).Version?.ToString();
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
