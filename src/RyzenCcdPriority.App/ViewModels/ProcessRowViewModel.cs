using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RyzenCcdPriority.App.Helpers;
using RyzenCcdPriority.Core.Models;

namespace RyzenCcdPriority.App.ViewModels;

public sealed class ProcessRowViewModel : ObservableObject
{
    public int Pid { get; }
    public string Name { get; }
    public string ExecutableName { get; }
    public string? ExecutablePath { get; }
    public bool IsProtected { get; }
    public bool IsCritical { get; }
    public bool IsBackground { get; }
    public bool HasCcd1 { get; }
    public string? ProtectionReason { get; }

    private double _cpuPercent;
    public double CpuPercent { get => _cpuPercent; set => SetProperty(ref _cpuPercent, value); }

    private double _memoryMB;
    public double MemoryMB { get => _memoryMB; set => SetProperty(ref _memoryMB, value); }

    private CcdAssignmentTarget _assignment;
    public CcdAssignmentTarget Assignment { get => _assignment; set => SetProperty(ref _assignment, value); }

    private CcdVerificationStatus _verificationStatus;
    public CcdVerificationStatus VerificationStatus { get => _verificationStatus; set => SetProperty(ref _verificationStatus, value); }

    private string _verificationText;
    public string VerificationText { get => _verificationText; set => SetProperty(ref _verificationText, value); }

    private nuint _activeAffinityMask;
    public nuint ActiveAffinityMask { get => _activeAffinityMask; set => SetProperty(ref _activeAffinityMask, value); }

    private bool _hasSavedRule;
    public bool HasSavedRule { get => _hasSavedRule; set => SetProperty(ref _hasSavedRule, value); }

    private CcdAssignmentTarget? _savedRuleTarget;
    public CcdAssignmentTarget? SavedRuleTarget { get => _savedRuleTarget; set => SetProperty(ref _savedRuleTarget, value); }

    private BitmapImage? _iconImage;
    public BitmapImage? IconImage
    {
        get => _iconImage;
        set
        {
            if (SetProperty(ref _iconImage, value))
            {
                OnPropertyChanged(nameof(FallbackIconVisibility));
            }
        }
    }

    public ProcessRowViewModel(ProcessEntry entry, bool hasCcd1)
    {
        Pid = entry.Pid;
        Name = entry.Name;
        ExecutableName = entry.ExecutableName;
        ExecutablePath = entry.ExecutablePath;
        IsProtected = entry.IsProtected;
        IsCritical = entry.IsCriticalSystemProcess;
        IsBackground = entry.IsBackgroundProcess;
        HasCcd1 = hasCcd1;
        ProtectionReason = entry.ProtectionReason;

        _cpuPercent = entry.CpuPercent;
        _memoryMB = entry.MemoryMB;
        _assignment = entry.Assignment;
        _verificationStatus = entry.VerificationStatus;
        _verificationText = entry.VerificationText;
        _activeAffinityMask = entry.ActiveAffinityMask;
        _hasSavedRule = entry.HasSavedRule;
        _savedRuleTarget = entry.SavedRuleTarget;
    }

    public void UpdateFrom(ProcessEntry entry)
    {
        CpuPercent = entry.CpuPercent;
        MemoryMB = entry.MemoryMB;
        Assignment = entry.Assignment;
        VerificationStatus = entry.VerificationStatus;
        VerificationText = entry.VerificationText;
        ActiveAffinityMask = entry.ActiveAffinityMask;
        HasSavedRule = entry.HasSavedRule;
        SavedRuleTarget = entry.SavedRuleTarget;

        NotifyComputedProperties();
    }

