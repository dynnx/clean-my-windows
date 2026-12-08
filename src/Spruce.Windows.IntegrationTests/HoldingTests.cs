using Spruce.Core.Cleanup;
using Spruce.Helper;
using Spruce.Ipc;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// Spruce.Helper's 7-day hold: WinFileSystem.TryMoveToHolding puts a file in, HelperHoldings + HeldFileMover put it back.
/// Proves: the NtCreateFile-relative folder pinning, the handle-relative rename (never replacing), the final-path
/// re-check and the "never through a junction" rule work on real NTFS, end to end through HelperHoldings.
/// Can't prove: behaviour as LocalSystem (the runner is an elevated administrator; the helper's hold is SYSTEM-only),
/// and the race against a real concurrent attacker: the attack tests use a seam (HeldFileMover.AfterPinForTests) that
/// runs at exactly the moment between pin and rename, which is the worst case a racing user could hit.
/// </summary>
public sealed class HoldingTests(ITestOutputHelper output)
{
    private const string RunId = "20261207-120000-abc123";
    private readonly WinFileSystem _fs = new();

    /// <summary>The temp folders these tests use belong to the test account, so the trust and rule-folder checks are
    /// switched off here; their own tests below turn them back on.</summary>
    private static HelperHoldings Holdings(string holdingRoot) =>
        new(holdingRoot, TimeProvider.System, mayRestoreTo: _ => true, isTrusted: _ => true);

    private static RequestContext Context(bool admin = false) =>
        new(new ClientIdentity(Environment.ProcessId, null, Environment.UserName, TestEnv.CurrentUserSid, IsAdmin: admin),
            new NullProgress(), CancellationToken.None);

    /// <summary>Holds <paramref name="original"/> the way cleanJunk does: Begin, move, Seal.</summary>
    private string Hold(string holdingRoot, string original)
    {
        var runDir = Path.Combine(holdingRoot, RunId);
        HelperHoldings.Begin(runDir, TestEnv.CurrentUserSid, DateTimeOffset.UtcNow);
        Assert.True(_fs.TryMoveToHolding(original, runDir, out var held), "setup: the file must move into the hold");
        HelperHoldings.Seal(runDir, TestEnv.CurrentUserSid, DateTimeOffset.UtcNow, new[] { new HeldItem(original, held!) });
        return held!;
    }

    [WindowsFact]
    public void Hold_then_restore_puts_the_file_back_byte_identical()
    {
        using var t = new TempDir();
        var content = FileSystemTests.RandomBytes(300_000);
        var original = t.File(@"orig\folder\report.dat", content);
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);
        Assert.False(File.Exists(original));

        // The original folder is gone too: the put-back recreates it (relative to its pinned parent).
        Directory.Delete(Path.GetDirectoryName(original)!);

        var holdings = Holdings(holdingRoot);
        var listed = holdings.List(Context().Client);
        var info = Assert.Single(listed.Holdings);
        Assert.Equal(1, info.ItemCount);

        var result = holdings.Restore(new RestoreHoldingRequest(RunId), Context());
        foreach (var p in result.Problems) output.WriteLine($"{p.ItemId}: {p.Error}");

