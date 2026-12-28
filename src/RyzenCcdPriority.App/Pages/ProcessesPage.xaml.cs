using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.App.ViewModels;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;

namespace RyzenCcdPriority.App.Pages;

public sealed partial class ProcessesPage : Page
{
    private readonly AppServices _services;
    private readonly ObservableCollection<ProcessRowViewModel> _displayedRows = new();
    private readonly Dictionary<int, ProcessRowViewModel> _rowCache = new();
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _drawerTimer;

    private string _searchQuery = string.Empty;
    private string _sortMode = "cpu";
    private bool _hideBackground;
    private int? _selectedPid;
    private bool _isRefreshing;
    private bool _initialized;

    public ProcessesPage()
    {
        _services = App.Services;
        InitializeComponent();

        ProcessListView.ItemsSource = _displayedRows;
        _hideBackground = _services.SettingsStore.Current.HideBackgroundSystemProcesses;
        HideBackgroundToggle.IsOn = _hideBackground;

        SetupHeaderSummary();
        _initialized = true;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += async (_, _) => await RefreshProcessesAsync();

        _drawerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _drawerTimer.Tick += async (_, _) => await UpdateVerificationDrawerAsync();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        WatcherModeText.Text = $"· Watcher: {_services.WatcherService.WatcherMode}";
        await RefreshProcessesAsync();
        _refreshTimer.Start();
        _drawerTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _refreshTimer.Stop();
        _drawerTimer.Stop();
        base.OnNavigatedFrom(e);
    }

    private void SetupHeaderSummary()
    {
        var topo = _services.Topology;
        CpuSummaryText.Text = $"{topo.CpuName} ({topo.TotalPhysicalCores}C / {topo.TotalLogicalProcessors}T)";

        if (topo.Ccd0 is not null)
            Ccd0SummaryText.Text = topo.Ccd0.DisplayLabel;

        if (topo.Ccd1 is not null)
        {
            Ccd1SummaryBadge.Visibility = Visibility.Visible;
            Ccd1SummaryText.Text = topo.Ccd1.DisplayLabel;
            SingleCcdInfoBar.IsOpen = false;
        }
        else
        {
            Ccd1SummaryBadge.Visibility = Visibility.Collapsed;
            SingleCcdInfoBar.IsOpen = true;
        }

        RestartAdminButton.Visibility = _services.IsAdministrator ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RefreshProcessesAsync()
    {
        if (_isRefreshing)
            return;

        _isRefreshing = true;
        try
        {
            var rules = _services.RuleStore.GetRules();
            var entries = await Task.Run(() => _services.AffinityService.GetRunningProcesses(rules));
            bool hasCcd1 = _services.Topology.Ccd1 is not null;

            var alivePids = new HashSet<int>();
            var pendingIcons = new List<(ProcessRowViewModel Row, byte[] Bytes)>();

            foreach (var entry in entries)
            {
                alivePids.Add(entry.Pid);
                if (_rowCache.TryGetValue(entry.Pid, out var existing))
                {
                    existing.UpdateFrom(entry);
                }
                else
                {
                    var row = new ProcessRowViewModel(entry, hasCcd1);
                    _rowCache[entry.Pid] = row;
                    if (entry.IconPngBytes is { Length: > 0 })
                        pendingIcons.Add((row, entry.IconPngBytes));
                }
            }

            foreach (var stalePid in _rowCache.Keys.Where(k => !alivePids.Contains(k)).ToList())
            {
                _rowCache.Remove(stalePid);
                if (_selectedPid == stalePid)
                {
                    _selectedPid = null;
                    VerificationDrawer.Visibility = Visibility.Collapsed;
                }
            }

            ApplyFilterAndSort();

            // Decode newly discovered process icons asynchronously off the hot path.
            foreach (var (row, bytes) in pendingIcons.Take(25))
            {
                var img = await UiHelpers.BytesToBitmapImageAsync(bytes);
                if (img != null)
                    row.IconImage = img;
            }
        }
        catch
        {
            // Keep UI alive across transient WMI / process races.
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void ApplyFilterAndSort()
    {
        IEnumerable<ProcessRowViewModel> query = _rowCache.Values;

        if (_hideBackground)
        {
            query = query.Where(p => !p.IsBackground || p.HasSavedRule || p.Assignment is CcdAssignmentTarget.Ccd0 or CcdAssignmentTarget.Ccd1);
        }

        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            var term = _searchQuery.Trim();
            query = query.Where(p =>
                p.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                p.ExecutableName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(term, StringComparison.Ordinal));
        }

        query = _sortMode switch
        {
            "name" => query.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Pid),
            "memory" => query.OrderByDescending(p => p.MemoryMB).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "rule" => query.OrderByDescending(p => p.HasSavedRule).ThenByDescending(p => p.CpuPercent).ThenBy(p => p.Name),
            _ => query.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.MemoryMB)
        };

        var desired = query.ToList();

        // In-place sync preserves scroll position and selection.
        int i = 0;
        for (; i < desired.Count; i++)
        {
            var target = desired[i];
            if (i < _displayedRows.Count)
            {
                if (!ReferenceEquals(_displayedRows[i], target))
                {
                    int existingIdx = _displayedRows.IndexOf(target);
                    if (existingIdx >= 0)
                        _displayedRows.Move(existingIdx, i);
                    else
                        _displayedRows.Insert(i, target);
                }
            }
            else
            {
                _displayedRows.Add(target);
            }
        }

        while (_displayedRows.Count > desired.Count)
        {
            _displayedRows.RemoveAt(_displayedRows.Count - 1);
        }

        if (ProcessCountText != null)
            ProcessCountText.Text = $"{_displayedRows.Count} shown · {_rowCache.Count} total";
    }

