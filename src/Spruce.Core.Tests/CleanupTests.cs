using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

public sealed class CleanupTests
{
    private readonly FakeSystem _sys = new();
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private DateTimeOffset Old => _sys.Clock.Now.AddDays(-10);

    private JunkScanner Scanner(IEnumerable<IJunkHandler>? handlers = null) =>
        new(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, handlers, _sys.Files);

    private JunkCleaner Cleaner(CleanOptions? options = null, IEnumerable<IJunkHandler>? handlers = null) =>
        new(_sys.Files, _sys.Files, handlers, _sys.RunningApps, options);

    [Fact]
    public async Task Scan_respects_min_age_and_groups_results()
    {
        _sys.Files.AddFile($@"{Temp}\old.tmp", 4000, Old);
        _sys.Files.AddFile($@"{Temp}\sub\older.log", 6000, Old);
        _sys.Files.AddFile($@"{Temp}\fresh.tmp", 1000, _sys.Clock.Now.AddHours(-2));
        _sys.Files.AddFile(@"C:\Windows\Logs\CBS\CBS.log", 9000, Old);

        var report = await Scanner().ScanAsync([
            Junk("temp", "%TEMP%", minAgeHours: 24),
            Junk("cbs", @"%WINDIR%\Logs\CBS", "*.log", group: "Logs & crash reports"),
        ]);

        var temp = report.Findings[0];
        Assert.Equal(JunkStatus.Ready, temp.Status);
        Assert.Equal([$@"{Temp}\old.tmp", $@"{Temp}\sub\older.log"], temp.Files.Select(f => f.Path));
        Assert.Equal(10_000, temp.SizeBytes);
        Assert.Equal(["System junk", "Logs & crash reports"], report.Groups.Select(g => g.Name));
        Assert.Equal(19_000, report.TotalBytes);

        _sys.Clock.Advance(TimeSpan.FromDays(1));
        var later = await Scanner().ScanAsync([Junk("temp", "%TEMP%", minAgeHours: 24)]);
        Assert.Equal(3, later.Findings[0].ItemCount);
    }

    [Fact]
    public async Task Rule_is_skipped_while_its_app_runs()
    {
        const string cache = @"C:\Users\bob\AppData\Local\Google\Chrome\User Data";
        _sys.Files.AddFile($@"{cache}\Default\Cache\Cache_Data\f_000001", 50_000, Old);
        _sys.Files.AddFile($@"{cache}\Profile 1\Cache\Cache_Data\f_000002", 70_000, Old);
        var rule = Junk("chrome", @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache", app: "chrome", group: "Browser caches");

        _sys.RunningApps.Running.Add("chrome");
        var running = (await Scanner().ScanAsync([rule])).Findings[0];
        Assert.Equal(JunkStatus.AppRunning, running.Status);
        Assert.Empty(running.Files);
        Assert.Equal("Close Chrome to clean this.", running.Note);

        _sys.RunningApps.Running.Clear();
        var closed = (await Scanner().ScanAsync([rule])).Findings[0];
        Assert.Equal(120_000, closed.SizeBytes);
        Assert.Equal(2, closed.Roots.Count); // both profiles via the glob

        // Reopened between scan and clean: the cleaner refuses too.
        _sys.RunningApps.Running.Add("chrome");
        var res = await Cleaner().CleanAsync([closed]);
        Assert.Equal(0, res.FreedBytes);
        Assert.Empty(_sys.Files.Deleted);
    }

    [Fact]
    public async Task Clean_deletes_only_scanned_files_and_removes_emptied_folders_bottom_up()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        _sys.Files.AddFile($@"{Temp}\x\y\z\deep.tmp", 200, Old);
        _sys.Files.AddFile($@"{Temp}\keep\locked.tmp", 300, Old);
        _sys.Files.Locked.Add($@"{Temp}\keep\locked.tmp");
        var report = await Scanner().ScanAsync([Junk("temp", "%TEMP%")]);

        _sys.Files.AddFile($@"{Temp}\x\arrived-after-scan.tmp", 999, Old);
        var res = await Cleaner().CleanAsync(report.Findings);

        Assert.Equal(300, res.FreedBytes);
        Assert.Equal(2, res.RemovedFiles);
        Assert.Contains(res.Skipped, s => s.Reason == "In use or access denied");
        Assert.True(_sys.Files.FileExists($@"{Temp}\x\arrived-after-scan.tmp"));
        Assert.False(_sys.Files.HasDirectory($@"{Temp}\x\y\z"));
        Assert.False(_sys.Files.HasDirectory($@"{Temp}\x\y"));
        Assert.True(_sys.Files.HasDirectory($@"{Temp}\x"));      // not empty
        Assert.True(_sys.Files.HasDirectory(Temp));               // the rule root is never removed
        Assert.Equal([$@"{Temp}\x\y\z", $@"{Temp}\x\y"], _sys.Files.DeletedDirectories);
    }

