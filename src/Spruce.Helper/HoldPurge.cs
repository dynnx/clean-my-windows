using Spruce.Core.Cleanup;

namespace Spruce.Helper;

/// <summary>
/// Deletes hold folders past their 7 days (polish plan 0.3). Runs when the helper starts, once a day after that
/// (<see cref="HoldPurgeService"/>), and before every cleanJunk, so held files never outlive their week by more than a
/// day even when nobody cleans again. The holding folder is SYSTEM/Administrators-only, so nothing in it was planted by
/// an ordinary user; links are still never followed (a link is removed as itself). Nothing is purged while the
/// <see cref="PurgeClock"/> holds expiry back (the wall clock just jumped forward by weeks).
/// Platform-neutral (Spruce.Core + System.IO only), so Spruce.Ipc.Tests compiles it in.
/// </summary>
internal static class HoldPurge
{
    /// <summary>Removes expired run folders under <paramref name="holdingRoot"/>. Returns how many were removed. Never
    /// throws for I/O: a folder that can't go now goes on the next pass.</summary>
    public static int PurgeExpired(string holdingRoot, DateTimeOffset now, PurgeClock clock, TimeSpan? holdFor = null)
    {
        var removed = 0;
        try
        {
            var root = new DirectoryInfo(holdingRoot);
            if (!root.Exists) return 0;
            if (!clock.Check(now).MayPurge) return 0;
            var cutoff = now.UtcDateTime - (holdFor ?? HoldingRules.HoldFor);
            foreach (var run in root.EnumerateDirectories())
            {
                try
                {
                    if (run.Attributes.HasFlag(FileAttributes.ReparsePoint)) { run.Delete(); removed++; continue; } // the link only
                    if (run.CreationTimeUtc < cutoff) { run.Delete(recursive: true); removed++; } // .NET removes links inside, never their targets
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }
}
