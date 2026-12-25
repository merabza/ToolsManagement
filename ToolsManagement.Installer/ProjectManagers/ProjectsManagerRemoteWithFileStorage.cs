using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using WebAgentContracts.WebAgentProjectsApiContracts;
using WebAgentContracts.WebAgentProjectsApiContracts.V1.Responses;

namespace ToolsManagement.Installer.ProjectManagers;

public sealed class ProjectsManagerRemoteWithFileStorage : IIProjectsManagerWithFileStorage
{
    private readonly ProjectsApiClient _projectsApiClient;

    // ReSharper disable once ConvertToPrimaryConstructor
    public ProjectsManagerRemoteWithFileStorage(ProjectsApiClient projectsApiClient)
    {
        _projectsApiClient = projectsApiClient;
    }

    public ValueTask<Result> UpdateAppParametersFile(string projectName, string environmentName,
        string appSettingsFileName, string parametersFileDateMask, string parametersFileExtension,
        CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.UpdateAppParametersFile(projectName, environmentName, appSettingsFileName,
            parametersFileDateMask, parametersFileExtension, cancellationToken);
    }

    public async ValueTask<Result<ProgramInstallResult>> InstallProgram(string projectName, string environmentName,
        string programArchiveDateMask, string programArchiveExtension, string parametersFileDateMask,
        string parametersFileExtension, string? spaEnvMode, bool forceInstall,
        CancellationToken cancellationToken = default)
    {
        return await _projectsApiClient.InstallProgram(projectName, environmentName, programArchiveDateMask,
            programArchiveExtension, parametersFileDateMask, parametersFileExtension, spaEnvMode, forceInstall,
            cancellationToken);
    }

    public async ValueTask<Result<ProgramInstallResult>> InstallService(string projectName, string environmentName,
        string serviceUserName, string appSettingsFileName, string programArchiveDateMask,
        string programArchiveExtension, string parametersFileDateMask, string parametersFileExtension,
        string? serviceDescriptionSignature, string? projectDescription, IReadOnlyCollection<int> portsToOpen,
        string? spaEnvMode, bool forceInstall, CancellationToken cancellationToken = default)
    {
        return await _projectsApiClient.InstallService(projectName, environmentName, serviceUserName,
            appSettingsFileName, programArchiveDateMask, programArchiveExtension, parametersFileDateMask,
            parametersFileExtension, serviceDescriptionSignature, projectDescription, portsToOpen, spaEnvMode,
            forceInstall, cancellationToken);
        //return ValueTask.FromResult(Result.Success(string.Empty));
    }

    public ValueTask<Result> UpdateHtml(string projectName, string environmentName, string htmlDeployFolder,
        string archiveDateMask, string archiveExtension, CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.UpdateHtml(projectName, environmentName, htmlDeployFolder, archiveDateMask,
            archiveExtension, cancellationToken);
    }

    public async ValueTask<Result<HtmlArchiveFileParameters>> DownloadHtml(string projectName, string environmentName,
        string htmlDeployFolder, string archiveDateMask, string archiveExtension, string uploadTempExtension,
        CancellationToken cancellationToken = default)
    {
        return await _projectsApiClient.DownloadHtml(projectName, environmentName, htmlDeployFolder, archiveDateMask,
            archiveExtension, uploadTempExtension, cancellationToken);
    }
}
