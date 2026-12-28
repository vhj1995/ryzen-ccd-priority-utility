using System.Diagnostics;
using System.Net;
using System.Text;
using RyzenCcdPriority.Core.Models;
using RyzenCcdPriority.Core.Services;
using Xunit;

namespace RyzenCcdPriority.Core.Tests;

public sealed class CoreTests
{
    [Fact]
    public void TopologyDetector_ParsesRyzen9950X3D_AsymmetricVcache()
    {
        var groups = new[]
        {
            new ProcessorGroupInfo(0, 64, 32, (nuint)0xFFFFFFFFUL)
        };

        // CCD0: 96 MB 3D V-Cache, threads 0..15 (0x0000FFFF)
        // CCD1: 32 MB standard L3, threads 16..31 (0xFFFF0000)
        var caches = new[]
        {
            new CacheSliceRecord(3, 0, 96 * 1024 * 1024, new[] { new GroupAffinityRecord(0, (nuint)0x0000FFFFUL) }),
            new CacheSliceRecord(3, 0, 32 * 1024 * 1024, new[] { new GroupAffinityRecord(0, (nuint)0xFFFF0000UL) })
        };

        var cores = Enumerable.Range(0, 16)
            .Select(i => new PhysicalCoreRecord(0, new[] { new GroupAffinityRecord(0, (nuint)(0b11UL << (i * 2))) }))
            .ToArray();

        var topo = TopologyDetector.BuildTopology("AMD Ryzen 9 9950X3D", "AuthenticAMD", groups, caches, cores, "Synthetic");

        Assert.True(topo.HasMultipleCcds);
        Assert.True(topo.Has3DVcacheDetection);
        Assert.Equal(2, topo.Ccds.Count);
        Assert.Equal(16, topo.TotalPhysicalCores);
        Assert.Equal(32, topo.TotalLogicalProcessors);
        Assert.Equal(128, topo.TotalL3CacheMB);

        Assert.Equal((nuint)0x0000FFFFUL, topo.Ccd0!.AffinityMask);
        Assert.True(topo.Ccd0.Is3DVcache);
        Assert.Contains("3D V-Cache", topo.Ccd0.DisplayLabel);
        Assert.Equal("0–15", topo.Ccd0.ThreadRangeLabel);

        Assert.Equal((nuint)0xFFFF0000UL, topo.Ccd1!.AffinityMask);
        Assert.True(topo.Ccd1.IsFrequencyPreferred);
        Assert.Contains("Frequency", topo.Ccd1.DisplayLabel);
        Assert.Equal("16–31", topo.Ccd1.ThreadRangeLabel);
    }

    [Fact]
    public void TopologyDetector_ParsesRyzen5950X_SymmetricDualCcd()
    {
        var groups = new[] { new ProcessorGroupInfo(0, 64, 32, (nuint)0xFFFFFFFFUL) };
        var caches = new[]
        {
            new CacheSliceRecord(3, 0, 32 * 1024 * 1024, new[] { new GroupAffinityRecord(0, (nuint)0x0000FFFFUL) }),
            new CacheSliceRecord(3, 0, 32 * 1024 * 1024, new[] { new GroupAffinityRecord(0, (nuint)0xFFFF0000UL) })
        };
        var cores = Enumerable.Range(0, 16)
            .Select(i => new PhysicalCoreRecord(0, new[] { new GroupAffinityRecord(0, (nuint)(0b11UL << (i * 2))) }))
            .ToArray();

        var topo = TopologyDetector.BuildTopology("AMD Ryzen 9 5950X", "AuthenticAMD", groups, caches, cores, "Synthetic");

        Assert.True(topo.HasMultipleCcds);
        Assert.False(topo.Has3DVcacheDetection);
        Assert.Equal("CCD0 (Threads 0–15)", topo.Ccd0!.DisplayLabel);
        Assert.Equal("CCD1 (Threads 16–31)", topo.Ccd1!.DisplayLabel);
    }

