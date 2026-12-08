using System.Globalization;
using System.Text.Json;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// Translated catalogue text. The catalogue (catalog/**/*.json) stays English; a translation adds
/// <c>catalog/i18n/&lt;lang&gt;.json</c>, keyed by entry id:
/// <code>{ "shortcut.control-panel": { "name": "Systemsteuerung", "description": "Öffnet die klassische Systemsteuerung." } }</code>
/// Entries or fields it leaves out keep the English text, so a partial translation is fine. Ids are the catalogue's
/// own (stable, unique across files), never the English names. Not wired in yet: the place that turns catalogue entries
/// into view-model records (Spruce.Client's catalogue mapping) asks <see cref="Name"/> / <see cref="Description"/>
/// with the entry's id and English text.
/// </summary>
public sealed class CatalogOverlay
{
    private readonly IReadOnlyDictionary<string, (string? Name, string? Description)> _entries;

    private CatalogOverlay(IReadOnlyDictionary<string, (string? Name, string? Description)> entries) => _entries = entries;

    public static CatalogOverlay Empty { get; } = new(new Dictionary<string, (string?, string?)>());

    public int Count => _entries.Count;

    public string Name(string id, string english) =>
        _entries.TryGetValue(id, out var e) && !string.IsNullOrWhiteSpace(e.Name) ? e.Name : english;

    public string Description(string id, string english) =>
        _entries.TryGetValue(id, out var e) && !string.IsNullOrWhiteSpace(e.Description) ? e.Description : english;

    /// <summary>The overlay for <paramref name="culture"/> from <paramref name="catalogDirectory"/>\i18n: the full tag
    /// first ("pt-BR.json"), then the language ("pt.json"). English, or no file, or a broken file: <see cref="Empty"/>.</summary>
    public static CatalogOverlay Load(string catalogDirectory, CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName == "en") return Empty;
        foreach (var name in new[] { culture.Name, culture.TwoLetterISOLanguageName })
        {
            if (string.IsNullOrEmpty(name)) continue;
            var file = Path.Combine(catalogDirectory, "i18n", name + ".json");
            try
            {
                if (File.Exists(file)) return Parse(File.ReadAllText(file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                return Empty;
            }
        }
        return Empty;
    }

    /// <summary>Reads an overlay document (see the class summary).</summary>
    public static CatalogOverlay Parse(string json)
    {
        var map = new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Object) continue;
            map[entry.Name] = (Text(entry.Value, "name"), Text(entry.Value, "description"));
        }
        return new CatalogOverlay(map);
    }

    private static string? Text(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
