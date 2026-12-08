using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>docs/POLISH_PLAN.md phase 5, scan speed: the link probe is cached per folder for one clean pass, PathGuard
/// answers from precomputed sets exactly as the old walk did, handler estimates run alongside the file rules, and the
/// DISM analysis is reused for a short time.</summary>
public sealed class Phase5ScanTests
{
    private readonly FakeSystem _sys = new();
    private const string WinTemp = @"C:\Windows\Temp";
    private DateTimeOffset Old => _sys.Clock.Now.AddDays(-10);

    private sealed class CountingProbe(IReparsePointProbe inner) : IReparsePointProbe
    {
        public Dictionary<string, int> Asked { get; } = new(WinPath.Comparer);
        public bool IsReparsePoint(string path)
        {
            lock (Asked) Asked[path] = Asked.GetValueOrDefault(path) + 1;
            return inner.IsReparsePoint(path);
        }
    }

    // ── link probe cache ──

    [Fact]
    public async Task Folders_are_probed_once_per_pass_and_every_file_every_time()
    {
        for (var i = 0; i < 50; i++) _sys.Files.AddFile($@"{WinTemp}\deep\x\f{i}.tmp", 10, Old);
        var report = await new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, null, _sys.Files)
            .ScanAsync([Junk("wt", WinTemp)]);
        Assert.Equal(50, report.Findings[0].ItemCount);

        var probe = new CountingProbe(_sys.Files);
        var r = await new JunkCleaner(_sys.Files, probe, null, _sys.RunningApps).CleanAsync(report.Findings);

