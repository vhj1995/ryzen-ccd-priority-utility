using System.Text.Json;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;
    private readonly object _lock = new();
    private AppSettings _current;

    public SettingsStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.SettingsFilePath : filePath;
        _current = LoadInternal();
    }

    public AppSettings Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_lock)
        {
            _current = settings;
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _filePath, overwrite: true);
        }
    }

    private AppSettings LoadInternal()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                if (string.Equals(settings.GitHubOwner, "vaibhavjltech", StringComparison.OrdinalIgnoreCase))
                {
                    settings.GitHubOwner = "vhj1995";
                }
                return settings;
            }
        }
        catch
        {
            // Fall back to defaults cleanly.
        }
        return new AppSettings();
    }
}
