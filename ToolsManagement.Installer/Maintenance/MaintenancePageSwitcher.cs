using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemTools.SharedKernel;
using SystemTools.SystemToolsShared;
using ToolsManagement.Installer.Errors;

namespace ToolsManagement.Installer.Maintenance;

//საიტის გადართვა დროებით გვერდზე („მიმდინარეობს სამუშაოები“) და უკან. საიტის nginx-ის კონფიგურაცია პირველი ჩართვისას
//ემზადება (NginxMaintenanceConf), შემდეგ ჩართვა გვერდის ფაილის ჩაწერაა, გამორთვა კი მისი წაშლა
public sealed partial class MaintenancePageSwitcher : MessageLogger
{
    private const string NginxSitesFolder = "/etc/nginx/sites-available";
    private const string MaintenancePagesFolder = "/var/www/maintenance";

    private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                            UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    private const UnixFileMode PageMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead |
                                          UnixFileMode.OtherRead;

    private readonly string _pagesFolder;
    private readonly Func<string, string, Result> _runProcess;
    private readonly string _sitesFolder;

    public MaintenancePageSwitcher(ILogger logger, bool useConsole, IMessagesDataManager? messagesDataManager,
        string? userName) : this(logger, useConsole, messagesDataManager, userName, NginxSitesFolder,
        MaintenancePagesFolder,
        (program, arguments) => StShared.RunProcess(useConsole, logger, program, arguments))
    {
    }

    //ფოლდერები და პროცესის გაშვება პარამეტრებადაა გამოტანილი, რომ ტესტებმა nginx არ გაუშვან
    // ReSharper disable once ConvertToPrimaryConstructor
    internal MaintenancePageSwitcher(ILogger logger, bool useConsole, IMessagesDataManager? messagesDataManager,
        string? userName, string sitesFolder, string pagesFolder, Func<string, string, Result> runProcess) : base(
        logger, messagesDataManager, userName, useConsole)
    {
        _sitesFolder = sitesFolder;
        _pagesFolder = pagesFolder;
        _runProcess = runProcess;
    }

    //დომენი ფაილისა და ფოლდერის სახელში და nginx-ის კონფიგურაციაში გადადის, ამიტომ სხვა სიმბოლო დაუშვებელია
    public static bool IsValidSiteDomain(string? siteDomain)
    {
        return siteDomain is { Length: <= 253 } && SiteDomainRegex().IsMatch(siteDomain);
    }

    public async ValueTask<Result> TurnOn(string siteDomain, string pageContent,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidSiteDomain(siteDomain))
        {
            return await LogErrorAndSendMessageFromError(MaintenancePageErrors.WrongSiteDomain(siteDomain),
                cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(pageContent))
        {
            return await LogErrorAndSendMessageFromError(MaintenancePageErrors.PageIsEmpty, cancellationToken);
        }

        try
        {
            Result prepareResult = await PrepareNginxConfig(siteDomain, cancellationToken);
            if (prepareResult.IsFailure)
            {
                return await LogErrorAndSendMessageFromError(prepareResult.Error, cancellationToken);
            }

            await WritePage(siteDomain, pageContent, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return await LogErrorAndSendMessageFromException(ex, nameof(TurnOn), cancellationToken);
        }

        await LogInfoAndSendMessage("Maintenance page of {0} is turned on", siteDomain, cancellationToken);
        return Result.Success();
    }

    //თუ გვერდი ჩართული არ არის, გამორთვა მაინც წარმატებულია
    public async ValueTask<Result> TurnOff(string siteDomain, CancellationToken cancellationToken = default)
    {
        if (!IsValidSiteDomain(siteDomain))
        {
            return await LogErrorAndSendMessageFromError(MaintenancePageErrors.WrongSiteDomain(siteDomain),
                cancellationToken);
        }

        try
        {
            string pageFileName = PageFileName(siteDomain);
            if (File.Exists(pageFileName))
            {
                File.Delete(pageFileName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return await LogErrorAndSendMessageFromException(ex, nameof(TurnOff), cancellationToken);
        }

        await LogInfoAndSendMessage("Maintenance page of {0} is turned off", siteDomain, cancellationToken);
        return Result.Success();
    }

    private async ValueTask<Result> PrepareNginxConfig(string siteDomain, CancellationToken cancellationToken)
    {
        string configFileName = Path.Combine(_sitesFolder, $"{siteDomain}.conf");
        if (!File.Exists(configFileName))
        {
            return MaintenancePageErrors.NginxConfigNotFound(configFileName);
        }

        string oldConfig = await File.ReadAllTextAsync(configFileName, cancellationToken);
        if (NginxMaintenanceConf.HasMaintenance(oldConfig))
        {
            return Result.Success();
        }

        string? newConfig = NginxMaintenanceConf.AddMaintenance(oldConfig, $"{_pagesFolder}/{siteDomain}");
        if (newConfig is null)
        {
            return MaintenancePageErrors.NginxConfigIsNotSupported(configFileName);
        }

        //არსებულ ფაილში ჩაწერა მის მფლობელსა და უფლებებს ინარჩუნებს. აქედან გაუქმება აღარ ხდება, რომ ფაილი
        //შეუმოწმებელი არ დარჩეს
        await File.WriteAllTextAsync(configFileName, newConfig, CancellationToken.None);
        if (_runProcess("nginx", "-t").IsFailure)
        {
            await File.WriteAllTextAsync(configFileName, oldConfig, CancellationToken.None);
            return MaintenancePageErrors.NginxRejectedConfig(configFileName);
        }

        if (_runProcess("systemctl", "reload nginx").IsFailure)
        {
            await File.WriteAllTextAsync(configFileName, oldConfig, CancellationToken.None);
            return MaintenancePageErrors.NginxNotReloaded(configFileName);
        }

        await LogInfoAndSendMessage("nginx config {0} is prepared for the maintenance page", configFileName,
            cancellationToken);
        return Result.Success();
    }

    //ჯერ დროებითი ფაილი იწერება, რომ nginx-მა ნახევრად ჩაწერილი გვერდი არასდროს აჩვენოს
    private async ValueTask WritePage(string siteDomain, string pageContent, CancellationToken cancellationToken)
    {
        string pageFileName = PageFileName(siteDomain);
        string siteFolder = Path.Combine(_pagesFolder, siteDomain);
        Directory.CreateDirectory(siteFolder);
        string tempFileName = $"{pageFileName}.tmp";
        await File.WriteAllTextAsync(tempFileName, pageContent, cancellationToken);

        //nginx სხვა მომხმარებლით მუშაობს, ამიტომ წაკითხვა ყველას უნდა შეეძლოს, umask-ის მიუხედავად
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_pagesFolder, FolderMode);
            File.SetUnixFileMode(siteFolder, FolderMode);
            File.SetUnixFileMode(tempFileName, PageMode);
        }

        File.Move(tempFileName, pageFileName, true);
    }

    private string PageFileName(string siteDomain)
    {
        return Path.Combine(_pagesFolder, siteDomain, "index.html");
    }

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+\z")]
    private static partial Regex SiteDomainRegex();
}
