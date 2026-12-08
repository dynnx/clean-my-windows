using System.Globalization;
using System.Text.RegularExpressions;
using Spruce.Presentation.Infrastructure;

namespace Spruce.Presentation.Tests;

/// <summary>The view-model and client-service strings (ILocalizer): every key the code uses is in the App's Strings.resw, the embedded
/// English copy matches it, plurals pick CLDR categories, and numbers and dates follow the culture.</summary>
public sealed partial class LocalizationTests
{
    private static DirectoryInfo SrcDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "Spruce.Presentation")) && Directory.Exists(Path.Combine(d.FullName, "Spruce.App")))
                return d;
        throw new DirectoryNotFoundException("src/ not found above " + AppContext.BaseDirectory);
    }

    private static string ReswPath() => Path.Combine(SrcDir().FullName, "Spruce.App", "Strings", "en-US", "Strings.resw");

    private static Dictionary<string, string> ReswOnDisk()
    {
        using var s = File.OpenRead(ReswPath());
        return ResourceLocalizer.ParseResw(s);
    }

    [GeneratedRegex(@"\bL\.T\(""([A-Za-z0-9_]+)""")]
    private static partial Regex TCall();

    [GeneratedRegex(@"\bL\.Plural\(""([A-Za-z0-9_]+)""")]
    private static partial Regex PluralCall();

    private static (HashSet<string> Keys, HashSet<string> Plurals) KeysUsed(string project)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var plurals = new HashSet<string>(StringComparer.Ordinal);
        var root = Path.Combine(SrcDir().FullName, project);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var parts = file.Split(Path.DirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj")) continue;
            var text = File.ReadAllText(file);
            foreach (Match m in TCall().Matches(text)) keys.Add(m.Groups[1].Value);
            foreach (Match m in PluralCall().Matches(text)) plurals.Add(m.Groups[1].Value);
        }
        return (keys, plurals);
    }

    // The projects whose code reads strings through L: the view-models and the client services.
    [Theory]
    [InlineData("Spruce.Presentation", 200)]
    [InlineData("Spruce.Client", 150)]
    public void Every_key_used_is_in_the_resw(string project, int atLeast)
    {
        var resw = ReswOnDisk();
        var (keys, plurals) = KeysUsed(project);
        Assert.True(keys.Count + plurals.Count > atLeast, $"only {keys.Count + plurals.Count} keys found in {project}: is the source scan looking in the right place?");
        var missing = keys.Where(k => !resw.ContainsKey(k))
            .Concat(plurals.SelectMany(k => new[] { k + "_one", k + "_other" }).Where(k => !resw.ContainsKey(k)))
            .Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "missing from Strings.resw: " + string.Join(", ", missing));
    }

    [Fact]
    public void Embedded_english_is_the_resw_on_disk()
    {
        var disk = ReswOnDisk();
        var english = ResourceLocalizer.English;
        Assert.Equal(disk.Keys.Order(StringComparer.Ordinal), english.Keys.Order(StringComparer.Ordinal));
        foreach (var (k, v) in disk) Assert.Equal(v, english.Find(k));
    }

    [Fact]
    public void Placeholders_in_plural_forms_agree()
    {
        // Every form of a plural key takes the same arguments, so a call fills each form.
        var resw = ReswOnDisk();
        var forms = resw.Keys.Where(k => k.EndsWith("_one", StringComparison.Ordinal)).Select(k => k[..^4]);
        foreach (var key in forms)
        {
            var one = Placeholders(resw[key + "_one"]);
            var other = Placeholders(resw[key + "_other"]);
            Assert.True(one.Max() <= Math.Max(other.DefaultIfEmpty(0).Max(), 1), $"{key}: _one uses an argument _other doesn't");
        }
    }

    private static int[] Placeholders(string s) =>
        Regex.Matches(s, @"\{(\d+)").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).ToArray();

    [Theory]
    [InlineData("en", 0, "other")]
    [InlineData("en", 1, "one")]
    [InlineData("en", 2, "other")]
    [InlineData("de", 1, "one")]
    [InlineData("fr", 0, "one")]
    [InlineData("fr", 1, "one")]
    [InlineData("fr", 2, "other")]
    [InlineData("ru", 1, "one")]
    [InlineData("ru", 3, "few")]
    [InlineData("ru", 11, "many")]
    [InlineData("ru", 22, "few")]
    [InlineData("ru", 25, "many")]
    [InlineData("pl", 1, "one")]
    [InlineData("pl", 4, "few")]
    [InlineData("pl", 21, "many")]
    [InlineData("cs", 3, "few")]
    [InlineData("ja", 1, "other")]
    [InlineData("ar", 2, "two")]
    public void Plural_categories_follow_cldr(string lang, long n, string expected) =>
        Assert.Equal(expected, PluralRules.Category(CultureInfo.GetCultureInfo(lang), n));

    [Fact]
    public void Plural_uses_the_language_forms_and_falls_back_to_other()
    {
        var table = new Dictionary<string, string>
        {
            ["Files_one"] = "{0} plik",
            ["Files_few"] = "{0} pliki",
            ["Files_other"] = "{0} plików ({1})",
        };
        var pl = new ResourceLocalizer(table, CultureInfo.GetCultureInfo("pl"));
        Assert.Equal("1 plik", pl.Plural("Files", 1));
        Assert.Equal("3 pliki", pl.Plural("Files", 3));
        // "many" isn't in the table: _other stands in.
        Assert.Equal("5 plików (x)", pl.Plural("Files", 5, "x"));
        Assert.Equal("Missing", pl.T("Missing"));
    }

    [Fact]
    public void English_plurals_and_arguments()
    {
        var en = ResourceLocalizer.English;
        Assert.Equal("1 item, 2 MB", en.Plural("LensSelectedItems", 1, "2 MB"));
        Assert.Equal("1,204 items, 2 MB", en.Plural("LensSelectedItems", 1204, "2 MB"));
        Assert.Equal("Last used 3 days ago", en.T("AppsLastUsed", "3 days ago"));
    }

    [Fact]
    public void Formats_follow_the_current_culture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1.234.567", Format.Num(1_234_567));
            Assert.Equal("4,21 GB", Format.Bytes(4_210_000_000));
            Assert.Equal("14. Dez.", Format.Day(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)));
            Assert.Equal("19:00", Format.Hour(19));
            Assert.Equal("Sonntag, 13. Dezember", Format.LongDay(new DateTime(2026, 12, 13)));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
        Assert.Equal("1,234,567", Format.Num(1_234_567));
        Assert.Equal("4.21 GB", Format.Bytes(4_210_000_000));
        Assert.Equal("1 byte", Format.Bytes(1));
        Assert.Equal("Dec 14", Format.Day(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal("Sunday, December 13", Format.LongDay(new DateTime(2026, 12, 13)));
        Assert.Equal("42%", Format.Percent(0.42));
    }

    [Fact]
    public void Catalog_overlay_replaces_names_and_descriptions_by_id()
    {
        var overlay = CatalogOverlay.Parse("""{ "shortcut.control-panel": { "name": "Systemsteuerung" }, "tweak.x": { "description": "Zeigt .txt" } }""");
        Assert.Equal("Systemsteuerung", overlay.Name("shortcut.control-panel", "Control Panel"));
        Assert.Equal("Open the classic Control Panel.", overlay.Description("shortcut.control-panel", "Open the classic Control Panel."));
        Assert.Equal("Zeigt .txt", overlay.Description("tweak.x", "Shows .txt"));
        Assert.Equal("Other", overlay.Name("other.id", "Other"));
        Assert.Equal("X", CatalogOverlay.Load(Path.Combine(SrcDir().Parent!.FullName, "catalog"), CultureInfo.GetCultureInfo("de-DE")).Name("x", "X"));
    }
}
