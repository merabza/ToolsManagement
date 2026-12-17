using Xunit;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ping.exe-ს პროცესებს ეძებენ და უშვებენ: პარალელურად გაშვებული ტესტები ერთმანეთის ping-ს დაითვლიდნენ
[CollectionDefinition(Name)]
public sealed class PingProcessesCollection
{
    public const string Name = "PingProcesses";
}
