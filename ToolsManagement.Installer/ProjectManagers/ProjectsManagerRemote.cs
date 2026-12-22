using System.Threading;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using WebAgentContracts.WebAgentProjectsApiContracts;

namespace ToolsManagement.Installer.ProjectManagers;

public sealed class ProjectsManagerRemote : IProjectsManager
{
    private readonly ProjectsApiClient _projectsApiClient;

    // ReSharper disable once ConvertToPrimaryConstructor
    public ProjectsManagerRemote(ProjectsApiClient projectsApiClient)
    {
        _projectsApiClient = projectsApiClient;
    }

    public ValueTask<Result> RemoveProjectAndService(string projectName, string environmentName, bool isService,
        CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.RemoveProjectAndService(projectName, environmentName, isService, cancellationToken);
    }

    public ValueTask<Result> StopService(string projectName, string environmentName,
        CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.StopService(projectName, environmentName, cancellationToken);
    }

    public ValueTask<Result> StartService(string projectName, string environmentName,
        CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.StartService(projectName, environmentName, cancellationToken);
    }

    public ValueTask<Result> TurnOnMaintenancePage(string siteDomain, string pageContent,
        CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.TurnOnMaintenancePage(siteDomain, pageContent, cancellationToken);
    }

    public ValueTask<Result> TurnOffMaintenancePage(string siteDomain, CancellationToken cancellationToken = default)
    {
        return _projectsApiClient.TurnOffMaintenancePage(siteDomain, cancellationToken);
    }
}