    [Fact]
    public void TopologyDetector_HandlesMultiGroupOver64Threads()
    {
        var groups = new[]
        {
            new ProcessorGroupInfo(0, 64, 64, unchecked((nuint)ulong.MaxValue)),
            new ProcessorGroupInfo(1, 64, 64, unchecked((nuint)ulong.MaxValue))
        };
        var caches = new[]
        {
            new CacheSliceRecord(3, 0, 32 * 1024 * 1024, new[] { new GroupAffinityRecord(0, (nuint)0xFFFFFFFFUL) }),
            new CacheSliceRecord(3, 0, 32 * 1024 * 1024, new[] { new GroupAffinityRecord(1, (nuint)0xFFFFFFFFUL) })
        };
        var cores = Array.Empty<PhysicalCoreRecord>();

        var topo = TopologyDetector.BuildTopology("AMD Threadripper 7995WX", "AuthenticAMD", groups, caches, cores, "Synthetic");

        Assert.True(topo.HasMultiGroup);
        Assert.Equal(2, topo.ProcessorGroupCount);
        Assert.Equal(128, topo.TotalLogicalProcessors);
        Assert.Equal(0, topo.Ccd0!.Group);
        Assert.Equal(1, topo.Ccd1!.Group);
        Assert.Equal("64–95", topo.Ccd1.ThreadRangeLabel);
    }

    [Fact]
    public void TopologyDetector_LiveSystemDetection_NeverCrashesAndReturnsValidMasks()
    {
        var topo = new TopologyDetector().Detect();

        Assert.NotEmpty(topo.CpuName);
        Assert.True(topo.TotalLogicalProcessors >= 1);
        Assert.NotEmpty(topo.Ccds);
        Assert.NotEqual((nuint)0, topo.Ccd0!.AffinityMask);
    }

    [Theory]
    [InlineData(0, "Idle", true)]
    [InlineData(4, "System", true)]
    [InlineData(500, "csrss.exe", true)]
    [InlineData(501, "wininit", true)]
    [InlineData(502, "lsass.exe", true)]
    [InlineData(503, "services.exe", true)]
    [InlineData(504, "dwm.exe", true)]
    [InlineData(505, "Photoshop.exe", false)]
    [InlineData(506, "notepad.exe", false)]
    public void ProcessSafety_BlocklistMatchesCriticalProcesses(int pid, string name, bool expectedCritical)
    {
        Assert.Equal(expectedCritical, ProcessSafety.IsCriticalSystemProcess(pid, name));
    }

