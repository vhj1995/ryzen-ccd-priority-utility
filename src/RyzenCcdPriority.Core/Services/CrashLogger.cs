using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace RyzenCcdPriority.Core.Services;

public static class CrashLogger
{
    private const int MaxBreadcrumbs = 40;
    private const int LogRetentionDays = 14;

    private static readonly object FileLock = new();
    private static readonly ConcurrentQueue<string> Breadcrumbs = new();
    private static string? _lastStage = "Startup";
    private static string? _cpuSummary;
    private static string? _customLogsDirectory;

    public static string LogsDirectory => _customLogsDirectory ?? AppPaths.LogsDirectory;

    public static string LastStage => _lastStage ?? "Unknown";

    public static void Initialize(string? customLogsDirectory = null)
    {
        _customLogsDirectory = customLogsDirectory;
        try
        {
            Directory.CreateDirectory(LogsDirectory);
            CleanupOldLogs();
        }
        catch
        {
            // Ignore directory errors here; WriteCrashReport will fall back to %TEMP%.
        }

        LogInfo("Session", $"=== Ryzen CCD Priority Utility starting (v{GetAppVersion()}) ===");
        LogInfo("Session", $"OS: {RuntimeInformation.OSDescription} | Arch: {RuntimeInformation.OSArchitecture} | ProcessArch: {RuntimeInformation.ProcessArchitecture}");
        LogInfo("Session", $".NET: {RuntimeInformation.FrameworkDescription} | Admin: {ElevationHelper.IsAdministrator()}");
        LogInfo("Session", $"BaseDir: {AppContext.BaseDirectory}");
        LogInfo("Session", $"Args: {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
    }

    public static void SetCpuSummary(string summary)
    {
        _cpuSummary = summary;
        LogInfo("Topology", summary);
    }

    public static void Step(string stage, string? detail = null)
    {
        _lastStage = stage;
        var msg = string.IsNullOrWhiteSpace(detail) ? stage : $"{stage} — {detail}";
        LogInfo("Step", msg);
    }

    public static void LogInfo(string category, string message) => WriteLine("INFO", category, message);

    public static void LogWarning(string category, string message) => WriteLine("WARN", category, message);

    public static void LogError(string category, string message, Exception? ex = null)
    {
        var full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}\r\n{ex}";
        WriteLine("ERROR", category, full);
    }

    public static string WriteCrashReport(string stage, Exception? ex, string? extraContext = null)
    {
        var timestamp = DateTimeOffset.Now;
        var fileName = $"crash-{timestamp:yyyyMMdd-HHmmss-fff}.log";
        var sb = new StringBuilder();

        sb.AppendLine("================================================================");
        sb.AppendLine("Ryzen CCD Priority Utility — Crash Report");
        sb.AppendLine("================================================================");
        sb.AppendLine($"Timestamp      : {timestamp:O}");
        sb.AppendLine($"App Version    : {GetAppVersion()}");
        sb.AppendLine($"Failed Stage   : {stage}");
        sb.AppendLine($"Last Breadcrumb: {LastStage}");
        sb.AppendLine($"Executable     : {Environment.ProcessPath ?? "Unknown"}");
        sb.AppendLine($"Base Directory : {AppContext.BaseDirectory}");
        sb.AppendLine($"Command Line   : {Environment.CommandLine}");
        sb.AppendLine($"OS             : {RuntimeInformation.OSDescription}");
        sb.AppendLine($"OS Version     : {Environment.OSVersion.Version}");
        sb.AppendLine($"Architecture   : OS={RuntimeInformation.OSArchitecture}, Process={RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($".NET Runtime   : {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Administrator  : {ElevationHelper.IsAdministrator()}");
        if (!string.IsNullOrWhiteSpace(_cpuSummary))
            sb.AppendLine($"CPU Summary    : {_cpuSummary}");
        if (!string.IsNullOrWhiteSpace(extraContext))
            sb.AppendLine($"Extra Context  : {extraContext}");

        sb.AppendLine();
        sb.AppendLine("--- Recent Breadcrumbs ---");
        foreach (var crumb in Breadcrumbs)
            sb.AppendLine(crumb);

        sb.AppendLine();
        sb.AppendLine("--- Exception Details ---");
        if (ex is not null)
        {
            var current = ex;
            int depth = 0;
            while (current is not null && depth < 10)
            {
                sb.AppendLine($"[{depth}] Type   : {current.GetType().FullName}");
                sb.AppendLine($"[{depth}] HRESULT: 0x{current.HResult:X8}");
                sb.AppendLine($"[{depth}] Message: {current.Message}");
                sb.AppendLine($"[{depth}] Stack  :");
                sb.AppendLine(current.StackTrace ?? "  (no stack trace)");
                sb.AppendLine();
                current = current.InnerException;
                depth++;
            }
        }
        else
        {
            sb.AppendLine("(No managed exception object was supplied.)");
        }

        sb.AppendLine("================================================================");

        var report = sb.ToString();

        // Also append summary to daily log.
        WriteLine("FATAL", stage, ex is null ? (extraContext ?? "Fatal error") : $"{ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");

        // Try primary logs directory first, fall back to %TEMP%.
        var primaryPath = Path.Combine(LogsDirectory, fileName);
        if (TryWriteText(primaryPath, report))
            return primaryPath;

        var fallbackPath = AppPaths.FallbackCrashLogPath;
        if (TryWriteText(fallbackPath, report))
            return fallbackPath;

        return primaryPath;
    }

    public static void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(LogsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", LogsDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenFile(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            }
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{filePath}\"") { UseShellExecute = true });
            }
            catch { }
        }
    }

    public static string GetAppVersion()
    {
        try
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(CrashLogger).Assembly;
            var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                var plusIdx = infoVer.IndexOf('+');
                return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
            }
            var v = asm.GetName().Version;
            return v is not null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
        }
        catch
        {
            return "1.0.0";
        }
    }

    private static void WriteLine(string level, string category, string message)
    {
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{category}] {message}";
        Breadcrumbs.Enqueue(line);
        while (Breadcrumbs.Count > MaxBreadcrumbs && Breadcrumbs.TryDequeue(out _)) { }

        try
        {
            lock (FileLock)
            {
                Directory.CreateDirectory(LogsDirectory);
                var dailyPath = Path.Combine(LogsDirectory, $"app-{DateTime.UtcNow:yyyy-MM-dd}.log");
                File.AppendAllText(dailyPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // Never crash while writing logs.
        }
    }

    private static bool TryWriteText(string path, string content)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, content, Encoding.UTF8);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CleanupOldLogs()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-LogRetentionDays);
            foreach (var file in Directory.EnumerateFiles(LogsDirectory, "*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch { }
    }
}
