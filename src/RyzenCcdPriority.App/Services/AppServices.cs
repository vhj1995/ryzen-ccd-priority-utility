using Microsoft.UI.Xaml;
using RyzenCcdPriority.App.Services;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App;

public sealed class AppServices
{
    public CpuTopology Topology { get; }
    public AffinityService AffinityService { get; }
    public RuleStore RuleStore { get; }
    public SettingsStore SettingsStore { get; }
    public ProcessWatcherService WatcherService { get; }
    public UpdateCheckerService UpdateChecker { get; }
    public NotificationService NotificationService { get; }
    public bool IsAdministrator { get; }
    public bool StartMinimized { get; }

    public UpdateCheckResult? LastUpdateResult { get; set; }
    public event EventHandler<UpdateCheckResult>? UpdateResultChanged;

    public AppServices(string[] args)
    {
        AppPaths.EnsureDataDirectory();
        StartMinimized = args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-m", StringComparison.OrdinalIgnoreCase));

        IsAdministrator = ElevationHelper.IsAdministrator();
        CrashLogger.Step("AppServices.Settings", "Loading settings and rules");
        SettingsStore = new SettingsStore();
        RuleStore = new RuleStore();

        CrashLogger.Step("AppServices.Topology", "Detecting CPU CCD topology via GetLogicalProcessorInformationEx");
        var detector = new TopologyDetector();
        Topology = detector.Detect();
        CrashLogger.SetCpuSummary($"{Topology.CpuName} | {Topology.TotalPhysicalCores}C/{Topology.TotalLogicalProcessors}T | {Topology.Ccds.Count} CCD(s) | Groups: {Topology.ProcessorGroupCount} | Source: {Topology.DetectionSource}");
        AffinityService = new AffinityService(Topology);

        WatcherService = new ProcessWatcherService(
            AffinityService,
            RuleStore,
            isEnabled: () => SettingsStore.Current.AutoApplyRulesEnabled);

        var settings = SettingsStore.Current;
        UpdateChecker = new UpdateCheckerService(settings.GitHubOwner, settings.GitHubRepo);
        NotificationService = new NotificationService();
    }

    public void PublishUpdateResult(UpdateCheckResult result)
    {
        LastUpdateResult = result;
        var s = SettingsStore.Current;
        s.LastUpdateCheckAt = result.CheckedAt;
        SettingsStore.Save(s);
        UpdateResultChanged?.Invoke(this, result);
    }

    public async Task<UpdateCheckResult> RunUpdateCheckAsync(bool showToastIfNewer, bool respectAlreadyNotified = true)
    {
        var result = await UpdateChecker.CheckForUpdatesAsync();
        PublishUpdateResult(result);

        if (showToastIfNewer && result.IsUpdateAvailable)
        {
            var settings = SettingsStore.Current;
            bool shouldNotify = !respectAlreadyNotified
                || !string.Equals(settings.LastNotifiedVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase);

            if (shouldNotify)
            {
                NotificationService.ShowUpdateAvailableToast(result.LatestVersion!, result.ReleaseUrl!);
                settings.LastNotifiedVersion = result.LatestVersion;
                SettingsStore.Save(settings);
            }
        }

        return result;
    }
}
