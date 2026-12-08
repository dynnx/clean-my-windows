using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Spruce.Core.Tools;

/// <summary>
/// Turns a console program's raw output into the lines a person would have seen in a console window.
/// <list type="bullet">
/// <item>Encoding: SFC writes UTF-16LE when its output is redirected; DISM, netsh and ipconfig write the console's OEM code
/// page. The first bytes decide: a UTF-16LE byte-order mark, or a zero high byte after an ASCII character, means UTF-16LE;
/// anything else is decoded with <c>fallback</c> (UTF-8 when none is given). Decoding is stateful, so a character split
/// across two reads is kept whole.</item>
/// <item>Carriage returns: a program that redraws a line in place ("Verification 45% complete.", DISM's
/// "[====   25.0%   ]") writes it again after a bare \r. Every redraw is not a new line: a redrawn line is passed on only
/// when its words change or its percentage moved by <see cref="PercentStep"/> points or more (and at 100%), so a long
/// SFC run gives about ten progress lines, not a thousand.</item>
/// <item>NUL characters are dropped; runs of blank lines become one blank line, and leading blank lines are dropped.</item>
/// </list>
/// Not thread-safe: one decoder per output stream.
/// </summary>
public sealed partial class ConsoleOutputDecoder(Encoding? fallback = null)
{
    /// <summary>A redrawn line is passed on again once its percentage has moved this far.</summary>
    public const double PercentStep = 10;

    private readonly Encoding _fallback = fallback ?? new UTF8Encoding(false);
    private Decoder? _decoder;
    private readonly List<byte> _head = new(4);
    private readonly StringBuilder _line = new();
    private bool _pendingCr;
    private bool _anyOutput;
    private bool _lastBlank;
    private string? _lastEmitted;
    private string? _lastRedrawKey;
    private double? _lastRedrawPercent;

    /// <summary>The newest percentage seen in the output (0..100), or null.</summary>
    public double? LastPercent { get; private set; }

    /// <summary>True once the output was recognised as UTF-16LE.</summary>
    public bool IsUtf16 { get; private set; }

    /// <summary>A program's whole output as text, with the same encoding choice as <see cref="Feed"/> (a UTF-16LE mark or a
    /// zero high byte after an ASCII character: UTF-16LE; a UTF-8 mark: UTF-8; anything else: <paramref name="fallback"/>,
    /// UTF-8 when none is given), but nothing else changed: no lines dropped, merged or trimmed. For output that is parsed
    /// as a document (schtasks /XML), where a collapsed line would change the meaning.</summary>
    public static string DecodeText(ReadOnlySpan<byte> bytes, Encoding? fallback = null)
    {
        if (bytes.IsEmpty) return "";
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: false).GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] != 0 && bytes[1] == 0)
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: false).GetString(bytes);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return new UTF8Encoding(false).GetString(bytes[3..]);
        return (fallback ?? new UTF8Encoding(false)).GetString(bytes);
    }

    public IReadOnlyList<string> Feed(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string>();
        if (bytes.IsEmpty) return lines;
        if (_decoder is null)
        {
            foreach (var b in bytes) _head.Add(b);
            if (_head.Count < 2) return lines;
            var head = _head.ToArray();
            _head.Clear();
            var start = 0;
            if (head[0] == 0xFF && head[1] == 0xFE) { IsUtf16 = true; start = 2; }
            else if (head[0] != 0 && head[1] == 0) IsUtf16 = true;
            else if (head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) start = 3;
            _decoder = (IsUtf16 ? new UnicodeEncoding(bigEndian: false, byteOrderMark: false) : _fallback).GetDecoder();
            Decode(head.AsSpan(start), lines, flush: false);
            return lines;
        }
        Decode(bytes, lines, flush: false);
        return lines;
    }

    /// <summary>The end of the output: whatever is left becomes the last line.</summary>
    public IReadOnlyList<string> Flush()
    {
        var lines = new List<string>();
        if (_decoder is null && _head.Count > 0)
        {
            _decoder = _fallback.GetDecoder();
            var head = _head.ToArray();
            _head.Clear();
            Decode(head, lines, flush: true);
        }
        else if (_decoder is not null) Decode([], lines, flush: true);
        if (_pendingCr) { Redrawn(lines); _pendingCr = false; }
        if (_line.Length > 0) Final(lines);
        return lines;
    }

    private void Decode(ReadOnlySpan<byte> bytes, List<string> lines, bool flush)
    {
        var count = _decoder!.GetCharCount(bytes, flush);
        if (count == 0) return;
        var chars = count <= 1024 ? stackalloc char[count] : new char[count];
        var n = _decoder.GetChars(bytes, chars, flush);
        foreach (var c in chars[..n]) Push(c, lines);
    }

    private void Push(char c, List<string> lines)
    {
        switch (c)
        {
            case '\n':
                _pendingCr = false;
                Final(lines);
                return;
            case '\r':
                _pendingCr = true;
                return;
            case '\0':
                return;
        }
        if (_pendingCr)
        {
            // A bare \r: what was on the line is being drawn over.
            Redrawn(lines);
            _pendingCr = false;
        }
        if (c == '\t' || !char.IsControl(c)) _line.Append(c);
    }

    private void Final(List<string> lines)
    {
        var text = _line.ToString().TrimEnd();
        _line.Clear();
        if (text.Length == 0)
        {
            if (_anyOutput && !_lastBlank) { lines.Add(""); _lastBlank = true; _lastEmitted = ""; }
            return;
        }
        Track(text);
        if (string.Equals(text, _lastEmitted, StringComparison.Ordinal)) return; // the redraw it ends was already shown
        Emit(text, lines);
        _lastRedrawKey = null;
        _lastRedrawPercent = null;
    }

    private void Redrawn(List<string> lines)
    {
        var text = _line.ToString().Trim();
        _line.Clear();
        if (text.Length == 0) return;
        var pct = Track(text);
        // Only the words count: digits, bar characters and spacing change with every redraw.
        var key = NonLetters().Replace(text, "");
        var show = !string.Equals(key, _lastRedrawKey, StringComparison.Ordinal)
                   || pct is { } p && (_lastRedrawPercent is not { } last || p - last >= PercentStep || p >= 100 && last < 100);
        if (!show) return;
        _lastRedrawKey = key;
        _lastRedrawPercent = pct;
        if (!string.Equals(text, _lastEmitted, StringComparison.Ordinal)) Emit(text, lines);
    }

    private void Emit(string text, List<string> lines)
    {
        lines.Add(text);
        _anyOutput = true;
        _lastBlank = false;
        _lastEmitted = text;
    }

    private double? Track(string text)
    {
        var pct = PercentOf(text);
        if (pct is not null) LastPercent = pct;
        return pct;
    }

    /// <summary>The last "NN%" or "NN.N%" in a line, clamped to 0..100; null when there is none.</summary>
    public static double? PercentOf(string text)
    {
        var matches = Percent().Matches(text);
        if (matches.Count == 0) return null;
        var raw = matches[^1].Groups[1].Value.Replace(',', '.');
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 0, 100) : null;
    }

    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s?%", RegexOptions.CultureInvariant)]
    private static partial Regex Percent();

    [GeneratedRegex(@"[^\p{L}]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonLetters();
}
