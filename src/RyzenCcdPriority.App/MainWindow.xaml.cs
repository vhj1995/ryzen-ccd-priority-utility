using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.App.Pages;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;
using WinRT.Interop;

namespace RyzenCcdPriority.App;

public sealed partial class MainWindow : Window
{
    private readonly AppServices _services;
    private AppWindow? _appWindow;
    private bool _forceClosing;

    public ICommand ShowWindowCommand { get; }

    public MainWindow(AppServices services)
    {
        _services = services;
        ShowWindowCommand = new RelayCommand(RestoreFromTray);

        CrashLogger.Step("MainWindow.InitializeComponent", "Parsing MainWindow.xaml");
        InitializeComponent();

        CrashLogger.Step("MainWindow.ConfigureWindow", "Configuring window size, icon, and title bar");
        ConfigureWindow();

        CrashLogger.Step("MainWindow.ConfigureBackdrop", "Configuring Mica/Acrylic backdrop");
        ConfigureBackdrop();

        CrashLogger.Step("MainWindow.ConfigureTrayIcon", "Initializing system tray icon");
        ConfigureTrayIcon();

        ConfigureHeaderBadges();

        _services.UpdateResultChanged += (_, res) =>
        {
            DispatcherQueue.TryEnqueue(() => UpdateHeaderForUpdateResult(res));
        };

        CrashLogger.Step("MainWindow.NavigateInitial", "Navigating to ProcessesPage");
        NavView.SelectedItem = NavView.MenuItems[0];
    }

    private void ConfigureWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        _appWindow.Resize(new Windows.Graphics.SizeInt32(1240, 780));
        _appWindow.Title = "Ryzen CCD Priority Utility";

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _appWindow.Closing += OnAppWindowClosing;
    }

    private void ConfigureBackdrop()
    {
        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
            }
            else if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning("MainWindow.Backdrop", $"System backdrop unavailable, using solid theme background: {ex.Message}");
        }
    }

    private void ConfigureTrayIcon()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(iconPath))
            {
                TrayIcon.Icon = new System.Drawing.Icon(iconPath);
            }
            else
            {
                CrashLogger.LogWarning("MainWindow.Tray", $"Tray icon missing at {iconPath}");
            }
            TrayIcon.ForceCreate(enablesEfficiencyMode: false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning("MainWindow.Tray", $"Tray initialization failed (app will continue without tray icon): {ex.Message}");
        }

        TrayAdminItem.Visibility = _services.IsAdministrator ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ConfigureHeaderBadges()
    {
        if (_services.IsAdministrator)
        {
            ElevationBadgeText.Text = "ADMIN";
            ElevationBadgeText.Foreground = UiHelpers.AllFg;
            ElevationBadge.Background = UiHelpers.AllBg;
            ElevationBadge.BorderBrush = UiHelpers.AllBorder;
        }
        else
        {
            ElevationBadgeText.Text = "STANDARD";
            ElevationBadgeText.Foreground = UiHelpers.ProtectedFg;
            ElevationBadge.Background = UiHelpers.ProtectedBg;
            ElevationBadge.BorderBrush = UiHelpers.ProtectedBorder;
        }
    }

    private void UpdateHeaderForUpdateResult(UpdateCheckResult result)
    {
        if (result.IsUpdateAvailable)
        {
            UpdateHeaderPillText.Text = $"UPDATE v{result.LatestVersion}";
            UpdateHeaderPill.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateHeaderPill.Visibility = Visibility.Collapsed;
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_forceClosing && _services.SettingsStore.Current.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            HideToTray();
        }
    }

    public void HideToTray()
    {
        _appWindow?.Hide();
    }

    public void RestoreFromTray()
    {
        _appWindow?.Show();
        Activate();
    }

    public void ShowTrayNotification(string title, string message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                TrayIcon.ShowNotification(title, message);
            }
            catch { }
        });
    }

    public void DisposeTrayAndClose()
    {
        _forceClosing = true;
        try { TrayIcon.Dispose(); } catch { }
        try { Close(); } catch { }
    }

    public void NavigateTo(string tag)
    {
        foreach (NavigationViewItem item in NavView.MenuItems.OfType<NavigationViewItem>()
            .Concat(NavView.FooterMenuItems.OfType<NavigationViewItem>()))
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                NavView.SelectedItem = item;
                break;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem item)
        {
            var pageType = item.Tag?.ToString() switch
            {
                "processes" => typeof(ProcessesPage),
                "rules" => typeof(RulesPage),
                "topology" => typeof(TopologyPage),
                "settings" => typeof(SettingsPage),
                _ => typeof(ProcessesPage)
            };

            if (ContentFrame.CurrentSourcePageType != pageType)
            {
                ContentFrame.Navigate(pageType);
            }
        }
    }

    private void TrayOpen_Click(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void TrayApplyRules_Click(object sender, RoutedEventArgs e)
    {
        _ = Task.Run(() =>
        {
            int count = _services.WatcherService.ApplyRulesToCurrentlyRunning();
            _services.NotificationService.ShowInfoToast(
                "Saved Rules Applied",
                count > 0 ? $"Updated affinity for {count} running process(es)." : "No matching running processes needed changes.");
        });
    }

    private async void TrayCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        var result = await _services.RunUpdateCheckAsync(showToastIfNewer: true, respectAlreadyNotified: false);
        if (result.IsUpdateAvailable && result.ReleaseUrl != null)
        {
            UpdateCheckerService.OpenReleaseInBrowser(result.ReleaseUrl);
        }
        else
        {
            RestoreFromTray();
            NavigateTo("settings");
        }
    }

    private void TrayAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.TryRestartAsAdmin())
        {
            ((App)Application.Current).ShutdownCompletely();
        }
    }

    private void TrayExit_Click(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ShutdownCompletely();
    }
}
