using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemTools.SharedKernel;
using WebAgentContracts.WebAgentProjectsApiContracts.V1.Responses;

namespace ToolsManagement.Installer.ProjectManagers;

public interface IIProjectsManagerWithFileStorage // : IDisposable
{
    ValueTask<Result> UpdateAppParametersFile(string projectName, string environmentName, string appSettingsFileName,
        string parametersFileDateMask, string parametersFileExtension, CancellationToken cancellationToken = default);

    //AlreadyInstalled: აუცილებელი დაინსტალირების გარეშე არქივის ვერსია უკვე დაინსტალირებული იყო და ინსტალაცია არ მოხდა
    ValueTask<Result<ProgramInstallResult>> InstallProgram(string projectName, string environmentName,
        string programArchiveDateMask, string programArchiveExtension, string parametersFileDateMask,
        string parametersFileExtension, string? spaEnvMode, bool forceInstall,
        CancellationToken cancellationToken = default);

    ValueTask<Result<ProgramInstallResult>> InstallService(string projectName, string environmentName,
        string serviceUserName, string appSettingsFileName, string programArchiveDateMask,
        string programArchiveExtension, string parametersFileDateMask, string parametersFileExtension,
        string? serviceDescriptionSignature, string? projectDescription, IReadOnlyCollection<int> portsToOpen,
        string? spaEnvMode, bool forceInstall, CancellationToken cancellationToken = default);

    //Update Html: გაცვლის ფაილსაცავიდან html არქივის ჩამოტვირთვა და htmlDeployFolder-ში სრული სარკით გაშლა
    ValueTask<Result> UpdateHtml(string projectName, string environmentName, string htmlDeployFolder,
        string archiveDateMask, string archiveExtension, CancellationToken cancellationToken = default);

    //Download Html: htmlDeployFolder-ის შიგთავსის დაარქივება და გაცვლის ფაილსაცავში ატვირთვა; ბრუნდება არქივის სახელი
    ValueTask<Result<HtmlArchiveFileParameters>> DownloadHtml(string projectName, string environmentName,
        string htmlDeployFolder, string archiveDateMask, string archiveExtension, string uploadTempExtension,
        CancellationToken cancellationToken = default);
}
