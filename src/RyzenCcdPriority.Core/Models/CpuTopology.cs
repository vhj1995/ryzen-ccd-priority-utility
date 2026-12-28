namespace RyzenCcdPriority.Core.Models;

public enum CcdAssignmentTarget
{
    All = 0,
    Ccd0 = 1,
    Ccd1 = 2,
    Custom = 3,
    Protected = 4,
    Unknown = 5
}

public enum CcdVerificationStatus
{
    VerifiedAll,
    VerifiedCcd0,
    VerifiedCcd1,
    Custom,
    Default,
    Protected,
    Error
}

public sealed record LogicalProcessorRef(
    ushort Group,
    int LocalIndex,
    int GlobalIndex,
    int PhysicalCoreIndex,
    bool IsSmtSibling);

public sealed record CoreInfo(
    int PhysicalCoreIndex,
    int CcdIndex,
    ushort Group,
    nuint AffinityMask,
    IReadOnlyList<LogicalProcessorRef> Threads,
    byte EfficiencyClass);

public sealed record CcdInfo(
    int Index,
    string Name,
    string DisplayLabel,
    string ThreadRangeLabel,
    ushort Group,
    nuint AffinityMask,
    int L3CacheSizeBytes,
    int PhysicalCoreCount,
    int LogicalProcessorCount,
    bool Is3DVcache,
    bool IsFrequencyPreferred,
    IReadOnlyList<CoreInfo> Cores,
    IReadOnlyList<LogicalProcessorRef> LogicalProcessors)
{
    public double L3CacheSizeMB => Math.Round(L3CacheSizeBytes / (1024.0 * 1024.0), 1);

    public string AffinityMaskHex => $"0x{AffinityMask:X}";
}

public sealed record ProcessorGroupInfo(
    ushort Group,
    int MaximumProcessorCount,
    int ActiveProcessorCount,
    nuint ActiveProcessorMask);

public sealed record CpuTopology(
    string CpuName,
    string Vendor,
    int TotalPhysicalCores,
    int TotalLogicalProcessors,
    int ProcessorGroupCount,
    bool HasMultiGroup,
    bool HasMultipleCcds,
    bool Has3DVcacheDetection,
    IReadOnlyList<ProcessorGroupInfo> Groups,
    IReadOnlyList<CcdInfo> Ccds,
    nuint AllProcessorsMaskGroup0,
    string DetectionSource)
{
    public CcdInfo? Ccd0 => Ccds.Count > 0 ? Ccds[0] : null;
    public CcdInfo? Ccd1 => Ccds.Count > 1 ? Ccds[1] : null;
    public int TotalL3CacheMB => (int)Math.Round(Ccds.Sum(c => c.L3CacheSizeBytes) / (1024.0 * 1024.0));
}