    [Fact]
    public void RuleStore_PersistsMatchesAndUpdatesAtomically()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ryzen-ccd-test-{Guid.NewGuid():N}", "rules.json");
        try
        {
            var store = new RuleStore(tempFile);
            store.UpsertRule("Photoshop", CcdAssignmentTarget.Ccd1, @"C:\Program Files\Adobe\Photoshop.exe", RuleMatchMode.ExecutableName);
            store.UpsertRule("Game.exe", CcdAssignmentTarget.Ccd0, @"D:\Games\Game.exe", RuleMatchMode.FullPath);

            Assert.True(File.Exists(tempFile));

            // Reload fresh instance from disk to confirm persistence.
            var reloaded = new RuleStore(tempFile);
            Assert.Equal(2, reloaded.GetRules().Count);

            var psMatch = reloaded.FindMatchingRule("photoshop.exe", @"C:\Any\photoshop.exe");
            Assert.NotNull(psMatch);
            Assert.Equal(CcdAssignmentTarget.Ccd1, psMatch!.Target);

            Assert.NotNull(reloaded.FindMatchingRule("Game.exe", @"D:\Games\Game.exe"));
            Assert.Null(reloaded.FindMatchingRule("Game.exe", @"C:\Other\Game.exe"));

            reloaded.RecordRuleApplied(psMatch.Id);
            var afterApply = new RuleStore(tempFile).FindMatchingRule("Photoshop.exe", null);
            Assert.Equal(1, afterApply!.AppliedCount);
            Assert.NotNull(afterApply.LastAppliedAt);

            Assert.True(reloaded.RemoveRuleByExe("photoshop.exe"));
            Assert.Single(new RuleStore(tempFile).GetRules());
        }
        finally
        {
            var dir = Path.GetDirectoryName(tempFile);
            if (dir != null && Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AffinityService_BlocksCriticalProcessAndVerifiesLiveSelfProcess()
    {
        var topo = new TopologyDetector().Detect();
        var service = new AffinityService(topo);

        var blocked = service.ApplyAffinity(4, "System", CcdAssignmentTarget.Ccd0);
        Assert.False(blocked.Success);
        Assert.Equal(CcdVerificationStatus.Protected, blocked.VerificationStatus);

        var self = Process.GetCurrentProcess();
        var result = service.ApplyAffinity(self.Id, self.ProcessName, CcdAssignmentTarget.All);
        Assert.True(result.Success);
        Assert.Equal(result.RequestedMask, result.ReadbackMask);

        var snapshot = service.CaptureVerificationSnapshot(self.Id, self.ProcessName);
        Assert.True(snapshot.IsAccessible);
        Assert.True(snapshot.TotalThreadCount > 0);
        Assert.NotEmpty(snapshot.CoreActivities);
    }

    [Fact]
    public async Task ProcessWatcher_AutoAppliesSavedRule_OnNewlyLaunchedProcess()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ryzen-ccd-watch-{Guid.NewGuid():N}", "rules.json");
        Process? child = null;
        try
        {
            var store = new RuleStore(tempFile);
            store.UpsertRule("PING.EXE", CcdAssignmentTarget.Ccd0, matchMode: RuleMatchMode.ExecutableName);

            var topo = new TopologyDetector().Detect();
            var affinity = new AffinityService(topo);

            using var watcher = new ProcessWatcherService(affinity, store, pollInterval: TimeSpan.FromMilliseconds(250));
            var appliedTcs = new TaskCompletionSource<WatcherRuleEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.RuleApplied += (_, args) => appliedTcs.TrySetResult(args);
            watcher.Start();

            child = Process.Start(new ProcessStartInfo("ping.exe", "-n 6 127.0.0.1")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            });
            Assert.NotNull(child);

            var completed = await Task.WhenAny(appliedTcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(appliedTcs.Task, completed);

            var evt = await appliedTcs.Task;
            Assert.True(evt.Result.Success);
            Assert.Equal(child!.Id, evt.Result.Pid);
            Assert.Equal(evt.Result.RequestedMask, evt.Result.ReadbackMask);
            Assert.True(new RuleStore(tempFile).FindMatchingRule("ping.exe", null)!.AppliedCount >= 1);
        }
        finally
        {
            try { if (child is { HasExited: false }) child.Kill(entireProcessTree: true); } catch { }
            child?.Dispose();
            var dir = Path.GetDirectoryName(tempFile);
            if (dir != null && Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UpdateChecker_DetectsNewerVersion_AndHandlesOfflineGracefully()
    {
        var json = """
        {
          "tag_name": "v1.2.3",
          "name": "Ryzen CCD Priority Utility v1.2.3",
          "html_url": "https://github.com/vaibhavjltech/ryzen-ccd-priority-utility/releases/tag/v1.2.3"
        }
        """;

        var okChecker = new UpdateCheckerService(
            currentVersion: new Version(1, 0, 0),
            httpMessageHandler: new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        var updateRes = await okChecker.CheckForUpdatesAsync();
        Assert.Equal(UpdateStatus.UpdateAvailable, updateRes.Status);
        Assert.True(updateRes.IsUpdateAvailable);
        Assert.Equal("1.2.3", updateRes.LatestVersion);

        var sameChecker = new UpdateCheckerService(
            currentVersion: new Version(1, 2, 3),
            httpMessageHandler: new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));
        var sameRes = await sameChecker.CheckForUpdatesAsync();
        Assert.Equal(UpdateStatus.UpToDate, sameRes.Status);

        var offlineChecker = new UpdateCheckerService(
            currentVersion: new Version(1, 0, 0),
            httpMessageHandler: new StubHandler(_ => throw new HttpRequestException("No network")));
        var offlineRes = await offlineChecker.CheckForUpdatesAsync();
        Assert.Equal(UpdateStatus.Offline, offlineRes.Status);
    }

    [Fact]
    public void CrashLogger_WritesBreadcrumbsAndCrashReport()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ryzen-ccd-logs-{Guid.NewGuid():N}");
        try
        {
            CrashLogger.Initialize(tempDir);
            CrashLogger.Step("Test.Init", "Preparing synthetic test");
            var reportPath = CrashLogger.WriteCrashReport(
                "Test.Stage",
                new InvalidOperationException("Boom", new ArgumentException("Inner detail")),
                "Unit test context");

            Assert.True(File.Exists(reportPath));
            var content = File.ReadAllText(reportPath);
            Assert.Contains("Test.Stage", content);
            Assert.Contains("Test.Init", content);
            Assert.Contains("InvalidOperationException", content);
            Assert.Contains("Inner detail", content);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PrerequisiteChecker_FlagsMissingRuntimeFilesInEmptyDirectory()
    {
        var emptyDir = Path.Combine(Path.GetTempPath(), $"ryzen-ccd-empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(emptyDir);
        try
        {
            var report = PrerequisiteChecker.Check(emptyDir);
            Assert.False(report.AllRequiredSatisfied);
            Assert.Contains(report.RequiredIssues, i => i.Id == "winui-runtime-files");
        }
        finally
        {
            Directory.Delete(emptyDir, recursive: true);
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_handler(request));
    }
}
