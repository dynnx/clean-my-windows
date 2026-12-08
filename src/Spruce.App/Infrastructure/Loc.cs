using System.Globalization;
using System.Xml.Linq;
using Microsoft.Windows.ApplicationModel.Resources;
using Spruce.Presentation.Infrastructure;

namespace Spruce.App.Infrastructure;

/// <summary>
/// App-owned UI text from Strings\en-US\Strings.resw. Reads through MRT Core (resources.pri) and falls back to
/// parsing the .resw copied next to CleanMyWindows.exe, so a missing or stale .pri never shows raw keys.
/// The view-models read the same file through <see cref="AppLocalizer"/> (Spruce.Presentation's ILocalizer), set as
/// <see cref="L.Current"/> at start-up; text they hand over (titles, results, messages) is final and not looked up here.
/// MRT Core picks the language from the app's PrimaryLanguageOverride (Settings › General › Language, applied at
/// start-up by <see cref="AppLanguage"/>) or the Windows display language; a translation is a Strings\&lt;lang&gt;\Strings.resw
/// beside the en-US one with the same keys.
/// </summary>
public static class Loc
{
    private static ResourceLoader? _loader;
    private static bool _loaderFailed;
    private static Dictionary<string, string>? _fallback;
    private static readonly Lock Gate = new();

    public static string T(string key) => Find(key) ?? key;

    /// <summary>The text for <paramref name="key"/>, or null when neither MRT Core nor the fallback file has it.</summary>
    public static string? Find(string key)
    {
        if (!_loaderFailed)
        {
            try
            {
                _loader ??= new ResourceLoader(ResourceLoader.GetDefaultResourceFilePath(), "Strings");
                var s = _loader.GetString(key);
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch (Exception)
            {
                _loaderFailed = true;
            }
        }
        return Fallback().TryGetValue(key, out var v) ? v : null;
    }

    /// <summary>T(key) with string.Format placeholders ({0}, {1}).</summary>
    public static string F(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);

    private static Dictionary<string, string> Fallback()
    {
        lock (Gate)
        {
            if (_fallback is not null) return _fallback;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var file = Path.Combine(AppContext.BaseDirectory, "Strings", "en-US", "Strings.resw");
                if (File.Exists(file))
                {
                    foreach (var data in XDocument.Load(file).Root!.Elements("data"))
                    {
                        var name = (string?)data.Attribute("name");
                        var value = (string?)data.Element("value");
                        if (name is not null && value is not null) map[name] = value;
                    }
                }
            }
            catch (Exception)
            {
                // Keys are shown as a last resort.
            }
            return _fallback = map;
        }
    }
}

/// <summary>The view-models' localizer in the app: the same strings as <see cref="Loc"/> (MRT Core, then the .resw next
/// to the exe), plural rules of the UI language.</summary>
public sealed class AppLocalizer : LocalizerBase
{
    public override string? Find(string key) => Loc.Find(key);
}

/// <summary>Settings › General › Language. Applied once at start-up, before any string is read: MRT Core and the
/// view-models then use that language (strings) and its formats (numbers, dates). "" or null follows Windows.</summary>
public static class AppLanguage
{
    public static void Apply(string? language)
    {
        try
        {
            // "" clears an override. Writing "" when none is set fails in an unpackaged app ("The parameter is
            // incorrect"), so it's only written when there is one to clear.
            var languages = Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
            if (!string.IsNullOrEmpty(language)) Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
            else if (!string.IsNullOrEmpty(languages)) Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "";
        }
        catch (Exception e)
        {
            CrashLog.Write("language", e);
        }
        if (string.IsNullOrEmpty(language)) return;
        try
        {
            var culture = CultureInfo.GetCultureInfo(language);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException e)
        {
            CrashLog.Write("language", e);
        }
    }
}
