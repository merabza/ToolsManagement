using SystemTools.SharedKernel;

namespace ToolsManagement.Installer.Errors;

public static class HtmlUpdaterErrors
{
    public static Error WrongDeployFolder(string reason)
    {
        return Error.Problem(nameof(WrongDeployFolder), reason);
    }

    public static Error HtmlArchiveNotFound(string prefix)
    {
        return Error.Problem(nameof(HtmlArchiveNotFound), $"Html archive {prefix}* not found on exchange storage");
    }

    public static Error HtmlArchiveNotUploaded(string fileName)
    {
        return Error.Problem(nameof(HtmlArchiveNotUploaded),
            $"Html archive {fileName} is not uploaded to exchange storage");
    }

    public static Error FolderOwnerIsNotKnown(string folderName)
    {
        return Error.Problem(nameof(FolderOwnerIsNotKnown), $"The owner of folder {folderName} is not known");
    }
}
