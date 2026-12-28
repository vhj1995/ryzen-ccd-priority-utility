namespace RyzenCcdPriority.Core.Models;

public sealed class AppSettings
{
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartOnWindowsStartup { get; set; } = false;
    public bool HideBackgroundSystemProcesses { get; set; } = true;
    public bool AutoApplyRulesEnabled { get; set; } = true;
    public bool ShowToastOnRuleApplied { get; set; } = false;
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;
    public bool AutoCheckUpdatesDaily { get; set; } = true;
    public string GitHubOwner { get; set; } = "vaibhavjltech";
    public string GitHubRepo { get; set; } = "ryzen-ccd-priority-utility";
    public DateTimeOffset? LastUpdateCheckAt { get; set; }
    public string? LastNotifiedVersion { get; set; }
    public string ThemePreference { get; set; } = "Default"; // Default, Light, Dark
}
