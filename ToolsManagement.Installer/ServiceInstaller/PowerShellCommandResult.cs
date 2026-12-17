using System;
using System.Collections.Generic;

namespace ToolsManagement.Installer.ServiceInstaller;

//PowerShell-ის ბრძანების შედეგი: ტერმინირებადი შეცდომა (exception) ან Error ნაკადის ჩანაწერები
internal sealed record PowerShellCommandResult(Exception? Exception, IReadOnlyList<string> Errors);
