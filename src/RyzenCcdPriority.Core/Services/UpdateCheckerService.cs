using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.Core.Services;

public sealed class UpdateCheckerService
{
    private readonly HttpClient _httpClient;
    private readonly string _owner;
    private readonly string _repo;
    private readonly Version _currentVersion;

    public UpdateCheckerService(
        string owner = "vaibhavjltech",
        string repo = "ryzen-ccd-priority-utility",
        Version? currentVersion = null,
        HttpMessageHandler? httpMessageHandler = null)
    {
        _owner = owner;
        _repo = repo;
        _currentVersion = currentVersion ?? GetAssemblyVersion();

        _httpClient = httpMessageHandler is not null
            ? new HttpClient(httpMessageHandler)
            : new HttpClient();

        _httpClient.Timeout = TimeSpan.FromSeconds(10);
        _httpClient.DefaultRequestHeaders.UserAgent.Clear();
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("RyzenCCDPriorityUtility", CurrentVersionDisplay));
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public string CurrentVersionDisplay => FormatVersion(_currentVersion);

    public Version CurrentVersion => _currentVersion;

    public string LatestReleaseApiUrl => $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";

    public string ReleasesWebUrl => $"https://github.com/{_owner}/{_repo}/releases";

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var response = await _httpClient.GetAsync(LatestReleaseApiUrl, cancellationToken);

            if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new UpdateCheckResult(
                    UpdateStatus.RateLimited, CurrentVersionDisplay, null, ReleasesWebUrl, null,
                    "GitHub API rate limit reached. Try again later.", now);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    UpdateStatus.UpToDate, CurrentVersionDisplay, CurrentVersionDisplay, ReleasesWebUrl, null,
                    "No published releases found yet.", now);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    UpdateStatus.Error, CurrentVersionDisplay, null, ReleasesWebUrl, null,
                    $"Server returned HTTP {(int)response.StatusCode}.", now);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : ReleasesWebUrl;
            var releaseName = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : tagName;

            return EvaluateTag(tagName, htmlUrl, releaseName, now);
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult(
                UpdateStatus.Offline, CurrentVersionDisplay, null, ReleasesWebUrl, null,
                "Offline — unable to reach GitHub Releases.", now);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(
                UpdateStatus.Offline, CurrentVersionDisplay, null, ReleasesWebUrl, null,
                "Update check timed out.", now);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                UpdateStatus.Error, CurrentVersionDisplay, null, ReleasesWebUrl, null,
                $"Update check error: {ex.Message}", now);
        }
    }

    public UpdateCheckResult EvaluateTag(string? tagName, string? releaseUrl = null, string? releaseName = null, DateTimeOffset? checkedAt = null)
    {
        var now = checkedAt ?? DateTimeOffset.UtcNow;
        var parsed = ParseVersionTag(tagName);
        if (parsed is null)
        {
            return new UpdateCheckResult(
                UpdateStatus.Error, CurrentVersionDisplay, tagName, releaseUrl ?? ReleasesWebUrl, releaseName,
                $"Could not parse release tag '{tagName}'.", now);
        }

        var normalizedCurrent = NormalizeToThreePart(_currentVersion);
        var normalizedRemote = NormalizeToThreePart(parsed);
        string latestDisplay = FormatVersion(normalizedRemote);

        if (normalizedRemote > normalizedCurrent)
        {
            return new UpdateCheckResult(
                UpdateStatus.UpdateAvailable,
                CurrentVersionDisplay,
                latestDisplay,
                releaseUrl ?? $"{ReleasesWebUrl}/tag/{tagName}",
                releaseName ?? $"v{latestDisplay}",
                $"Ryzen CCD Priority Utility v{latestDisplay} is available.",
                now);
        }

        return new UpdateCheckResult(
            UpdateStatus.UpToDate,
            CurrentVersionDisplay,
            latestDisplay,
            releaseUrl ?? ReleasesWebUrl,
            releaseName,
            "You are running the latest version.",
            now);
    }

    public static Version? ParseVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;

        var cleaned = tag.Trim().TrimStart('v', 'V');
        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
            cleaned = cleaned[..dashIdx];
        var plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
            cleaned = cleaned[..plusIdx];

        if (!Version.TryParse(cleaned, out var parsed))
            return null;

        return NormalizeToThreePart(parsed);
    }

    public static bool OpenReleaseInBrowser(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return false;

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Version NormalizeToThreePart(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string FormatVersion(Version v)
    {
        var n = NormalizeToThreePart(v);
        return $"{n.Major}.{n.Minor}.{n.Build}";
    }

    public static Version GetAssemblyVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(UpdateCheckerService).Assembly;
        var ver = asm.GetName().Version;
        return ver is not null ? NormalizeToThreePart(ver) : new Version(1, 0, 0);
    }
}
