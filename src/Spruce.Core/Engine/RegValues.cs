using System.Globalization;
using System.Text.Json;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Engine;

/// <summary>Turns catalogue JSON into registry values and compares values.</summary>
public static class RegValues
{
    /// <summary>
    /// DWord/QWord: a JSON number, or a string "0x1F" / "31". String/ExpandString: a JSON string.
    /// MultiString: an array of strings. Binary: an array of byte numbers or a hex string "01 0a ff" / "010aff".
    /// </summary>
    public static RegValue FromJson(RegValueKind kind, JsonElement json)
    {
        switch (kind)
        {
            case RegValueKind.DWord:
                return new RegValue(kind, unchecked((uint)ParseInteger(json, 32)));
            case RegValueKind.QWord:
                return new RegValue(kind, ParseInteger(json, 64));
            case RegValueKind.String:
            case RegValueKind.ExpandString:
                return new RegValue(kind, json.ValueKind == JsonValueKind.String ? json.GetString()! : json.GetRawText());
            case RegValueKind.MultiString:
                if (json.ValueKind != JsonValueKind.Array) throw new FormatException("MultiString value must be an array of strings");
                return new RegValue(kind, json.EnumerateArray().Select(e => e.GetString() ?? "").ToArray());
            case RegValueKind.Binary:
                if (json.ValueKind == JsonValueKind.Array)
                    return new RegValue(kind, json.EnumerateArray().Select(e => e.GetByte()).ToArray());
                if (json.ValueKind == JsonValueKind.String)
                {
                    var hex = new string(json.GetString()!.Where(Uri.IsHexDigit).ToArray());
                    return new RegValue(kind, Convert.FromHexString(hex));
                }
                throw new FormatException("Binary value must be an array of bytes or a hex string");
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static ulong ParseInteger(JsonElement json, int bits)
    {
        ulong v;
        if (json.ValueKind == JsonValueKind.Number)
        {
            if (json.TryGetUInt64(out var u)) v = u;
            else if (json.TryGetInt64(out var s)) v = unchecked((ulong)s);
            else throw new FormatException($"Not an integer: {json.GetRawText()}");
        }
        else if (json.ValueKind == JsonValueKind.String)
        {
            var t = json.GetString()!.Trim();
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                v = ulong.Parse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            else if (t.StartsWith('-'))
                v = unchecked((ulong)long.Parse(t, NumberStyles.Integer, CultureInfo.InvariantCulture));
            else
                v = ulong.Parse(t, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        else throw new FormatException($"Not an integer: {json.GetRawText()}");

        if (bits == 32)
        {
            // Negative numbers are written as two's complement (-1 → 0xFFFFFFFF); otherwise it must fit.
            var asSigned = unchecked((long)v);
            if (asSigned < 0 && asSigned >= int.MinValue) return unchecked((uint)(int)asSigned);
            if (v > uint.MaxValue) throw new FormatException($"DWord out of range: {json.GetRawText()}");
        }
        return v;
    }

    public static bool AreEqual(RegValue? a, RegValue? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return Journal.RegValueData.From(a).SameAs(Journal.RegValueData.From(b));
    }

    public static string Describe(RegValue v) => v.Kind switch
    {
        RegValueKind.DWord or RegValueKind.QWord => $"{v.Kind} {Journal.RegValueData.From(v).Number}",
        RegValueKind.MultiString => $"{v.Kind} [{string.Join(", ", (IEnumerable<string>)v.Data)}]",
        RegValueKind.Binary => $"{v.Kind} {Convert.ToHexString((byte[])v.Data)}",
        _ => $"{v.Kind} \"{v.Data}\"",
    };
}
