using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Native;

namespace RyzenCcdPriority.Core.Services;

public sealed record GroupAffinityRecord(ushort Group, nuint Mask);

public sealed record CacheSliceRecord(
    int Level,
    int CacheType,
    int CacheSizeBytes,
    IReadOnlyList<GroupAffinityRecord> GroupMasks);

public sealed record PhysicalCoreRecord(
    byte EfficiencyClass,
    IReadOnlyList<GroupAffinityRecord> GroupMasks);

public sealed class TopologyDetector
{
    public CpuTopology Detect()
    {
        var (cpuName, vendor) = ReadCpuBrandFromRegistry();
        var groups = ReadProcessorGroups();
        var caches = ReadL3CacheSlices();
        var cores = ReadPhysicalCores();

        return BuildTopology(cpuName, vendor, groups, caches, cores, "GetLogicalProcessorInformationEx (L3 Cache)");
    }

    public static CpuTopology BuildTopology(
        string cpuName,
        string vendor,
        IReadOnlyList<ProcessorGroupInfo> groups,
        IReadOnlyList<CacheSliceRecord> l3Caches,
        IReadOnlyList<PhysicalCoreRecord> physicalCores,
        string detectionSource)
    {
        var effectiveGroups = groups.Count > 0
            ? groups.OrderBy(g => g.Group).ToList()
            : new List<ProcessorGroupInfo>
            {
                new(0, Environment.ProcessorCount, Environment.ProcessorCount, ComputeFallbackAllMask(Environment.ProcessorCount))
            };

        // Compute global logical processor offsets per group.
        var groupBaseOffset = new Dictionary<ushort, int>();
        int runningOffset = 0;
        foreach (var g in effectiveGroups)
        {
            groupBaseOffset[g.Group] = runningOffset;
            runningOffset += g.ActiveProcessorCount > 0 ? g.ActiveProcessorCount : BitOperations.PopCount(g.ActiveProcessorMask);
        }

        // Assign each physical core an index and map (group, localIndex) -> (physicalCoreIndex, isSmtSibling, efficiencyClass)
        var logicalToCore = new Dictionary<(ushort Group, int LocalIndex), (int CoreIndex, bool IsSmt, byte EffClass)>();
        var coreDefinitions = new List<(int CoreIndex, byte EffClass, ushort Group, nuint Mask, List<int> LocalThreads)>();

        int nextCoreIndex = 0;
        foreach (var core in physicalCores)
        {
            foreach (var gm in core.GroupMasks)
            {
                var threads = EnumerateSetBits(gm.Mask);
                if (threads.Count == 0)
                    continue;

                var idx = nextCoreIndex++;
                for (int i = 0; i < threads.Count; i++)
                {
                    logicalToCore[(gm.Group, threads[i])] = (idx, i > 0, core.EfficiencyClass);
                }
                coreDefinitions.Add((idx, core.EfficiencyClass, gm.Group, gm.Mask, threads));
            }
        }

        // Filter to unified L3 cache slices (each CCD on Zen 2/3/4/5 shares one unified L3 cache slice).
        var validL3 = l3Caches
            .Where(c => c.Level == 3 && c.CacheType == NativeMethods.CacheUnified && c.GroupMasks.Any(g => g.Mask != 0))
            .Select(c => new
            {
                c.CacheSizeBytes,
                PrimaryGroup = c.GroupMasks.OrderBy(g => g.Group).First().Group,
                CombinedMask = c.GroupMasks
                    .Where(g => g.Group == c.GroupMasks.OrderBy(x => x.Group).First().Group)
                    .Aggregate((nuint)0, (acc, x) => acc | x.Mask),
                FirstBitGlobal = GetFirstGlobalBit(c.GroupMasks.OrderBy(g => g.Group).First(), groupBaseOffset),
                GroupMasks = c.GroupMasks
            })
            .OrderBy(c => c.PrimaryGroup)
            .ThenBy(c => c.FirstBitGlobal)
            .ToList();

        // Fallback if L3 cache enumeration returned nothing (rare virtualized environments).
        if (validL3.Count == 0)
        {
            var g0 = effectiveGroups[0];
            validL3.Add(new
            {
                CacheSizeBytes = 0,
                PrimaryGroup = g0.Group,
                CombinedMask = g0.ActiveProcessorMask != 0 ? g0.ActiveProcessorMask : ComputeFallbackAllMask(Environment.ProcessorCount),
                FirstBitGlobal = 0,
                GroupMasks = (IReadOnlyList<GroupAffinityRecord>)new[] { new GroupAffinityRecord(g0.Group, g0.ActiveProcessorMask) }
            });
            detectionSource = "Fallback (single group)";
        }

        // Deduplicate identical (group, mask) slices just in case firmware reports duplicates.
        var dedupL3 = validL3
            .GroupBy(x => (x.PrimaryGroup, x.CombinedMask))
            .Select(g => g.OrderByDescending(x => x.CacheSizeBytes).First())
            .OrderBy(x => x.PrimaryGroup)
            .ThenBy(x => x.FirstBitGlobal)
            .ToList();

        // Detect 3D V-Cache CCD when asymmetric L3 cache sizes are present (e.g., 96 MB vs 32 MB on 7950X3D/9950X3D/7900X3D).
        int maxL3 = dedupL3.Max(c => c.CacheSizeBytes);
        int minL3 = dedupL3.Min(c => c.CacheSizeBytes);
        bool hasAsymmetricL3 = dedupL3.Count >= 2 && minL3 > 0 && maxL3 >= minL3 * 1.5;

        // Also detect 3D V-Cache hint via CPU name when single-CCD X3D (e.g., 7800X3D / 9800X3D).
        bool nameMentionsX3D = cpuName.Contains("X3D", StringComparison.OrdinalIgnoreCase);

        var ccds = new List<CcdInfo>(dedupL3.Count);
        for (int i = 0; i < dedupL3.Count; i++)
        {
            var slice = dedupL3[i];
            var logicalRefs = new List<LogicalProcessorRef>();
            var ccdCoreInfos = new List<CoreInfo>();

            foreach (var gm in slice.GroupMasks.OrderBy(g => g.Group))
            {
                int baseOff = groupBaseOffset.GetValueOrDefault(gm.Group, 0);
                foreach (var bit in EnumerateSetBits(gm.Mask))
                {
                    if (logicalToCore.TryGetValue((gm.Group, bit), out var meta))
                    {
                        logicalRefs.Add(new LogicalProcessorRef(gm.Group, bit, baseOff + bit, meta.CoreIndex, meta.IsSmt));
                    }
                    else
                    {
                        logicalRefs.Add(new LogicalProcessorRef(gm.Group, bit, baseOff + bit, baseOff + bit, false));
                    }
                }
            }

            logicalRefs = logicalRefs.OrderBy(r => r.GlobalIndex).ToList();

            var coreGroups = logicalRefs.GroupBy(r => (r.Group, r.PhysicalCoreIndex)).OrderBy(g => g.First().GlobalIndex);
            foreach (var cg in coreGroups)
            {
                var threads = cg.OrderBy(t => t.GlobalIndex).ToList();
                nuint coreMask = 0;
                foreach (var t in threads)
                    coreMask |= (nuint)1UL << t.LocalIndex;

                byte eff = coreDefinitions.FirstOrDefault(cd => cd.CoreIndex == cg.Key.PhysicalCoreIndex).EffClass;
                ccdCoreInfos.Add(new CoreInfo(cg.Key.PhysicalCoreIndex, i, cg.Key.Group, coreMask, threads, eff));
            }

            string threadRange = FormatThreadRange(logicalRefs.Select(r => r.GlobalIndex).ToList());
            bool is3DVcache = (hasAsymmetricL3 && slice.CacheSizeBytes == maxL3)
                              || (!hasAsymmetricL3 && dedupL3.Count == 1 && nameMentionsX3D);
            bool isFreqPreferred = hasAsymmetricL3 && slice.CacheSizeBytes == minL3;

            string name = $"CCD{i}";
            string displayLabel = is3DVcache
                ? $"{name} (3D V-Cache · Threads {threadRange})"
                : isFreqPreferred
                    ? $"{name} (Frequency · Threads {threadRange})"
                    : $"{name} (Threads {threadRange})";

            ccds.Add(new CcdInfo(
                Index: i,
                Name: name,
                DisplayLabel: displayLabel,
                ThreadRangeLabel: threadRange,
                Group: slice.PrimaryGroup,
                AffinityMask: slice.CombinedMask,
                L3CacheSizeBytes: slice.CacheSizeBytes,
                PhysicalCoreCount: ccdCoreInfos.Count,
                LogicalProcessorCount: logicalRefs.Count,
                Is3DVcache: is3DVcache,
                IsFrequencyPreferred: isFreqPreferred,
                Cores: ccdCoreInfos,
                LogicalProcessors: logicalRefs));
        }

        int totalLogical = effectiveGroups.Sum(g => g.ActiveProcessorCount > 0 ? g.ActiveProcessorCount : BitOperations.PopCount(g.ActiveProcessorMask));
        int totalPhysical = coreDefinitions.Count > 0 ? coreDefinitions.Count : ccds.Sum(c => c.PhysicalCoreCount);
        nuint allMaskG0 = effectiveGroups.FirstOrDefault(g => g.Group == 0)?.ActiveProcessorMask
                          ?? ComputeFallbackAllMask(Math.Min(64, totalLogical));

        return new CpuTopology(
            CpuName: cpuName,
            Vendor: vendor,
            TotalPhysicalCores: totalPhysical,
            TotalLogicalProcessors: totalLogical,
            ProcessorGroupCount: effectiveGroups.Count,
            HasMultiGroup: effectiveGroups.Count > 1,
            HasMultipleCcds: ccds.Count > 1,
            Has3DVcacheDetection: hasAsymmetricL3 || (dedupL3.Count == 1 && nameMentionsX3D),
            Groups: effectiveGroups,
            Ccds: ccds,
            AllProcessorsMaskGroup0: allMaskG0,
            DetectionSource: detectionSource);
    }