    [Fact]
    public async Task A_finding_built_outside_the_scanner_deletes_nothing()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        _sys.Files.AddFile(@"C:\Users\bob\Documents\thesis.docx", 100, Old);
        var forged = new JunkFinding
        {
            Rule = Junk("temp", "%TEMP%"),
            Status = JunkStatus.Ready,
            Files = [new FileEntry($@"{Temp}\a.tmp", 100, Old, Old, false), new FileEntry(@"C:\Users\bob\Documents\thesis.docx", 100, Old, Old, false)],
        };
        var res = await Cleaner().CleanAsync([forged]);
        Assert.Equal(0, res.RemovedFiles);
        Assert.All(res.Skipped, s => Assert.Equal("Not part of the scan", s.Reason));

        // A real finding edited with "with" to add an outside file can't widen it either.
        var real = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        var widened = real with { Files = [.. real.Files, new FileEntry(@"C:\Users\bob\Documents\thesis.docx", 100, Old, Old, false),
                                           new FileEntry($@"{Temp}\..\..\..\Documents\thesis.docx", 100, Old, Old, false)] };
        var res2 = await Cleaner().CleanAsync([widened]);
        Assert.Equal(1, res2.RemovedFiles);
        Assert.True(_sys.Files.FileExists(@"C:\Users\bob\Documents\thesis.docx"));
    }

    [Fact]
    public async Task WithOnly_narrows_a_finding()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        _sys.Files.AddFile($@"{Temp}\b.tmp", 100, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        var res = await Cleaner().CleanAsync([f.WithOnly([$@"{Temp}\B.TMP"])]);
        Assert.Equal([$@"{Temp}\b.tmp"], _sys.Files.Deleted);
        Assert.Equal(100, res.FreedBytes);
    }

    [Theory]
    [InlineData(@"%TEMP%\..\..\..\Documents", true)]          // escapes into Documents
    [InlineData(@"C:\", true)]                                // drive root
    [InlineData(@"D:\", true)]
    [InlineData(@"%USERPROFILE%", true)]                      // profile root
    [InlineData(@"C:\Users", true)]
    [InlineData(@"C:\Users\alice", true)]                     // another profile root
    [InlineData(@"C:\Users\alice\Desktop\stuff", true)]       // someone else's Desktop
    [InlineData(@"%USERPROFILE%\Pictures", true)]
    [InlineData(@"%USERPROFILE%\Videos\Captures", true)]
    [InlineData(@"%USERPROFILE%\Music", true)]
    [InlineData(@"%USERPROFILE%\OneDrive - Contoso", true)]
    [InlineData(@"%OneDrive%\Temp", true)]
    [InlineData(@"%WINDIR%\System32\LogFiles", true)]
    [InlineData(@"%WINDIR%", true)]                           // broad root, recursive
    [InlineData(@"%ProgramFiles%\App\cache", true)]
    [InlineData(@"C:\PROGRA~1\App\cache", true)]              // 8.3 alias of Program Files
    [InlineData(@"%LOCALAPPDATA%", true)]                     // broad root, recursive
    [InlineData(@"C:\Spruce\Holding\x", true)]                // the holding folder
    [InlineData(@"\\?\C:\Users\bob\AppData\Local\Temp", true)] // device path
    [InlineData(@"%TEMP%", false)]
    [InlineData(@"%WINDIR%\Logs\CBS", false)]
    [InlineData(@"%LOCALAPPDATA%\Microsoft\Windows\Explorer", false)]
    public void Guard_refuses_dangerous_roots(string raw, bool refused)
    {
        var guard = new PathGuard(_sys.Files, @"C:\Spruce\Holding");
        var expanded = _sys.Files.ExpandEnvironment(raw);
        var ok = WinPath.TryNormalize(expanded, out var n);
        var refusal = ok ? guard.RootRefusal(n, recursive: true, "*") : "unparseable";
        Assert.Equal(refused, refusal is not null);
    }

    [Fact]
    public void Broad_roots_allow_only_a_literal_non_recursive_file()
    {
        var guard = new PathGuard(_sys.Files);
        Assert.Null(guard.RootRefusal(@"C:\Users\bob\AppData\Local", recursive: false, "IconCache.db"));
        Assert.NotNull(guard.RootRefusal(@"C:\Users\bob\AppData\Local", recursive: false, "*.db"));
        Assert.NotNull(guard.RootRefusal(@"C:\Users\bob", recursive: false, "ntuser.dat"));
        Assert.NotNull(guard.FileRefusal(@"C:\pagefile.sys"));
        Assert.NotNull(guard.FileRefusal(@"C:\Users\bob\NTUSER.DAT"));
        Assert.Null(guard.FileRefusal(@"C:\Users\bob\AppData\Local\IconCache.db"));
    }

    [Fact]
    public async Task Rules_pointing_at_protected_places_are_refused_and_nothing_is_listed()
    {
        _sys.Files.AddFile(@"C:\Users\bob\Documents\a.docx", 100, Old);
        _sys.Files.AddFile(@"C:\Windows\System32\LogFiles\x.log", 100, Old);
        _sys.Files.AddFile(@"C:\boot.ini", 100, Old);
        var report = await Scanner().ScanAsync([
            Junk("docs", @"%TEMP%\..\..\..\Documents"),
            Junk("sys32", @"%WINDIR%\System32\LogFiles"),
            Junk("root", @"C:\", "*.ini", recursive: false),
        ]);
        Assert.All(report.Findings, f => Assert.Equal(JunkStatus.Refused, f.Status));
        Assert.All(report.Findings, f => Assert.Empty(f.Files));
        var res = await Cleaner().CleanAsync(report.Findings);
        Assert.Empty(_sys.Files.Deleted);
        Assert.Equal(0, res.FreedBytes);
    }

    [Fact]
    public async Task Links_are_never_followed()
    {
        // A junction inside Temp pointing at Documents: the scan doesn't descend into it.
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        _sys.Files.AddFile($@"{Temp}\docs-link\thesis.docx", 100, Old);
        _sys.Files.MakeLink($@"{Temp}\docs-link");
        _sys.Files.AddFile($@"{Temp}\file-link.tmp", 100, Old);
        _sys.Files.MakeLink($@"{Temp}\file-link.tmp");
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        Assert.Equal([$@"{Temp}\a.tmp"], f.Files.Select(x => x.Path));

        // A rule whose root is itself a link is refused.
        _sys.Files.AddFile(@"C:\Users\bob\AppData\Local\LinkedCache\x.bin", 100, Old);
        _sys.Files.MakeLink(@"C:\Users\bob\AppData\Local\LinkedCache");
        var linked = (await Scanner().ScanAsync([Junk("lc", @"%LOCALAPPDATA%\LinkedCache")])).Findings[0];
        Assert.Equal(JunkStatus.Refused, linked.Status);
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_after_the_scan_is_left_alone()
    {
        _sys.Files.AddFile($@"{Temp}\sub\a.tmp", 100, Old);
        _sys.Files.AddFile($@"{Temp}\b.tmp", 100, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        _sys.Files.MakeLink($@"{Temp}\sub"); // swapped between scan and clean
        var res = await Cleaner().CleanAsync([f]);
        Assert.Equal([$@"{Temp}\b.tmp"], _sys.Files.Deleted);
        Assert.Contains(res.Skipped, s => s.Reason == "Is or sits under a link");
        Assert.True(_sys.Files.HasDirectory($@"{Temp}\sub"));

        // And a link above the rule root (Temp redirected) stops the whole rule.
        _sys.Files.AddFile($@"{Temp}\c.tmp", 100, Old);
        var g = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        _sys.Files.MakeLink(@"C:\Users\bob\AppData\Local");
        var res2 = await Cleaner().CleanAsync([g]);
        Assert.Equal(0, res2.RemovedFiles);
    }

    [Fact]
    public async Task A_file_matched_by_two_rules_counts_once()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        var report = await Scanner().ScanAsync([Junk("t1", "%TEMP%"), Junk("t2", @"%LOCALAPPDATA%\Temp")]);
        Assert.Equal(100, report.TotalBytes);
        Assert.Equal(JunkStatus.Empty, report.Findings[1].Status);
    }

    [Fact]
    public async Task Holding_mode_moves_files_instead_of_deleting()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 100, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        var res = await Cleaner(new CleanOptions { HoldingRoot = @"C:\ProgramData\Spruce\Holding" }).CleanAsync([f]);
        var held = Assert.Single(res.HeldPaths);
        Assert.StartsWith(@"C:\ProgramData\Spruce\Holding\", held, StringComparison.OrdinalIgnoreCase);
        Assert.True(_sys.Files.FileExists(held));
        Assert.False(_sys.Files.FileExists($@"{Temp}\a.tmp"));
        Assert.Equal(100, res.FreedBytes);
    }

    [Fact]
    public async Task Recycle_bin_handler_estimates_and_empties()
    {
        _sys.RecycleBin.SizeBytes = 1_200_000_000;
        _sys.RecycleBin.ItemCount = 214;
        var rule = Junk("bin", "", handler: JunkHandler.RecycleBin);
        var f = (await Scanner().ScanAsync([rule])).Findings[0];
        Assert.Equal(JunkStatus.Ready, f.Status);
        Assert.Equal(214, f.ItemCount);
        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);
        Assert.Equal(1_200_000_000, res.FreedBytes);
        Assert.Equal(0, _sys.RecycleBin.SizeBytes);
    }

    /// <summary>Data-loss review finding 10: SHEmptyRecycleBin takes everything, so a bin that grew since the scan is
    /// left alone (files My Clutter recycled a moment ago would be destroyed with it).</summary>
    [Fact]
    public async Task Recycle_bin_that_grew_since_the_scan_is_not_emptied()
    {
        _sys.RecycleBin.SizeBytes = 1_000;
        _sys.RecycleBin.ItemCount = 2;
        var rule = Junk("bin", "", handler: JunkHandler.RecycleBin);
        var f = (await Scanner().ScanAsync([rule])).Findings[0];
        _sys.RecycleBin.SizeBytes = 900_000;  // My Clutter just recycled a photo
        _sys.RecycleBin.ItemCount = 3;

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.Equal(0, res.FreedBytes);
        Assert.Contains("after the scan", res.Rules.Single().Error);
        Assert.Equal(900_000, _sys.RecycleBin.SizeBytes);
    }

    [Fact]
    public async Task Component_store_runs_dism_through_the_process_runner()
    {
        _sys.Processes.Handler = (file, args) => args.Contains("/analyzecomponentstore")
            ? new ProcessResult(0, """
                Windows Explorer Reported Size of Component Store : 8.12 GB
                Backups and Disabled Features : 1,50 GB
                Cache and Temporary Data :  512.00 MB
                Component Store Cleanup Recommended : Yes
                """, "")
            : new ProcessResult(0, "", "");
        var handler = new ComponentStoreHandler(_sys.Processes, _sys.Files);
        var rule = Junk("wu", "", handler: JunkHandler.ComponentStore);
        var f = (await Scanner([handler]).ScanAsync([rule])).Findings[0];
        Assert.Equal(JunkStatus.Ready, f.Status);
        Assert.Equal((long)(1.5 * 1024 * 1024 * 1024) + 512L * 1024 * 1024, f.SizeBytes);

        var res = await Cleaner(handlers: [handler]).CleanAsync([f]);
        Assert.Null(res.Rules[0].Error);
        Assert.Equal(@"C:\Windows\System32\dism.exe /online /cleanup-image /startcomponentcleanup", _sys.Processes.CommandLines().Last());

        _sys.Processes.Handler = (_, _) => new ProcessResult(740, "", "Elevated permissions are required");
        var denied = (await Scanner([handler]).ScanAsync([rule])).Findings[0];
        Assert.Equal(JunkStatus.Unavailable, denied.Status);
    }

    [Fact]
    public async Task Delivery_optimization_and_windows_old_handlers()
    {
        _sys.Files.AddFile(@"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache\a\b.dat", 5000, Old);
        var doHandler = new DeliveryOptimizationHandler(_sys.Processes, _sys.Files);
        var est = await doHandler.EstimateAsync(Junk("do", "", handler: JunkHandler.DeliveryOptimization), default);
        Assert.Equal(5000, est.SizeBytes);
        await doHandler.CleanAsync(Junk("do", "", handler: JunkHandler.DeliveryOptimization), default);
        Assert.Contains(_sys.Processes.CommandLines(), c => c.EndsWith("Delete-DeliveryOptimizationCache -Force", StringComparison.Ordinal));

        _sys.Files.AddFile(@"C:\Windows.old\Windows\System32\kernel32.dll", 7000, Old);
        _sys.Files.AddFile(@"C:\Windows.old\Users\bob\Documents\old.docx", 3000, Old);
        _sys.Files.AddFile(@"C:\Users\bob\Documents\keep.docx", 3000, Old);
        var wo = new WindowsOldHandler(_sys.Processes, _sys.Files, _sys.Files, _sys.Registry);
        var bad = Junk("wo", "", handler: JunkHandler.WindowsOld) with { Paths = [@"C:\Users\bob\Documents", @"C:\Windows.old\..\Users", @"%SystemDrive%\Windows.old"] };
        Assert.Equal([@"C:\Windows.old"], wo.Targets(bad));

        // Spruce hands the job to Windows' Disk Cleanup: no takeown, no icacls, no file-by-file delete of its own.
        foreach (var h in WindowsOldHandler.CleanupHandlers) _sys.Registry.CreateKey(RegHive.HKLM, WindowsOldHandler.VolumeCaches + "\\" + h);
        _sys.Files.AddFile(@"C:\Windows\System32\cleanmgr.exe", 1, Old);
        var flagsSeen = false;
        _sys.Processes.Handler = (file, args) =>
        {
            if (file.EndsWith("cleanmgr.exe", StringComparison.OrdinalIgnoreCase))
            {
                flagsSeen = _sys.Registry.GetValue(RegHive.HKLM, WindowsOldHandler.VolumeCaches + @"\Previous Installations", WindowsOldHandler.StateFlagsName) is not null;
                foreach (var f in _sys.Files.AllFiles().Where(f => f.StartsWith(@"C:\Windows.old\", StringComparison.OrdinalIgnoreCase))) _sys.Files.TryDeleteFile(f);
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old\Windows\System32");
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old\Windows");
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old\Users\bob\Documents");
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old\Users\bob");
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old\Users");
                _sys.Files.TryDeleteEmptyDirectory(@"C:\Windows.old");
            }
            return new ProcessResult(0, "", "");
        };

        // Waiting for a restart: refused, nothing run.
        _sys.Registry.CreateKey(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        var pending = await wo.CleanAsync(bad, default);
        Assert.False(pending.Ok);
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.Contains("cleanmgr", StringComparison.OrdinalIgnoreCase));
        _sys.Registry.DeleteKey(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");

        var r = await wo.CleanAsync(bad, default);
        Assert.True(r.Ok, r.Error);
        Assert.True(flagsSeen);
        Assert.Equal(10_000, r.FreedBytes);
        Assert.Contains(_sys.Processes.CommandLines(), c => c.EndsWith($"cleanmgr.exe /sagerun:{WindowsOldHandler.SageSlot}", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.Contains("takeown", StringComparison.OrdinalIgnoreCase) || c.Contains("icacls", StringComparison.OrdinalIgnoreCase));
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, WindowsOldHandler.VolumeCaches + @"\Previous Installations", WindowsOldHandler.StateFlagsName));
        Assert.True(_sys.Files.FileExists(@"C:\Users\bob\Documents\keep.docx"));
        Assert.False(_sys.Files.HasDirectory(@"C:\Windows.old"));
    }

    [Theory]
    [InlineData(@"C:\a\b\..\c", @"C:\a\c")]
    [InlineData(@"c:/a//b/./c", @"C:\a\b\c")]
    [InlineData(@"C:\Users\bob\Documents.\x", @"C:\Users\bob\Documents\x")]   // Windows drops trailing dots
    [InlineData(@"C:\Users\bob\Documents \x", @"C:\Users\bob\Documents\x")]   // and trailing spaces
    [InlineData(@"\\server\share\dir\..\f", @"\\server\share\f")]
    [InlineData(@"C:\a\..\..\b", null)]                // climbs above the root
    [InlineData(@"C:\a\file.txt:secret", null)]        // alternate data stream
    [InlineData(@"\\?\C:\a", null)]
    [InlineData(@"\\.\PhysicalDrive0", null)]
    [InlineData(@"C:relative", null)]
    [InlineData(@"relative\path", null)]
    [InlineData(@"C:\a\*", null)]
    [InlineData(@"C:\a\...\b", null)]
    public void WinPath_normalizes_or_refuses(string input, string? expected)
    {
        Assert.Equal(expected, WinPath.Normalize(input));
    }
}
