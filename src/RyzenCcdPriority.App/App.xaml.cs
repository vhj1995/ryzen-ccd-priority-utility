using Microsoft.UI.Xaml;
using RyzenCcdPriority.App.Services;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    public static MainWindow? MainWindowInstance { get; private set; }

    private CancellationTokenSource? _dailyUpdateCts;
    private bool _launchCompleted;

    public App()
    {
        CrashLogger.Step("App.ctor", "Initializing App XAML resources");
        InitializeComponent();
        UnhandledException += OnAppUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            CrashLogger.Step("App.OnLaunched", "Parsing arguments and creating services");
            var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
            Services = new AppServices(cmdArgs);

            CrashLogger.Step("MainWindow.ctor", "Creating main window");
            MainWindowInstance = new MainWindow(Services);
            ApplyThemePreference(Services.SettingsStore.Current.ThemePreference);

            // Initialize notifications after MainWindow so tray fallback is wired cleanly.
            CrashLogger.Step("Notifications.Init", "Initializing notification service");
            Services.NotificationService.Initialize(
                trayFallback: (title, msg) => MainWindowInstance?.ShowTrayNotification(title, msg));

            // Start background auto-apply process watcher (WMI with 2s polling fallback).
            CrashLogger.Step("Watcher.Start", "Starting background process watcher");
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
            CrashLogger.LogInfo("Watcher", $"Active mode: {Services.WatcherService.WatcherMode}");

            // Apply saved rules to any already-running matching apps.
            _ = Task.Run(() =>
            {
                try { Services.WatcherService.ApplyRulesToCurrentlyRunning(); }
                catch (Exception ex) { CrashLogger.LogError("Watcher", "Initial rule sweep failed", ex); }
            });

            if (Services.StartMinimized)
            {
                CrashLogger.Step("MainWindow.HideToTray", "Launching minimized to system tray");
                MainWindowInstance.HideToTray();
            }
            else
            {
                CrashLogger.Step("MainWindow.Activate", "Activating main window");
                MainWindowInstance.Activate();
            }

            _launchCompleted = true;
            CrashLogger.Step("App.Ready", "Startup completed successfully");

            // Check for updates on startup + schedule optional 24h background check.
            StartUpdateLoop();
        }
        catch (Exception ex)
        {
            CrashLogger.LogError("App.OnLaunched", "Fatal exception during launch", ex);
            Program.ShowFatalCrashPopup("App.OnLaunched", ex);
            try { ShutdownCompletely(); } catch { }
        }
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
        CrashLogger.LogError("WinUI.UnhandledException", e.Message ?? "Unhandled XAML/UI exception", e.Exception);
        if (!_launchCompleted)
        {
            Program.ShowFatalCrashPopup("WinUI.UnhandledException", e.Exception, e.Message);
        }
        else
        {
            CrashLogger.WriteCrashReport("WinUI.UnhandledException", e.Exception, e.Message);
        }
        e.Handled = true;
    }
}
