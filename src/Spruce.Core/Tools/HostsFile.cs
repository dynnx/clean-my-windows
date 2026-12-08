using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Spruce.Core.Tools;

/// <summary>One name in the hosts file. Enabled false = the line is commented out ("# 0.0.0.0 ads.example").</summary>
public sealed record HostsRecord(string Address, string Host, bool Enabled, string? Comment = null);

/// <summary>
/// Reads and writes %SystemRoot%\System32\drivers\etc\hosts. Shared by the app (which reads it as the user) and the
/// helper (which writes it): both use the same parser, validation and layout.
/// <list type="bullet">
/// <item>An entry is an IPv4 or IPv6 literal and one or more host names; each name becomes its own record.</item>
/// <item>A commented-out line that is exactly an entry is a disabled record. Every other comment line and blank line is
/// "kept text": the helper writes it back as it was, above the entries.</item>
/// <item>Validation is strict (<see cref="Validate"/>): an address must be an IP literal, a host an RFC 1123 name, a
/// comment one line of at most <see cref="MaxCommentLength"/> characters, and at most <see cref="MaxEntries"/> records.
/// Nothing that could break the file's layout or smuggle in another line passes.</item>
/// </list>
/// </summary>
public static class HostsFile
{
    public const int MaxEntries = 2000;
    public const int MaxCommentLength = 200;
    public const int MaxHostLength = 253;

    /// <summary>The hosts file Windows reads.</summary>
    public static string DefaultPath => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    /// <summary>Every record in <paramref name="text"/>, in file order.</summary>
    public static IReadOnlyList<HostsRecord> Parse(string text)
    {
        var list = new List<HostsRecord>();
        foreach (var raw in SplitLines(text))
            if (ParseLine(raw) is { } records) list.AddRange(records);
        return list;
    }

    /// <summary>The lines that are not records (comments, blank lines), in file order, as they were.</summary>
    public static IReadOnlyList<string> KeptLines(string text) =>
        SplitLines(text).Where(l => ParseLine(l) is null).ToList();

    /// <summary>Kept text first (trailing blank lines dropped), one blank line, then one line per record.</summary>
    public static string Render(IReadOnlyList<string> keptLines, IReadOnlyList<HostsRecord> records)
    {
        var kept = keptLines.ToList();
        while (kept.Count > 0 && kept[^1].Trim().Length == 0) kept.RemoveAt(kept.Count - 1);
        var sb = new StringBuilder();
        foreach (var l in kept) sb.Append(l.TrimEnd()).Append("\r\n");
        if (kept.Count > 0 && records.Count > 0) sb.Append("\r\n");
        foreach (var r in records)
        {
            if (!r.Enabled) sb.Append("# ");
            sb.Append(r.Address).Append('\t').Append(r.Host);
            if (!string.IsNullOrWhiteSpace(r.Comment)) sb.Append("\t# ").Append(r.Comment.Trim());
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Null when every record may be written; otherwise a short reason.</summary>
    public static string? Validate(IReadOnlyList<HostsRecord>? records)
    {
        if (records is null) return "entries is missing.";
        if (records.Count > MaxEntries) return $"At most {MaxEntries} entries.";
        foreach (var r in records)
        {
            if (r is null) return "An entry is empty.";
            if (!IsValidAddress(r.Address)) return "An entry's address is not an IP address.";
            if (!IsValidHost(r.Host)) return "An entry's host name is not valid.";
            if (r.Comment is { } c && !IsValidComment(c)) return $"An entry's note is longer than {MaxCommentLength} characters or spans lines.";
        }
        return null;
    }

    /// <summary>An IPv4 dotted quad or an IPv6 literal (no scope id, no brackets).</summary>
    public static bool IsValidAddress(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 45) return false;
        foreach (var ch in s)
            if (!(char.IsAsciiHexDigit(ch) || ch is '.' or ':')) return false;
        if (!IPAddress.TryParse(s, out var ip)) return false;
        return ip.AddressFamily switch
        {
            AddressFamily.InterNetwork => s.Split('.').Length == 4 && s.Split('.').All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit)),
            AddressFamily.InterNetworkV6 => s.Contains(':'),
            _ => false,
        };
    }

    public static bool IsIPv6(string s) => IsValidAddress(s) && s.Contains(':');

    /// <summary>RFC 1123: labels of 1-63 letters, digits and hyphens, not starting or ending with a hyphen, 253 at most.</summary>
    public static bool IsValidHost(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > MaxHostLength) return false;
        foreach (var label in s.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-') return false;
            foreach (var ch in label)
                if (!(char.IsAsciiLetterOrDigit(ch) || ch == '-')) return false;
        }
        // An all-numeric name would read as an address.
        return !s.All(ch => char.IsAsciiDigit(ch) || ch == '.');
    }

    public static bool IsValidComment(string s) =>
        s.Length <= MaxCommentLength && !s.Any(ch => char.IsControl(ch) || ch is '\u2028' or '\u2029' or '\u0085');

    private static string[] SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        return lines.Length > 0 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    /// <summary>The records on one line, or null when it holds none (a comment, a blank line, or a line that is not
    /// valid; an invalid uncommented line is kept as it was so nothing is lost).</summary>
    private static List<HostsRecord>? ParseLine(string line)
    {
        var t = line.Trim();
        if (t.Length == 0) return null;
        var enabled = true;
        if (t[0] == '#')
        {
            enabled = false;
            t = t.TrimStart('#').Trim();
        }
        string? comment = null;
        var hash = t.IndexOf('#');
        if (hash >= 0)
        {
            var note = new string(t[(hash + 1)..].Where(ch => !char.IsControl(ch)).ToArray()).Trim();
            comment = note.Length == 0 ? null : note[..Math.Min(note.Length, MaxCommentLength)];
            t = t[..hash].Trim();
        }
        var parts = t.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !IsValidAddress(parts[0]) || !parts.Skip(1).All(IsValidHost)) return null;
        return parts.Skip(1).Select(h => new HostsRecord(parts[0], h, enabled, comment)).ToList();
    }
}
