using Spruce.Presentation.Models;
using Spruce.Core.Cleanup;

namespace Spruce.Client.State;

/// <summary>
/// The 7-day "Undo cleanup" hold (PLAN.md §5 rule 2) for files the client cleans itself (user-folder junk).
/// Each cleanup gets its own folder under %LocalAppData%\Clean My Windows\Holding\&lt;id&gt;. Spruce.Windows'
/// TryMoveToHolding keeps each file's full path underneath (C:\Users\a\x.tmp → &lt;run&gt;\C\Users\a\x.tmp), so the
/// original location is read back from the held path. A small manifest records size, count, expiry and each file's
/// original path (so a file renamed on its way in, "x (2).tmp", is restored under its own name).
/// Expired holds are deleted when the list is read. A hold that was never sealed (cleanup cancelled or the app stopped)
/// but holds files is never thrown away early: it is listed and restorable for 7 days from when it was made.
/// Nothing is deleted on a guess: a run folder is only removed as empty when its files were listed successfully and
/// there were none (a folder antivirus is scanning, or a manifest that can't be read right now, is left for next time),
/// and expiry is held back when the clock jumped forward (<see cref="PurgeClock"/>).
/// <paramref name="restoreRefusal"/> says why a file may not be put back at a path (null = it may); without one,
/// nothing is put back. The hold lives in the user's own folder, so its manifest is the user's to change: the original
/// paths it names are checked again here, never trusted.
/// </summary>
public sealed class HoldingStore(string root, Func<string, string?>? restoreRefusal = null)
{
    private readonly Func<string, string?> _restoreRefusal = restoreRefusal ?? (_ => "Clean My Windows can't check where this file goes.");
    private readonly PurgeClock _clock = new(Path.Combine(root, "purge-clock.json"));

    public const string ManifestName = "spruce-hold.json";

    /// <summary>Original = the file's full path before cleaning; Held = its path relative to the run folder.</summary>
    public sealed record HeldFile(string Original, string Held);

    public sealed record Manifest(DateTimeOffset CleanedAt, DateTimeOffset ExpiresAt, long Bytes, int ItemCount, IReadOnlyList<HeldFile>? Files = null);

    public static readonly TimeSpan UnsealedHold = TimeSpan.FromDays(7);

    public string Root => root;

    /// <summary>A fresh, empty folder for one cleanup.</summary>
    public string NewRun(DateTimeOffset now)
    {
        var id = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Seal(string runDir, Manifest manifest)
    {
        if (manifest.ItemCount <= 0 && HeldFiles(runDir) is { Count: 0 }) { TryDelete(runDir); return; }
        JsonFile.Write(Path.Combine(runDir, ManifestName), manifest);
    }

    /// <summary>Every held file in a run folder (the manifest excluded). Null when the folder couldn't be listed: that is
    /// not the same as empty, and nothing is deleted on it.</summary>
    private static List<FileInfo>? HeldFiles(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return [];
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false,
            };
            return new DirectoryInfo(dir).EnumerateFiles("*", options)
                .Where(f => !(string.Equals(f.Name, ManifestName, StringComparison.OrdinalIgnoreCase) && f.DirectoryName == dir))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Current holds, newest first. Deletes expired ones and unsealed leftovers older than a day, unless the
    /// clock just jumped (then expired holds stay listed, and restorable, until the grace period ends).</summary>
    public IReadOnlyList<HeldCleanup> List(DateTimeOffset now)
    {
        if (!Directory.Exists(root)) return [];
        var purge = _clock.Check(now);
        var list = new List<HeldCleanup>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var id = Path.GetFileName(dir);
            var manifestFile = Path.Combine(dir, ManifestName);
            var m = JsonFile.Read<Manifest?>(manifestFile, () => null);
            var unreadable = m is null && File.Exists(manifestFile);
            if (m is null || m.ItemCount <= 0)
            {
                // Never sealed (or unreadable): judge by what is on disk, never by the missing manifest.
                var files = HeldFiles(dir);
                if (files is null) continue; // couldn't look: decide next time
                var made = new DateTimeOffset(Directory.GetCreationTimeUtc(dir), TimeSpan.Zero);
                if (files.Count == 0)
                {
                    if (!unreadable && purge.MayPurge && now - made > TimeSpan.FromDays(1)) TryDelete(dir);
                    continue;
                }
                var expires = (m?.CleanedAt ?? made) + UnsealedHold;
                if (expires <= now)
                {
                    if (purge.MayPurge) { TryDelete(dir); continue; }
                    expires = purge.HoldUntil ?? now + PurgeClock.Grace;
                }
                list.Add(new HeldCleanup(id, m?.CleanedAt ?? made, files.Sum(f => f.Length), files.Count, expires));
                continue;
            }
            var until = m.ExpiresAt;
            if (until <= now)
            {
                if (purge.MayPurge) { TryDelete(dir); continue; }
                until = purge.HoldUntil ?? now + PurgeClock.Grace;
            }
            list.Add(new HeldCleanup(id, m.CleanedAt, m.Bytes, m.ItemCount, until));
        }
        return list.OrderByDescending(h => h.CleanedAt).ToList();
    }

