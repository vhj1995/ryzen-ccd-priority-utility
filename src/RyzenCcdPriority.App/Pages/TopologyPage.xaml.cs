using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.App.Pages;

public sealed partial class TopologyPage : Page
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<int, (Border Bar, TextBlock Label)> _threadUiMap = new();

    public TopologyPage()
    {
        _services = App.Services;
        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await UpdateUtilizationAsync();

        RenderTopology();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await UpdateUtilizationAsync();
        _timer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer.Stop();
        base.OnNavigatedFrom(e);
    }

    private void RenderTopology()
    {
        var topo = _services.Topology;
        CpuNameText.Text = topo.CpuName;
        CpuMetaText.Text = $"Vendor: {topo.Vendor}  ·  Detected CCDs: {topo.Ccds.Count}  ·  3D V-Cache Detection: {(topo.Has3DVcacheDetection ? "Active (asymmetric L3 / X3D)" : "Symmetric / Standard")}";
        DetectionSourceText.Text = $"Source: {topo.DetectionSource}";

        StatCoresText.Text = topo.TotalPhysicalCores.ToString();
        StatThreadsText.Text = topo.TotalLogicalProcessors.ToString();
        StatL3Text.Text = topo.TotalL3CacheMB > 0 ? $"{topo.TotalL3CacheMB} MB" : "—";
        StatGroupsText.Text = topo.ProcessorGroupCount.ToString();

        TopologyInfoBar.IsOpen = !topo.HasMultipleCcds;

        CcdGrid.Children.Clear();
        CcdGrid.ColumnDefinitions.Clear();
        CcdGrid.RowDefinitions.Clear();
        _threadUiMap.Clear();

        int cols = topo.Ccds.Count == 1 ? 1 : 2;
        for (int c = 0; c < cols; c++)
            CcdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        int rows = (int)Math.Ceiling(topo.Ccds.Count / (double)cols);
        for (int r = 0; r < rows; r++)
            CcdGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < topo.Ccds.Count; i++)
        {
            var ccd = topo.Ccds[i];
            var card = BuildCcdCard(ccd);
            Grid.SetColumn(card, i % cols);
            Grid.SetRow(card, i / cols);
            CcdGrid.Children.Add(card);
        }
    }

    private Border BuildCcdCard(CcdInfo ccd)
    {
        bool isCcd0 = ccd.Index == 0;
        var accent = isCcd0 ? UiHelpers.Ccd0Fg : UiHelpers.Ccd1Fg;
        var softBg = isCcd0 ? UiHelpers.Ccd0Bg : UiHelpers.Ccd1Bg;
        var border = isCcd0 ? UiHelpers.Ccd0Border : UiHelpers.Ccd1Border;

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["SectionCardStyle"],
            BorderBrush = border
        };

        var root = new StackPanel { Spacing = 12 };

        // Header
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Spacing = 2 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(new TextBlock { Text = ccd.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = accent });

        if (ccd.Is3DVcache)
        {
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Background = softBg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "3D V-CACHE", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = accent }
            });
        }
        else if (ccd.IsFrequencyPreferred)
        {
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Background = softBg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "FREQUENCY", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = accent }
            });
        }

        titleStack.Children.Add(titleRow);
        titleStack.Children.Add(new TextBlock
        {
            Text = $"Threads {ccd.ThreadRangeLabel}  ·  {ccd.PhysicalCoreCount} Cores / {ccd.LogicalProcessorCount} Logical  ·  Group {ccd.Group}",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });
        header.Children.Add(titleStack);

        var rightMeta = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        rightMeta.Children.Add(new TextBlock
        {
            Text = ccd.L3CacheSizeMB > 0 ? $"{ccd.L3CacheSizeMB:0.#} MB L3" : "L3 N/A",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right
        });
        rightMeta.Children.Add(new TextBlock
        {
            Text = $"Mask: {ccd.AffinityMaskHex}",
            FontSize = 11.5,
            Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"],
            HorizontalAlignment = HorizontalAlignment.Right
        });
        Grid.SetColumn(rightMeta, 1);
        header.Children.Add(rightMeta);

        root.Children.Add(header);

        // Visual core grid
        var coresPanel = new VariableSizedWrapGrid
        {
            Orientation = Orientation.Horizontal,
            MaximumRowsOrColumns = 4,
            ItemWidth = 132,
            ItemHeight = 82
        };

        foreach (var core in ccd.Cores)
        {
            var coreCard = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(6),
                Background = softBg,
                BorderBrush = border,
                BorderThickness = new Thickness(1)
            };

            var stack = new StackPanel { Spacing = 5 };
            stack.Children.Add(new TextBlock
            {
                Text = $"Core {core.PhysicalCoreIndex}",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = accent
            });

            foreach (var lp in core.Threads)
            {
                var tRow = new Grid { ColumnSpacing = 6 };
                tRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                tRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                tRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

                tRow.Children.Add(new TextBlock
                {
                    Text = $"T{lp.GlobalIndex}",
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var track = new Border
                {
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(48, 148, 163, 184)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var fill = new Border
                {
                    Height = 6,
                    Width = 0,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    CornerRadius = new CornerRadius(3),
                    Background = accent
                };
                track.Child = fill;
                Grid.SetColumn(track, 1);
                tRow.Children.Add(track);

                var pctText = new TextBlock
                {
                    Text = "0%",
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
                };
                Grid.SetColumn(pctText, 2);
                tRow.Children.Add(pctText);

                _threadUiMap[lp.GlobalIndex] = (fill, pctText);
                stack.Children.Add(tRow);
            }

            coreCard.Child = stack;
            coresPanel.Children.Add(coreCard);
        }

        root.Children.Add(coresPanel);
        card.Child = root;
        return card;
    }

    private async Task UpdateUtilizationAsync()
    {
        var utils = await Task.Run(() => _services.AffinityService.SamplePerCoreUtilization());
        foreach (var (globalIdx, (bar, label)) in _threadUiMap)
        {
            double pct = utils.TryGetValue(globalIdx, out var v) ? v : 0;
            bar.Width = Math.Clamp(pct / 100.0 * 44.0, 2, 44);
            label.Text = $"{pct:0}%";
        }
    }
}
