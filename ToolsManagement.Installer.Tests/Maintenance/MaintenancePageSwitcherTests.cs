using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemTools.SharedKernel;
using ToolsManagement.Installer.Errors;
using ToolsManagement.Installer.Maintenance;
using Xunit;

namespace ToolsManagement.Installer.Tests.Maintenance;

public sealed class MaintenancePageSwitcherTests : IDisposable
{
    private const string Domain = "app.example.ge";
    private const string Conf = "server {\n     server_name app.example.ge www.app.example.ge;\n     listen 80;\n}\n";
    private readonly List<string> _commands = [];
    private readonly string _confFileName;
    private readonly string _pageFileName;
    private readonly string _pagesFolder;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("MaintenancePageSwitcherTests");
    private readonly string _sitesFolder;
    private string? _failingCommand;

    public MaintenancePageSwitcherTests()
    {
        _sitesFolder = Directory.CreateDirectory(Path.Combine(_root.FullName, "sites")).FullName;
        _pagesFolder = Path.Combine(_root.FullName, "pages");
        _confFileName = Path.Combine(_sitesFolder, $"{Domain}.conf");
        _pageFileName = Path.Combine(_pagesFolder, Domain, "index.html");
        File.WriteAllText(_confFileName, Conf);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Theory]
    [InlineData("app.grammar.ge", true)]
    [InlineData("travelguide.merab.pvt.ge", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("localhost", false)]
    [InlineData("../nginx.conf", false)]
    [InlineData("a/b.ge", false)]
    [InlineData("a..ge", false)]
    [InlineData("a.ge;", false)]
    [InlineData("a.ge\n", false)]
    [InlineData("-a.ge", false)]
    [InlineData("https://a.ge", false)]
    public void IsValidSiteDomain_AcceptsOnlyDomainNames(string? domain, bool expected)
    {
        Assert.Equal(expected, MaintenancePageSwitcher.IsValidSiteDomain(domain));
    }

    [Fact]
    public async Task TurnOn_FirstTime_PreparesNginxAndWritesPage()
    {
        Result result = await CreateSwitcher().TurnOn(Domain, "<h1>მალე</h1>");

        Assert.True(result.IsSuccess);
        Assert.Equal(["nginx -t", "systemctl reload nginx"], _commands);
        Assert.Equal("<h1>მალე</h1>", await File.ReadAllTextAsync(_pageFileName));
        Assert.Equal([_pageFileName], Directory.GetFiles(Path.GetDirectoryName(_pageFileName)!));
        string conf = await File.ReadAllTextAsync(_confFileName);
        Assert.Contains($"if (-f {_pagesFolder}/{Domain}/index.html)", conf, StringComparison.Ordinal);
        Assert.StartsWith("server {\n     server_name app.example.ge www.app.example.ge;\n     set $", conf,
            StringComparison.Ordinal);
        Assert.EndsWith("     }\n     listen 80;\n}\n", conf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TurnOn_SecondTime_ChangesOnlyThePage()
    {
        await CreateSwitcher().TurnOn(Domain, "first");
        string conf = await File.ReadAllTextAsync(_confFileName);
        _commands.Clear();

        Result result = await CreateSwitcher().TurnOn(Domain, "second");

        Assert.True(result.IsSuccess);
        Assert.Empty(_commands);
        Assert.Equal(conf, await File.ReadAllTextAsync(_confFileName));
        Assert.Equal("second", await File.ReadAllTextAsync(_pageFileName));
    }

    [Theory]
    [InlineData("nginx -t", nameof(MaintenancePageErrors.NginxRejectedConfig))]
    [InlineData("systemctl reload nginx", nameof(MaintenancePageErrors.NginxNotReloaded))]
    public async Task TurnOn_WhenNginxFails_RestoresConfigAndWritesNoPage(string failingCommand, string errorCode)
    {
        _failingCommand = failingCommand;

        Result result = await CreateSwitcher().TurnOn(Domain, "page");

        Assert.Equal(errorCode, result.Error.Code);
        Assert.Equal(Conf, await File.ReadAllTextAsync(_confFileName));
        Assert.False(File.Exists(_pageFileName));
    }

    [Theory]
    [InlineData("server {\n}\nserver {\n     server_name a.ge;\n}\n")]
    [InlineData("server {\n     listen 80;\n}\n")]
    public async Task TurnOn_UnsupportedConfig_ChangesNothing(string conf)
    {
        await File.WriteAllTextAsync(_confFileName, conf);

        Result result = await CreateSwitcher().TurnOn(Domain, "page");

        Assert.Equal(nameof(MaintenancePageErrors.NginxConfigIsNotSupported), result.Error.Code);
        Assert.Equal(conf, await File.ReadAllTextAsync(_confFileName));
        Assert.Empty(_commands);
        Assert.False(File.Exists(_pageFileName));
    }

    [Theory]
    [InlineData("other.example.ge", "page", nameof(MaintenancePageErrors.NginxConfigNotFound))]
    [InlineData("../x", "page", nameof(MaintenancePageErrors.WrongSiteDomain))]
    [InlineData(Domain, " ", nameof(MaintenancePageErrors.PageIsEmpty))]
    public async Task TurnOn_WrongInput_ReturnsError(string domain, string page, string errorCode)
    {
        Result result = await CreateSwitcher().TurnOn(domain, page);

        Assert.Equal(errorCode, result.Error.Code);
        Assert.False(Directory.Exists(_pagesFolder));
    }

    [Fact]
    public async Task TurnOff_DeletesPageAndKeepsConfig()
    {
        await CreateSwitcher().TurnOn(Domain, "page");
        string conf = await File.ReadAllTextAsync(_confFileName);
        _commands.Clear();

        Result result = await CreateSwitcher().TurnOff(Domain);

        Assert.True(result.IsSuccess);
        Assert.False(File.Exists(_pageFileName));
        Assert.Equal(conf, await File.ReadAllTextAsync(_confFileName));
        Assert.Empty(_commands);
    }

    [Fact]
    public async Task TurnOff_WhenNotTurnedOn_Succeeds()
    {
        Assert.True((await CreateSwitcher().TurnOff(Domain)).IsSuccess);
    }

    [Fact]
    public async Task TurnOff_WrongDomain_ReturnsError()
    {
        Result result = await CreateSwitcher().TurnOff("../x");

        Assert.Equal(nameof(MaintenancePageErrors.WrongSiteDomain), result.Error.Code);
    }

    private MaintenancePageSwitcher CreateSwitcher()
    {
        return new MaintenancePageSwitcher(NullLogger.Instance, false, null, null, _sitesFolder, _pagesFolder,
            (program, arguments) =>
            {
                string command = $"{program} {arguments}";
                _commands.Add(command);
                return command == _failingCommand
                    ? Result.Failure(Error.Problem("Fake", command))
                    : Result.Success();
            });
    }
}
