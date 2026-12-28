namespace RyzenCcdPriority.Core.Models;

public sealed record ProcessEntry(
    int Pid,
    string Name,
    string ExecutableName,
    string? ExecutablePath,
    double CpuPercent,
    double MemoryMB,
    CcdAssignmentTarget Assignment,
    CcdVerificationStatus VerificationStatus,
    string VerificationText,
    nuint ActiveAffinityMask,
    nuint SystemAffinityMask,
    ushort PrimaryGroup,
    bool IsProtected,
    bool IsCriticalSystemProcess,
    bool IsBackgroundProcess,
    string? ProtectionReason,
    bool HasSavedRule,
    CcdAssignmentTarget? SavedRuleTarget,
    byte[]? IconPngBytes);

public sealed record AffinityApplyResult(
    bool Success,
    int Pid,
    string ProcessName,
    CcdAssignmentTarget RequestedTarget,
    CcdAssignmentTarget VerifiedTarget,
    CcdVerificationStatus VerificationStatus,
    nuint RequestedMask,
    nuint ReadbackMask,
    string VerificationLabel,
    string? ErrorMessage);

public sealed record ThreadPlacementInfo(
    int ThreadId,
    ushort Group,
    int IdealProcessorLocal,
    int IdealProcessorGlobal,
    int CcdIndex);

public sealed record CoreActivitySnapshot(
    int GlobalIndex,
    ushort Group,
    int LocalIndex,
    int CcdIndex,
    double UtilizationPercent,
    int AssignedIdealThreadCount);

public sealed record ProcessVerificationSnapshot(
    int Pid,
    string ProcessName,
    bool IsAccessible,
    string? ErrorMessage,
    nuint ActiveAffinityMask,
    nuint SystemAffinityMask,
    CcdVerificationStatus VerificationStatus,
    string VerificationLabel,
    int TotalThreadCount,
    int Ccd0ThreadCount,
    int Ccd1ThreadCount,
    int OtherThreadCount,
    IReadOnlyList<CoreActivitySnapshot> CoreActivities,
    DateTimeOffset CapturedAt);
