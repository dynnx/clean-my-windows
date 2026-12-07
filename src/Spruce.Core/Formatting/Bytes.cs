using System.Globalization;

namespace Spruce.Core.Formatting;

/// <summary>
/// Sizes as the prototype shows them: "4.21 GB", "18.4 GB", "640 MB", "12 KB", "0 B".
/// Base 1024 with KB/MB/GB labels, the same numbers File Explorer shows, so the two never disagree.
/// Three significant digits, trailing zeros dropped, never four digits before the unit (1000 KB shows as 0.98 MB).
/// </summary>
public static class Bytes
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];

    public static string Format(long bytes, IFormatProvider? culture = null)
    {
        var (number, unit) = Split(bytes, culture);
        return number + " " + unit;
    }

    /// <summary>The number and unit apart, for the big-number-small-unit result cards.</summary>
    public static (string Number, string Unit) Split(long bytes, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.InvariantCulture;
        var negative = bytes < 0;
        // long.MinValue has no positive counterpart; clamp it.
        var magnitude = bytes == long.MinValue ? (double)long.MaxValue : Math.Abs((double)bytes);
        var sign = negative ? "-" : "";

        if (magnitude < 1000)
            return (sign + ((long)magnitude).ToString("0", culture), Units[0]);

        var unit = 0;
        var v = magnitude;
        do
        {
            v /= 1024;
            unit++;
        } while (unit < Units.Length - 1 && Rounded(v) >= 1000);

        var decimals = Rounded(v) switch { >= 100 => 0, >= 10 => 1, _ => 2 };
        var text = Math.Round(v, decimals, MidpointRounding.AwayFromZero).ToString("0." + new string('#', Math.Max(decimals, 1)), culture);
        if (decimals == 0) text = Math.Round(v, 0, MidpointRounding.AwayFromZero).ToString("#,0", culture);
        return (sign + text, Units[unit]);
    }

    private static double Rounded(double v) =>
        v >= 99.95 ? Math.Round(v, 0, MidpointRounding.AwayFromZero)
        : v >= 9.995 ? Math.Round(v, 1, MidpointRounding.AwayFromZero)
        : Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
