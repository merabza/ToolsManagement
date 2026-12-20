namespace ToolsManagement.Installer;

//პროგრამის საინსტალაციო არქივის სახელის დასაწყისი გაცვლის ფაილსაცავში: {ProjectName}-{Runtime}-[{SpaEnvMode}-],
//რასაც თარიღი და გაფართოება მოსდევს. სერვერისა და გარემოს სახელი სახელში არ შედის: ერთი და იმავე runtime-ისა და
//SpaEnvMode-ის პაკეტი ყველა სერვერისთვის ერთია (პარამეტრების ფაილი ცალკე იტვირთება)
public static class ProgramArchiveName
{
    public static string GetPrefix(string projectName, string runtime, string? spaEnvMode)
    {
        return string.IsNullOrWhiteSpace(spaEnvMode)
            ? $"{projectName}-{runtime}-"
            : $"{projectName}-{runtime}-{spaEnvMode.Trim()}-";
    }
}
