using SystemTools.SharedKernel;

namespace ToolsManagement.Installer.Errors;

public static class LinuxServiceInstallerErrors
{
    public static Error DotnetDetectError => Error.Problem(nameof(DotnetDetectError), "Dotnet detect Errors");

    public static Error DotnetLocationIsNotFound =>
        Error.Problem(nameof(DotnetLocationIsNotFound), "dotnet location can not found");

    public static Error WhichDotnetError =>
        Error.Problem(nameof(WhichDotnetError), "Which Dotnet finished with Errors");

    public static Error FoldersCanNotBeChecked => Error.Problem(nameof(FoldersCanNotBeChecked),
        "Owners and permissions of the work folder, the project folder and their parent folders can not be checked");

    public static Error FolderIsNotProtected(string problem)
    {
        return Error.Problem(nameof(FolderIsNotProtected),
            $"{problem}: a service that does not run as the files user is installed only when root alone can change the work folder, the project folder and all their parent folders");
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
