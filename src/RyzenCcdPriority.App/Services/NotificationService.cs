using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App.Services;

public sealed class NotificationService : IDisposable
{
    private bool _appNotificationsRegistered;
    private Action<string, string>? _trayFallback;
    private string? _lastFallbackUrl;
    private bool _disposed;

    public void Initialize(Action<string, string>? trayFallback = null)
    {
        _trayFallback = trayFallback;

        try
        {
            var mgr = AppNotificationManager.Default;
            mgr.NotificationInvoked += OnNotificationInvoked;
            mgr.Register();
            _appNotificationsRegistered = true;
        }
        catch
        {
            // Unpackaged/dev environment without notification activator registration falls back to tray toast.
            _appNotificationsRegistered = false;
        }
    }

    public void ShowUpdateAvailableToast(string latestVersion, string releaseUrl)
    {
        _lastFallbackUrl = releaseUrl;
        string title = "Update Available";
        string body = $"Ryzen CCD Priority Utility v{latestVersion} is available. Click to open the download page.";

        if (_appNotificationsRegistered)
        {
            try
            {
                var builder = new AppNotificationBuilder()
                    .AddText(title)
                    .AddText(body)
                    .AddArgument("action", "open-url")
                    .AddArgument("url", releaseUrl);

                builder.AddButton(new AppNotificationButton("Download")
                    .AddArgument("action", "open-url")
                    .AddArgument("url", releaseUrl));

                AppNotificationManager.Default.Show(builder.BuildNotification());
                return;
            }
            catch
            {
                // Fall through to tray notification fallback.
            }
        }

        _trayFallback?.Invoke(title, body);
    }

    public void ShowInfoToast(string title, string message)
    {
        if (_appNotificationsRegistered)
        {
            try
            {
                var notification = new AppNotificationBuilder()
                    .AddText(title)
                    .AddText(message)
                    .BuildNotification();
                AppNotificationManager.Default.Show(notification);
                return;
            }
            catch
            {
                // Fall through to tray notification fallback.
            }
        }

        _trayFallback?.Invoke(title, message);
    }

    public void OpenLastNotificationUrlIfAny()
    {
        if (!string.IsNullOrWhiteSpace(_lastFallbackUrl))
        {
            UpdateCheckerService.OpenReleaseInBrowser(_lastFallbackUrl);
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            if (args.Arguments.TryGetValue("action", out var action)
                && string.Equals(action, "open-url", StringComparison.OrdinalIgnoreCase)
                && args.Arguments.TryGetValue("url", out var url))
            {
                UpdateCheckerService.OpenReleaseInBrowser(url);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_appNotificationsRegistered)
        {
            try
            {
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                AppNotificationManager.Default.Unregister();
            }
            catch { }
        }
    }
}
