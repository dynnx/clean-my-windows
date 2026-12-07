using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// Line icons for the review pane (mockup .rv-cat .ci / .rv-row .ri): a category gets the icon of its kind (folder,
/// globe for browsers, shield, gauge, video…), an item the icon of its file type, else its category's. Never a letter.
/// </summary>
public static class ReviewIcons
{
    private static readonly (string[] Words, string Icon)[] Kinds =
    [
        (["browser", "edge", "chrome", "firefox", "opera", "brave", "web"], "globe"),
        (["recycle", "bin"], "trash"),
        (["update", "updates", "updater", "leftover"], "refresh"),
        (["threat", "malware", "virus", "quarantine", "defender", "security"], "shield"),
        (["privacy", "diagnostic", "telemetry", "ads", "advertising", "tracking", "tailored"], "eye"),
        (["location"], "globe"),
        (["search"], "search"),
        (["startup", "start-up", "sign-in"], "startup"),
        (["task", "tasks", "maintenance"], "gear"),
        (["performance", "speed", "memory", "ram"], "performance"),
        (["windows feature", "features", "tweak"], "sliders"),
        (["app", "apps", "unused", "uninstall", "built-in", "builtin", "applications", "program"], "applications"),
        (["video", "videos", "movie"], "video"),
        (["picture", "pictures", "photo", "photos", "image", "images", "thumbnail", "shot", "shots", "screenshot"], "photo"),
        (["music", "audio", "sound"], "music"),
        (["archive", "archives", "disk image", "diskimage", "iso", "zip", "compressed"], "archive"),
        (["installer", "installers", "setup", "download", "downloads"], "download"),
        (["shader", "gpu", "graphics", "directx"], "cpu"),
        (["crash", "dump", "dumps", "log", "logs", "report"], "file"),
        (["document", "documents", "doc", "docs", "pdf"], "file"),
        (["duplicate", "duplicates", "copies"], "file"),
        (["large", "old", "largeold"], "archive"),
        (["temp", "temporary", "cache", "caches", "folder", "windows-folder", "system"], "folder"),
    ];

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video", [".mkv"] = "video", [".mov"] = "video", [".avi"] = "video", [".wmv"] = "video", [".webm"] = "video", [".m4v"] = "video",
        [".jpg"] = "photo", [".jpeg"] = "photo", [".png"] = "photo", [".gif"] = "photo", [".heic"] = "photo", [".webp"] = "photo", [".bmp"] = "photo", [".raw"] = "photo", [".dng"] = "photo",
        [".mp3"] = "music", [".flac"] = "music", [".wav"] = "music", [".m4a"] = "music", [".ogg"] = "music", [".aac"] = "music",
        [".zip"] = "archive", [".7z"] = "archive", [".rar"] = "archive", [".tar"] = "archive", [".gz"] = "archive", [".iso"] = "archive", [".img"] = "archive", [".vhd"] = "archive", [".vhdx"] = "archive", [".cab"] = "archive",
        [".exe"] = "download", [".msi"] = "download", [".msix"] = "download", [".appx"] = "download",
        [".pdf"] = "file", [".doc"] = "file", [".docx"] = "file", [".log"] = "file", [".txt"] = "file", [".dmp"] = "file", [".etl"] = "file", [".db"] = "file", [".tmp"] = "file",
    };

    /// <summary>Kinds whose icon also suits every item in them (a browser cache item gets the globe).</summary>
    private static readonly HashSet<string> Inherited = ["globe", "trash", "refresh", "shield", "eye", "search", "startup", "gear", "performance", "sliders", "applications"];

    public static string ForCategory(ReviewCategoryViewModel c)
        => Icons.ForKey(Clean(c.IconKey)) ?? Guess(c.IconKey, c.Id, c.CardKey, c.Name) ?? "folder";

    public static string ForItem(ReviewItemViewModel item)
    {
        var key = item.IconKey;
        if (key is not null && key.StartsWith("path:", StringComparison.Ordinal)) return ByExtension(key[5..]) ?? "file";
        if (Icons.ForKey(Clean(key)) is { } k) return k;
        if (ByExtension(item.Name) is { } byName) return byName;
        var cat = ForCategory(item.Category);
        if (Inherited.Contains(cat)) return cat;
        if (cat is "video" or "photo" or "music" or "archive") return cat;
        // A path without an extension is a folder ("…\\Temp\\NV_Cache"); anything else is a file.
        var name = item.Name;
        bool looksLikePath = name.Contains('\\') || name.Contains('/');
        return looksLikePath && Path.GetExtension(name.TrimEnd('\\', '/')).Length == 0 && !name.Contains('*') ? "folder" : "file";
    }

    private static string? Clean(string? key) => key is "windows-folder" or "temp" or "system" ? "folder" : key;

    private static string? ByExtension(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        try
        {
            var ext = Path.GetExtension(name.Trim());
            return ext.Length > 1 && Extensions.TryGetValue(ext, out var icon) ? icon : null;
        }
        catch (ArgumentException) { return null; }
    }

    private static string? Guess(params string?[] texts)
    {
        foreach (var raw in texts)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var t = raw.ToLowerInvariant();
            foreach (var (words, icon) in Kinds)
                foreach (var w in words)
                    if (ContainsWord(t, w)) return icon;
        }
        return null;
    }

    private static bool ContainsWord(string text, string word)
    {
        int i = text.IndexOf(word, StringComparison.Ordinal);
        while (i >= 0)
        {
            bool start = i == 0 || !char.IsLetter(text[i - 1]);
            int end = i + word.Length;
            bool stop = end >= text.Length || !char.IsLetter(text[end]) || text[end] == 's';
            if (start && stop) return true;
            i = text.IndexOf(word, i + 1, StringComparison.Ordinal);
        }
        return false;
    }
}
