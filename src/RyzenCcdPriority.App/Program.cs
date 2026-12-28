using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App;

public static class Program
{
    private static int _fatalDialogShown;

    [STAThread]
    public static int Main(string[] args)
    {
        CrashLogger.Initialize();
        CrashLogger.Step("Program.Main", "Entry point reached");

        if (args.Any(a => a.Equals("--open-logs", StringComparison.OrdinalIgnoreCase)))
        {
            CrashLogger.OpenLogsFolder();
            return 0;
        }

        // Catch managed crashes outside WinUI's dispatcher as well.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            CrashLogger.LogError("AppDomain.UnhandledException", $"IsTerminating={e.IsTerminating}", ex);
            ShowFatalCrashPopup("AppDomain.UnhandledException", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLogger.LogError("TaskScheduler.UnobservedTaskException", "Background task threw an unhandled exception.", e.Exception);
            e.SetObserved();
        };

        try
        {
            CrashLogger.Step("PrerequisiteCheck", "Checking OS, VC++ x64 runtime, and bundled WinUI files");
            var report = PrerequisiteChecker.Check();

            foreach (var issue in report.Issues)
            {
                CrashLogger.LogWarning("Prerequisite", $"[{issue.Severity}] {issue.Name}: {issue.Reason}");
            }

            if (!report.AllRequiredSatisfied)
            {
                bool shouldContinue = RunPrerequisiteWizard(report);
                if (!shouldContinue)
                {
                    CrashLogger.LogInfo("Startup", "User exited from prerequisite wizard.");
                    return 2;
                }
            }

            if (args.Any(a => a.Equals("--check-prereqs", StringComparison.OrdinalIgnoreCase)))
            {
                if (report.AllRequiredSatisfied)
                {
                    NativeDialog.ShowInfo(
                        "Ryzen CCD Priority Utility — Prerequisites OK",
                        "All required prerequisites are installed and verified.\n\n" +
                        $"Logs folder:\n{CrashLogger.LogsDirectory}");
                }
                return report.AllRequiredSatisfied ? 0 : 2;
            }

            CrashLogger.Step("WinRT.Init", "Initializing COM wrappers");
            WinRT.ComWrappersSupport.InitializeComWrappers();

            CrashLogger.Step("WinUI.Application.Start", "Starting WinUI 3 message loop");
            Application.Start(callbackParams =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });

            CrashLogger.Step("Shutdown", "Application exited cleanly");
            return 0;
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("Program.Main", "Fatal startup or runtime exception", ex);
            ShowFatalCrashPopup("Startup / Runtime", ex);
            return ex.HResult != 0 ? ex.HResult : 1;
        }
    }

    /// <summary>
    /// Guided native prerequisite prompt that works even when WinUI 3 cannot load.
    /// Returns true only if the user explicitly chooses to try launching anyway.
    /// </summary>
    private static bool RunPrerequisiteWizard(PrerequisiteCheckReport report)
    {
        var required = report.RequiredIssues;
        var summary = string.Join("\n", required.Select((r, i) => $"  {i + 1}. {r.Name}"));

        var introChoice = NativeDialog.ShowWarningYesNoCancel(
            "Ryzen CCD Priority Utility — Missing Prerequisites",
            "Some required components are missing on this PC and may cause the app to crash on launch:\n\n" +
            summary + "\n\n" +
            "Click YES to open the guided download wizard for each missing component.\n" +
            "Click NO to try launching anyway.\n" +
            "Click CANCEL to exit.");

        if (introChoice == NativeDialog.IDCANCEL)
            return false;

        if (introChoice == NativeDialog.IDNO)
            return true;

        // Guided step-by-step download prompt for each missing required item.
        for (int i = 0; i < required.Count; i++)
        {
            var item = required[i];
            var stepChoice = NativeDialog.ShowWarningYesNoCancel(
                $"Prerequisite Wizard ({i + 1} of {required.Count})",
                $"Component: {item.Name}\n\n" +
                $"Issue:\n{item.Reason}\n\n" +
                $"How to fix:\n{item.InstallInstructions}\n\n" +
                $"Download URL:\n{item.DownloadUrl}\n\n" +
                "Click YES to open this download in your browser.\n" +
                "Click NO to skip to the next item.\n" +
                "Click CANCEL to exit setup.");

            if (stepChoice == NativeDialog.IDCANCEL)
                return false;

            if (stepChoice == NativeDialog.IDYES)
            {
                bool opened = UpdateCheckerService.OpenReleaseInBrowser(item.DownloadUrl);
                CrashLogger.LogInfo("PrerequisiteWizard", $"Opened download URL for '{item.Id}': {item.DownloadUrl} (ok={opened})");
            }
        }

        NativeDialog.ShowInfo(
            "Prerequisite Wizard Complete",
            "After installing the downloaded component(s), relaunch Ryzen CCD Priority Utility.\n\n" +
            $"Diagnostic logs are saved at:\n{CrashLogger.LogsDirectory}");

        return false;
    }

    public static void ShowFatalCrashPopup(string stage, Exception? ex, string? extraContext = null)
    {
        if (Interlocked.Exchange(ref _fatalDialogShown, 1) != 0)
            return;

        string logPath = CrashLogger.WriteCrashReport(stage, ex, extraContext);

        string errHeadline = ex is null
            ? "An unexpected native error occurred."
            : $"{ex.GetType().Name} (0x{ex.HResult:X8})\n{ex.Message}";

        string message =
            "Ryzen CCD Priority Utility encountered a problem and could not continue.\n\n" +
            $"Stage: {stage}\n" +
            $"Last Step: {CrashLogger.LastStage}\n\n" +
            $"Error:\n{errHeadline}\n\n" +
            $"Crash log saved to:\n{logPath}\n\n" +
            "Click YES to open the crash log.\n" +
            "Click NO to open the logs folder.\n" +
            "Click CANCEL to close.";

        try
        {
            int choice = NativeDialog.ShowErrorYesNoCancel("Ryzen CCD Priority Utility — Error Report", message);
            if (choice == NativeDialog.IDYES)
            {
                CrashLogger.OpenFile(logPath);
            }
            else if (choice == NativeDialog.IDNO)
            {
                CrashLogger.OpenLogsFolder();
            }
        }
        catch
        {
            // Never throw while presenting crash dialog.
        }
    }
}
