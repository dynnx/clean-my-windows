using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// A settings file: every tweak's on/off state, saved from one PC and loaded on another (Tweaks › Settings file). Loading
/// only stages the differences for review; nothing changes until Apply. The file is plain JSON:
/// <code>{ "format": "clean-my-windows-tweaks/1", "saved": "…", "app": "0.3.0", "settings": { "taskbar.align-left": true } }</code>
/// Reading is strict and bounded: the format line must match, ids are catalogue-shaped, values are true or false.
/// </summary>
public static partial class TweakProfile
{
    public const string FormatId = "clean-my-windows-tweaks/1";
    public const string Extension = ".json";
    public const int MaxBytes = 512 * 1024;
    public const int MaxSettings = 5000;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]{0,127}$")]
    private static partial Regex IdShape();

    public static string Write(IEnumerable<(string Id, bool On)> states, DateTimeOffset saved, string? appVersion)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatId);
            w.WriteString("saved", saved.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            if (appVersion is not null) w.WriteString("app", appVersion);
            w.WriteStartObject("settings");
            foreach (var (id, on) in states.OrderBy(s => s.Id, StringComparer.Ordinal)) w.WriteBoolean(id, on);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    /// <summary>The settings in a file. Throws <see cref="FormatException"/> with a sentence for people when it isn't a
    /// Clean My Windows settings file (or is too large, or malformed).</summary>
    public static IReadOnlyDictionary<string, bool> Read(string json)
    {
        if (json.Length > MaxBytes) throw Bad();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 }); }
        catch (JsonException) { throw Bad(); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String
                || format.GetString() != FormatId
                || !root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
                throw Bad();
            var map = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var p in settings.EnumerateObject())
            {
                if (map.Count >= MaxSettings || !IdShape().IsMatch(p.Name)) throw Bad();
                map[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw Bad(),
                };
            }
            return map;
        }
    }

    private static FormatException Bad() => new(L.T("TweaksProfileBadFile"));
}
