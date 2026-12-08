using System.Text.RegularExpressions;

namespace Spruce.Client.Update;

/// <summary>Release versions: <c>MAJOR.MINOR.PATCH</c> with an optional <c>-prerelease</c> (from a tag such as
/// <c>v0.2.0</c> or <c>v0.3.0-beta.1</c>). Build metadata after '+' is ignored.</summary>
public static partial class UpdateVersion
{
    [GeneratedRegex(@"^(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})(?:-([0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*))?$")]
    private static partial Regex Shape();

    /// <summary>"v0.2.0" → "0.2.0". Null when it isn't a release version (the version also names files, so it is strict).</summary>
    public static string? Normalize(string? tagOrVersion)
    {
        if (string.IsNullOrWhiteSpace(tagOrVersion)) return null;
        var v = tagOrVersion.Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        return v.Length <= 64 && Shape().IsMatch(v) ? v : null;
    }

    /// <summary>Semantic-version order. Both must be normalized versions.</summary>
    public static int Compare(string a, string b)
    {
        var ma = Shape().Match(a);
        var mb = Shape().Match(b);
        if (!ma.Success || !mb.Success) throw new ArgumentException("Not a release version.");
        for (var i = 1; i <= 3; i++)
        {
            var c = long.Parse(ma.Groups[i].Value).CompareTo(long.Parse(mb.Groups[i].Value));
            if (c != 0) return c;
        }
        var pa = ma.Groups[4].Success ? ma.Groups[4].Value : null;
        var pb = mb.Groups[4].Success ? mb.Groups[4].Value : null;
        if (pa is null || pb is null) return pa is null ? (pb is null ? 0 : 1) : -1; // a release outranks its prereleases
        var xa = pa.Split('.');
        var xb = pb.Split('.');
        for (var i = 0; i < Math.Min(xa.Length, xb.Length); i++)
        {
            var na = long.TryParse(xa[i], out var ia);
            var nb = long.TryParse(xb[i], out var ib);
            var c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(xa[i], xb[i]);
            if (c != 0) return Math.Sign(c);
        }
        return xa.Length.CompareTo(xb.Length);
    }

    public static bool IsNewer(string candidate, string current) => Compare(candidate, current) > 0;
}
