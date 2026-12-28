using System.Text.Json;
using System.Text.Json.Serialization;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.Core.Services;

public sealed class RuleStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly object _lock = new();
    private List<CcdRule> _rules = new();

    public event EventHandler? RulesChanged;

    public RuleStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.RulesFilePath : filePath;
        Load();
    }

    public string FilePath => _filePath;

    public IReadOnlyList<CcdRule> GetRules()
    {
        lock (_lock)
        {
            return _rules.Select(CloneRule).ToList();
        }
    }

    public CcdRule? FindMatchingRule(string executableName, string? fullPath)
    {
        lock (_lock)
        {
            // Prefer exact full-path rule first, then executable name rule.
            var fullPathMatch = _rules.FirstOrDefault(r =>
                r.Enabled && r.MatchMode == RuleMatchMode.FullPath && r.Matches(executableName, fullPath));
            if (fullPathMatch != null)
                return CloneRule(fullPathMatch);

            var nameMatch = _rules.FirstOrDefault(r =>
                r.Enabled && r.MatchMode == RuleMatchMode.ExecutableName && r.Matches(executableName, fullPath));
            return nameMatch != null ? CloneRule(nameMatch) : null;
        }
    }

    public CcdRule UpsertRule(
        string executableName,
        CcdAssignmentTarget target,
        string? fullPath = null,
        RuleMatchMode matchMode = RuleMatchMode.ExecutableName,
        bool enabled = true,
        string? notes = null)
    {
        var normalizedExe = CcdRule.NormalizeExeName(executableName);
        if (string.IsNullOrWhiteSpace(normalizedExe))
            throw new ArgumentException("Executable name cannot be empty.", nameof(executableName));

        CcdRule saved;
        lock (_lock)
        {
            var existing = _rules.FirstOrDefault(r =>
                r.MatchMode == matchMode &&
                ((matchMode == RuleMatchMode.FullPath && !string.IsNullOrWhiteSpace(fullPath)
                    && string.Equals(r.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                 || (matchMode == RuleMatchMode.ExecutableName
                    && string.Equals(CcdRule.NormalizeExeName(r.ExecutableName), normalizedExe, StringComparison.OrdinalIgnoreCase))));

            if (existing != null)
            {
                existing.ExecutableName = normalizedExe;
                existing.FullPath = string.IsNullOrWhiteSpace(fullPath) ? existing.FullPath : fullPath;
                existing.Target = target;
                existing.Enabled = enabled;
                existing.Notes = notes ?? existing.Notes;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                saved = CloneRule(existing);
            }
            else
            {
                var created = new CcdRule
                {
                    ExecutableName = normalizedExe,
                    FullPath = string.IsNullOrWhiteSpace(fullPath) ? null : fullPath,
                    MatchMode = matchMode,
                    Target = target,
                    Enabled = enabled,
                    Notes = notes,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                _rules.Add(created);
                saved = CloneRule(created);
            }

            SaveLocked();
        }

        RulesChanged?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    public bool UpdateRule(CcdRule updated)
    {
        bool changed = false;
        lock (_lock)
        {
            var idx = _rules.FindIndex(r => r.Id == updated.Id);
            if (idx >= 0)
            {
                updated.ExecutableName = CcdRule.NormalizeExeName(updated.ExecutableName);
                updated.UpdatedAt = DateTimeOffset.UtcNow;
                _rules[idx] = CloneRule(updated);
                SaveLocked();
                changed = true;
            }
        }

        if (changed)
            RulesChanged?.Invoke(this, EventArgs.Empty);

        return changed;
    }

    public void RecordRuleApplied(string ruleId)
    {
        lock (_lock)
        {
            var rule = _rules.FirstOrDefault(r => r.Id == ruleId);
            if (rule != null)
            {
                rule.LastAppliedAt = DateTimeOffset.UtcNow;
                rule.AppliedCount++;
                SaveLocked();
            }
        }
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool RemoveRule(string ruleId)
    {
        bool removed;
        lock (_lock)
        {
            removed = _rules.RemoveAll(r => r.Id == ruleId) > 0;
            if (removed)
                SaveLocked();
        }

        if (removed)
            RulesChanged?.Invoke(this, EventArgs.Empty);

        return removed;
    }

    public bool RemoveRuleByExe(string executableName)
    {
        var normalized = CcdRule.NormalizeExeName(executableName);
        bool removed;
        lock (_lock)
        {
            removed = _rules.RemoveAll(r =>
                string.Equals(CcdRule.NormalizeExeName(r.ExecutableName), normalized, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
                SaveLocked();
        }

        if (removed)
            RulesChanged?.Invoke(this, EventArgs.Empty);

        return removed;
    }

    public void Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    _rules = new List<CcdRule>();
                    return;
                }

                var json = File.ReadAllText(_filePath);
                var doc = JsonSerializer.Deserialize<CcdRuleStoreDocument>(json, JsonOptions);
                _rules = doc?.Rules ?? new List<CcdRule>();
            }
            catch
            {
                // Preserve resilience on malformed JSON by starting with empty list rather than crashing.
                _rules = new List<CcdRule>();
            }
        }
    }

    private void SaveLocked()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var doc = new CcdRuleStoreDocument
        {
            SchemaVersion = 1,
            Rules = _rules.OrderBy(r => r.ExecutableName, StringComparer.OrdinalIgnoreCase).ToList()
        };

        var json = JsonSerializer.Serialize(doc, JsonOptions);
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    private static CcdRule CloneRule(CcdRule r) => new()
    {
        Id = r.Id,
        ExecutableName = r.ExecutableName,
        FullPath = r.FullPath,
        MatchMode = r.MatchMode,
        Target = r.Target,
        Enabled = r.Enabled,
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt,
        LastAppliedAt = r.LastAppliedAt,
        AppliedCount = r.AppliedCount,
        Notes = r.Notes
    };
}
