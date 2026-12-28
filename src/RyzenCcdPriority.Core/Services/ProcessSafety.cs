namespace RyzenCcdPriority.Core.Services;

public static class ProcessSafety
{
    // Critical Windows processes that must NEVER have their CPU affinity modified.
    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system",
        "idle",
        "system idle process",
        "registry",
        "memory compression",
        "secure system",
        "smss",
        "csrss",
        "wininit",
        "lsass",
        "lsaiso",
        "services",
        "dwm",
        "winlogon",
        "fontdrvhost"
    };

    // Background OS processes optionally hidden when "Hide background system processes" is enabled.
    private static readonly HashSet<string> BackgroundSystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost",
        "conhost",
        "sihost",
        "taskhostw",
        "ctfmon",
        "runtimebroker",
        "searchindexer",
        "searchhost",
        "shellexperiencehost",
        "startmenuexperiencehost",
        "applicationframehost",
        "textinputhost",
        "dllhost",
        "wmiprvse",
        "spoolsv",
        "audiodg",
        "msmpeng",
        "nisSrv",
        "securityhealthservice",
        "securityhealthsystray",
        "aggregatorhost",
        "smartscreen",
        "widgets",
        "widgetservice",
        "lockapp",
        "systemsettingsbroker",
        "useroobebroker",
        "backgroundtaskhost",
        "searchprotocolhost",
        "searchfilterhost",
        "trustedinstaller",
        "tiworker",
        "wuauclt",
        "usocoreworker",
        "compattelrunner",
        "dashost",
        "wudfhost",
        "unsecapp",
        "sppsvc",
        "sgrmbroker",
        "nissrv",
        "vmcompute",
        "wslservice",
        "lsass",
        "csrss",
        "wininit",
        "services",
        "smss",
        "winlogon",
        "fontdrvhost",
        "dwm",
        "system",
        "idle",
        "registry",
        "memory compression",
        "secure system"
    };

    public static string StripExtension(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return string.Empty;

        var trimmed = processName.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    public static bool IsCriticalSystemProcess(int pid, string processName)
    {
        if (pid is 0 or 4)
            return true;

        var baseName = StripExtension(processName);
        return CriticalProcessNames.Contains(baseName);
    }

    public static bool IsBackgroundSystemProcess(int pid, string processName, string? executablePath)
    {
        if (IsCriticalSystemProcess(pid, processName))
            return true;

        var baseName = StripExtension(processName);
        if (BackgroundSystemProcessNames.Contains(baseName))
            return true;

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (executablePath.StartsWith(Path.Combine(windowsDir, "System32"), StringComparison.OrdinalIgnoreCase)
                || executablePath.StartsWith(Path.Combine(windowsDir, "SysWOW64"), StringComparison.OrdinalIgnoreCase))
            {
                // Keep user-facing tools like notepad/explorer/taskmgr visible.
                if (!baseName.Equals("explorer", StringComparison.OrdinalIgnoreCase)
                    && !baseName.Equals("notepad", StringComparison.OrdinalIgnoreCase)
                    && !baseName.Equals("taskmgr", StringComparison.OrdinalIgnoreCase)
                    && !baseName.Equals("cmd", StringComparison.OrdinalIgnoreCase)
                    && !baseName.Equals("powershell", StringComparison.OrdinalIgnoreCase)
                    && !baseName.Equals("wt", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
