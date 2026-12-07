using System.Text.Json;
using System.Text.Json.Serialization;

namespace Spruce.Core.Catalog;

public sealed record CatalogBundle(IReadOnlyList<TweakDefinition> Tweaks, IReadOnlyList<JunkRule> Junk);

public static class CatalogLoader
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = true,
    };

    /// <summary>Loads catalog/tweaks/*.json and catalog/junk/*.json under root.</summary>
    public static CatalogBundle LoadDirectory(string root)
    {
        var tweaks = new List<TweakDefinition>();
        var junk = new List<JunkRule>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "tweaks"), "*.json").Order())
            tweaks.AddRange(JsonSerializer.Deserialize<List<TweakDefinition>>(File.ReadAllText(f), Json)
                ?? throw new InvalidDataException($"{f}: empty"));
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "junk"), "*.json").Order())
            junk.AddRange(JsonSerializer.Deserialize<List<JunkRule>>(File.ReadAllText(f), Json)
                ?? throw new InvalidDataException($"{f}: empty"));
        return new CatalogBundle(tweaks, junk);
    }
}