    public sealed record RestoreOutcome(int Restored, int Conflicts, int Failed);

    /// <summary>Moves every held file back where it came from. A file whose original place is taken again stays held.
    /// The place comes from the file's own spot in the hold (the manifest may only rename it within that folder), and
    /// must pass <c>restoreRefusal</c> (a folder Spruce's own cleanup rules clean, no link on the way).</summary>
    public RestoreOutcome Restore(string id)
    {
        if (id.IndexOfAny(['\\', '/', ':']) >= 0 || id is "." or "..") throw new InvalidOperationException("That cleanup is no longer held.");
        var dir = Path.Combine(root, id);
        var files = HeldFiles(dir) ?? throw new InvalidOperationException("Clean My Windows couldn't read that held cleanup just now. Try again in a moment.");
        if (!File.Exists(Path.Combine(dir, ManifestName)) && files.Count == 0) throw new InvalidOperationException("That cleanup is no longer held.");
        var manifest = JsonFile.Read<Manifest?>(Path.Combine(dir, ManifestName), () => null);
        var recorded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in manifest?.Files ?? []) recorded.TryAdd(Path.GetFullPath(Path.Combine(dir, f.Held)), f.Original);
        int ok = 0, conflicts = 0, failed = 0;
        foreach (var held in files.Select(f => f.FullName))
        {
            var fromLayout = OriginalPathOf(dir, held);
            var original = recorded.TryGetValue(Path.GetFullPath(held), out var o) ? o : fromLayout;
            // The manifest is in a folder the user (and any program they run) can write: it may give a file back its own
            // name ("x (2).tmp" → "x.tmp"), never send it to another folder.
            if (original is null || fromLayout is null || !SameFolder(original, fromLayout) || _restoreRefusal(original) is not null)
            {
                failed++;
                continue;
            }
            try
            {
                if (File.Exists(original)) { conflicts++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                File.Move(held, original);
                ok++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; }
        }
        if (conflicts == 0 && failed == 0) TryDelete(dir);
        return new RestoreOutcome(ok, conflicts, failed);
    }

    private static bool SameFolder(string a, string b) =>
        Path.GetDirectoryName(a) is { } da && Path.GetDirectoryName(b) is { } db
        && string.Equals(Path.TrimEndingDirectorySeparator(da), Path.TrimEndingDirectorySeparator(db), StringComparison.OrdinalIgnoreCase);

    /// <summary>&lt;run&gt;\C\Users\a\x.tmp → C:\Users\a\x.tmp; &lt;run&gt;\UNC\srv\share\x → \\srv\share\x. Null if the
    /// held path isn't inside the run folder or has no drive part.</summary>
    public static string? OriginalPathOf(string runDir, string heldPath)
    {
        var rel = Path.GetRelativePath(runDir, heldPath);
        var segs = rel.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length < 2 || segs.Any(s => s == "..")) return null;
        if (string.Equals(segs[0], "UNC", StringComparison.OrdinalIgnoreCase))
            return segs.Length < 4 ? null : @"\\" + string.Join('\\', segs[1..]);
        if (segs[0].Length == 1 && char.IsAsciiLetter(segs[0][0]))
            return char.ToUpperInvariant(segs[0][0]) + @":\" + string.Join('\\', segs[1..]);
        return null;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
