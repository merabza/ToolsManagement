using SystemTools.SharedKernel;

namespace ToolsManagement.Installer.Errors;

public static class LinuxServiceInstallerErrors
{
    public static Error DotnetDetectError => Error.Problem(nameof(DotnetDetectError), "Dotnet detect Errors");

    public static Error DotnetLocationIsNotFound =>
        Error.Problem(nameof(DotnetLocationIsNotFound), "dotnet location can not found");

    public static Error WhichDotnetError =>
        Error.Problem(nameof(WhichDotnetError), "Which Dotnet finished with Errors");

    public static Error FoldersCanNotBeChecked =>
        Error.Problem(nameof(FoldersCanNotBeChecked),
            "Owners and permissions of the work folder, the project folder and their parent folders can not be checked");

    public static Error DataFoldersParentsCanNotBeChecked =>
        Error.Problem(nameof(DataFoldersParentsCanNotBeChecked),
            "Owners and permissions of the parent folders of the service log and data folders can not be checked");

    public static Error FolderIsNotProtected(string problem)
    {
        return Error.Problem(nameof(FolderIsNotProtected),
            $"{problem}: a service that does not run as the files user is installed only when root alone can change the work folder, the project folder and all their parent folders");
    }

    public static Error DataFolderParentIsNotProtected(string problem)
    {
        return Error.Problem(nameof(DataFolderParentIsNotProtected),
            $"{problem}: systemd creates the log and data folders of a service that does not run as root, so a service is installed only when their parent folders are real folders that root alone can change and everyone can enter");
    }

    public static Error DataFolderParentCanNotBeProtected(string folder)
    {
        return Error.Problem(nameof(DataFolderParentCanNotBeProtected),
            $"{folder} can not be given to root (root:root 755) or the entry in place of its environment folder can not be removed");
    }

    public static Error ServiceCanNotBeEnabled(string serviceEnvName)
    {
        return Error.Problem(nameof(ServiceCanNotBeEnabled), $"Service {serviceEnvName} is not enabled");
    }

    public static Error ServiceIsNotEnabled(string serviceEnvName)
    {
        return Error.Problem(nameof(ServiceIsNotEnabled), $"Service {serviceEnvName} is not enabled");
    }

    public static Error ProcessCanNotBeKilled(int processId)
    {
        return Error.Problem(nameof(ProcessCanNotBeKilled), $"Process with PID {processId} can not be killed");
    }
}
