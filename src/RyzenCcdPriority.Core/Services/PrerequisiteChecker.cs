using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RyzenCcdPriority.Core.Services;

public enum PrerequisiteSeverity
{
    Required,
    Recommended
}

public sealed record PrerequisiteIssue(
    string Id,
    string Name,
    PrerequisiteSeverity Severity,
    string Reason,
    string DownloadUrl,
    string InstallInstructions);

public sealed record PrerequisiteCheckReport(
    bool AllRequiredSatisfied,
    IReadOnlyList<PrerequisiteIssue> Issues)
{
    public IReadOnlyList<PrerequisiteIssue> RequiredIssues =>
        Issues.Where(i => i.Severity == PrerequisiteSeverity.Required).ToList();

    public IReadOnlyList<PrerequisiteIssue> RecommendedIssues =>
        Issues.Where(i => i.Severity == PrerequisiteSeverity.Recommended).ToList();
}

public static class PrerequisiteChecker
{
    public const string VcRedistX64DownloadUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    public const string WindowsAppRuntimeDownloadUrl = "https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe";
    public const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    public const string WindowsUpdateUrl = "https://www.microsoft.com/software-download/windows11";
    public const string AppReleasesUrl = "https://github.com/vhj1995/ryzen-ccd-priority-utility/releases/latest";

    private const int MinimumWindowsBuild = 17763; // Windows 10 1809

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr hModule);

    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

    public static PrerequisiteCheckReport Check(string? baseDirectory = null)
    {
        var issues = new List<PrerequisiteIssue>();
        var appDir = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;

        // 1. Windows OS Build check (WinUI 3 / Windows App SDK minimum = 17763)
        var osBuild = Environment.OSVersion.Version.Build;
        if (osBuild < MinimumWindowsBuild)
        {
            issues.Add(new PrerequisiteIssue(
                Id: "windows-version",
                Name: "Windows 10 (1809+) or Windows 11",
                Severity: PrerequisiteSeverity.Required,
                Reason: $"Detected Windows build {osBuild}. Minimum supported build is {MinimumWindowsBuild} (Windows 10 1809 / Windows 11).",
                DownloadUrl: WindowsUpdateUrl,
                InstallInstructions: "Update Windows via Settings > Windows Update before running this utility."));
        }

        // 2. Microsoft Visual C++ 2015–2022 Redistributable (x64)
        var vcResult = CheckVcRedistX64(appDir);
        if (!vcResult.IsInstalled)
        {
            issues.Add(new PrerequisiteIssue(
                Id: "vcredist-x64",
                Name: "Microsoft Visual C++ 2015–2022 Redistributable (x64)",
                Severity: PrerequisiteSeverity.Required,
                Reason: vcResult.Reason,
                DownloadUrl: VcRedistX64DownloadUrl,
                InstallInstructions: "Download and run vc_redist.x64.exe from Microsoft, then relaunch Ryzen CCD Priority Utility."));
        }

        // 3. Bundled Windows App SDK / WinUI 3 runtime files check (catches partial portable zip extraction)
        var missingRuntimeFiles = CheckBundledRuntimeFiles(appDir);
        if (missingRuntimeFiles.Count > 0)
        {
            issues.Add(new PrerequisiteIssue(
                Id: "winui-runtime-files",
                Name: "Windows App SDK Runtime Files",
                Severity: PrerequisiteSeverity.Required,
                Reason: $"Missing required app runtime file(s) in '{appDir}': {string.Join(", ", missingRuntimeFiles)}. " +
                        "If using the portable ZIP, extract ALL files from the archive into the same folder instead of running only the .exe.",
                DownloadUrl: AppReleasesUrl,
                InstallInstructions: "Reinstall using the Setup installer or extract the complete portable ZIP archive."));
        }

        // 4. WebView2 Runtime (recommended only; not required for core UI)
        if (!IsWebView2Installed())
        {
            issues.Add(new PrerequisiteIssue(
                Id: "webview2",
                Name: "Microsoft Edge WebView2 Runtime",
                Severity: PrerequisiteSeverity.Recommended,
                Reason: "WebView2 Runtime was not detected. Core features work without it, though some Windows components use it.",
                DownloadUrl: WebView2DownloadUrl,
                InstallInstructions: "Download the Evergreen WebView2 Runtime installer from Microsoft."));
        }

        return new PrerequisiteCheckReport(
            AllRequiredSatisfied: !issues.Any(i => i.Severity == PrerequisiteSeverity.Required),
            Issues: issues);
    }

    public static (bool IsInstalled, string Reason) CheckVcRedistX64(string? appDir = null)
    {
        bool regOk = false;
        string? regVersion = null;

        try
        {
            foreach (var subKey in new[]
            {
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64",
                @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\X64"
            })
            {
                using var key = Registry.LocalMachine.OpenSubKey(subKey, false);
                if (key is null) continue;
                var installed = key.GetValue("Installed");
                var major = key.GetValue("Major");
                if (installed is int inst && inst == 1 && major is int maj && maj >= 14)
                {
                    regOk = true;
                    regVersion = key.GetValue("Version") as string;
                    break;
                }
            }
        }
        catch
        {
            // Fall through to DLL load verification.
        }

        var requiredDlls = new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" };
        var missingDlls = new List<string>();

        foreach (var dll in requiredDlls)
        {
            // Check app-local copy first (in case bundled alongside exe)
            if (!string.IsNullOrWhiteSpace(appDir) && File.Exists(Path.Combine(appDir, dll)))
                continue;

            IntPtr handle = LoadLibraryEx(dll, IntPtr.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
            if (handle != IntPtr.Zero)
            {
                FreeLibrary(handle);
            }
            else
            {
                missingDlls.Add(dll);
            }
        }

        if (missingDlls.Count > 0)
        {
            return (false, $"Required Visual C++ runtime DLL(s) could not be loaded: {string.Join(", ", missingDlls)}.");
        }

        if (!regOk)
        {
            // DLLs exist and load cleanly; don't block launch purely due to missing registry metadata.
            return (true, "Visual C++ runtime DLLs loaded successfully.");
        }

        return (true, $"Installed ({regVersion ?? "v14.x"}).");
    }

    public static List<string> CheckBundledRuntimeFiles(string appDir)
    {
        var required = new[]
        {
            "Microsoft.UI.Xaml.dll",
            "Microsoft.WindowsAppRuntime.dll",
            "RyzenCcdPriority.pri"
        };

        var missing = new List<string>();
        foreach (var file in required)
        {
            if (!File.Exists(Path.Combine(appDir, file)))
                missing.Add(file);
        }
        return missing;
    }

    public static bool IsWebView2Installed()
    {
        var guids = new[]
        {
            "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", // Evergreen Runtime
        };

        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var sub in new[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\"
            })
            {
                foreach (var guid in guids)
                {
                    try
                    {
                        using var key = root.OpenSubKey(sub + guid, false);
                        var pv = key?.GetValue("pv") as string;
                        if (!string.IsNullOrWhiteSpace(pv) && pv != "0.0.0.0")
                            return true;
                    }
                    catch { }
                }
            }
        }

        return false;
    }
}
