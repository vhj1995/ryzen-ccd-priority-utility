using System.Diagnostics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace RyzenCcdPriority.App.Pages;

public sealed partial class RulesPage : Page
{
    private readonly AppServices _services;

    public RulesPage()
    {
        _services = App.Services;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _services.RuleStore.RulesChanged += OnRulesChanged;
        RenderRules();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _services.RuleStore.RulesChanged -= OnRulesChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnRulesChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderRules);
    }

    private void RenderRules()
    {
        RulesSubtitleText.Text = $"Persisted locally at {_services.RuleStore.FilePath} · Watcher: {_services.WatcherService.WatcherMode}";
        RulesListPanel.Children.Clear();

        var rules = _services.RuleStore.GetRules();
        EmptyStatePanel.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var rule in rules)
        {
            var row = new Grid
            {
                Padding = new Thickness(16, 10, 16, 10),
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

            // Name & optional full path
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            nameStack.Children.Add(new TextBlock { Text = rule.ExecutableName, FontSize = 13.5, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrWhiteSpace(rule.FullPath))
            {
                nameStack.Children.Add(new TextBlock
                {
                    Text = rule.FullPath,
                    FontSize = 11,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorTertiaryBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            Grid.SetColumn(nameStack, 0);
            row.Children.Add(nameStack);

            // Match mode pill
            var modeText = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Background = UiHelpers.ProtectedBg,
                BorderBrush = UiHelpers.ProtectedBorder,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = rule.MatchMode == RuleMatchMode.FullPath ? "Full Path" : "Exe Name",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                }
            };
            Grid.SetColumn(modeText, 1);
            row.Children.Add(modeText);

            // Target selector
            var combo = new ComboBox { Width = 122, VerticalAlignment = VerticalAlignment.Center };
            combo.Items.Add(new ComboBoxItem { Content = "All (Default)", Tag = CcdAssignmentTarget.All });
            combo.Items.Add(new ComboBoxItem { Content = "CCD0", Tag = CcdAssignmentTarget.Ccd0 });
            combo.Items.Add(new ComboBoxItem { Content = "CCD1", Tag = CcdAssignmentTarget.Ccd1, IsEnabled = _services.Topology.Ccd1 is not null });

            combo.SelectedIndex = rule.Target switch
            {
                CcdAssignmentTarget.Ccd0 => 1,
                CcdAssignmentTarget.Ccd1 => 2,
                _ => 0
            };

            var capturedRule = rule;
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem ci && ci.Tag is CcdAssignmentTarget target)
                {
                    capturedRule.Target = target;
                    _services.RuleStore.UpdateRule(capturedRule);
                }
            };
            Grid.SetColumn(combo, 2);
            row.Children.Add(combo);

            // Applied stats
            var appliedStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            appliedStack.Children.Add(new TextBlock { Text = $"{rule.AppliedCount}×", FontSize = 12.5, FontWeight = FontWeights.Medium });
            appliedStack.Children.Add(new TextBlock
            {
                Text = rule.LastAppliedAt.HasValue ? rule.LastAppliedAt.Value.ToLocalTime().ToString("g") : "Never",
                FontSize = 10.5,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorTertiaryBrush"]
            });
            Grid.SetColumn(appliedStack, 3);
            row.Children.Add(appliedStack);

            // Enabled toggle
            var toggle = new ToggleSwitch
            {
                IsOn = rule.Enabled,
                OnContent = "",
                OffContent = "",
                MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Toggled += (_, _) =>
            {
                capturedRule.Enabled = toggle.IsOn;
                _services.RuleStore.UpdateRule(capturedRule);
            };
            Grid.SetColumn(toggle, 4);
            row.Children.Add(toggle);

            // Delete button
            var delBtn = new Button
            {
                Padding = new Thickness(8, 6, 8, 6),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new FontIcon { Glyph = "\uE74D", FontSize = 14, Foreground = UiHelpers.ErrorFg }
            };
            ToolTipService.SetToolTip(delBtn, "Delete rule");
            delBtn.Click += (_, _) => _services.RuleStore.RemoveRule(capturedRule.Id);
            Grid.SetColumn(delBtn, 5);
            row.Children.Add(delBtn);

            RulesListPanel.Children.Add(row);
        }
    }

    private async void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var exeBox = new TextBox { PlaceholderText = "e.g., Photoshop.exe", Header = "Executable Name" };
        var pathBox = new TextBox { PlaceholderText = "Optional full path for exact matching", Header = "Full Path (optional)" };
        var browseBtn = new Button { Content = "Browse .exe..." };
        browseBtn.Click += async (_, _) =>
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".exe");
            var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance!);
            InitializeWithWindow.Initialize(picker, hwnd);
            var file = await picker.PickSingleFileAsync();
            if (file != null)
            {
                exeBox.Text = file.Name;
                pathBox.Text = file.Path;
            }
        };

        var matchCombo = new ComboBox { Header = "Match Mode", HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
        matchCombo.Items.Add(new ComboBoxItem { Content = "Executable Name (recommended)", Tag = RuleMatchMode.ExecutableName });
        matchCombo.Items.Add(new ComboBoxItem { Content = "Full Executable Path", Tag = RuleMatchMode.FullPath });

        var targetCombo = new ComboBox { Header = "Target CCD", HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
        targetCombo.Items.Add(new ComboBoxItem { Content = "CCD0", Tag = CcdAssignmentTarget.Ccd0 });
        targetCombo.Items.Add(new ComboBoxItem { Content = "CCD1", Tag = CcdAssignmentTarget.Ccd1, IsEnabled = _services.Topology.Ccd1 is not null });
        targetCombo.Items.Add(new ComboBoxItem { Content = "All (Default)", Tag = CcdAssignmentTarget.All });

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(exeBox);
        panel.Children.Add(pathBox);
        panel.Children.Add(browseBtn);
        panel.Children.Add(matchCombo);
        panel.Children.Add(targetCombo);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Add Auto-Apply CCD Rule",
            Content = panel,
            PrimaryButtonText = "Save Rule",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var exe = exeBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(exe))
            {
                ShowBanner(InfoBarSeverity.Warning, "Executable name is required.");
                return;
            }

            if (ProcessSafety.IsCriticalSystemProcess(-1, exe))
            {
                ShowBanner(InfoBarSeverity.Error, $"{exe} is on the critical Windows safety blocklist and cannot be modified.");
                return;
            }

            var mode = (matchCombo.SelectedItem as ComboBoxItem)?.Tag as RuleMatchMode? ?? RuleMatchMode.ExecutableName;
            var target = (targetCombo.SelectedItem as ComboBoxItem)?.Tag as CcdAssignmentTarget? ?? CcdAssignmentTarget.Ccd0;

            _services.RuleStore.UpsertRule(exe, target, pathBox.Text?.Trim(), mode);
            ShowBanner(InfoBarSeverity.Success, $"Saved rule: {CcdRule.NormalizeExeName(exe)} → {UiHelpers.FormatTargetDisplay(target)}");
        }
    }

    private async void ApplyAllRules_Click(object sender, RoutedEventArgs e)
    {
        int count = await Task.Run(() => _services.WatcherService.ApplyRulesToCurrentlyRunning());
        ShowBanner(InfoBarSeverity.Success, count > 0
            ? $"Applied saved rules to {count} running process(es)."
            : "No matching running processes needed updates.");
    }

    private void OpenRulesFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppPaths.EnsureDataDirectory();
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    private void ShowBanner(InfoBarSeverity severity, string message)
    {
        RulesInfoBar.Severity = severity;
        RulesInfoBar.Message = message;
        RulesInfoBar.IsOpen = true;
    }
}
