namespace RyzenCcdPriority.Core.Models;

public enum UpdateStatus
{
    Unknown,
    UpToDate,
    UpdateAvailable,
    Offline,
    RateLimited,
    Error
}

public sealed record UpdateCheckResult(
    UpdateStatus Status,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string? ReleaseName,
    string? Message,
    DateTimeOffset CheckedAt)
{
    public bool IsUpdateAvailable => Status == UpdateStatus.UpdateAvailable && !string.IsNullOrWhiteSpace(ReleaseUrl);
}