    private async Task ApplyTargetToPidAsync(int pid, CcdAssignmentTarget target)
    {
        if (!_rowCache.TryGetValue(pid, out var row))
            return;

        var result = await Task.Run(() => _services.AffinityService.ApplyAffinity(pid, row.Name, target));

        row.Assignment = result.VerifiedTarget;
        row.VerificationStatus = result.VerificationStatus;
        row.VerificationText = result.VerificationLabel;
        row.ActiveAffinityMask = result.ReadbackMask;
        row.NotifyComputedProperties();

        if (!result.Success)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"Could not assign {row.Name}",
                Content = result.ErrorMessage ?? "The operating system rejected the affinity change.",
                CloseButtonText = "OK"
            };
            await dialog.ShowAsync();
        }
        else if (_selectedPid == pid)
        {
            await UpdateVerificationDrawerAsync();
        }
    }

    private async Task UpdateVerificationDrawerAsync()
    {
        if (_selectedPid is null || !_rowCache.TryGetValue(_selectedPid.Value, out var row))
        {
            VerificationDrawer.Visibility = Visibility.Collapsed;
            return;
        }

        VerificationDrawer.Visibility = Visibility.Visible;
        var snap = await Task.Run(() => _services.AffinityService.CaptureVerificationSnapshot(row.Pid, row.Name));

        DrawerProcessTitle.Text = $"{snap.ProcessName} (PID {snap.Pid})";
        DrawerVerifyText.Text = snap.VerificationLabel;

        var (fg, bg, border, _) = UiHelpers.GetBadgeStyle(row.Assignment);
        DrawerVerifyText.Foreground = fg;
        DrawerVerifyBadge.Background = bg;
        DrawerVerifyBadge.BorderBrush = border;

        DrawerMaskText.Text = snap.ActiveAffinityMask != 0
            ? $"Active Mask: 0x{snap.ActiveAffinityMask:X}  /  System Mask: 0x{snap.SystemAffinityMask:X}"
            : snap.ErrorMessage ?? "Affinity mask unavailable";

        int c0 = snap.Ccd0ThreadCount;
        int c1 = snap.Ccd1ThreadCount;
        DrawerThreadSummary.Text = _services.Topology.HasMultipleCcds
            ? $"Ideal Threads · CCD0: {c0}  |  CCD1: {c1}  (Total: {snap.TotalThreadCount})"
            : $"Ideal Threads · CCD0: {c0}  (Total: {snap.TotalThreadCount})";

        Ccd0ThreadCol.Width = new GridLength(Math.Max(c0, c1 == 0 ? 1 : 0), GridUnitType.Star);
        Ccd1ThreadCol.Width = new GridLength(Math.Max(0, c1), GridUnitType.Star);

        CoreActivityBarsPanel.Children.Clear();
        foreach (var core in snap.CoreActivities)
        {
            var isCcd0 = core.CcdIndex == 0;
            var accent = isCcd0 ? UiHelpers.Ccd0Fg : UiHelpers.Ccd1Fg;
            var fillPct = Math.Clamp(core.UtilizationPercent, 2, 100);
            var barHeight = 28.0 * (fillPct / 100.0);

            var col = new StackPanel { Width = 28, Spacing = 2 };
            var barContainer = new Grid
            {
                Height = 28,
                Width = 18,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 148, 163, 184)),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            barContainer.Children.Add(new Border
            {
                Height = barHeight,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = accent,
                CornerRadius = new CornerRadius(2)
            });

            ToolTipService.SetToolTip(col, $"T{core.GlobalIndex} (CCD{core.CcdIndex}) · CPU: {core.UtilizationPercent:0.0}% · Ideal threads: {core.AssignedIdealThreadCount}");

            col.Children.Add(barContainer);
            col.Children.Add(new TextBlock
            {
                Text = $"T{core.GlobalIndex}",
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = core.AssignedIdealThreadCount > 0 ? accent : UiHelpers.ProtectedFg
            });

            CoreActivityBarsPanel.Children.Add(col);
        }
    }

    private async void SetAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
            await ApplyTargetToPidAsync(pid, CcdAssignmentTarget.All);
    }

    private async void SetCcd0Button_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
            await ApplyTargetToPidAsync(pid, CcdAssignmentTarget.Ccd0);
    }

    private async void SetCcd1Button_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
            await ApplyTargetToPidAsync(pid, CcdAssignmentTarget.Ccd1);
    }

    private void PinRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int pid } || !_rowCache.TryGetValue(pid, out var row))
            return;

        if (row.HasSavedRule)
        {
            _services.RuleStore.RemoveRuleByExe(row.ExecutableName);
            row.HasSavedRule = false;
            row.SavedRuleTarget = null;
        }
        else
        {
            var target = row.Assignment is CcdAssignmentTarget.Ccd0 or CcdAssignmentTarget.Ccd1
                ? row.Assignment
                : CcdAssignmentTarget.Ccd0;

            _services.RuleStore.UpsertRule(row.ExecutableName, target, row.ExecutablePath, RuleMatchMode.ExecutableName);
            row.HasSavedRule = true;
            row.SavedRuleTarget = target;
        }

        row.NotifyComputedProperties();
    }

    private async void ProcessListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProcessListView.SelectedItem is ProcessRowViewModel row)
        {
            _selectedPid = row.Pid;
            await UpdateVerificationDrawerAsync();
        }
    }

    private void CloseDrawer_Click(object sender, RoutedEventArgs e)
    {
        _selectedPid = null;
        ProcessListView.SelectedItem = null;
        VerificationDrawer.Visibility = Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        _searchQuery = sender.Text ?? string.Empty;
        ApplyFilterAndSort();
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        if (SortCombo?.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _sortMode = tag;
            ApplyFilterAndSort();
        }
    }

    private void HideBackgroundToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        _hideBackground = HideBackgroundToggle.IsOn;
        var s = _services.SettingsStore.Current;
        s.HideBackgroundSystemProcesses = _hideBackground;
        _services.SettingsStore.Save(s);
        ApplyFilterAndSort();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshProcessesAsync();
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.TryRestartAsAdmin())
        {
            ((App)Application.Current).ShutdownCompletely();
        }
    }
}
