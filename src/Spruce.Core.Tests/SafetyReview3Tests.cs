using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Clutter;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>Third safety review (2026-12-07): cleanup, undo and privilege findings.</summary>
public sealed class SafetyReview3Tests
{
    private readonly FakeSystem _sys = new();
    private DateTimeOffset Old => _sys.Clock.Now.AddDays(-10);

    private JunkScanner Scanner() => new(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, null, _sys.Files);

    [Theory]
    [InlineData(@"D:\Data")]
    [InlineData(@"C:\Users\bob\source")]
    [InlineData(@"E:\Work\Projects")]
    public async Task Temp_pointing_at_a_data_folder_is_refused(string temp)
    {
        _sys.Files.Env["TEMP"] = temp;
        _sys.Files.AddFile($@"{temp}\thesis.docx", 4000, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%", minAgeHours: 24)])).Findings[0];
        Assert.Equal(JunkStatus.Refused, f.Status);
        Assert.Empty(f.Files);
        Assert.Contains("isn't a temp folder", f.Note);
    }

    [Theory]
    [InlineData(@"C:\Users\bob\AppData\Local\Temp", @"C:\Users\bob\AppData\Local\Temp")]
    [InlineData(@"C:\Users\bob\AppData\Local\Temp\2", @"C:\Users\bob\AppData\Local\Temp\2")]
    [InlineData(@"C:\Windows\Temp", @"C:\Windows\Temp")]
    [InlineData(@"D:\Temp", @"D:\Temp")]
    [InlineData(@"D:\scratch\tmp", @"D:\scratch\tmp")]
    public void Real_temp_folders_are_accepted(string temp, string expected)
    {
        _sys.Files.Env["TEMP"] = temp;
        Assert.Equal(expected, JunkRoots.ResolveTemp(_sys.Files, "TEMP", out var why));
        Assert.Null(why);
    }

    [Fact]
    public async Task Short_form_temp_matches_the_long_local_temp()
    {
        _sys.Files.Env["LOCALAPPDATA"] = @"C:\Users\John Smith\AppData\Local";
        _sys.Files.Env["TEMP"] = @"C:\Users\JOHNSM~1\AppData\Local\Temp";
        Assert.Equal(@"C:\Users\John Smith\AppData\Local\Temp", JunkRoots.ResolveTemp(_sys.Files, "TEMP", out _));

        // A short form that doesn't match this profile stays short, and short names are refused as cleanup roots.
        _sys.Files.Env["TEMP"] = @"C:\Users\OTHERU~1\AppData\Local\Temp";
        _sys.Files.AddFile(@"C:\Users\OTHERU~1\AppData\Local\Temp\a.tmp", 10, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%", minAgeHours: 24)])).Findings[0];
        Assert.Equal(JunkStatus.Refused, f.Status);
    }

    [Fact]
    public void Temp_at_a_drive_root_is_refused()
    {
        _sys.Files.Env["TEMP"] = @"D:\";
        Assert.Null(JunkRoots.ResolveTemp(_sys.Files, "TEMP", out _));
    }

    // ---- R1 #2: similar photos chained by single linkage ----

    private static FileEntry Photo(string name, long size = 1000) =>
        new(@"C:\Users\bob\Pictures\" + name, size, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, false);

    [Fact]
    public void Similar_photos_never_chain_distant_photos_together()
    {
        // A~B (4 bits), B~C (4 bits), A to C 8 bits: single linkage put all three in one group.
        var items = new List<(FileEntry, ulong)>
        {
            (Photo("a.jpg"), 0UL),
            (Photo("b.jpg"), 0b1111UL),
            (Photo("c.jpg"), 0b1111_1111UL),
        };
        var groups = SimilarImages.Group(items, maxDistance: 4);
        var g = Assert.Single(groups);
        Assert.Equal(2, g.Files.Count);
        Assert.DoesNotContain(g.Files, f => f.Path.EndsWith("c.jpg", StringComparison.Ordinal));
    }

    [Fact]
    public void Similar_photo_groups_are_capped()
    {
        var items = Enumerable.Range(0, 40).Select(i => (Photo($"p{i:00}.jpg"), 0UL)).ToList();
        var groups = SimilarImages.Group(items);
        Assert.All(groups, g => Assert.True(g.Files.Count <= SimilarImages.MaxGroupSize));
        Assert.Equal(40, groups.Sum(g => g.Files.Count));
        Assert.True(SimilarImages.DefaultMaxDistance <= 5);
    }

    // ---- R1 #9: duplicates ----

    [Fact]
    public void Duplicates_skip_project_folders_and_keep_the_copy_outside_downloads()
    {
        var bytes = new byte[5000];
        new Random(7).NextBytes(bytes);
        var t = _sys.Clock.Now.AddDays(-30);
        _sys.Files.AddFile(@"C:\Users\bob\Documents\report.bin", content: bytes, write: t);
        _sys.Files.AddFile(@"C:\Users\bob\Downloads\report.bin", content: bytes, write: t.AddDays(3)); // newer, but in Downloads
        _sys.Files.AddFile(@"C:\Users\bob\Documents\app\node_modules\x\report.bin", content: bytes, write: t);
        _sys.Files.AddDirectory(@"C:\Users\bob\Documents\repo\.git");
        _sys.Files.AddFile(@"C:\Users\bob\Documents\repo\src\report.bin", content: bytes, write: t);

        var r = new DuplicateFinder(_sys.Files, _sys.Files).Find([@"%USERPROFILE%"]);
        var g = Assert.Single(r.Groups);
        Assert.Equal(2, g.Files.Count);
        Assert.Equal(@"C:\Users\bob\Documents\report.bin", g.KeepPath);
    }

    // ---- R1 #8: Downloads installers ----

    [Fact]
    public void Downloads_suggests_only_old_top_level_installers()
    {
        var now = _sys.Clock.Now;
        const string dl = @"C:\Users\bob\Downloads";
        _sys.Files.AddFile($@"{dl}\ChromeSetup.exe", 1000, now.AddDays(-60), now.AddDays(-60));
        _sys.Files.AddFile($@"{dl}\NewSetup.msi", 1000, now.AddDays(-2), now.AddDays(-2));              // too new
        _sys.Files.AddFile($@"{dl}\SomeTool\tool.exe", 1000, now.AddDays(-60), now.AddDays(-60));       // in a subfolder
        _sys.Files.AddFile($@"{dl}\Portable\app.exe", 1000, now.AddDays(-60), now.AddDays(-60));
        _sys.Files.AddFile($@"{dl}\Portable\core.dll", 1000, now.AddDays(-60), now.AddDays(-60));

        var r = new DownloadsAnalyzer(_sys.Files, _sys.Clock).Analyze();
        Assert.Equal([$@"{dl}\ChromeSetup.exe"], r.Installers.Select(f => f.Path));
    }

    // ---- R1 #3: app leftovers ----

    private static readonly string[] Roots =
    [
        @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData",
        @"C:\Users\bob\AppData\Local", @"C:\Users\bob\AppData\Roaming",
    ];

    private static bool Shared(string n) => n is "Microsoft" or "Google" or "Start Menu" or "Programs";

    [Theory]
    [InlineData(@"C:\Users\bob\AppData\Roaming\Microsoft\Protect")]
    [InlineData(@"C:\Users\bob\AppData\Local\Google\Chrome\User Data")]
    [InlineData(@"C:\Users\bob\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup")]
    [InlineData(@"C:\Users\bob\AppData\Local\...")]
    [InlineData(@"C:\Users\bob\AppData\Local\. . .")]
    [InlineData(@"C:\Users\bob\AppData\Local\App.")]
    [InlineData(@"C:\Users\bob\AppData\Local")]
    [InlineData(@"C:\Users\bob\Documents\MyApp")]
    [InlineData(@"C:\Users\bob\AppData\Local\Vendor\App\Data")]
    public void Leftover_guard_refuses_deep_shared_and_dotted_folders(string candidate)
    {
        var guard = new PathGuard(_sys.Files);
        Assert.NotNull(LeftoverGuard.Refusal(candidate, Roots, guard, Shared));
    }

    [Theory]
    [InlineData(@"C:\Users\bob\AppData\Local\CoolApp")]
    [InlineData(@"C:\Users\bob\AppData\Roaming\Vendor\CoolApp")]
    [InlineData(@"C:\Program Files\CoolApp")]
    [InlineData(@"C:\ProgramData\Vendor\CoolApp")]
    public void Leftover_guard_allows_app_folders(string candidate)
    {
        var guard = new PathGuard(_sys.Files);
        Assert.Null(LeftoverGuard.Refusal(candidate, Roots, guard, Shared));
    }

    // ---- R3 #3: a held file only goes back into a folder a cleanup rule cleans ----

    [Theory]
    [InlineData(@"C:\Windows\Temp\x.tmp", true)]
    [InlineData(@"C:\Windows\Temp\sub\deep\x.tmp", true)]
    [InlineData(@"c:\windows\temp\X.TMP", true)]
    [InlineData(@"C:\Windows\System32\x.dll", false)]
    [InlineData(@"C:\Windows\Temp", false)]
    [InlineData(@"C:\Windows\Temp\..\System32\x.dll", false)]
    [InlineData(@"D:\Windows\Temp\x.tmp", false)]
    [InlineData(@"\\server\share\Windows\Temp\x.tmp", false)]
    public void Covers_matches_only_files_inside_the_rule_roots(string file, bool expected) =>
        Assert.Equal(expected, JunkRoots.Covers(_sys.Files, Junk("windows-temp", @"%SystemRoot%\Temp"), file));

    [Fact]
    public void Covers_follows_the_pattern_depth_and_wildcard_segments()
    {
        var dumps = Junk("minidumps", @"%SystemRoot%\Minidump", pattern: "*.dmp", recursive: false);
        Assert.True(JunkRoots.Covers(_sys.Files, dumps, @"C:\Windows\Minidump\120724-01.dmp"));
        Assert.False(JunkRoots.Covers(_sys.Files, dumps, @"C:\Windows\Minidump\notes.txt"));
        Assert.False(JunkRoots.Covers(_sys.Files, dumps, @"C:\Windows\Minidump\sub\a.dmp"));

        var chrome = Junk("chrome", @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache");
        Assert.True(JunkRoots.Covers(_sys.Files, chrome, @"C:\Users\bob\AppData\Local\Google\Chrome\User Data\Profile 1\Cache\data_1"));
        Assert.False(JunkRoots.Covers(_sys.Files, chrome, @"C:\Users\bob\AppData\Local\Google\Chrome\User Data\Profile 1\Login Data"));

        // A rule on %TEMP% follows TEMP only where it points at a real temp folder.
        var temp = Junk("temp", "%TEMP%");
        Assert.True(JunkRoots.Covers(_sys.Files, temp, @"C:\Users\bob\AppData\Local\Temp\a.tmp"));
        _sys.Files.Env["TEMP"] = @"D:\Data";
        Assert.False(JunkRoots.Covers(_sys.Files, temp, @"D:\Data\thesis.docx"));
        // Handler rules clean no files of their own.
        Assert.False(JunkRoots.Covers(_sys.Files, Junk("bin", "", handler: JunkHandler.RecycleBin), @"C:\$Recycle.Bin\x"));
    }

    /// <summary>Data-loss review, defence in depth: profiles outside %SystemDrive%\Users (ProfileList) are protected too,
    /// which matters in the helper, where %USERPROFILE% is SYSTEM's.</summary>
    [Theory]
    [InlineData(@"D:\Users\bob\Documents\thesis.docx")]
    [InlineData(@"D:\Users\bob\AppData\Roaming\Microsoft\Protect\x")]
    [InlineData(@"E:\carol\Desktop\a.txt")]
    public void Profiles_on_other_drives_are_protected(string file)
    {
        _sys.Files.Profiles.AddRange([@"C:\Users\alice", @"D:\Users\bob", @"E:\carol"]);
        var guard = new PathGuard(_sys.Files, @"C:\ProgramData\Spruce\holding");
        Assert.NotNull(guard.ProtectedReason(file));
        Assert.NotNull(guard.RootRefusal(@"D:\Users\bob", true, "*"));
        Assert.NotNull(guard.RootRefusal(@"E:\carol", true, "*"));
        Assert.Null(guard.ProtectedReason(@"D:\Users\bob\AppData\Local\Temp\x.tmp"));
    }
}