        Assert.Equal(50, r.Rules[0].RemovedFiles);
        Assert.All(Enumerable.Range(0, 50), i => Assert.Equal(1, probe.Asked[$@"{WinTemp}\deep\x\f{i}.tmp"]));
        // x is asked once for the files (cached) and once more by the emptied-folder sweep (fresh); same for deep.
        Assert.Equal(2, probe.Asked[$@"{WinTemp}\deep\x"]);
        Assert.True(probe.Asked[@"C:\Windows"] <= 4, $"C:\\Windows asked {probe.Asked[@"C:\Windows"]} times");
    }

    [Fact]
    public async Task A_folder_found_to_be_a_link_stays_refused_for_the_pass()
    {
        _sys.Files.AddFile($@"{WinTemp}\x\a.tmp", 10, Old);
        _sys.Files.AddFile($@"{WinTemp}\x\b.tmp", 10, Old);
        var report = await new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, null, _sys.Files)
            .ScanAsync([Junk("wt", WinTemp)]);
        _sys.Files.MakeLink($@"{WinTemp}\x");

        var r = await new JunkCleaner(_sys.Files, _sys.Files, null, _sys.RunningApps).CleanAsync(report.Findings);
        Assert.Empty(_sys.Files.Deleted);
        Assert.Equal(2, r.Rules[0].Skipped.Count(s => s.Reason.Contains("link", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void The_cached_probe_answers_like_the_fresh_one()
    {
        _sys.Files.AddFile(@"C:\a\b\c\d.txt", 1, Old);
        _sys.Files.MakeLink(@"C:\a\b");
        var cache = new Dictionary<string, bool>(WinPath.Comparer);
        foreach (var p in new[] { @"C:\a\b\c\d.txt", @"C:\a\b\c", @"C:\a\b", @"C:\a", @"C:\", @"C:\a\x.txt", @"C:\z\y.txt" })
            Assert.Equal(JunkRoots.CrossesReparsePoint(_sys.Files, p), JunkRoots.CrossesReparsePoint(_sys.Files, p, cache));
    }

    // ── PathGuard ──

    /// <summary>The old ProtectedReason, a walk over every tree and profiles root, kept here as the reference.</summary>
    private static string? ReferenceProtectedReason(PathGuard g, string p)
    {
        foreach (var t in g.ProtectedTrees)
            if (WinPath.IsSameOrUnder(p, t)) return $"Protected folder ({t})";
        foreach (var r in g.ProfilesRoots)
        {
            if (!WinPath.IsStrictlyUnder(p, r)) continue;
            var rel = WinPath.RelativeSegments(p, r);
            if (rel.Length >= 2 && (PathGuard.ProtectedProfileFolders.Contains(rel[1], StringComparer.OrdinalIgnoreCase)
                                    || rel[1].StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
                return $"Personal folder ({rel[1]})";
            if (rel.Length >= 2)
            {
                var inside = string.Join('\\', rel.Skip(1));
                foreach (var sub in PathGuard.ProtectedProfileSubtrees)
                    if (inside.Equals(sub, StringComparison.OrdinalIgnoreCase) || inside.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase))
                        return $"Keys, passwords or mail ({sub})";
            }
        }
        return null;
    }

    private static IEnumerable<string> Paths(PathGuard g)
    {
        string[] tails = ["", @"\x", @"\x\y.tmp", @"Temp\a.log", @"Documents\cv.docx", @"onedrive - work\f", @"AppData\Roaming\Microsoft\Protect\k",
            @"AppData\Roaming\Microsoft\ProtectX\k", @"AppData\Local\Microsoft\Outlook", @"AppData\Local\Temp\t.tmp", @"Saved Games\s"];
        var bases = new List<string> { @"C:\", @"D:\", @"E:\", @"C:\Windows", @"C:\windows\system32", @"C:\Windows\System32x", @"C:\Program Files",
            @"C:\Program Files (x86)\App", @"C:\ProgramData\Microsoft\Crypto\RSA", @"C:\ProgramData\Microsoft\CryptoX", @"\\server\share" };
        bases.AddRange(g.ProtectedTrees);
        foreach (var r in g.ProfilesRoots) { bases.Add(r); bases.Add(r + @"\bob"); bases.Add(r + @"\Alice"); bases.Add(r + @"\Public"); }
        foreach (var b in bases)
            foreach (var t in tails)
            {
                var raw = t.Length == 0 ? b : b.TrimEnd('\\') + "\\" + t.TrimStart('\\');
                if (WinPath.Normalize(raw) is { } n) { yield return n; yield return n.ToUpperInvariant(); }
            }
    }

    [Fact]
    public void Protected_reasons_match_the_walk_over_every_tree()
    {
        _sys.Files.Profiles.AddRange([@"C:\Users\bob", @"D:\Users\alice", @"E:\carol"]);
        _sys.Files.Env["OneDriveCommercial"] = @"D:\";   // a tree that is a drive root: its key ends in a backslash
        foreach (var guard in new[] { new PathGuard(_sys.Files), new PathGuard(_sys.Files, @"C:\ProgramData\Spruce\Holding") })
        {
            var checkedPaths = 0;
            foreach (var p in Paths(guard))
            {
                Assert.Equal(ReferenceProtectedReason(guard, p), guard.ProtectedReason(p));
                checkedPaths++;
            }
            Assert.True(checkedPaths > 500);
        }
    }

    [Fact]
    public void File_refusals_still_cover_roots_profiles_and_broad_folders()
    {
        _sys.Files.Profiles.AddRange([@"C:\Users\bob", @"D:\Users\alice", @"E:\carol"]);
        var g = new PathGuard(_sys.Files);
        Assert.NotNull(g.FileRefusal(@"C:\Users\bob\ntuser.dat"));          // directly in a profile
        Assert.NotNull(g.FileRefusal(@"D:\Users\alice\ntuser.dat"));
        Assert.NotNull(g.FileRefusal(@"E:\carol\ntuser.dat"));
        Assert.NotNull(g.FileRefusal(@"E:\carol\Documents\a.txt"));
        Assert.NotNull(g.FileRefusal(@"C:\pagefile.sys"));
        Assert.NotNull(g.FileRefusal(@"C:\Windows\System32\drivers\x.sys"));
        Assert.Null(g.FileRefusal(@"C:\Windows\Temp\a.tmp"));
        Assert.Null(g.FileRefusal(@"D:\Users\alice\AppData\Local\Temp\a.tmp"));
        Assert.NotNull(g.RootRefusal(@"D:\Users\alice\AppData\Local", recursive: true, "*"));  // broad, every profile
        Assert.Null(g.RootRefusal(@"D:\Users\alice\AppData\Local", recursive: false, "IconCache.db"));
        Assert.False(g.CanRemoveDirectory(@"D:\Users\alice\AppData\LocalLow"));
        Assert.True(g.CanRemoveDirectory(@"D:\Users\alice\AppData\Local\Temp\x"));
    }

    // ── handlers alongside file rules ──

    private sealed class SlowHandler(JunkHandler kind, Func<CancellationToken, Task<HandlerEstimate>> estimate) : IJunkHandler
    {
        public static int Running;
        public static int MaxRunning;
        public JunkHandler Kind => kind;
        public async Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
        {
            var now = Interlocked.Increment(ref Running);
            lock (typeof(SlowHandler)) MaxRunning = Math.Max(MaxRunning, now);
            try { return await estimate(ct); }
            finally { Interlocked.Decrement(ref Running); }
        }
        public Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct) => Task.FromResult(new HandlerCleanResult(true, 0, null));
    }

    private sealed class SyncProgress(Action<JunkScanProgress> on) : IProgress<JunkScanProgress>
    {
        public void Report(JunkScanProgress value) => on(value);
    }

    [Fact]
    public async Task A_slow_handler_does_not_hold_up_the_file_rules_after_it()
    {
        _sys.Files.AddFile($@"{WinTemp}\a.tmp", 100, Old);
        var fileRuleSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new SlowHandler(JunkHandler.ComponentStore, async ct =>
        {
            // Finishes only once the file rule listed after it has been scanned (or gives up, which fails the test).
            var done = await Task.WhenAny(fileRuleSeen.Task, Task.Delay(TimeSpan.FromSeconds(10), ct));
            return done == fileRuleSeen.Task
                ? new HandlerEstimate(JunkStatus.Ready, 5000, 1, null)
                : new HandlerEstimate(JunkStatus.Failed, 0, 0, "waited for the file rule");
        });
        var scanner = new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, [slow], _sys.Files);
        var progress = new SyncProgress(p => { if (p.CurrentPath is not null || p.RuleName == "Rule wt") fileRuleSeen.TrySetResult(); });

        var report = await scanner.ScanAsync([Junk("dism", "", handler: JunkHandler.ComponentStore), Junk("wt", WinTemp)], progress);

        Assert.Equal(["dism", "wt"], report.Findings.Select(f => f.Rule.Id));   // rule order kept
        Assert.Equal(JunkStatus.Ready, report.Findings[0].Status);
        Assert.Equal(5000, report.Findings[0].SizeBytes);
        Assert.Equal(100, report.Findings[1].SizeBytes);
    }

    [Fact]
    public async Task Handler_estimates_run_a_few_at_a_time_and_a_failing_one_fails_alone()
    {
        SlowHandler.Running = 0;
        SlowHandler.MaxRunning = 0;
        async Task<HandlerEstimate> Wait(CancellationToken ct)
        {
            await Task.Delay(100, ct);
            return new HandlerEstimate(JunkStatus.Ready, 1, 1, null);
        }
        IJunkHandler[] handlers =
        [
            new SlowHandler(JunkHandler.ComponentStore, Wait),
            new SlowHandler(JunkHandler.DeliveryOptimization, Wait),
            new SlowHandler(JunkHandler.WindowsOld, Wait),
            new SlowHandler(JunkHandler.RecycleBin, _ => throw new InvalidOperationException("bin broke")),
        ];
        var scanner = new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, handlers, _sys.Files) { MaxHandlerConcurrency = 2 };
        var report = await scanner.ScanAsync([
            Junk("a", "", handler: JunkHandler.ComponentStore), Junk("b", "", handler: JunkHandler.DeliveryOptimization),
            Junk("c", "", handler: JunkHandler.WindowsOld), Junk("d", "", handler: JunkHandler.RecycleBin)]);

        Assert.InRange(SlowHandler.MaxRunning, 1, 2);
        Assert.Equal([JunkStatus.Ready, JunkStatus.Ready, JunkStatus.Ready, JunkStatus.Failed], report.Findings.Select(f => f.Status));
        Assert.Equal("bin broke", report.Findings[3].Note);
    }

    [Fact]
    public async Task Stopping_a_scan_stops_the_handler_estimates_too()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new SlowHandler(JunkHandler.ComponentStore, async ct =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new HandlerEstimate(JunkStatus.Ready, 1, 1, null);
        });
        var scanner = new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, [slow], _sys.Files);
        var scan = scanner.ScanAsync([Junk("dism", "", handler: JunkHandler.ComponentStore)], ct: cts.Token);
        await started.Task;
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
    }

    // ── DISM analysis cache ──

    private const string DismOut = """
        Backups and Disabled Features : 1.00 GB
        Cache and Temporary Data : 0 bytes
        Component Store Cleanup Recommended : Yes
        """;

    private int Analyses() => _sys.Processes.CommandLines().Count(c => c.Contains("/analyzecomponentstore", StringComparison.Ordinal));

    [Fact]
    public async Task The_dism_analysis_is_reused_for_ten_minutes_and_forgotten_by_a_clean()
    {
        _sys.Processes.Handler = (_, args) => new ProcessResult(0, args.Contains("/analyzecomponentstore") ? DismOut : "", "");
        var rule = Junk("wu", "", handler: JunkHandler.ComponentStore);

        var first = await new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock).EstimateAsync(rule, default);
        _sys.Clock.Advance(TimeSpan.FromMinutes(9));
        var second = await new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock).EstimateAsync(rule, default); // a new scan's handler
        Assert.Equal(1, Analyses());
        Assert.Equal(first, second);

        _sys.Clock.Advance(TimeSpan.FromMinutes(2));
        await new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock).EstimateAsync(rule, default);
        Assert.Equal(2, Analyses());

        var h = new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock);
        await h.CleanAsync(rule, default);
        await h.EstimateAsync(rule, default);
        Assert.Equal(3, Analyses());
    }

    [Fact]
    public async Task A_failed_analysis_is_not_reused_and_another_runner_has_its_own()
    {
        _sys.Processes.Handler = (_, _) => new ProcessResult(740, "", "Elevated permissions are required");
        var rule = Junk("wu", "", handler: JunkHandler.ComponentStore);
        var h = new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock);
        Assert.Equal(JunkStatus.Unavailable, (await h.EstimateAsync(rule, default)).Status);

        _sys.Processes.Handler = (_, args) => new ProcessResult(0, args.Contains("/analyzecomponentstore") ? DismOut : "", "");
        Assert.Equal(JunkStatus.Ready, (await h.EstimateAsync(rule, default)).Status);
        Assert.Equal(2, Analyses());

        var other = new FakeProcessRunner { Handler = (_, _) => new ProcessResult(0, "Component Store Cleanup Recommended : No", "") };
        Assert.Equal(JunkStatus.Empty, (await new ComponentStoreHandler(other, _sys.Files, _sys.Clock).EstimateAsync(rule, default)).Status);
    }

    [Fact]
    public async Task A_clock_set_back_does_not_keep_an_analysis_alive()
    {
        _sys.Processes.Handler = (_, args) => new ProcessResult(0, args.Contains("/analyzecomponentstore") ? DismOut : "", "");
        var rule = Junk("wu", "", handler: JunkHandler.ComponentStore);
        await new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock).EstimateAsync(rule, default);
        _sys.Clock.Advance(TimeSpan.FromHours(-3));
        await new ComponentStoreHandler(_sys.Processes, _sys.Files, _sys.Clock).EstimateAsync(rule, default);
        Assert.Equal(2, Analyses());
    }
}
