using System;
using System.Collections.Generic;
using ConnectionTools.ConnectTools;
using Microsoft.Extensions.Logging;

namespace ToolsManagement.FileManagersMain.Tests;

//FileManager whose storage answers are scripted by the test; it records the calls made by the base class logic
internal sealed class ScriptedFileManager : FileManager
{
    // ReSharper disable once ConvertToPrimaryConstructor
    public ScriptedFileManager(ILogger logger) : base(false, logger, null)
    {
    }

    public override char DirectorySeparatorChar => '/';

    public List<string> FileNames { get; } = [];
    public List<string> FolderNames { get; } = [];
    public List<MyFileInfo> Files { get; } = [];
    public HashSet<string> ExistingDirectories { get; } = new(StringComparer.Ordinal);
    public bool CreateDirectoryResult { get; set; } = true;
    public List<string> Calls { get; } = [];
    public List<string> DeletedFiles { get; } = [];

    public override List<string> GetFileNames(string? afterRootPath, string? searchPattern)
    {
        Calls.Add($"files:{afterRootPath}:{searchPattern}");
        return [.. FileNames];
    }

    public override List<string> GetFolderNames(string? afterRootPath, string? searchPattern)
    {
        Calls.Add($"folders:{afterRootPath}:{searchPattern}");
        return [.. FolderNames];
    }

    public override IEnumerable<MyFileInfo> GetFilesWithInfo(string? afterRootPath, string? searchPattern)
    {
        Calls.Add($"infos:{afterRootPath}:{searchPattern}");
        return [.. Files];
    }

    protected override bool DeleteFile(string fileName)
    {
        DeletedFiles.Add(fileName);
        return true;
    }

    protected override bool DirectoryExists(string directoryName)
    {
        return ExistingDirectories.Contains(directoryName);
    }

    public override bool DirectoryExists(string? afterRootPath, string directoryName)
    {
        return ExistingDirectories.Contains(PathCombine(afterRootPath, directoryName));
    }

    protected override bool CreateDirectory(string directoryName)
    {
        Calls.Add("create:" + directoryName);
        return CreateDirectoryResult;
    }

    public override bool CreateDirectory(string? afterRootPath, string directoryName)
    {
        Calls.Add($"create:{afterRootPath}:{directoryName}");
        return CreateDirectoryResult;
    }
}
