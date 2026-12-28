using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Native;

namespace RyzenCcdPriority.Core.Services;

public sealed class AffinityService
{
    private readonly CpuTopology _topology;
    private readonly object _sampleLock = new();
    private readonly Dictionary<int, (TimeSpan TotalProcessorTime, DateTimeOffset Timestamp)> _prevProcessTimes = new();
    private readonly ConcurrentDictionary<string, byte[]?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private long[]? _prevCoreTotal;
    private long[]? _prevCoreIdle;
    private readonly Dictionary<int, int> _globalIndexToCcd = new();
    private readonly Dictionary<ushort, int> _groupBaseOffset = new();

    public AffinityService(CpuTopology topology)
    {
        _topology = topology;

        int offset = 0;
        foreach (var g in topology.Groups.OrderBy(x => x.Group))
        {
            _groupBaseOffset[g.Group] = offset;
            offset += g.ActiveProcessorCount;
        }

        foreach (var ccd in topology.Ccds)
        {
            foreach (var lp in ccd.LogicalProcessors)
            {
                _globalIndexToCcd[lp.GlobalIndex] = ccd.Index;
            }
        }
    }

    public CpuTopology Topology => _topology;

    public IReadOnlyList<ProcessEntry> GetRunningProcesses(IReadOnlyList<CcdRule> rules)
    {
        var now = DateTimeOffset.UtcNow;
        var entries = new List<ProcessEntry>();
        var alivePids = new HashSet<int>();
        int logicalCount = Math.Max(1, _topology.TotalLogicalProcessors);

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return entries;
        }

        foreach (var proc in processes)
        {
            using (proc)
            {
                try
                {
                    int pid = proc.Id;
                    alivePids.Add(pid);

                    string rawName;
                    try { rawName = proc.ProcessName; }
                    catch { continue; }

                    string exeName = CcdRule.NormalizeExeName(rawName);
                    bool isCritical = ProcessSafety.IsCriticalSystemProcess(pid, rawName);

                    string? exePath = null;
                    double memoryMB = 0;
                    double cpuPercent = 0;

                    try { memoryMB = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1); }
                    catch { /* ignore exited or restricted */ }

                    try
                    {
                        var totalCpu = proc.TotalProcessorTime;
                        lock (_sampleLock)
                        {
                            if (_prevProcessTimes.TryGetValue(pid, out var prev))
                            {
                                var elapsedMs = (now - prev.Timestamp).TotalMilliseconds;
                                if (elapsedMs > 50)
                                {
                                    var deltaCpuMs = (totalCpu - prev.TotalProcessorTime).TotalMilliseconds;
                                    cpuPercent = Math.Clamp(deltaCpuMs / (elapsedMs * logicalCount) * 100.0, 0.0, 100.0);
                                }
                            }
                            _prevProcessTimes[pid] = (totalCpu, now);
                        }
                    }
                    catch { /* access denied for protected processes */ }

                    bool isProtected = isCritical;
                    string? protectionReason = isCritical ? "Critical Windows system process" : null;
                    CcdAssignmentTarget assignment = isCritical ? CcdAssignmentTarget.Protected : CcdAssignmentTarget.Unknown;
                    CcdVerificationStatus verStatus = isCritical ? CcdVerificationStatus.Protected : CcdVerificationStatus.Error;
                    string verText = isCritical ? "Protected" : "Unavailable";
                    nuint procMask = 0;
                    nuint sysMask = _topology.AllProcessorsMaskGroup0;
                    ushort primaryGroup = 0;

                    if (pid > 4)
                    {
                        IntPtr handle = NativeMethods.OpenProcess(
                            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);

                        if (handle == IntPtr.Zero)
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err == NativeMethods.ERROR_ACCESS_DENIED)
                            {
                                isProtected = true;
                                protectionReason ??= "Access denied (elevated or anti-cheat protected)";
                                assignment = CcdAssignmentTarget.Protected;
                                verStatus = CcdVerificationStatus.Protected;
                                verText = "Protected";
                            }
                            else
                            {
                                // Process likely exited or is unavailable.
                                continue;
                            }
                        }
                        else
                        {
                            try
                            {
                                exePath = TryQueryImagePath(handle);

                                ushort groupCount = 1;
                                var groupArray = new ushort[1];
                                if (NativeMethods.GetProcessGroupAffinity(handle, ref groupCount, groupArray) && groupCount > 0)
                                {
                                    primaryGroup = groupArray[0];
                                }

                                if (NativeMethods.GetProcessAffinityMask(handle, out var pMask, out var sMask))
                                {
                                    procMask = pMask;
                                    sysMask = sMask;

                                    if (!isCritical)
                                    {
                                        (assignment, verStatus, verText) = ClassifyMask(procMask, sysMask);
                                    }
                                }
                                else if (!isCritical)
                                {
                                    int err = Marshal.GetLastWin32Error();
                                    if (err == NativeMethods.ERROR_ACCESS_DENIED)
                                    {
                                        isProtected = true;
                                        protectionReason = "Access denied";
                                        assignment = CcdAssignmentTarget.Protected;
                                        verStatus = CcdVerificationStatus.Protected;
                                        verText = "Protected";
                                    }
                                }
                            }
                            finally
                            {
                                NativeMethods.CloseHandle(handle);
                            }
                        }

                        // Check write permission probe only if not already marked protected
                        if (!isProtected)
                        {
                            IntPtr setHandle = NativeMethods.OpenProcess(
                                NativeMethods.PROCESS_SET_INFORMATION | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
                                false, pid);
                            if (setHandle == IntPtr.Zero)
                            {
                                int err = Marshal.GetLastWin32Error();
                                if (err == NativeMethods.ERROR_ACCESS_DENIED)
                                {
                                    isProtected = true;
                                    protectionReason = "Elevated / anti-cheat protected (try Restart as Admin)";
                                    assignment = CcdAssignmentTarget.Protected;
                                    verStatus = CcdVerificationStatus.Protected;
                                    verText = "Protected";
                                }
                            }
                            else
                            {
                                NativeMethods.CloseHandle(setHandle);
                            }
                        }
                    }

