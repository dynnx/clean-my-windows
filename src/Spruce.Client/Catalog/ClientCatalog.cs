using System.Globalization;
using Spruce.Core.Catalog;
using Spruce.Presentation.Infrastructure;

namespace Spruce.Client.Catalog;

/// <summary>The tweak and junk catalog, read once from <see cref="ClientOptions.CatalogDirectory"/>. The helper reads the
/// same files from the same folder, so ids sent over the pipe always match. Names and descriptions come in the app's
/// language when <c>catalog/i18n/&lt;lang&gt;.json</c> has them (<see cref="CatalogOverlay"/>); ids never change.</summary>
public sealed class ClientCatalog
{
    private readonly Lazy<CatalogBundle> _bundle;
    private readonly Lazy<Dictionary<string, TweakDefinition>> _byId;

    /// <summary>Read lazily, so the overlay follows the UI culture the app sets at start-up (Settings › Language).</summary>
    public ClientCatalog(string directory, CultureInfo? culture = null)
        : this(() => Translate(CatalogLoader.LoadDirectory(directory), CatalogOverlay.Load(directory, culture ?? CultureInfo.CurrentUICulture))) { }

    public ClientCatalog(CatalogBundle bundle) : this(() => bundle) { }

    private ClientCatalog(Func<CatalogBundle> load)
    {
        _bundle = new Lazy<CatalogBundle>(load, LazyThreadSafetyMode.ExecutionAndPublication);
        _byId = new Lazy<Dictionary<string, TweakDefinition>>(() => Tweaks.ToDictionary(t => t.Id, StringComparer.Ordinal));
    }

    /// <summary>The bundle with each entry's name and description from <paramref name="overlay"/> where it has one.</summary>
    public static CatalogBundle Translate(CatalogBundle bundle, CatalogOverlay overlay) => overlay.Count == 0 ? bundle : new(
        bundle.Tweaks.Select(t => t with { Name = overlay.Name(t.Id, t.Name), Description = overlay.Description(t.Id, t.Description) }).ToList(),
        bundle.Junk.Select(j => j with { Name = overlay.Name(j.Id, j.Name), Description = overlay.Description(j.Id, j.Description) }).ToList());

    public IReadOnlyList<TweakDefinition> Tweaks => _bundle.Value.Tweaks;
    public IReadOnlyList<JunkRule> Junk => _bundle.Value.Junk;

    public TweakDefinition? Tweak(string id) => _byId.Value.GetValueOrDefault(id);

    /// <summary>Toggles of one module, catalog order.</summary>
    public IReadOnlyList<TweakDefinition> Toggles(Module module) =>
        Tweaks.Where(t => t.Module == module && t.Kind == TweakKind.Toggle).ToList();

    /// <summary>Built-in Store apps the catalog can remove: toggles whose only step is an appx removal.</summary>
    public IReadOnlyList<(TweakDefinition Tweak, string Package)> BuiltInApps() =>
        Tweaks.Where(t => t.Module == Module.Applications && t.Kind == TweakKind.Toggle && t.Steps.Count == 1 && t.Steps[0] is AppxStep)
            .Select(t => (t, ((AppxStep)t.Steps[0]).Package)).ToList();

    /// <summary>Optional Windows features: the "Windows features" group of Applications.</summary>
    public IReadOnlyList<TweakDefinition> Features() =>
        Tweaks.Where(t => t.Module == Module.Applications && t.Kind == TweakKind.Toggle
            && string.Equals(t.Group, "Windows features", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Speed presets: every tweak tagged with the preset name (gentle, balanced, thorough).</summary>
    public IReadOnlyList<TweakDefinition> Preset(string presetId) =>
        Tweaks.Where(t => t.Presets.Contains(presetId, StringComparer.OrdinalIgnoreCase)).ToList();
}
