using System.IO;

namespace ToolsManagement.Installer.Domain;

public sealed class FileNameAndTextContent
{
    private readonly string _fileName;
    private readonly string _textContent;

    // ReSharper disable once ConvertToPrimaryConstructor
    public FileNameAndTextContent(string fileName, string textContent)
    {
        _fileName = fileName;
        _textContent = textContent;
    }

    public string AppSettingsFileFullPath(string fullPath)
    {
        return Path.Combine(fullPath, _fileName);
    }

    public void WriteAllTextToPath(string fullPath)
    {
        //პარამეტრების ფაილი საიდუმლოებებს შეიცავს, ამიტომ მისი წაკითხვა Linux-ზე მხოლოდ მფლობელს შეუძლია, Windows-ზე
        //კი მხოლოდ SYSTEM-სა და Administrators-ს
        OwnerOnlyTextFile.Write(AppSettingsFileFullPath(fullPath), _textContent);
    }
}
