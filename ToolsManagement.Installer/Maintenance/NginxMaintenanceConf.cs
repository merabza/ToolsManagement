using System;
using System.Text.RegularExpressions;

namespace ToolsManagement.Installer.Maintenance;

//nginx-ის საიტის კონფიგურაცია დროებითი გვერდისთვის. ბლოკი ერთხელ ემატება და რჩება: საიტი დროებით გვერდზე მაშინ
//გადადის, როცა {pagesFolder}/{siteDomain}/index.html არსებობს, ამიტომ ჩართვა-გამორთვას არც proxy_pass-ის შეცვლა
//სჭირდება და არც nginx-ის ხელახლა ჩატვირთვა. კომენტარი ბლოკში არ არის, რადგან Virtualmin ფაილს თავიდან წერს
public static partial class NginxMaintenanceConf
{
    private const string LocationName = "@supporttools_maintenance";

    public static bool HasMaintenance(string conf)
    {
        return conf.Contains(LocationName, StringComparison.Ordinal);
    }

    //null — ფაილში ზუსტად ერთი server ბლოკი და ერთი server_name სტრიქონი არ არის
    public static string? AddMaintenance(string conf, string siteFolder)
    {
        MatchCollection serverNames = ServerNameRegex().Matches(conf);
        if (serverNames.Count != 1 || ServerBlockRegex().Count(conf) != 1)
        {
            return null;
        }

        int position = serverNames[0].Index + serverNames[0].Length;
        return conf.Insert(position, CreateBlock(siteFolder));
    }

    // /.well-known/ გამონაკლისია, რომ სამუშაოების დროსაც Let's Encrypt-ის სერტიფიკატი განახლდეს.
    //სტატიკური ფაილი მხოლოდ GET და HEAD მოთხოვნას პასუხობს, დანარჩენს (API-ს POST) nginx-ის ჩვეულებრივი 503 მიდის
    private static string CreateBlock(string siteFolder)
    {
        return $$"""

                      set $supporttools_maintenance "";
                      if (-f {{siteFolder}}/index.html) {
                           set $supporttools_maintenance "on";
                      }
                      if ($request_uri ~ ^/\.well-known/) {
                           set $supporttools_maintenance "";
                      }
                      if ($supporttools_maintenance = "on") {
                           return 503;
                      }
                      error_page 503 {{LocationName}};
                      location {{LocationName}} {
                           root {{siteFolder}};
                           if ($request_method !~ ^(GET|HEAD)$) {
                                return 503;
                           }
                           add_header Cache-Control "no-store" always;
                           rewrite ^ /index.html break;
                      }
                 """.ReplaceLineEndings("\n");
    }

    [GeneratedRegex(@"^[ \t]*server_name\s[^;]*;", RegexOptions.Multiline)]
    private static partial Regex ServerNameRegex();

    [GeneratedRegex(@"^[ \t]*server\s*\{", RegexOptions.Multiline)]
    private static partial Regex ServerBlockRegex();
}
