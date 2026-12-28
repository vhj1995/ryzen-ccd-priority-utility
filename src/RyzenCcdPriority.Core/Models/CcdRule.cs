using System.Text.Json.Serialization;

namespace RyzenCcdPriority.Core.Models;

public enum RuleMatchMode
{
    ExecutableName = 0,
    FullPath = 1
}

public sealed class CcdRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ExecutableName { get; set; } = string.Empty;
    public string? FullPath { get; set; }
    public RuleMatchMode MatchMode { get; set; } = RuleMatchMode.ExecutableName;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CcdAssignmentTarget Target { get; set; } = CcdAssignmentTarget.All;

    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAppliedAt { get; set; }
    public int AppliedCount { get; set; }
    public string? Notes { get; set; }

    public bool Matches(string executableName, string? fullPath)
    {
        if (!Enabled)
            return false;

        if (MatchMode == RuleMatchMode.FullPath && !string.IsNullOrWhiteSpace(FullPath))
        {
            return !string.IsNullOrWhiteSpace(fullPath)
                && string.Equals(FullPath.Trim(), fullPath.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(
            NormalizeExeName(ExecutableName),
            NormalizeExeName(executableName),
            StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeExeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var trimmed = Path.GetFileName(name.Trim());
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + ".exe";
    }
}

public sealed class CcdRuleStoreDocument
{
    public int SchemaVersion { get; set; } = 1;
    public List<CcdRule> Rules { get; set; } = new();
}