                    bool isBackground = ProcessSafety.IsBackgroundSystemProcess(pid, rawName, exePath);
                    var matchingRule = rules.FirstOrDefault(r => r.Matches(exeName, exePath));
                    byte[]? iconBytes = GetCachedIconPng(exePath);

                    entries.Add(new ProcessEntry(
                        Pid: pid,
                        Name: rawName,
                        ExecutableName: exeName,
                        ExecutablePath: exePath,
                        CpuPercent: Math.Round(cpuPercent, 1),
                        MemoryMB: memoryMB,
                        Assignment: assignment,
                        VerificationStatus: verStatus,
                        VerificationText: verText,
                        ActiveAffinityMask: procMask,
                        SystemAffinityMask: sysMask,
                        PrimaryGroup: primaryGroup,
                        IsProtected: isProtected,
                        IsCriticalSystemProcess: isCritical,
                        IsBackgroundProcess: isBackground,
                        ProtectionReason: protectionReason,
                        HasSavedRule: matchingRule != null,
                        SavedRuleTarget: matchingRule?.Target,
                        IconPngBytes: iconBytes));
                }
                catch
                {
                    // Never crash due to a disappearing or protected process.
                }
            }
        }

        lock (_sampleLock)
        {
            var stale = _prevProcessTimes.Keys.Where(k => !alivePids.Contains(k)).ToList();
            foreach (var k in stale)
                _prevProcessTimes.Remove(k);
        }

        return entries;
    }

    public AffinityApplyResult ApplyAffinity(int pid, string processName, CcdAssignmentTarget target)
    {
        if (ProcessSafety.IsCriticalSystemProcess(pid, processName))
        {
            return new AffinityApplyResult(
                false, pid, processName, target, CcdAssignmentTarget.Protected,
                CcdVerificationStatus.Protected, 0, 0, "Protected",
                "Blocked by safety blocklist (critical Windows process).");
        }

        if (target is not (CcdAssignmentTarget.All or CcdAssignmentTarget.Ccd0 or CcdAssignmentTarget.Ccd1))
        {
            return new AffinityApplyResult(
                false, pid, processName, target, CcdAssignmentTarget.Unknown,
                CcdVerificationStatus.Error, 0, 0, "Error",
                $"Unsupported target assignment: {target}");
        }

        if (target == CcdAssignmentTarget.Ccd1 && _topology.Ccd1 is null)
        {
            return new AffinityApplyResult(
                false, pid, processName, target, CcdAssignmentTarget.Unknown,
                CcdVerificationStatus.Error, 0, 0, "No CCD1",
                "This CPU only has a single L3 cache group (CCD0).");
        }

        IntPtr handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_SET_INFORMATION | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
            false, pid);

        if (handle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == NativeMethods.ERROR_ACCESS_DENIED)
            {
                return new AffinityApplyResult(
                    false, pid, processName, target, CcdAssignmentTarget.Protected,
                    CcdVerificationStatus.Protected, 0, 0, "Protected",
                    "Access denied. The process may be elevated or protected by anti-cheat.");
            }

            return new AffinityApplyResult(
                false, pid, processName, target, CcdAssignmentTarget.Unknown,
                CcdVerificationStatus.Error, 0, 0, "Exited",
                $"Could not open process (Win32 error {err}).");
        }

        try
        {
            if (!NativeMethods.GetProcessAffinityMask(handle, out _, out var sysMask))
            {
                int err = Marshal.GetLastWin32Error();
                return new AffinityApplyResult(
                    false, pid, processName, target, CcdAssignmentTarget.Unknown,
                    CcdVerificationStatus.Error, 0, 0, "Error",
                    $"GetProcessAffinityMask failed (Win32 error {err}).");
            }

            nuint desiredMask = target switch
            {
                CcdAssignmentTarget.Ccd0 => _topology.Ccd0!.AffinityMask & sysMask,
                CcdAssignmentTarget.Ccd1 => _topology.Ccd1!.AffinityMask & sysMask,
                _ => sysMask
            };

            if (desiredMask == 0)
            {
                return new AffinityApplyResult(
                    false, pid, processName, target, CcdAssignmentTarget.Unknown,
                    CcdVerificationStatus.Error, 0, 0, "Error",
                    "Target CCD mask does not overlap with the process's processor group.");
            }

            if (!NativeMethods.SetProcessAffinityMask(handle, desiredMask))
            {
                int err = Marshal.GetLastWin32Error();
                var isAccessDenied = err == NativeMethods.ERROR_ACCESS_DENIED;
                return new AffinityApplyResult(
                    false, pid, processName, target,
                    isAccessDenied ? CcdAssignmentTarget.Protected : CcdAssignmentTarget.Unknown,
                    isAccessDenied ? CcdVerificationStatus.Protected : CcdVerificationStatus.Error,
                    desiredMask, 0,
                    isAccessDenied ? "Protected" : "Error",
                    isAccessDenied
                        ? "Access denied while applying affinity mask."
                        : new Win32Exception(err).Message);
            }

            // Immediately re-read the active affinity mask to verify the assignment succeeded.
            if (!NativeMethods.GetProcessAffinityMask(handle, out var readbackMask, out var readbackSysMask))
            {
                return new AffinityApplyResult(
                    false, pid, processName, target, CcdAssignmentTarget.Unknown,
                    CcdVerificationStatus.Error, desiredMask, 0, "Unverified",
                    "Applied mask, but verification readback failed.");
            }

            var (verifiedTarget, verStatus, verText) = ClassifyMask(readbackMask, readbackSysMask);
            bool exactMatch = readbackMask == desiredMask;

            return new AffinityApplyResult(
                Success: exactMatch,
                Pid: pid,
                ProcessName: processName,
                RequestedTarget: target,
                VerifiedTarget: verifiedTarget,
                VerificationStatus: verStatus,
                RequestedMask: desiredMask,
                ReadbackMask: readbackMask,
                VerificationLabel: exactMatch ? verText : $"Mismatch (0x{readbackMask:X})",
                ErrorMessage: exactMatch ? null : $"OS returned mask 0x{readbackMask:X} instead of 0x{desiredMask:X}.");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public (CcdAssignmentTarget Target, CcdVerificationStatus Status, string Label) ClassifyMask(nuint procMask, nuint sysMask)
    {
        if (procMask == 0)
            return (CcdAssignmentTarget.Unknown, CcdVerificationStatus.Error, "Unknown");

        if (_topology.Ccd0 is not null && procMask == (_topology.Ccd0.AffinityMask & sysMask) && _topology.HasMultipleCcds)
            return (CcdAssignmentTarget.Ccd0, CcdVerificationStatus.VerifiedCcd0, "Verified: CCD0");

        if (_topology.Ccd1 is not null && procMask == (_topology.Ccd1.AffinityMask & sysMask))
            return (CcdAssignmentTarget.Ccd1, CcdVerificationStatus.VerifiedCcd1, "Verified: CCD1");

        if (procMask == sysMask)
            return (CcdAssignmentTarget.All, CcdVerificationStatus.Default, "Default (All)");

        return (CcdAssignmentTarget.Custom, CcdVerificationStatus.Custom, $"Custom (0x{procMask:X})");
    }

    public ProcessVerificationSnapshot CaptureVerificationSnapshot(int pid, string processName)
    {
        var coreUtils = SamplePerCoreUtilization();
        var idealCounts = new Dictionary<int, int>();
        int totalThreads = 0;
        int ccd0Threads = 0;
        int ccd1Threads = 0;
        int otherThreads = 0;

        nuint activeMask = 0;
        nuint sysMask = _topology.AllProcessorsMaskGroup0;
        bool accessible = true;
        string? error = null;
        var verStatus = CcdVerificationStatus.Error;
        string verLabel = "Unavailable";

        if (ProcessSafety.IsCriticalSystemProcess(pid, processName))
        {
            verStatus = CcdVerificationStatus.Protected;
            verLabel = "Protected";
            error = "Critical Windows system process.";
        }

        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
        {
            accessible = false;
            int err = Marshal.GetLastWin32Error();
            if (err == NativeMethods.ERROR_ACCESS_DENIED)
            {
                verStatus = CcdVerificationStatus.Protected;
                verLabel = "Protected";
                error = "Access denied.";
            }
            else
            {
                error = $"Process unavailable (Win32 error {err}).";
            }
        }
        else
        {
            try
            {
                if (NativeMethods.GetProcessAffinityMask(hProc, out activeMask, out sysMask))
                {
                    if (!ProcessSafety.IsCriticalSystemProcess(pid, processName))
                    {
                        (_, verStatus, verLabel) = ClassifyMask(activeMask, sysMask);
                    }
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            foreach (ProcessThread thread in proc.Threads)
            {
                using (thread)
                {
                    totalThreads++;
                    IntPtr hThread = NativeMethods.OpenThread(
                        NativeMethods.THREAD_QUERY_LIMITED_INFORMATION, false, (uint)thread.Id);
                    if (hThread == IntPtr.Zero)
                        continue;

                    try
                    {
                        if (NativeMethods.GetThreadIdealProcessorEx(hThread, out var procNum))
                        {
                            int baseOff = _groupBaseOffset.GetValueOrDefault(procNum.Group, 0);
                            int globalIdx = baseOff + procNum.Number;
                            idealCounts[globalIdx] = idealCounts.GetValueOrDefault(globalIdx, 0) + 1;

                            int ccdIdx = _globalIndexToCcd.GetValueOrDefault(globalIdx, -1);
                            if (ccdIdx == 0) ccd0Threads++;
                            else if (ccdIdx == 1) ccd1Threads++;
                            else otherThreads++;
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseHandle(hThread);
                    }
                }
            }
        }
        catch
        {
            // Thread enumeration can fail on exited or heavily protected processes.
        }

        var activities = new List<CoreActivitySnapshot>();
        foreach (var ccd in _topology.Ccds)
        {
            foreach (var lp in ccd.LogicalProcessors.OrderBy(x => x.GlobalIndex))
            {
                double util = coreUtils.TryGetValue(lp.GlobalIndex, out var u) ? u : 0;
                int ideal = idealCounts.GetValueOrDefault(lp.GlobalIndex, 0);
                activities.Add(new CoreActivitySnapshot(lp.GlobalIndex, lp.Group, lp.LocalIndex, ccd.Index, Math.Round(util, 1), ideal));
            }
        }

        return new ProcessVerificationSnapshot(
            Pid: pid,
            ProcessName: processName,
            IsAccessible: accessible,
            ErrorMessage: error,
            ActiveAffinityMask: activeMask,
            SystemAffinityMask: sysMask,
            VerificationStatus: verStatus,
            VerificationLabel: verLabel,
            TotalThreadCount: totalThreads,
            Ccd0ThreadCount: ccd0Threads,
            Ccd1ThreadCount: ccd1Threads,
            OtherThreadCount: otherThreads,
            CoreActivities: activities,
            CapturedAt: DateTimeOffset.UtcNow);
    }

    public Dictionary<int, double> SamplePerCoreUtilization()
    {
        var result = new Dictionary<int, double>();
        int count = Math.Max(1, _topology.TotalLogicalProcessors);
        int structSize = Marshal.SizeOf<NativeMethods.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
        uint bufferSize = (uint)(structSize * count);
        IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);

        try
        {
            int status = NativeMethods.NtQuerySystemInformation(
                NativeMethods.SystemProcessorPerformanceInformation,
                buffer,
                bufferSize,
                out uint returnedLength);

            if (status != 0 || returnedLength < structSize)
                return result;

            int actualCount = (int)(returnedLength / structSize);
            var curTotal = new long[actualCount];
            var curIdle = new long[actualCount];

            for (int i = 0; i < actualCount; i++)
            {
                var info = Marshal.PtrToStructure<NativeMethods.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>(
                    IntPtr.Add(buffer, i * structSize));
                curTotal[i] = info.KernelTime + info.UserTime;
                curIdle[i] = info.IdleTime;
            }

            lock (_sampleLock)
            {
                if (_prevCoreTotal is not null && _prevCoreIdle is not null && _prevCoreTotal.Length == actualCount)
                {
                    for (int i = 0; i < actualCount; i++)
                    {
                        long dTotal = curTotal[i] - _prevCoreTotal[i];
                        long dIdle = curIdle[i] - _prevCoreIdle[i];
                        if (dTotal > 0)
                        {
                            double busy = (double)(dTotal - dIdle) / dTotal * 100.0;
                            result[i] = Math.Clamp(busy, 0.0, 100.0);
                        }
                        else
                        {
                            result[i] = 0.0;
                        }
                    }
                }

                _prevCoreTotal = curTotal;
                _prevCoreIdle = curIdle;
            }
        }
        catch
        {
            // Ignore sampling errors gracefully.
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    private static string? TryQueryImagePath(IntPtr hProcess)
    {
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (NativeMethods.QueryFullProcessImageName(hProcess, 0, sb, ref size))
                return sb.ToString();
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private byte[]? GetCachedIconPng(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return null;

        return _iconCache.GetOrAdd(exePath, path =>
        {
            try
            {
                if (!File.Exists(path))
                    return null;

                var shfi = new NativeMethods.SHFILEINFO();
                IntPtr res = NativeMethods.SHGetFileInfo(
                    path,
                    0,
                    ref shfi,
                    (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                    NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON);

                if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
                    return null;

                try
                {
                    using var icon = Icon.FromHandle(shfi.hIcon);
                    using var bmp = icon.ToBitmap();
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
                finally
                {
                    NativeMethods.DestroyIcon(shfi.hIcon);
                }
            }
            catch
            {
                return null;
            }
        });
    }
}
