using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Extensions.Logging.Abstractions;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Core.Journal;
using Spruce.Helper;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// Native parts of the fixes from the third 2026-12-07 safety review, against the real machine. Nothing here changes
/// a service, task or system setting: service checks only read, the registry refusal is tried on a key that doesn't
/// exist, and every file lives in a throwaway temp folder.
/// Proves: in-use files are left alone, the install-folder parent check, the pinned child environment, the signer
/// identity read from a real signed binary, the dependents query against the SCM, the journal's write-through replace,
/// and that the helper drops catalogue entries that hit critical targets.
/// Can't prove: the checks as LocalSystem, or the Authenticode client check end to end (needs a signed build).
/// </summary>
public sealed class SafetyReview3Tests(ITestOutputHelper output)
{
    private readonly WinFileSystem _fs = new();

    // ---- data loss 7: files another program has open are "in use", even with FILE_SHARE_DELETE ----

    [WindowsFact]
    public void A_file_open_elsewhere_is_not_deleted_or_moved()
    {
        using var t = new TempDir();
        var file = t.File(@"in-use\cache.tmp", new byte[2048]);
        var hold = t.Dir("hold");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.False(_fs.TryDeleteFile(file));
            Assert.False(_fs.TryMoveToHolding(file, hold, out _));
            Assert.True(File.Exists(file));
        }
        Assert.True(_fs.TryDeleteFile(file)); // closed: now it goes
        Assert.False(File.Exists(file));
    }

    // ---- privilege 4: a folder above the install folder that someone else could replace ----

    [WindowsFact]
    public void Install_folder_parents_are_checked()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        Assert.Null(SecureDirectory.ReplaceableAncestor(Path.Combine(system32, "SpruceNoSuchFolder")));
        Assert.True(SecureDirectory.IsTrusted(system32));

        // A folder in the user's temp: its parents are owned by this account, which is not SYSTEM/Administrators/TI
        // unless the runner is itself the built-in Administrator account owning its profile.
        using var t = new TempDir();
        var inner = t.Dir("Spruce");
        var found = SecureDirectory.ReplaceableAncestor(inner);
        output.WriteLine($"replaceable ancestor of {inner}: {found ?? "(none)"}");
        Assert.NotNull(found);
        Assert.False(SecureDirectory.IsTrusted(inner));
    }

    // ---- privilege 7: helper children get a fixed PATH and an admin-only TEMP ----

    [WindowsFact]
    public async Task Child_programs_get_a_pinned_PATH_and_TEMP()
    {
        using var t = new TempDir();
        var temp = t.Dir("child-temp");
        var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        var r = await new WinProcessRunner(temp).RunAsync(cmd, ["/d", "/c", "set"], TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(0, r.ExitCode);
        var vars = r.StdOut.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()[1], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(temp, vars["TEMP"], ignoreCase: true);
        Assert.Equal(temp, vars["TMP"], ignoreCase: true);
        var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.All(vars["PATH"].Split(';', StringSplitOptions.RemoveEmptyEntries),
            p => Assert.StartsWith(windir, p, StringComparison.OrdinalIgnoreCase));

        // Without a pinned temp (the client), the child keeps this process's environment.
        var plain = await new WinProcessRunner().RunAsync(cmd, ["/d", "/c", "echo %TEMP%"], TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.NotEqual(temp, plain.StdOut.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    // ---- privilege 8: the signer identity, not the certificate thumbprint ----

    [WindowsFact]
    public void Signer_identity_is_read_from_a_signed_binary_and_absent_for_an_unsigned_one()
    {
        var dotnet = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
        var signed = ClientVerifier.SignerIdentity(dotnet);
        output.WriteLine($"{dotnet}: {signed ?? "(no identity)"}");
        Assert.NotNull(signed);
        Assert.Contains("|root:", signed);
        Assert.Contains("|eku:", signed);
        Assert.Equal(signed, ClientVerifier.SignerIdentity(dotnet)); // stable

        using var t = new TempDir();
        var unsigned = t.File("plain.exe", [0x4D, 0x5A, 0, 0]);
        Assert.Null(ClientVerifier.SignerIdentity(unsigned));
    }

    // ---- undo 10: services that others depend on (read only) ----

    [WindowsTheory]
    [InlineData("RpcSs")]
    [InlineData("Winmgmt")]
    [InlineData("W32Time")]
    [InlineData("Spooler")]
    public void Running_dependents_match_the_SCM(string name)
    {
        bool expected;
        try
        {
            using var sc = new ServiceController(name);
            var deps = sc.DependentServices;
            expected = deps.Any(d => d.Status != ServiceControllerStatus.Stopped);
            foreach (var d in deps) d.Dispose();
        }
        catch (InvalidOperationException)
        {
            output.WriteLine($"{name} is not installed on this image.");
            expected = false;
        }
        Assert.Equal(expected, new WinServiceControl().HasRunningDependents(name));
    }

    // ---- undo 2: critical targets are refused at the moment of change ----

    [WindowsFact]
    public void A_broad_HKLM_key_is_never_deleted()
    {
        // Doesn't exist, so even a broken guard would change nothing. The old guard allowed any 3-level path.
        var reg = new WinRegistry();
        Assert.Throws<ArgumentException>(() => reg.DeleteKey(RegHive.HKLM, @"SOFTWARE\Microsoft\SpruceTestNoSuchKey"));
        Assert.Throws<ArgumentException>(() => reg.DeleteKey(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services\SpruceTestNoSuchService"));
    }

    [WindowsFact]
    public void The_helper_drops_catalogue_entries_that_hit_critical_targets()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.Combine("catalog", "junk"));
        File.WriteAllText(t.Combine("catalog", "junk", "none.json"), "[]");
        Directory.CreateDirectory(t.Combine("catalog", "tweaks"));
        File.WriteAllText(t.Combine("catalog", "tweaks", "t.json"), """
            [
              {"id":"test.rpcss-off","module":"tweaks","group":"x","name":"x","description":"x","risk":"safe","kind":"toggle",
               "source":{"repo":"spruce"},"steps":[{"type":"service","name":"RpcSs","startup":"disabled"}]},
              {"id":"test.diagtrack-off","module":"tweaks","group":"x","name":"x","description":"x","risk":"safe","kind":"toggle",
               "source":{"repo":"spruce"},"steps":[{"type":"service","name":"DiagTrack","startup":"disabled"}]}
            ]
            """);
        var bundle = HelperState.LoadCatalog(t.Combine("catalog"), NullLogger.Instance);
        Assert.Equal(["test.diagtrack-off"], bundle.Tweaks.Select(x => x.Id));
    }

    // ---- undo 6: the journal's rename is written through ----

    [WindowsFact]
    public void Journal_survives_a_reload_after_write_through_replaces()
    {
        using var t = new TempDir();
        var dir = t.Dir("journal");
        var journal = new UndoJournal(dir);
        var run = journal.BeginRun("t");
        var id = journal.AppendStep(run, "x", "x", 0, true, new RegistryValueState(RegHive.HKCU, @"Software\SpruceTest", "v", null, null), "d");
        journal.AppendResult(run, id, true, null, null);
        Assert.Empty(Directory.EnumerateFiles(dir, "*.tmp"));
        Assert.Equal(id, Assert.Single(new UndoJournal(dir).GetRun(run)!.Entries).EntryId);

        // DurableFile itself: replaces an existing file, and refuses a missing source.
        var a = t.File("a.txt", "new"u8.ToArray());
        var b = t.File("b.txt", "old"u8.ToArray());
        DurableFile.Replace(a, b);
        Assert.Equal("new", File.ReadAllText(b));
        Assert.False(File.Exists(a));
        Assert.Throws<IOException>(() => DurableFile.Replace(a, b));
    }

    // ---- data loss, defence in depth: profiles from ProfileList ----

    [WindowsFact]
    public void Profile_folders_include_this_account()
    {
        var mine = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var all = _fs.ProfileFolders();
        output.WriteLine(string.Join(Environment.NewLine, all));
        Assert.Contains(all, p => string.Equals(p.TrimEnd('\\'), mine.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                                  || WindowsIdentity.GetCurrent().User?.Value.StartsWith("S-1-5-21-", StringComparison.Ordinal) != true);
        Assert.DoesNotContain(all, p => p.Contains(@"\ServiceProfiles\", StringComparison.OrdinalIgnoreCase)
                                        || p.EndsWith(@"\systemprofile", StringComparison.OrdinalIgnoreCase));
    }
}
