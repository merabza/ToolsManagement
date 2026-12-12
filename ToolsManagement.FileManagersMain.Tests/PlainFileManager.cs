using Microsoft.Extensions.Logging;

namespace ToolsManagement.FileManagersMain.Tests;

//FileManager without overrides: exposes the protected members to test the base behavior
internal sealed class PlainFileManager : FileManager
{
    // ReSharper disable once ConvertToPrimaryConstructor
    public PlainFileManager(ILogger logger) : base(false, logger, null)
    {
    }

    public bool CallDeleteFile(string fileName)
    {
        return DeleteFile(fileName);
    }

    public bool CallCreateDirectory(string directoryName)
    {
        return CreateDirectory(directoryName);
    }

    public bool CallDirectoryExists(string directoryName)
    {
        return DirectoryExists(directoryName);
    }

    public static bool CallCopyFile(string fromFileName, string toFullName, ILogger logger)
    {
        return CopyFile(fromFileName, toFullName, false, logger);
    }

    public static bool CallStaticDeleteFile(string fileFullName, ILogger logger)
    {
        return DeleteFile(fileFullName, false, logger);
    }

    public static bool CallRenameFile(string fromFileName, string toFullName, ILogger logger)
    {
        return RenameFile(fromFileName, toFullName, false, logger);
    }

    public static bool CallRenameFolder(string fromFolderName, string toFullName, ILogger logger)
    {
        return RenameFolder(fromFolderName, toFullName, false, logger);
    }
}
