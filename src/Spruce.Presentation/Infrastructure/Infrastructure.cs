using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// IProgress that runs the callback on the UI context captured at construction (if any), inline otherwise.
/// Unlike Progress&lt;T&gt; it is synchronous when already on that context, which keeps view-model state deterministic in tests.
/// </summary>
public sealed class UiProgress<T>(Action<T> handler) : IProgress<T>
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    public void Report(T value)
    {
        if (_context is null || SynchronizationContext.Current == _context) handler(value);
        else _context.Post(static s => { var (h, v) = ((Action<T>, T))s!; h(v); }, (handler, value));
    }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
}

public static class HolidaySeason
{
    /// <summary>Automatic holiday window: 1 December to 6 January, both inclusive, local date.</summary>
    public static bool Contains(DateOnly date) =>
        date.Month == 12 || (date.Month == 1 && date.Day <= 6);

    public static bool IsActive(HolidayMode mode, DateOnly today) => mode switch
    {
        HolidayMode.On => true,
        HolidayMode.Off => false,
        _ => Contains(today),
    };

    /// <summary>The season's "year" for once-per-season things (the greeting): Jan 1..6 belongs to the previous December.</summary>
    public static int SeasonYear(DateOnly date) => date.Month == 1 ? date.Year - 1 : date.Year;
}

public sealed class InMemorySettingsStore(AppSettings? initial = null) : ISettingsStore
{
    public AppSettings Current { get; private set; } = initial ?? new AppSettings();
    public int SaveCount { get; private set; }
    public AppSettings Load() => Current;
    public void Save(AppSettings settings) { Current = settings; SaveCount++; }
}

/// <summary>JSON file store, e.g. %LocalAppData%\Clean My Windows\settings.json. Corrupt or missing file = defaults.</summary>
public sealed class JsonFileSettingsStore(string path) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Text formatting shared by all view-models (same output as the mockup's S.fmt in en-US). Numbers, sizes and
/// dates follow the user's culture (<see cref="CultureInfo.CurrentCulture"/>); words come from <see cref="L"/>.</summary>
public static class Format
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    public static string Bytes(long n)
    {
        var (number, unit) = BytesParts(n);
        return L.T("FormatBytes", number, unit);
    }

    /// <summary>Splits into number and unit for the big result-card numbers: ("4.21", "GB").</summary>
    public static (string Number, string Unit) BytesParts(long n)
    {
        if (n < 0) n = 0;
        double v = n;
        int u = 0;
        while (v >= 1000 && u < 4) { v /= 1000; u++; }
        if (u == 0) return (Num(n), L.Plural("UnitByte", n));
        var unit = u switch { 1 => L.T("UnitKB"), 2 => L.T("UnitMB"), 3 => L.T("UnitGB"), _ => L.T("UnitTB") };
        return (v >= 100 || u == 1 ? v.ToString("0", Culture) : v.ToString("0.##", Culture), unit);
    }

    public static string Num(long n) => n.ToString("N0", Culture);

    public static string Percent(double fraction) => (Math.Round(fraction * 100) / 100).ToString("P0", Culture);

    public static string Speed(long bytesPerSec) => L.T("FormatSpeed", Bytes(bytesPerSec));

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var d = now - when;
        if (d < TimeSpan.FromMinutes(1)) return L.T("AgoJustNow");
        if (d < TimeSpan.FromHours(1)) return L.Plural("AgoMinutes", (int)d.TotalMinutes);
        if (d < TimeSpan.FromDays(1)) return L.Plural("AgoHours", (int)d.TotalHours);
        if (d < TimeSpan.FromDays(30)) return L.Plural("AgoDays", (int)d.TotalDays);
        if (d < TimeSpan.FromDays(365)) return L.Plural("AgoMonths", (int)(d.TotalDays / 30));
        return L.Plural("AgoYears", (int)(d.TotalDays / 365));
    }

    /// <summary>English-only "3 items": count plus the word, with "s" added when it isn't 1. Kept for the text the
    /// services and the demo build (Spruce.Client, Demo/), which is English for now; view-model text uses
    /// <see cref="L.Plural"/> with real plural forms.</summary>
    public static string Plural(long n, string word) => Num(n) + " " + (n == 1 ? word : word + "s");

    /// <summary>A day in the user's local calendar, short: "Dec 14" (the culture's month-day pattern, short month).</summary>
    public static string Day(DateTimeOffset when) => when.ToLocalTime().ToString(ShortMonthDayPattern(Culture), Culture);

    /// <summary>A weekday and date without the year: "Sunday, December 14" (the culture's long date, year left out).</summary>
    public static string LongDay(DateTime when) => when.ToString(LongDayPattern(Culture), Culture);

    /// <summary>An hour on the clock in the culture's short time: "7:00 PM", "19:00".</summary>
    public static string Hour(int hour) => new TimeOnly(Math.Clamp(hour, 0, 23), 0).ToString(Culture.DateTimeFormat.ShortTimePattern, Culture);

    internal static string ShortMonthDayPattern(CultureInfo c)
    {
        var p = c.DateTimeFormat.MonthDayPattern;
        return p.Contains("MMMM", StringComparison.Ordinal) ? p.Replace("MMMM", "MMM", StringComparison.Ordinal) : p;
    }

    internal static string LongDayPattern(CultureInfo c)
    {
        // "dddd, MMMM d, yyyy" → "dddd, MMMM d"; "dddd, d. MMMM yyyy" → "dddd, d. MMMM"; "yyyy年M月d日dddd" → "M月d日dddd".
        var p = System.Text.RegularExpressions.Regex.Replace(c.DateTimeFormat.LongDatePattern, @"[\s,.]*y+(\s*'[^']*')?[年년]?", "");
        return p.Trim(' ', ',');
    }

    /// <summary>What a cleanup did to the disk: "1.2 GB freed now, 300 MB frees on Dec 14" when files went to the 7-day
    /// hold (still on the disk until it expires), otherwise "1.2 GB freed". Held bytes are never counted as freed.</summary>
    public static string FreedAndHeld(long freedNow, long heldBytes, DateTimeOffset? freesOn) =>
        heldBytes > 0 && freesOn is { } d
            ? L.T("FormatFreedAndHeld", Bytes(freedNow), Bytes(heldBytes), Day(d))
            : L.T("FormatFreed", Bytes(freedNow));

    /// <summary>Trims a long path in the middle, as the scan ticker does.</summary>
    public static string MiddleTrim(string text, int max = 64)
    {
        if (text.Length <= max) return text;
        int keep = (max - 1) / 2;
        return text[..keep] + "…" + text[^(max - 1 - keep)..];
    }
}
