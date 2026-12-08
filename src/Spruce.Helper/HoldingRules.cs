using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Spruce.Ipc;

namespace Spruce.Helper;

// Platform-neutral rules for the helper's 7-day hold (%ProgramData%\Clean My Windows\holding\<run>\). Kept free of Windows and
// Spruce.Core types so Spruce.Ipc.Tests can compile this file and test it on any OS. The file moves themselves are in
// HeldFileMover (Windows only); the folder walking is in HelperHoldings.

/// <summary>One held file. Original = its full path before cleaning; Held = its path relative to the run folder
/// (C:\Windows\Temp\x.tmp is held as C\Windows\Temp\x.tmp, or "x (2).tmp" when that name was taken).</summary>
internal sealed record HoldManifestItem(string Id, string Original, string Held, long SizeBytes);

/// <summary>spruce-hold.json in a run folder. Written by the helper only, inside a folder only SYSTEM and Administrators
/// can write to. OwnerSid is the account that cleaned (null = unknown: administrators only). Items null = the cleanup
/// never finished sealing the hold (cancelled, or the service stopped): the files on disk are the truth.</summary>
internal sealed record HoldManifest(int Version, string? OwnerSid, DateTimeOffset HeldUtc, IReadOnlyList<HoldManifestItem>? Items);

internal static class HoldingRules
{
    public const string ManifestName = "spruce-hold.json";
    public const int CurrentVersion = 1;

    /// <summary>PLAN.md §5 rule 2: held files are purged after this long (counted from the run folder's creation).</summary>
    public static readonly TimeSpan HoldFor = TimeSpan.FromDays(7);

    /// <summary>Items listed per hold in a listHoldings reply (the frame is capped at 4 MB; totals still cover all).</summary>
    public const int MaxItemsListed = 200;

    /// <summary>Problems listed in a restoreHolding reply.</summary>
    public const int MaxProblemsListed = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(HoldManifest manifest) => JsonSerializer.Serialize(manifest, Json);

    /// <summary>Null when the text is not a manifest this helper wrote (unreadable, wrong version, a bad item).</summary>
    public static HoldManifest? Parse(string json)
    {
        HoldManifest? m;
        try { m = JsonSerializer.Deserialize<HoldManifest>(json, Json); }
        catch (JsonException) { return null; }
        if (m is null || m.Version != CurrentVersion) return null;
        if (m.Items is { } items && items.Any(i => i is null || !RequestValidator.IsValidId(i.Id) || i.SizeBytes < 0
                || !IsPlainLocalPath(i.Original) || !IsSafeRelative(i.Held) || !HeldMatchesOriginal(i.Held, i.Original)))
            return null;
        return m;
    }

    /// <summary>The undo rule: administrators reach every hold, anyone else only holds their own account made.
    /// A hold whose owner is unknown is administrators only.</summary>
    public static bool MaySee(string? ownerSid, ClientIdentity caller) =>
        caller.IsAdmin || (ownerSid is not null && caller.UserSid is not null
                           && string.Equals(ownerSid, caller.UserSid, StringComparison.OrdinalIgnoreCase));

    /// <summary>A run folder's name: "yyyyMMdd-HHmmss-xxxxxx", or anything else that is a plain id.</summary>
    public static bool IsRunId(string? name) => RequestValidator.IsValidId(name);

