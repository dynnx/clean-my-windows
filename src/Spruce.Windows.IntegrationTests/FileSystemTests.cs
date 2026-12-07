using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// WinFileSystem / SafeFileOps: delete and move by handle on a real NTFS volume.
/// Proves: the by-handle open, final-path check, link and hard-link refusals and the rename/delete through the handle
/// behave as documented against real junctions, symbolic links and hard links.
/// Can't prove: the race itself (a link swapped in between the open and the delete) — these tests build the hostile
/// shape before the call, which exercises the same final-path check the race would hit. They also run as the runner's
/// administrator, not as SYSTEM, and on the runner's NTFS volumes only (no FAT, ReFS or network paths).
/// </summary>
public sealed class FileSystemTests(ITestOutputHelper output)
{
    private readonly WinFileSystem _fs = new();

    [WindowsFact]
    public void Deletes_a_plain_file()
    {
        using var t = new TempDir();
        var file = t.File(@"a\plain.tmp", RandomBytes(4096));

        Assert.True(_fs.TryDeleteFile(file));
        Assert.False(File.Exists(file));
        // A path that is already gone counts as deleted.
        Assert.True(_fs.TryDeleteFile(file));
    }

    [WindowsFact]
    public void Deletes_a_read_only_file()
    {
        using var t = new TempDir();
        var file = t.File("ro.tmp", RandomBytes(16));
        File.SetAttributes(file, FileAttributes.ReadOnly);

        Assert.True(_fs.TryDeleteFile(file));
        Assert.False(File.Exists(file));
    }

    [WindowsFact]
    public void Refuses_a_file_with_two_hard_links()
    {
        using var t = new TempDir();
        var content = RandomBytes(1024);
        var a = t.File(@"links\a.tmp", content);
        var b = t.Combine("links", "b.tmp");
        NativeTestOps.CreateHardLink(b, a);

        Assert.False(_fs.TryDeleteFile(a));
        Assert.False(_fs.TryDeleteFile(b));
        Assert.Equal(content, File.ReadAllBytes(a));
        Assert.Equal(content, File.ReadAllBytes(b));

        // Moving to the hold is refused the same way (the held copy would share its data with a live file).
        Assert.False(_fs.TryMoveToHolding(a, t.Combine("hold", "run"), out var held));
        Assert.Null(held);
        Assert.True(File.Exists(a));
    }

    [WindowsFact]
    public void Never_deletes_through_a_junction_in_the_path()
    {
        using var t = new TempDir();
        var content = RandomBytes(512);
        var target = t.Dir("target");
        var canary = t.File(@"target\canary.txt", content);
        var link = t.Combine("link");
        NativeTestOps.CreateJunction(link, target);
        var throughLink = Path.Combine(link, "canary.txt");
        Assert.True(File.Exists(throughLink), "setup: the junction must resolve");

        Assert.False(_fs.TryDeleteFile(throughLink));
        Assert.False(_fs.TryMoveToHolding(throughLink, t.Combine("hold", "run"), out _));
        Assert.Equal(content, File.ReadAllBytes(canary));

        // Removing the junction itself is allowed and leaves its target alone.
        Assert.True(_fs.TryDeleteEmptyDirectory(link));
        Assert.False(Directory.Exists(link));
        Assert.Equal(content, File.ReadAllBytes(canary));
    }

    [WindowsAdminFact] // file and directory symbolic links need SeCreateSymbolicLinkPrivilege (or Developer Mode)
    public void Never_follows_a_symbolic_link()
    {
        using var t = new TempDir();
        var content = RandomBytes(256);
        var target = t.File(@"target\canary.txt", content);
        var fileLink = t.Combine("file-link.txt");
        File.CreateSymbolicLink(fileLink, target);
        var dirLink = t.Combine("dir-link");
        Directory.CreateSymbolicLink(dirLink, Path.GetDirectoryName(target)!);

        Assert.False(_fs.TryDeleteFile(fileLink));                               // the link itself: a reparse point
        Assert.False(_fs.TryDeleteFile(Path.Combine(dirLink, "canary.txt")));    // through a folder link: final path differs
        Assert.Equal(content, File.ReadAllBytes(target));
        Assert.Null(_fs.GetFileEntry(fileLink));
    }

    [WindowsFact]
    public void Enumeration_never_enters_a_junction()
    {
        using var t = new TempDir();
        t.File(@"root\keep\a.tmp", RandomBytes(10));
        t.File(@"outside\canary.txt", RandomBytes(10));
        NativeTestOps.CreateJunction(t.Combine("root", "link"), t.Combine("outside"));

        var found = _fs.EnumerateFiles(t.Combine("root"), "*", recursive: true).Select(f => f.Path).ToList();

        Assert.Single(found);
        Assert.EndsWith(@"keep\a.tmp", found[0], StringComparison.OrdinalIgnoreCase);
    }

