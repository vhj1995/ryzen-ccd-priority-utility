using Microsoft.UI.Xaml;
using RyzenCcdPriority.App.Services;

namespace RyzenCcdPriority.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    public static MainWindow? MainWindowInstance { get; private set; }

    private CancellationTokenSource? _dailyUpdateCts;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnAppUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
            Services = new AppServices(cmdArgs);

            MainWindowInstance = new MainWindow(Services);
            ApplyThemePreference(Services.SettingsStore.Current.ThemePreference);

            // Initialize notifications after MainWindow so tray fallback is wired cleanly.
            Services.NotificationService.Initialize(
                trayFallback: (title, msg) => MainWindowInstance?.ShowTrayNotification(title, msg));

            // Start background auto-apply process watcher (WMI with 2s polling fallback).
            Services.WatcherService.RuleApplied += (_, evt) =>
            {
                if (evt.Result.Success && Services.SettingsStore.Current.ShowToastOnRuleApplied)
                {
                    Services.NotificationService.ShowInfoToast(
                        "CCD Rule Applied",
                        $"{evt.Rule.ExecutableName} → {evt.Result.VerificationLabel}");
                }
            };
            Services.WatcherService.Start();

            // Apply saved rules to any already-running matching apps.
            _ = Task.Run(() => Services.WatcherService.ApplyRulesToCurrentlyRunning());

            if (Services.StartMinimized)
            {
                MainWindowInstance.HideToTray();
            }
            else
            {
                MainWindowInstance.Activate();
            }

            // Check for updates on startup + schedule optional 24h background check.
            StartUpdateLoop();
        }
        catch (Exception ex)
        {
            LogStartupError("OnLaunched", ex);
            throw;
        }
    }

    internal static void LogStartupError(string stage, Exception ex)
    {
        try
        {
            RyzenCcdPriority.Core.Services.AppPaths.EnsureDataDirectory();
            File.AppendAllText(
                Path.Combine(RyzenCcdPriority.Core.Services.AppPaths.DataDirectory, "startup-error.log"),
                $"[{DateTimeOffset.Now:O}] {stage}: {ex}\r\n\r\n");
        }
        catch { }
    }

    public static void ApplyThemePreference(string? preference)
    {
        if (MainWindowInstance?.Content is FrameworkElement root)
        {
            root.RequestedTheme = preference switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    private void StartUpdateLoop()
    {
        _dailyUpdateCts = new CancellationTokenSource();
        var token = _dailyUpdateCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                if (Services.SettingsStore.Current.AutoCheckUpdatesOnStartup)
                {
                    await Task.Delay(TimeSpan.FromSeconds(4), token);
                    await Services.RunUpdateCheckAsync(showToastIfNewer: true, respectAlreadyNotified: true);
                }

                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromHours(24), token);
                    if (Services.SettingsStore.Current.AutoCheckUpdatesDaily)
                    {
                        await Services.RunUpdateCheckAsync(showToastIfNewer: true, respectAlreadyNotified: true);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // expected on shutdown
            }
            catch
            {
                // Never crash on background update checks.
            }
        }, token);
    }

    public void ShutdownCompletely()
    {
        try { _dailyUpdateCts?.Cancel(); } catch { }
        try { Services.WatcherService.Dispose(); } catch { }
        try { Services.NotificationService.Dispose(); } catch { }
        MainWindowInstance?.DisposeTrayAndClose();
        Exit();
    }

    private void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Guard against transient WinUI / process race exceptions tearing down the tray utility.
        LogStartupError("UnhandledException", e.Exception);
        System.Diagnostics.Debug.WriteLine($"Unhandled UI exception: {e.Exception}");
        e.Handled = true;
    }
}