    private static string FormatThreadRange(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0)
            return "—";
        if (indices.Count == 1)
            return indices[0].ToString();

        var ranges = new List<string>();
        int start = indices[0];
        int prev = indices[0];

        for (int i = 1; i < indices.Count; i++)
        {
            if (indices[i] == prev + 1)
            {
                prev = indices[i];
            }
            else
            {
                ranges.Add(start == prev ? $"{start}" : $"{start}–{prev}");
                start = prev = indices[i];
            }
        }
        ranges.Add(start == prev ? $"{start}" : $"{start}–{prev}");
        return string.Join(", ", ranges);
    }

    private static int GetFirstGlobalBit(GroupAffinityRecord gm, Dictionary<ushort, int> baseOffsets)
    {
        var bits = EnumerateSetBits(gm.Mask);
        int local = bits.Count > 0 ? bits[0] : 0;
        return baseOffsets.GetValueOrDefault(gm.Group, 0) + local;
    }

    public static List<int> EnumerateSetBits(nuint mask)
    {
        var result = new List<int>();
        ulong val = mask;
        for (int bit = 0; bit < 64; bit++)
        {
            if ((val & (1UL << bit)) != 0)
                result.Add(bit);
        }
        return result;
    }

    private static nuint ComputeFallbackAllMask(int count)
    {
        if (count >= 64)
            return unchecked((nuint)ulong.MaxValue);
        if (count <= 0)
            return 1;
        return (nuint)((1UL << count) - 1UL);
    }

    private static (string Name, string Vendor) ReadCpuBrandFromRegistry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = (key?.GetValue("ProcessorNameString") as string)?.Trim();
            var vendor = (key?.GetValue("VendorIdentifier") as string)?.Trim();
            return (string.IsNullOrWhiteSpace(name) ? "Unknown Processor" : name,
                    string.IsNullOrWhiteSpace(vendor) ? "Unknown" : vendor);
        }
        catch
        {
            return ("Unknown Processor", "Unknown");
        }
    }

    private static List<ProcessorGroupInfo> ReadProcessorGroups()
    {
        var groups = new List<ProcessorGroupInfo>();
        var buffer = AllocateProcessorInfoBuffer(NativeMethods.RelationGroup, out uint length);
        if (buffer == IntPtr.Zero)
            return groups;

        try
        {
            int offset = 0;
            while (offset + 8 <= length)
            {
                int relationship = Marshal.ReadInt32(buffer, offset);
                int size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;

                if (relationship == NativeMethods.RelationGroup && offset + 32 <= length)
                {
                    ushort activeCount = (ushort)Marshal.ReadInt16(buffer, offset + 10);
                    int infoBase = offset + 32;
                    for (ushort i = 0; i < activeCount; i++)
                    {
                        int itemOff = infoBase + (i * 48);
                        if (itemOff + 48 > offset + size) break;

                        byte maxProc = Marshal.ReadByte(buffer, itemOff);
                        byte activeProc = Marshal.ReadByte(buffer, itemOff + 1);
                        ulong mask = (ulong)Marshal.ReadInt64(buffer, itemOff + 40);
                        groups.Add(new ProcessorGroupInfo(i, maxProc, activeProc, (nuint)mask));
                    }
                }

                offset += size;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return groups;
    }

    private static List<CacheSliceRecord> ReadL3CacheSlices()
    {
        var result = new List<CacheSliceRecord>();
        var buffer = AllocateProcessorInfoBuffer(NativeMethods.RelationCache, out uint length);
        if (buffer == IntPtr.Zero)
            return result;

        try
        {
            int offset = 0;
            while (offset + 8 <= length)
            {
                int relationship = Marshal.ReadInt32(buffer, offset);
                int size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;

                if (relationship == NativeMethods.RelationCache && offset + 56 <= length)
                {
                    byte level = Marshal.ReadByte(buffer, offset + 8);
                    int cacheSize = Marshal.ReadInt32(buffer, offset + 12);
                    int cacheType = Marshal.ReadInt32(buffer, offset + 16);
                    ushort groupCount = (ushort)Marshal.ReadInt16(buffer, offset + 38);

                    if (level == 3 && cacheType == NativeMethods.CacheUnified)
                    {
                        int actualGroups = groupCount > 0 ? groupCount : 1;
                        var groupMasks = new List<GroupAffinityRecord>(actualGroups);
                        int gmBase = offset + 40;
                        for (int g = 0; g < actualGroups; g++)
                        {
                            int gmOff = gmBase + (g * 16);
                            if (gmOff + 16 > offset + size) break;

                            ulong mask = (ulong)Marshal.ReadInt64(buffer, gmOff);
                            ushort group = (ushort)Marshal.ReadInt16(buffer, gmOff + 8);
                            groupMasks.Add(new GroupAffinityRecord(group, (nuint)mask));
                        }

                        if (groupMasks.Count > 0)
                            result.Add(new CacheSliceRecord(level, cacheType, cacheSize, groupMasks));
                    }
                }

                offset += size;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    private static List<PhysicalCoreRecord> ReadPhysicalCores()
    {
        var result = new List<PhysicalCoreRecord>();
        var buffer = AllocateProcessorInfoBuffer(NativeMethods.RelationProcessorCore, out uint length);
        if (buffer == IntPtr.Zero)
            return result;

        try
        {
            int offset = 0;
            while (offset + 8 <= length)
            {
                int relationship = Marshal.ReadInt32(buffer, offset);
                int size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;

                if (relationship == NativeMethods.RelationProcessorCore && offset + 32 <= length)
                {
                    byte efficiencyClass = Marshal.ReadByte(buffer, offset + 9);
                    ushort groupCount = (ushort)Marshal.ReadInt16(buffer, offset + 30);
                    int actualGroups = groupCount > 0 ? groupCount : 1;
                    var groupMasks = new List<GroupAffinityRecord>(actualGroups);

                    int gmBase = offset + 32;
                    for (int g = 0; g < actualGroups; g++)
                    {
                        int gmOff = gmBase + (g * 16);
                        if (gmOff + 16 > offset + size) break;

                        ulong mask = (ulong)Marshal.ReadInt64(buffer, gmOff);
                        ushort group = (ushort)Marshal.ReadInt16(buffer, gmOff + 8);
                        groupMasks.Add(new GroupAffinityRecord(group, (nuint)mask));
                    }

                    if (groupMasks.Count > 0)
                        result.Add(new PhysicalCoreRecord(efficiencyClass, groupMasks));
                }

                offset += size;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    private static IntPtr AllocateProcessorInfoBuffer(int relationship, out uint length)
    {
        length = 0;
        NativeMethods.GetLogicalProcessorInformationEx(relationship, IntPtr.Zero, ref length);
        if (length == 0)
            return IntPtr.Zero;

        var buffer = Marshal.AllocHGlobal((int)length);
        if (!NativeMethods.GetLogicalProcessorInformationEx(relationship, buffer, ref length))
        {
            Marshal.FreeHGlobal(buffer);
            length = 0;
            return IntPtr.Zero;
        }
        return buffer;
    }
}