    [WindowsFact]
    public async Task Cleaner_skips_a_file_changed_since_the_scan_and_never_crosses_a_junction()
    {
        using var t = new TempDir();
        var root = t.Dir("junk");
        var plain = t.File(@"junk\a.tmp", RandomBytes(2048));
        var changed = t.File(@"junk\sub\b.tmp", RandomBytes(2048));
        var canaryContent = RandomBytes(64);
        var canary = t.File(@"outside\canary.txt", canaryContent);
        NativeTestOps.CreateJunction(Path.Combine(root, "link"), Path.GetDirectoryName(canary)!);

        var sys = WindowsSystem.Create();
        var rule = new JunkRule
        {
            Id = "test.integration", Name = "Integration test files", Group = "Test", Description = "Test", Risk = Risk.Safe,
            Paths = new[] { root }, Pattern = "*", Recursive = true, MinAgeHours = 0, NeedsAdmin = false,
        };
        var scanner = new JunkScanner(sys.Core.Files, sys.RunningApps, sys.RecycleBin, probe: PhysicalReparsePointProbe.Instance);
        var report = await scanner.ScanAsync(new[] { rule });
        var finding = Assert.Single(report.Findings);
        Assert.Equal(JunkStatus.Ready, finding.Status);
        Assert.Equal(2, finding.Files.Count); // a.tmp and sub\b.tmp; nothing through the junction

        // Rewrite b.tmp after the scan: new size and write time.
        var rewritten = RandomBytes(4096);
        File.WriteAllBytes(changed, rewritten);

        var cleaner = new JunkCleaner(sys.Core.Files, PhysicalReparsePointProbe.Instance, apps: sys.RunningApps);
        var result = await cleaner.CleanAsync(report.Findings);
        var rr = Assert.Single(result.Rules);
        foreach (var s in rr.Skipped) output.WriteLine($"skipped {s.Path}: {s.Reason}");

        Assert.Null(rr.Error);
        Assert.Equal(1, rr.RemovedFiles);
        Assert.False(File.Exists(plain));
        Assert.Equal(rewritten, File.ReadAllBytes(changed));
        Assert.Contains(rr.Skipped, s => s.Path.EndsWith(@"sub\b.tmp", StringComparison.OrdinalIgnoreCase) && s.Reason == "Changed since the scan");
        Assert.Equal(canaryContent, File.ReadAllBytes(canary));
    }

    [WindowsFact]
    public void Move_to_holding_moves_records_and_locks_down_the_run_folder()
    {
        using var t = new TempDir();
        var content = RandomBytes(100_000);
        var source = t.File(@"src\deep\x.bin", content);
        var hold = t.Combine("hold", "20261207-120000-abc123");

        Assert.True(_fs.TryMoveToHolding(source, hold, out var held));
        Assert.Equal(Path.Combine(hold, WinFileSystem.RelativeForHolding(source)), held);
        Assert.False(File.Exists(source));
        Assert.Equal(content, File.ReadAllBytes(held!));

        // A second file of the same name gets "x (2).bin", never overwrites the first.
        var again = RandomBytes(10);
        File.WriteAllBytes(source, again);
        Assert.True(_fs.TryMoveToHolding(source, hold, out var held2));
        Assert.EndsWith("x (2).bin", held2, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(content, File.ReadAllBytes(held!));
        Assert.Equal(again, File.ReadAllBytes(held2!));

        // The run folder is protected: no inherited entries, only SYSTEM, Administrators and this account.
        var acl = new DirectoryInfo(hold).GetAccessControl(AccessControlSections.Access);
        Assert.True(acl.AreAccessRulesProtected);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value,
            TestEnv.CurrentUserSid,
        };
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            Assert.Contains(rule.IdentityReference.Value, allowed);

        // The hold never swallows itself.
        Assert.False(_fs.TryMoveToHolding(held!, hold, out _));
    }

    [WindowsFact]
    public void Move_to_holding_across_drives_copies_through_the_handle()
    {
        var other = TestEnv.OtherDriveFolder();
        if (other is null)
        {
            output.WriteLine("No second drive (RUNNER_TEMP / GITHUB_WORKSPACE on another letter): cross-volume path not exercised.");
            return;
        }
        using var src = new TempDir();
        using var dst = new TempDir(other);
        var content = RandomBytes(3 * 1024 * 1024 + 17); // more than one 1 MB copy buffer
        var source = src.File(@"x\big.bin", content);

        Assert.True(_fs.TryMoveToHolding(source, dst.Combine("run"), out var held));
        Assert.False(File.Exists(source));
        Assert.Equal(SHA256.HashData(content), SHA256.HashData(File.ReadAllBytes(held!)));
    }

    internal static byte[] RandomBytes(int n)
    {
        var b = new byte[n];
        Random.Shared.NextBytes(b);
        return b;
    }
}
