using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Native;

namespace RyzenCcdPriority.Core.Services;

public sealed record WatcherRuleEventArgs(
    CcdRule Rule,
    AffinityApplyResult Result,
    DateTimeOffset Timestamp);

public sealed class ProcessWatcherService : IDisposable
{
    private readonly AffinityService _affinityService;
    private readonly RuleStore _ruleStore;
    private readonly Func<bool> _isEnabled;
    private readonly TimeSpan _pollInterval;

    private ManagementEventWatcher? _wmiWatcher;
    private Timer? _pollTimer;
    private readonly HashSet<int> _seenPids = new();
    private readonly object _sync = new();
    private bool _running;
    private bool _disposed;

    public event EventHandler<WatcherRuleEventArgs>? RuleApplied;

    public string WatcherMode { get; private set; } = "Stopped";
    public bool IsRunning => _running;

    public ProcessWatcherService(
        AffinityService affinityService,
        RuleStore ruleStore,
        Func<bool>? isEnabled = null,
        TimeSpan? pollInterval = null)
    {
        _affinityService = affinityService;
        _ruleStore = ruleStore;
        _isEnabled = isEnabled ?? (() => true);
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_running || _disposed)
                return;

            _running = true;
            SeedExistingPids();

            if (TryStartWmiWatcher())
            {
                WatcherMode = "WMI Event Trace";
            }
            else
            {
                WatcherMode = $"Polling ({_pollInterval.TotalSeconds:0.#}s fallback)";
                _pollTimer = new Timer(_ => PollNewProcesses(), null, _pollInterval, _pollInterval);
            }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _running = false;
            WatcherMode = "Stopped";

            if (_wmiWatcher != null)
            {
                try
                {
                    _wmiWatcher.Stop();
                    _wmiWatcher.Dispose();
                }
                catch { }
                _wmiWatcher = null;
            }

            _pollTimer?.Dispose();
            _pollTimer = null;
        }
    }

    public int ApplyRulesToCurrentlyRunning()
    {
        if (!_isEnabled())
            return 0;

        int applied = 0;
        var rules = _ruleStore.GetRules().Where(r => r.Enabled).ToList();
        if (rules.Count == 0)
            return 0;

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        var pid = proc.Id;
                        if (pid <= 4) continue;
                        string rawName = proc.ProcessName;
                        if (ProcessSafety.IsCriticalSystemProcess(pid, rawName))
                            continue;

                        string? fullPath = TryGetProcessPath(pid);
                        var exeName = CcdRule.NormalizeExeName(rawName);
                        var rule = _ruleStore.FindMatchingRule(exeName, fullPath);
                        if (rule is null)
                            continue;

                        var result = _affinityService.ApplyAffinity(pid, rawName, rule.Target);
                        if (result.Success)
                        {
                            _ruleStore.RecordRuleApplied(rule.Id);
                            applied++;
                        }
                        RuleApplied?.Invoke(this, new WatcherRuleEventArgs(rule, result, DateTimeOffset.UtcNow));
                    }
                    catch { }
                }
            }
        }
        catch { }

        return applied;
    }

    private bool TryStartWmiWatcher()
    {
        try
        {
            var query = new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace");
            var watcher = new ManagementEventWatcher(query);
            watcher.EventArrived += OnWmiProcessStarted;
            watcher.Start();
            _wmiWatcher = watcher;
            return true;
        }
        catch
        {
            // Non-admin users typically receive Access Denied on Win32_ProcessStartTrace -> fall back cleanly to 2s polling.
            return false;
        }
    }

    private void OnWmiProcessStarted(object sender, EventArrivedEventArgs e)
    {
        if (!_running || !_isEnabled())
            return;

        try
        {
            int pid = Convert.ToInt32(e.NewEvent.Properties["ProcessID"].Value);
            string procName = e.NewEvent.Properties["ProcessName"].Value?.ToString() ?? string.Empty;
            if (pid <= 4 || string.IsNullOrWhiteSpace(procName))
                return;

            // Brief delay lets newly created process finish initializing its image path cleanly.
            _ = Task.Run(async () =>
            {
                await Task.Delay(150);
                EvaluateProcess(pid, procName);
            });
        }
        catch { }
    }

    private void SeedExistingPids()
    {
        _seenPids.Clear();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try { _seenPids.Add(p.Id); }
                    catch { }
                }
            }
        }
        catch { }
    }

    private void PollNewProcesses()
    {
        if (!_running || _disposed)
            return;

        try
        {
            var currentPids = new HashSet<int>();
            var newlySeen = new List<(int Pid, string Name)>();

            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        int pid = proc.Id;
                        currentPids.Add(pid);
                        if (pid <= 4) continue;

                        if (!_seenPids.Contains(pid))
                        {
                            newlySeen.Add((pid, proc.ProcessName));
                        }
                    }
                    catch { }
                }
            }

            lock (_sync)
            {
                _seenPids.Clear();
                foreach (var id in currentPids)
                    _seenPids.Add(id);
            }

            if (!_isEnabled())
                return;

            foreach (var (pid, name) in newlySeen)
            {
                EvaluateProcess(pid, name);
            }
        }
        catch { }
    }

    private void EvaluateProcess(int pid, string rawName)
    {
        try
        {
            if (ProcessSafety.IsCriticalSystemProcess(pid, rawName))
                return;

            string exeName = CcdRule.NormalizeExeName(rawName);
            string? fullPath = TryGetProcessPath(pid);

            var rule = _ruleStore.FindMatchingRule(exeName, fullPath);
            if (rule is null)
                return;

            var result = _affinityService.ApplyAffinity(pid, rawName, rule.Target);
            if (result.Success)
            {
                _ruleStore.RecordRuleApplied(rule.Id);
            }

            RuleApplied?.Invoke(this, new WatcherRuleEventArgs(rule, result, DateTimeOffset.UtcNow));
        }
        catch { }
    }

    private static string? TryGetProcessPath(int pid)
    {
        IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
    }
}
