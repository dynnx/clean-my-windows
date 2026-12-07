using System.Text.Json;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;

namespace Spruce.Core.Tests;

/// <summary>Builders for catalogue entries used across tests.</summary>
public static class TestCatalog
{
    public static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public static TweakDefinition Tweak(string id, Risk risk, params TweakStep[] steps) => new()
    {
        Id = id,
        Module = Module.Protection,
        Group = "Privacy",
        Name = "Tweak " + id,
        Description = "Test tweak.",
        Risk = risk,
        Kind = TweakKind.Toggle,
        Warning = risk == Risk.Expert ? "Test warning." : null,
        Steps = steps,
    };

    public static RegistryStep Reg(RegHive hive, string path, string name, uint value, uint? off = null, bool offDelete = false) =>
        new(hive, path, name, RegValueKind.DWord, J(value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            off is null ? null : J(off.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), offDelete);

    public static JunkRule Junk(string id, string path, string pattern = "*", bool recursive = true, int minAgeHours = 0, string? app = null,
        JunkHandler handler = JunkHandler.Files, string group = "System junk") => new()
    {
        Id = id,
        Name = "Rule " + id,
        Group = group,
        Description = "Test rule.",
        Risk = Risk.Safe,
        Handler = handler,
        Paths = handler == JunkHandler.Files ? [path] : [],
        Pattern = pattern,
        Recursive = recursive,
        MinAgeHours = minAgeHours,
        AppProcess = app,
    };
}
