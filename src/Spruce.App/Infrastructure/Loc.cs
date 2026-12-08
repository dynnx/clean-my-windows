using System.Globalization;
using System.Xml.Linq;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Spruce.App.Infrastructure;

/// <summary>
/// App-owned UI text from Strings\en-US\Strings.resw. Reads through MRT Core (resources.pri) and falls back to
/// parsing the .resw copied next to CleanMyWindows.exe, so a missing or stale .pri never shows raw keys.
/// Text that comes from the view-models (titles, results, messages) is already final and is not looked up here.
/// </summary>
public static class Loc
{
    private static ResourceLoader? _loader;
    private static bool _loaderFailed;
    private static Dictionary<string, string>? _fallback;
    private static readonly Lock Gate = new();

    public static string T(string key)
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
        return Fallback().TryGetValue(key, out var v) ? v : key;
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
