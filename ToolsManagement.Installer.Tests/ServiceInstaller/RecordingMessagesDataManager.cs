using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemTools.SystemToolsShared;

namespace ToolsManagement.Installer.Tests.ServiceInstaller;

//ინსტალერის შეტყობინებები (ინფორმაცია, გაფრთხილება, შეცდომა) ფორმატირებული ტექსტით და თანმიმდევრობით
internal sealed class RecordingMessagesDataManager : IMessagesDataManager
{
    public List<string> Messages { get; } = [];

    public Task SendMessage(string? userName, string message, CancellationToken cancellationToken = default)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }

    public void UserConnected(string connectionId, string userName)
    {
    }

    public void UserDisconnected(string connectionId, string userName)
    {
    }
}
