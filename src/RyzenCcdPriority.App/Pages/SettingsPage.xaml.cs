using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly AppServices _services;
    private bool _loading;

    public SettingsPage()
    {
        _services = App.Services;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _services.UpdateResultChanged += OnUpdateResultChanged;
        LoadSettingsIntoUi();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _services.UpdateResultChanged -= OnUpdateResultChanged;
        base.OnNavigatedFrom(e);
    }

    private void LoadSettingsIntoUi()
    {
        _loading = true;
        var s = _services.SettingsStore.Current;

        MinimizeToTrayToggle.IsOn = s.MinimizeToTrayOnClose;
        StartupToggle.IsOn = StartupRegistrationService.IsEnabled() || s.StartOnWindowsStartup;
        AutoApplyToggle.IsOn = s.AutoApplyRulesEnabled;
        RuleToastToggle.IsOn = s.ShowToastOnRuleApplied;
        AutoUpdateStartupToggle.IsOn = s.AutoCheckUpdatesOnStartup;
        AutoUpdateDailyToggle.IsOn = s.AutoCheckUpdatesDaily;

        WatcherInfoText.Text = $"Active watcher mode: {_services.WatcherService.WatcherMode}";
        CurrentVersionText.Text = $"Current version: v{_services.UpdateChecker.CurrentVersionDisplay}  ·  Repo: {s.GitHubOwner}/{s.GitHubRepo}";
        DataPathText.Text = $"Rules & settings directory: {AppPaths.DataDirectory}";
        LogsPathText.Text = $"Diagnostic logs directory: {CrashLogger.LogsDirectory}";

        ThemeCombo.SelectedIndex = s.ThemePreference switch
        {
            "Dark" => 1,
            "Light" => 2,
            _ => 0
        };

        if (_services.IsAdministrator)
        {
            ElevationStatusText.Text = "Running as Administrator (full access to elevated apps and WMI event trace).";
            RestartAdminButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ElevationStatusText.Text = "Running as Standard User. Restart as Admin only when controlling elevated apps.";
            RestartAdminButton.Visibility = Visibility.Visible;
        }

        if (_services.LastUpdateResult is not null)
        {
            RenderUpdateResult(_services.LastUpdateResult);
        }
        else
        {
            UpdateStatusBadgeText.Text = "Not checked";
            UpdateStatusBadgeText.Foreground = UiHelpers.ProtectedFg;
            UpdateStatusBadge.Background = UiHelpers.ProtectedBg;
            UpdateStatusBadge.BorderBrush = UiHelpers.ProtectedBorder;
            UpdateMessageText.Text = "Click 'Check for Updates' to check GitHub Releases for newer builds.";
            LastCheckedText.Text = s.LastUpdateCheckAt.HasValue
                ? $"Last checked: {s.LastUpdateCheckAt.Value.ToLocalTime():g}"
                : "Last checked: Never";
        }

        _loading = false;
    }

    private void OnUpdateResultChanged(object? sender, UpdateCheckResult result)
    {
        DispatcherQueue.TryEnqueue(() => RenderUpdateResult(result));
    }

    private void RenderUpdateResult(UpdateCheckResult result)
    {
        LastCheckedText.Text = $"Last checked: {result.CheckedAt.ToLocalTime():g}";
        UpdateMessageText.Text = result.Message ?? string.Empty;

        switch (result.Status)
        {
            case UpdateStatus.UpdateAvailable:
                UpdateStatusBadgeText.Text = $"Update available: v{result.LatestVersion}";
                UpdateStatusBadgeText.Foreground = UiHelpers.Ccd1Fg;
                UpdateStatusBadge.Background = UiHelpers.Ccd1Bg;
                UpdateStatusBadge.BorderBrush = UiHelpers.Ccd1Border;
                OpenDownloadButton.Visibility = Visibility.Visible;
                OpenDownloadButtonText.Text = $"Download v{result.LatestVersion}";
                CheckUpdatesButtonText.Text = "Open Update in Browser";
                break;

            case UpdateStatus.UpToDate:
                UpdateStatusBadgeText.Text = "Up to date";
                UpdateStatusBadgeText.Foreground = UiHelpers.AllFg;
                UpdateStatusBadge.Background = UiHelpers.AllBg;
                UpdateStatusBadge.BorderBrush = UiHelpers.AllBorder;
                OpenDownloadButton.Visibility = Visibility.Collapsed;
                CheckUpdatesButtonText.Text = "Check for Updates";
                break;

            case UpdateStatus.Offline:
                UpdateStatusBadgeText.Text = "Offline";
                UpdateStatusBadgeText.Foreground = UiHelpers.Ccd0Fg;
                UpdateStatusBadge.Background = UiHelpers.Ccd0Bg;
                UpdateStatusBadge.BorderBrush = UiHelpers.Ccd0Border;
                OpenDownloadButton.Visibility = Visibility.Collapsed;
                CheckUpdatesButtonText.Text = "Check for Updates";
                break;

            case UpdateStatus.RateLimited:
                UpdateStatusBadgeText.Text = "Rate limited";
                UpdateStatusBadgeText.Foreground = UiHelpers.Ccd0Fg;
                UpdateStatusBadge.Background = UiHelpers.Ccd0Bg;
                UpdateStatusBadge.BorderBrush = UiHelpers.Ccd0Border;
                OpenDownloadButton.Visibility = Visibility.Collapsed;
                CheckUpdatesButtonText.Text = "Check for Updates";
                break;

            default:
                UpdateStatusBadgeText.Text = "Error";
                UpdateStatusBadgeText.Foreground = UiHelpers.ErrorFg;
                UpdateStatusBadge.Background = UiHelpers.ErrorBg;
                UpdateStatusBadge.BorderBrush = UiHelpers.ErrorBorder;
                OpenDownloadButton.Visibility = Visibility.Collapsed;
                CheckUpdatesButtonText.Text = "Check for Updates";
                break;
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        // Per specification: if an update is already known to be available when clicked, open GitHub Release URL in default browser.
        if (_services.LastUpdateResult is { IsUpdateAvailable: true, ReleaseUrl: not null } known)
        {
            UpdateCheckerService.OpenReleaseInBrowser(known.ReleaseUrl);
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        CheckUpdatesButtonText.Text = "Checking...";
        try
        {
            var result = await _services.RunUpdateCheckAsync(showToastIfNewer: true, respectAlreadyNotified: false);
            if (result.IsUpdateAvailable && result.ReleaseUrl != null)
            {
                UpdateCheckerService.OpenReleaseInBrowser(result.ReleaseUrl);
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            if (_services.LastUpdateResult is not null)
                RenderUpdateResult(_services.LastUpdateResult);
        }
    }

    private void OpenDownload_Click(object sender, RoutedEventArgs e)
    {
        var url = _services.LastUpdateResult?.ReleaseUrl ?? _services.UpdateChecker.ReleasesWebUrl;
        UpdateCheckerService.OpenReleaseInBrowser(url);
    }

    private void SimulateUpdate_Click(object sender, RoutedEventArgs e)
    {
        var simulated = _services.UpdateChecker.EvaluateTag(
            "v9.9.9",
            _services.UpdateChecker.ReleasesWebUrl,
            "Simulated Release v9.9.9");

        _services.PublishUpdateResult(simulated);
        _services.NotificationService.ShowUpdateAvailableToast(simulated.LatestVersion!, simulated.ReleaseUrl!);
    }

    private void SaveSetting(Action<AppSettings> mutate)
    {
        if (_loading) return;
        var s = _services.SettingsStore.Current;
        mutate(s);
        _services.SettingsStore.Save(s);
    }

    private void MinimizeToTrayToggle_Toggled(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.MinimizeToTrayOnClose = MinimizeToTrayToggle.IsOn);

    private void StartupToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool desired = StartupToggle.IsOn;
        StartupRegistrationService.SetEnabled(desired);
        SaveSetting(s => s.StartOnWindowsStartup = desired);
    }

    private void AutoApplyToggle_Toggled(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.AutoApplyRulesEnabled = AutoApplyToggle.IsOn);

    private void RuleToastToggle_Toggled(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.ShowToastOnRuleApplied = RuleToastToggle.IsOn);

    private void AutoUpdateStartupToggle_Toggled(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.AutoCheckUpdatesOnStartup = AutoUpdateStartupToggle.IsOn);

    private void AutoUpdateDailyToggle_Toggled(object sender, RoutedEventArgs e) =>
        SaveSetting(s => s.AutoCheckUpdatesDaily = AutoUpdateDailyToggle.IsOn);

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string pref)
        {
            SaveSetting(s => s.ThemePreference = pref);
            App.ApplyThemePreference(pref);
        }
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.TryRestartAsAdmin())
        {
            ((App)Application.Current).ShutdownCompletely();
        }
    }

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        CrashLogger.OpenLogsFolder();
    }

    private async void CheckPrerequisites_Click(object sender, RoutedEventArgs e)
    {
        var report = await Task.Run(() => PrerequisiteChecker.Check());
        var lines = new List<string>();
        if (report.AllRequiredSatisfied)
        {
            lines.Add("All required prerequisites are installed.");
        }
        else
        {
            lines.Add("Missing required prerequisite(s):");
            foreach (var issue in report.RequiredIssues)
                lines.Add($"• {issue.Name}\n  {issue.Reason}");
        }

        if (report.RecommendedIssues.Count > 0)
        {
            lines.Add("\nRecommended:");
            foreach (var issue in report.RecommendedIssues)
                lines.Add($"• {issue.Name}\n  {issue.Reason}");
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = report.AllRequiredSatisfied ? "Prerequisites Verified" : "Missing Prerequisites",
            Content = string.Join("\n", lines),
            CloseButtonText = "OK",
            PrimaryButtonText = report.AllRequiredSatisfied ? null : "Download Missing"
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            foreach (var issue in report.RequiredIssues)
                UpdateCheckerService.OpenReleaseInBrowser(issue.DownloadUrl);
        }
    }
}