        Assert.Equal(1, result.Restored);
        Assert.Equal(0, result.Remaining);
        Assert.Equal(content, File.ReadAllBytes(original));
        Assert.False(File.Exists(held));
        Assert.False(Directory.Exists(Path.Combine(holdingRoot, RunId))); // an emptied run folder is removed
    }

    [WindowsFact]
    public void A_hold_folder_someone_else_could_have_written_is_ignored()
    {
        // Review 3 (privilege #3): an installer that pre-made %ProgramData%\Clean My Windows\holding with ProgramData's inherited
        // permissions would let a user plant <run>\C\Windows\System32\x.dll plus a manifest naming themselves. A run
        // folder or manifest owned or writable by anyone but SYSTEM, Administrators or TrustedInstaller is never read.
        using var t = new TempDir();
        var original = t.File(@"orig\x.tmp", FileSystemTests.RandomBytes(100));
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);
        Assert.False(SecureDirectory.IsTrusted(Path.Combine(holdingRoot, RunId)), "a folder this test account made is not trusted");

        var real = new HelperHoldings(holdingRoot, TimeProvider.System, mayRestoreTo: _ => true); // real trust check
        Assert.Empty(real.List(Context(admin: true).Client).Holdings);
        var e = Assert.Throws<HelperException>(() => real.Restore(new RestoreHoldingRequest(RunId), Context(admin: true)));
        Assert.Equal(IpcErrorCode.NotFound, e.Code);
        Assert.True(File.Exists(held));
        Assert.False(File.Exists(original));

        // Windows' own folders pass the same check.
        Assert.True(SecureDirectory.IsTrusted(Environment.SystemDirectory));
    }

    [WindowsFact]
    public void A_file_only_goes_back_into_a_folder_a_cleanup_rule_cleans()
    {
        using var t = new TempDir();
        var original = t.File(@"orig\x.tmp", FileSystemTests.RandomBytes(100));
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);

        var result = new HelperHoldings(holdingRoot, TimeProvider.System, mayRestoreTo: p => !p.StartsWith(t.Path, StringComparison.OrdinalIgnoreCase),
            isTrusted: _ => true).Restore(new RestoreHoldingRequest(RunId), Context());
        Assert.Equal(0, result.Restored);
        Assert.Equal(1, result.Failed);
        Assert.Contains("folders its cleanup rules clean", Assert.Single(result.Problems).Error);
        Assert.True(File.Exists(held));
    }

    [WindowsFact]
    public void Restore_never_overwrites_a_file_at_the_original_place()
    {
        using var t = new TempDir();
        var content = FileSystemTests.RandomBytes(1000);
        var original = t.File(@"orig\x.tmp", content);
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);

        var newer = FileSystemTests.RandomBytes(10);
        File.WriteAllBytes(original, newer);

        // Straight through the mover…
        Assert.Equal(PutBackStatus.Occupied, HeldFileMover.Restore(held, original).Status);
        // …and through the holdings (the early probe is only a hint; the rename itself never replaces).
        var result = Holdings(holdingRoot).Restore(new RestoreHoldingRequest(RunId), Context());
        Assert.Equal(0, result.Restored);
        Assert.Equal(1, result.Occupied);
        Assert.Equal(1, result.Remaining);
        Assert.Equal(newer, File.ReadAllBytes(original));
        Assert.Equal(content, File.ReadAllBytes(held));
    }

    [WindowsFact]
    public void Restore_refuses_a_hold_on_another_drive()
    {
        using var t = new TempDir();
        var original = t.Combine("orig", "f.bin");
        var tempDrive = char.ToUpperInvariant(original[0]);

        // The rule path: decided before any file is opened, whatever drives exist.
        var otherLetter = tempDrive == 'Z' ? 'Y' : 'Z';
        var r = HeldFileMover.Restore($@"{otherLetter}:\holding\{RunId}\{tempDrive}\x\f.bin", original);
        Assert.Equal(PutBackStatus.Failed, r.Status);
        Assert.Contains("another drive", r.Reason);
        Assert.False(File.Exists(original));

        // A real second drive, when the runner has one (D: on GitHub's windows-latest).
        var other = TestEnv.OtherDriveFolder();
        if (other is null)
        {
            output.WriteLine("No second drive: only the rule path was exercised.");
            return;
        }
        using var far = new TempDir(other);
        var content = FileSystemTests.RandomBytes(100);
        var held = far.File(@"held\f.bin", content);
        r = HeldFileMover.Restore(held, original);
        Assert.Equal(PutBackStatus.Failed, r.Status);
        Assert.Contains("another drive", r.Reason);
        Assert.False(File.Exists(original));
        Assert.Equal(content, File.ReadAllBytes(held));
    }

    [WindowsFact]
    public void Restore_refuses_a_junction_already_on_the_way_back()
    {
        using var t = new TempDir();
        var content = FileSystemTests.RandomBytes(100);
        var original = t.File(@"orig\link\f.bin", content);
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);

        // Replace orig\link (now empty) with a junction to a folder the attacker wants the file in.
        var target = t.Dir("attacker-target");
        Directory.Delete(t.Combine("orig", "link"));
        NativeTestOps.CreateJunction(t.Combine("orig", "link"), target);

        var r = HeldFileMover.Restore(held, original);

        Assert.Equal(PutBackStatus.Failed, r.Status);
        output.WriteLine(r.Reason);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.Equal(content, File.ReadAllBytes(held));
    }

    /// <summary>THE ATTACK, variant 1: the original folder is pinned (open, no delete sharing), then turned into a
    /// junction in place (an empty folder can be made a mount point by anyone who may write to it; share modes don't
    /// stop that). The rename is relative to the pinned folder's handle, so the file must not land in the junction's
    /// target. Asserted: nothing ever appears in the target, and the file is not lost (it is in the real folder or still
    /// held).</summary>
    [WindowsFact]
    public void Attack_folder_turned_into_a_junction_after_pinning_never_redirects_the_file()
    {
        using var t = new TempDir();
        var content = FileSystemTests.RandomBytes(4096);
        var original = t.File(@"orig\temp\f.bin", content);
        var parent = Path.GetDirectoryName(original)!;
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);
        var target = t.Dir("attacker-target");

        string? hookResult = null;
        HeldFileMover.AfterPinForTests = pinned =>
        {
            if (!string.Equals(pinned, parent, StringComparison.OrdinalIgnoreCase)) return;
            hookResult = NativeTestOps.TrySetJunction(pinned, target, out var err)
                ? "junction set on the pinned folder"
                : $"junction refused while pinned (Win32 error {err})";
        };
        PutBack r;
        try
        {
            r = HeldFileMover.Restore(held, original);
        }
        finally
        {
            HeldFileMover.AfterPinForTests = null;
        }
        output.WriteLine($"hook: {hookResult ?? "not called"}; result: {r.Status} {r.Reason}");
        Assert.NotNull(hookResult);

        Assert.Empty(Directory.EnumerateFileSystemEntries(target));

        // Turn the folder back into a plain one and find the file: restored into the real folder, or still held.
        if (NativeTestOps.IsReparsePoint(parent)) Assert.True(NativeTestOps.TryRemoveJunction(parent));
        var inPlace = File.Exists(original);
        var stillHeld = File.Exists(held);
        Assert.True(inPlace ^ stillHeld, $"file lost or duplicated (in place {inPlace}, held {stillHeld})");
        Assert.Equal(content, File.ReadAllBytes(inPlace ? original : held));
        Assert.Equal(inPlace, r.Status == PutBackStatus.Restored);
    }

    /// <summary>THE ATTACK, variant 2: after pinning, the attacker tries to rename the pinned folder away and put a
    /// junction at its name. The pin (no FILE_SHARE_DELETE) must make the rename fail; if it somehow succeeded, the
    /// junction goes in and nothing may still land in its target.</summary>
    [WindowsFact]
    public void Attack_pinned_folder_cannot_be_swapped_for_a_junction()
    {
        using var t = new TempDir();
        var content = FileSystemTests.RandomBytes(4096);
        var original = t.File(@"orig\temp\f.bin", content);
        var parent = Path.GetDirectoryName(original)!;
        var holdingRoot = t.Dir("holding");
        var held = Hold(holdingRoot, original);
        var target = t.Dir("attacker-target");

        string? hookResult = null;
        HeldFileMover.AfterPinForTests = pinned =>
        {
            if (!string.Equals(pinned, parent, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                Directory.Move(pinned, pinned + ".moved");
                NativeTestOps.CreateJunction(pinned, target);
                hookResult = "SWAPPED: the pinned folder was renamed and a junction put in its place";
            }
            catch (IOException e) { hookResult = "rename refused while pinned: " + e.Message; }
            catch (UnauthorizedAccessException e) { hookResult = "rename refused while pinned: " + e.Message; }
        };
        PutBack r;
        try
        {
            r = HeldFileMover.Restore(held, original);
        }
        finally
        {
            HeldFileMover.AfterPinForTests = null;
        }
        output.WriteLine($"hook: {hookResult ?? "not called"}; result: {r.Status} {r.Reason}");
        Assert.NotNull(hookResult);
        Assert.StartsWith("rename refused", hookResult);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.Equal(PutBackStatus.Restored, r.Status);
        Assert.Equal(content, File.ReadAllBytes(original));
    }

    private sealed class NullProgress : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) { }
    }
}
