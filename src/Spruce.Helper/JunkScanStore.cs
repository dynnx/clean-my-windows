using System.Collections.Concurrent;
using System.Security.Cryptography;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>Junk scan results kept inside the helper. The client gets a random token and item ids; to clean it sends
/// those back, never paths. A token belongs to the account that scanned, lives 30 minutes, and works once.</summary>
internal sealed class JunkScanStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private const int MaxScans = 32;
    /// <summary>Per account: one user's new scans only ever push out that user's own older scans, never someone else's.</summary>
    private const int MaxScansPerOwner = 2;

    public sealed record Entry(string Token, string OwnerSid, DateTimeOffset ExpiresUtc, IReadOnlyDictionary<string, object> Items);

    private readonly ConcurrentDictionary<string, Entry> _scans = new(StringComparer.Ordinal);

    public Entry Add(string ownerSid, IReadOnlyDictionary<string, object> items)
    {
        Prune();
        while (_scans.Values.Count(e => string.Equals(e.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase)) >= MaxScansPerOwner)
        {
            var own = _scans.Values.Where(e => string.Equals(e.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.ExpiresUtc).FirstOrDefault();
            if (own is null) break;
            _scans.TryRemove(own.Token, out _);
        }
        while (_scans.Count >= MaxScans)
        {
            var oldest = _scans.Values.OrderBy(e => e.ExpiresUtc).FirstOrDefault();
            if (oldest is null) break;
            _scans.TryRemove(oldest.Token, out _);
        }
        var token = Base64Url(RandomNumberGenerator.GetBytes(24));
        var entry = new Entry(token, ownerSid, time.GetUtcNow() + Lifetime, items);
        _scans[token] = entry;
        return entry;
    }

    /// <summary>Checks token, owner, age and that every id belongs to the scan, then removes the scan (single use).</summary>
    public IReadOnlyList<object> Take(string token, string ownerSid, IReadOnlyList<string> itemIds)
    {
        var picked = Peek(token, ownerSid, itemIds);
        if (!_scans.TryRemove(token, out _))
            throw new HelperException(IpcErrorCode.Expired, "This scan was already used. Scan again.");
        return picked;
    }

    /// <summary>The same checks as <see cref="Take"/>, without using the scan up: for a request that must pass another
    /// check (a restore point) before it may spend the token.</summary>
    public IReadOnlyList<object> Peek(string token, string ownerSid, IReadOnlyList<string> itemIds)
    {
        if (!_scans.TryGetValue(token, out var entry) || !string.Equals(entry.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase))
            throw new HelperException(IpcErrorCode.NotFound, "Unknown scan. Scan again.");
        if (time.GetUtcNow() > entry.ExpiresUtc)
        {
            _scans.TryRemove(token, out _);
            throw new HelperException(IpcErrorCode.Expired, "This scan is too old. Scan again.");
        }
        var picked = new List<object>(itemIds.Count);
        foreach (var id in itemIds.Distinct(StringComparer.Ordinal))
        {
            if (!entry.Items.TryGetValue(id, out var item))
                throw new HelperException(IpcErrorCode.NotFound, "An item is not part of this scan.");
            picked.Add(item);
        }
        return picked;
    }

    private void Prune()
    {
        var now = time.GetUtcNow();
        foreach (var e in _scans.Values)
            if (now > e.ExpiresUtc) _scans.TryRemove(e.Token, out _);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
