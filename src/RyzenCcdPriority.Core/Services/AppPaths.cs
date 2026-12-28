namespace RyzenCcdPriority.Core.Services;

public static class AppPaths
{
    public const string AppFolderName = "RyzenCCDPriorityUtility";

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

    public static string RulesFilePath => Path.Combine(DataDirectory, "rules.json");

    public static string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public static string LogFilePath => Path.Combine(LogsDirectory, $"app-{DateTime.UtcNow:yyyy-MM-dd}.log");

    public static string FallbackCrashLogPath => Path.Combine(Path.GetTempPath(), "RyzenCCDPriorityUtility-crash.log");

    public static void EnsureDataDirectory()
    {
        if (!Directory.Exists(DataDirectory))
            Directory.CreateDirectory(DataDirectory);
    }

    public static void EnsureLogsDirectory()
    {
        if (!Directory.Exists(LogsDirectory))
            Directory.CreateDirectory(LogsDirectory);
    }
}
