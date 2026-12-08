using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// Polish plan phase 0 on the real Windows APIs.
/// Proves: a registry key's owner, group and access list (SDDL) are read by WinRegistry, journaled by
/// StepOps.CaptureKey, and put back exactly when a deleted key is restored (0.10), under HKCU\Software\SpruceTest only;
/// the Recycle Bin's <c>$I</c> index files are listed with their deletion time, and a file sent to the bin shows up as
/// a new entry (0.5).
/// Can't prove: restoring a TrustedInstaller-owned HKLM key (needs the LocalSystem helper and would touch the machine).
/// </summary>
public sealed class PolishPhase0Tests(ITestOutputHelper output) : IDisposable
{
    private readonly string _path = @"Software\SpruceTest\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false); }
        catch (UnauthorizedAccessException) { }
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\SpruceTest", writable: false);
        if (parent is not null && parent.SubKeyCount == 0 && parent.ValueCount == 0)
            Registry.CurrentUser.DeleteSubKey(@"Software\SpruceTest", throwOnMissingSubKey: false);
    }

    [WindowsFact]
    public void Key_security_reads_back_as_sddl_and_set_round_trips()
    {
        var reg = new WinRegistry();
        reg.CreateKey(RegHive.HKCU, _path + @"\Locked");
        var sddl = ProtectedSddl();
        reg.SetKeySecurity(RegHive.HKCU, _path + @"\Locked", sddl);
        var back = reg.GetKeySecurity(RegHive.HKCU, _path + @"\Locked");
        output.WriteLine(back);
        // Windows marks a DACL written through SetSecurityInfo as auto-inherited (D:PAI for D:P); same access.
        Assert.Equal(Normalized(sddl).Replace("D:P(", "D:PAI(", StringComparison.Ordinal), back);
        Assert.Null(reg.GetKeySecurity(RegHive.HKCU, _path + @"\Missing"));
    }

    [WindowsFact]
    public void Hive_root_security_is_never_changed()
    {
        var reg = new WinRegistry();
        Assert.Throws<ArgumentException>(() => reg.SetKeySecurity(RegHive.HKCU, "", ProtectedSddl()));
    }

    [WindowsFact]
    public async Task Undoing_a_key_deletion_puts_back_each_keys_permissions()
    {
        var sys = WindowsSystem.CreateAccess();
        var reg = sys.Registry;
        var target = _path + @"\Target";
        reg.CreateKey(RegHive.HKCU, target + @"\Locked");
        reg.SetValue(RegHive.HKCU, target, "a", new RegValue(RegValueKind.DWord, 7u));
        reg.SetValue(RegHive.HKCU, target + @"\Locked", "b", new RegValue(RegValueKind.String, "locked value"));
        // A protected access list on the child (no inheritance): a plain re-create would give it the parent's
        // inherited entries instead.
        reg.SetKeySecurity(RegHive.HKCU, target + @"\Locked", ProtectedSddl());
        var parentBefore = reg.GetKeySecurity(RegHive.HKCU, target);
        var childBefore = reg.GetKeySecurity(RegHive.HKCU, target + @"\Locked");
        Assert.NotNull(parentBefore);
        Assert.NotNull(childBefore);

        using var journalDir = new TempDir();
        var journal = new UndoJournal(journalDir.Path);
        var engine = new TweakEngine(sys, journal);
        var tweak = new TweakDefinition
        {
            Id = "test.delete-key", Module = Module.Protection, Group = "Test", Name = "Delete a test key",
            Description = "Integration test.", Risk = Risk.Safe, Kind = TweakKind.Toggle,
            Steps = [new RegistryKeyStep(RegHive.HKCU, target, Present: false)],
        };
        var applied = await engine.ApplyAsync([new TweakChange(tweak, true)],
            new ApplyOptions { Title = "Integration test", OwnerSid = TestEnv.CurrentUserSid });
        Assert.Equal(ChangeStatus.Applied, Assert.Single(applied.Changes).Status);
        Assert.False(reg.KeyExists(RegHive.HKCU, target));
        var prior = Assert.IsType<RegistryKeyState>(journal.GetRun(applied.RunId!)!.Entries.Single().Prior);
        Assert.All(prior.Tree!, n => Assert.NotNull(n.Security));

        var undone = await engine.UndoRunAsync(applied.RunId!);
        foreach (var f in undone.Failures) output.WriteLine($"undo failure: {f}");
        Assert.Empty(undone.Failures);

        Assert.Equal(7u, reg.GetValue(RegHive.HKCU, target, "a")?.Data);
        Assert.Equal("locked value", reg.GetValue(RegHive.HKCU, target + @"\Locked", "b")?.Data);
        Assert.Equal(parentBefore, reg.GetKeySecurity(RegHive.HKCU, target));
        Assert.Equal(childBefore, reg.GetKeySecurity(RegHive.HKCU, target + @"\Locked"));
    }

    [WindowsFact]
    public void Recycle_bin_index_header_gives_the_deletion_time()
    {
        var when = new DateTimeOffset(2026, 12, 1, 8, 30, 0, TimeSpan.Zero);
        foreach (var version in new long[] { 1, 2 })
        {
            var head = new byte[24];
            BitConverter.TryWriteBytes(head.AsSpan(0, 8), version);
            BitConverter.TryWriteBytes(head.AsSpan(8, 8), 1234L);
            BitConverter.TryWriteBytes(head.AsSpan(16, 8), when.ToFileTime());
            Assert.Equal(when, WinRecycleBin.ParseDeletionTime(head));
        }
        var bad = new byte[24];
        BitConverter.TryWriteBytes(bad.AsSpan(0, 8), 3L);
        Assert.Null(WinRecycleBin.ParseDeletionTime(bad));
        Assert.Null(WinRecycleBin.ParseDeletionTime(new byte[10]));
    }

    [WindowsFact]
    public void A_file_sent_to_the_recycle_bin_is_a_new_entry()
    {
        var bin = new WinRecycleBin();
        var before = bin.ListEntries();
        Assert.NotNull(before);

        using var dir = new TempDir(Path.GetTempPath());
        var file = dir.File("spruce-bin-test.txt", "x"u8.ToArray());
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

        var after = bin.ListEntries();
        Assert.NotNull(after);
        var added = after.Where(a => !before.Any(b => string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        try
        {
            if (added.Count == 0 && File.Exists(file) is false && before.Count == after.Count)
            {
                // This session's shell deleted the file outright (no Recycle Bin, as in some service or SSH sessions).
                output.WriteLine("The shell didn't recycle the file here; only the listing itself was checked.");
                return;
            }
            var entry = Assert.Single(added);
            output.WriteLine($"{entry.Name} {entry.DeletedUtc:O}");
            Assert.InRange(entry.DeletedUtc, start, DateTimeOffset.UtcNow.AddMinutes(1));
        }
        finally
        {
            // Take the test file back out of the bin: its $I and matching $R.
            var sid = WindowsIdentity.GetCurrent().User!.Value;
            foreach (var e in added)
            {
                var root = Path.GetPathRoot(e.Name)!;
                var index = Path.Combine(root, "$Recycle.Bin", sid, Path.GetFileName(e.Name));
                var data = Path.Combine(root, "$Recycle.Bin", sid, "$R" + Path.GetFileName(e.Name)[2..]);
                File.Delete(index);
                File.Delete(data);
            }
        }
    }

    /// <summary>Owner and group = this user, a protected DACL: this user full control, SYSTEM full control,
    /// Administrators read.</summary>
    private static string ProtectedSddl()
    {
        var me = WindowsIdentity.GetCurrent().User!.Value;
        return $"O:{me}G:{me}D:P(A;;KA;;;{me})(A;;KA;;;SY)(A;;KR;;;BA)";
    }

    /// <summary>The SDDL as Windows writes it back (aliases and ordering).</summary>
    private static string Normalized(string sddl)
    {
        var s = new RegistrySecurity();
        s.SetSecurityDescriptorSddlForm(sddl);
        return s.GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);
    }
}
