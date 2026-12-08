using System.Globalization;
using Spruce.Client.Catalog;
using Spruce.Core.Catalog;

namespace Spruce.Client.Tests;

public class CatalogOverlayClientTests
{
    [Fact]
    public void A_translation_file_renames_entries_and_keeps_ids_and_steps()
    {
        var dir = Path.Combine(Path.GetTempPath(), "spruce-overlay-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(Path.Combine(AppContext.BaseDirectory, "catalog"), dir);
            var english = CatalogLoader.LoadDirectory(dir);
            var tweak = english.Tweaks[0];
            var junk = english.Junk[0];
            Directory.CreateDirectory(Path.Combine(dir, "i18n"));
            File.WriteAllText(Path.Combine(dir, "i18n", "de.json"),
                $$"""{ "{{tweak.Id}}": { "name": "Übersetzt" }, "{{junk.Id}}": { "description": "Beschreibung" } }""");

            var de = new ClientCatalog(dir, CultureInfo.GetCultureInfo("de-DE"));
            var en = new ClientCatalog(dir, CultureInfo.GetCultureInfo("en-US"));

            Assert.Equal("Übersetzt", de.Tweak(tweak.Id)!.Name);
            Assert.Equal(tweak.Description, de.Tweak(tweak.Id)!.Description);   // left out: English stays
            Assert.Equal(tweak.Steps.Count, de.Tweak(tweak.Id)!.Steps.Count);
            Assert.Equal("Beschreibung", de.Junk.Single(j => j.Id == junk.Id).Description);
            Assert.Equal(english.Tweaks.Select(t => t.Id), de.Tweaks.Select(t => t.Id));
            Assert.Equal(tweak.Name, en.Tweak(tweak.Id)!.Name);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }
}