    public void NotifyComputedProperties()
    {
        OnPropertyChanged(nameof(CpuDisplay));
        OnPropertyChanged(nameof(MemoryDisplay));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(BadgeForeground));
        OnPropertyChanged(nameof(BadgeBackground));
        OnPropertyChanged(nameof(BadgeBorder));
        OnPropertyChanged(nameof(BadgeGlyph));
        OnPropertyChanged(nameof(BadgeGlyphVisibility));
        OnPropertyChanged(nameof(VerificationTooltip));
        OnPropertyChanged(nameof(PinGlyph));
        OnPropertyChanged(nameof(PinForeground));
        OnPropertyChanged(nameof(RuleTooltip));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(CanToggleCcd1));
        OnPropertyChanged(nameof(CanPinRule));
        OnPropertyChanged(nameof(AllButtonBg));
        OnPropertyChanged(nameof(AllButtonFg));
        OnPropertyChanged(nameof(AllButtonBorder));
        OnPropertyChanged(nameof(Ccd0ButtonBg));
        OnPropertyChanged(nameof(Ccd0ButtonFg));
        OnPropertyChanged(nameof(Ccd0ButtonBorder));
        OnPropertyChanged(nameof(Ccd1ButtonBg));
        OnPropertyChanged(nameof(Ccd1ButtonFg));
        OnPropertyChanged(nameof(Ccd1ButtonBorder));
    }

    public Visibility FallbackIconVisibility => IconImage is null ? Visibility.Visible : Visibility.Collapsed;
    public string CpuDisplay => $"{CpuPercent:0.0}%";
    public string MemoryDisplay => MemoryMB >= 1024 ? $"{MemoryMB / 1024.0:0.0} GB" : $"{MemoryMB:0.0} MB";

    public bool CanToggle => !IsProtected && !IsCritical;
    public bool CanToggleCcd1 => CanToggle && HasCcd1;
    public bool CanPinRule => !IsCritical;

    public string BadgeText => UiHelpers.GetBadgeStyle(Assignment).ShortLabel;
    public SolidColorBrush BadgeForeground => UiHelpers.GetBadgeStyle(Assignment).Fg;
    public SolidColorBrush BadgeBackground => UiHelpers.GetBadgeStyle(Assignment).Bg;
    public SolidColorBrush BadgeBorder => UiHelpers.GetBadgeStyle(Assignment).Border;

    public string BadgeGlyph => IsProtected ? "\uE72E" : VerificationStatus is CcdVerificationStatus.VerifiedCcd0 or CcdVerificationStatus.VerifiedCcd1 ? "\uE73E" : "";
    public Visibility BadgeGlyphVisibility => string.IsNullOrEmpty(BadgeGlyph) ? Visibility.Collapsed : Visibility.Visible;

    public string VerificationTooltip => IsProtected
        ? ProtectionReason ?? "Protected process"
        : $"{VerificationText} · Mask: 0x{ActiveAffinityMask:X}";

    public string PinGlyph => HasSavedRule ? "\uE718" : "\uE840";
    public SolidColorBrush PinForeground => HasSavedRule
        ? SavedRuleTarget == CcdAssignmentTarget.Ccd0 ? UiHelpers.Ccd0Fg
            : SavedRuleTarget == CcdAssignmentTarget.Ccd1 ? UiHelpers.Ccd1Fg
            : UiHelpers.AllFg
        : UiHelpers.ProtectedFg;

    public string RuleTooltip => HasSavedRule
        ? $"Saved rule: {ExecutableName} → {UiHelpers.FormatTargetDisplay(SavedRuleTarget ?? CcdAssignmentTarget.All)} (click to remove)"
        : "Save current assignment as persistent auto-apply rule";

    private static readonly SolidColorBrush TransparentBg = new(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush SubtleBorder = new(Windows.UI.Color.FromArgb(45, 148, 163, 184));
    private static readonly SolidColorBrush DefaultText = new(Windows.UI.Color.FromArgb(200, 148, 163, 184));

    public SolidColorBrush AllButtonBg => Assignment == CcdAssignmentTarget.All ? UiHelpers.AllBg : TransparentBg;
    public SolidColorBrush AllButtonFg => Assignment == CcdAssignmentTarget.All ? UiHelpers.AllFg : DefaultText;
    public SolidColorBrush AllButtonBorder => Assignment == CcdAssignmentTarget.All ? UiHelpers.AllBorder : SubtleBorder;

    public SolidColorBrush Ccd0ButtonBg => Assignment == CcdAssignmentTarget.Ccd0 ? UiHelpers.Ccd0Bg : TransparentBg;
    public SolidColorBrush Ccd0ButtonFg => Assignment == CcdAssignmentTarget.Ccd0 ? UiHelpers.Ccd0Fg : DefaultText;
    public SolidColorBrush Ccd0ButtonBorder => Assignment == CcdAssignmentTarget.Ccd0 ? UiHelpers.Ccd0Border : SubtleBorder;

    public SolidColorBrush Ccd1ButtonBg => Assignment == CcdAssignmentTarget.Ccd1 ? UiHelpers.Ccd1Bg : TransparentBg;
    public SolidColorBrush Ccd1ButtonFg => Assignment == CcdAssignmentTarget.Ccd1 ? UiHelpers.Ccd1Fg : DefaultText;
    public SolidColorBrush Ccd1ButtonBorder => Assignment == CcdAssignmentTarget.Ccd1 ? UiHelpers.Ccd1Border : SubtleBorder;
}
