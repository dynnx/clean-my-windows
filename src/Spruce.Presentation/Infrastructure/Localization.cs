using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// The text the view-models show, looked up by key in Strings\en-US\Strings.resw (the App's file; one file for the App
/// and the view-models). <see cref="L.Current"/> is the one in use: the App sets its MRT Core one at start-up, tests and
/// anything else get <see cref="ResourceLocalizer.English"/>, read from the same .resw embedded in this assembly.
///
/// Plurals use ICU / CLDR categories: the key "Items" stands for "Items_one", "Items_other" and, when a language needs
/// them, "Items_zero", "Items_two", "Items_few", "Items_many". A missing category falls back to "_other", so a
/// translation adds only the forms its language has (<see cref="PluralRules"/>).
/// </summary>
public interface ILocalizer
{
    /// <summary>The raw text for <paramref name="key"/>, or null when there is none.</summary>
    string? Find(string key);

    /// <summary>The text for <paramref name="key"/> (the key itself when missing, so a gap shows instead of breaking).</summary>
    string T(string key);

    /// <summary><see cref="T(string)"/> with string.Format placeholders ({0}, {1}) filled in the current culture.</summary>
    string T(string key, params object?[] args);

    /// <summary>The plural form of <paramref name="key"/> for <paramref name="count"/>: {0} is the count, formatted for
    /// the current culture ("1,204"); <paramref name="args"/> fill {1}, {2}…</summary>
    string Plural(string key, long count, params object?[] args);
}

/// <summary>Lookup, formatting and plural selection on top of <see cref="ILocalizer.Find"/>.</summary>
public abstract class LocalizerBase : ILocalizer
{
    public abstract string? Find(string key);

    /// <summary>The language whose plural rules apply (the UI language by default).</summary>
    protected virtual CultureInfo PluralCulture => CultureInfo.CurrentUICulture;

    public string T(string key) => Find(key) ?? key;

    public string T(string key, params object?[] args) =>
        args.Length == 0 ? T(key) : string.Format(CultureInfo.CurrentCulture, T(key), args);

    public string Plural(string key, long count, params object?[] args)
    {
        var category = PluralRules.Category(PluralCulture, count);
        var text = Find($"{key}_{category}") ?? Find($"{key}_other") ?? Find(key) ?? key;
        var all = new object?[args.Length + 1];
        all[0] = count.ToString("N0", CultureInfo.CurrentCulture);
        Array.Copy(args, 0, all, 1, args.Length);
        return string.Format(CultureInfo.CurrentCulture, text, all);
    }
}

/// <summary>An in-memory string table. <see cref="English"/> is the App's Strings.resw, embedded in this assembly.</summary>
public sealed class ResourceLocalizer : LocalizerBase
{
    private readonly IReadOnlyDictionary<string, string> _strings;
    private readonly CultureInfo? _pluralCulture;

    public ResourceLocalizer(IReadOnlyDictionary<string, string> strings, CultureInfo? pluralCulture = null)
    {
        _strings = strings;
        _pluralCulture = pluralCulture;
    }

    private static readonly Lazy<ResourceLocalizer> LazyEnglish = new(() =>
        new ResourceLocalizer(LoadEmbeddedEnglish(), CultureInfo.GetCultureInfo("en")));

    /// <summary>English from the embedded Strings.resw, with English plural rules whatever the UI language.</summary>
    public static ResourceLocalizer English => LazyEnglish.Value;

    /// <summary>Every key in the table.</summary>
    public IEnumerable<string> Keys => _strings.Keys;

    protected override CultureInfo PluralCulture => _pluralCulture ?? base.PluralCulture;

    public override string? Find(string key) => _strings.TryGetValue(key, out var v) ? v : null;

    /// <summary>name → value of every &lt;data&gt; entry in a .resw / .resx document.</summary>
    public static Dictionary<string, string> ParseResw(Stream stream)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var data in XDocument.Load(stream).Root!.Elements("data"))
        {
            var name = (string?)data.Attribute("name");
            var value = (string?)data.Element("value");
            if (name is not null && value is not null) map[name] = value;
        }
        return map;
    }

    /// <summary>The embedded copy's resource name (Spruce.Presentation.csproj links the App's file).</summary>
    public const string EmbeddedName = "Spruce.Presentation.Strings.en-US.resw";

    private static Dictionary<string, string> LoadEmbeddedEnglish()
    {
        using var s = typeof(ResourceLocalizer).Assembly.GetManifestResourceStream(EmbeddedName)
                      ?? throw new InvalidOperationException($"{EmbeddedName} is not embedded.");
        return ParseResw(s);
    }
}

/// <summary>The localizer in use, and short forms of its methods for view-model code.</summary>
public static class L
{
    private static ILocalizer? _current;

    /// <summary>Set once by the App at start-up, before any view-model exists. Defaults to embedded English.</summary>
    public static ILocalizer Current
    {
        get => _current ?? ResourceLocalizer.English;
        set => _current = value;
    }

    public static string T(string key) => Current.T(key);
    public static string T(string key, params object?[] args) => Current.T(key, args);
    public static string Plural(string key, long count, params object?[] args) => Current.Plural(key, count, args);
}

/// <summary>CLDR plural categories ("zero", "one", "two", "few", "many", "other") for integer counts. Languages not
/// listed use the English rule (one for 1, other for the rest), which is right for most European languages; a new
/// translation whose language counts differently adds its rule here.</summary>
public static class PluralRules
{
    public static string Category(CultureInfo culture, long n)
    {
        n = Math.Abs(n);
        long mod10 = n % 10, mod100 = n % 100;
        switch (culture.TwoLetterISOLanguageName)
        {
            case "ja" or "zh" or "ko" or "th" or "vi" or "id" or "ms":
                return "other";
            case "fr":
                return n is 0 or 1 ? "one" : "other";
            case "ru" or "uk" or "be":
                if (mod10 == 1 && mod100 != 11) return "one";
                if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "few";
                return "many";
            case "pl":
                if (n == 1) return "one";
                if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "few";
                return "many";
            case "cs" or "sk":
                if (n == 1) return "one";
                if (n is >= 2 and <= 4) return "few";
                return "other";
            case "ar":
                if (n == 0) return "zero";
                if (n == 1) return "one";
                if (n == 2) return "two";
                if (mod100 is >= 3 and <= 10) return "few";
                if (mod100 is >= 11 and <= 99) return "many";
                return "other";
            default:
                return n == 1 ? "one" : "other";
        }
    }
}