    /// <summary>A plain local path, "X:\a\b": a drive letter, at least one name, no "." or "..", no stream (":"),
    /// wildcard, device or UNC form, and no name ending in a dot or space (Windows would silently drop those).</summary>
    public static bool IsPlainLocalPath(string? path)
    {
        if (path is null || path.Length < 4 || path.Length > 32000) return false;
        if (!char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return false;
        return AreSafeNames(path[3..]);
    }

    /// <summary>A path relative to a run folder: plain names separated by '\', nothing that climbs out.</summary>
    public static bool IsSafeRelative(string? rel) => rel is { Length: > 0 and <= 32000 } && AreSafeNames(rel);

    private static bool AreSafeNames(string rest)
    {
        if (rest.Length == 0) return false;
        foreach (var name in rest.Split('\\'))
        {
            if (name.Length == 0 || name is "." or "..") return false;
            if (name[^1] is '.' or ' ') return false;
            foreach (var c in name)
                if (c < 0x20 || c is '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|') return false;
        }
        return true;
    }

    /// <summary>Where a held file came from, read from its place in the run folder: C\Windows\Temp\x.tmp →
    /// C:\Windows\Temp\x.tmp. Null for anything else (UNC holds are never put back by the helper).</summary>
    public static string? OriginalFromHeld(string rel)
    {
        if (!IsSafeRelative(rel)) return null;
        var cut = rel.IndexOf('\\');
        if (cut != 1 || !char.IsAsciiLetter(rel[0])) return null;
        var original = char.ToUpperInvariant(rel[0]) + ":" + rel[1..];
        return IsPlainLocalPath(original) ? original : null;
    }

    /// <summary>True when the held file sits in the folder that mirrors its original's folder. Only the file name may
    /// differ (a clash on the way in makes "x (2).tmp"), so even a damaged manifest can't send a file anywhere else.</summary>
    public static bool HeldMatchesOriginal(string rel, string original)
    {
        var fromLayout = OriginalFromHeld(rel);
        var parent = ParentOf(original);
        return fromLayout is not null && parent is not null
            && string.Equals(ParentOf(fromLayout), parent, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when both plain local paths are on the same drive letter. The helper only puts a file back by
    /// renaming it (which keeps its own owner and permissions); a copy to another drive would not, so it isn't done.</summary>
    public static bool OnSameDrive(string a, string b) =>
        a.Length >= 3 && b.Length >= 3 && a[1] == ':' && b[1] == ':' && char.IsAsciiLetter(a[0])
        && char.ToUpperInvariant(a[0]) == char.ToUpperInvariant(b[0]);

    /// <summary>The id of an item read from the files on disk (a hold without a sealed list): "f" and 16 hex digits of a
    /// hash of its path inside the run folder (case-insensitive, as Windows names are). It depends on nothing but that
    /// file, so it doesn't change when other items are restored and the rest of the hold is read again.</summary>
    public static string DiskItemId(string rel)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rel.ToUpperInvariant()));
        return "f" + Convert.ToHexStringLower(hash)[..16];
    }

    /// <summary>"C:\a\b.txt" → "C:\a"; "C:\b.txt" → "C:\".</summary>
    public static string? ParentOf(string path)
    {
        var cut = path.LastIndexOf('\\');
        if (cut < 2) return null;
        return cut == 2 ? path[..3] : path[..cut];
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or inside it (both plain Windows paths).</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        var p = path.TrimEnd('\\') + "\\";
        var r = root.TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The items a restore asks for. Null or empty = all of them; any id not in the hold is notFound (nothing
    /// is restored then).</summary>
    public static IReadOnlyList<HoldManifestItem> Select(IReadOnlyList<HoldManifestItem> items, IReadOnlyList<string>? ids)
    {
        if (ids is null || ids.Count == 0) return items;
        var byId = new Dictionary<string, HoldManifestItem>(StringComparer.Ordinal);
        foreach (var i in items) byId.TryAdd(i.Id, i);
        var picked = new List<HoldManifestItem>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
            picked.Add(byId.TryGetValue(id, out var item) ? item : throw new HelperException(IpcErrorCode.NotFound, "An item is not part of this hold."));
        return picked;
    }

    /// <summary>The reply entry for one hold. Original paths go to administrators only.</summary>
    public static HoldingInfo ToInfo(string runId, DateTimeOffset heldUtc, DateTimeOffset createdUtc, IReadOnlyList<HoldManifestItem> items,
        ClientIdentity caller)
    {
        var listed = items.Take(MaxItemsListed)
            .Select(i => new HeldItemInfo(i.Id, caller.IsAdmin ? i.Original : null, i.SizeBytes))
            .ToList();
        return new HoldingInfo(runId, heldUtc, createdUtc + HoldFor, items.Count, items.Sum(i => i.SizeBytes), listed,
            ItemsTruncated: items.Count > listed.Count);
    }

    public static bool IsExpired(DateTimeOffset createdUtc, DateTimeOffset now) => createdUtc + HoldFor <= now;
}
