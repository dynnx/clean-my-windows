using Spruce.Presentation.Models;

namespace Spruce.Client.Catalog;

/// <summary>Applications → Install: well-known apps by their public winget package id. Names and ids are facts;
/// descriptions are ours. The presets follow the idea of vukilis's lite/dev/gaming app presets (MIT), not its list.</summary>
public static class InstallCatalog
{
    public sealed record Entry(string Id, string Name, string Category, string Description, string WingetId);

    public static readonly IReadOnlyList<Entry> Apps =
    [
        new("c-firefox", "Firefox", "Browsers", "Fast, private browser from Mozilla", "Mozilla.Firefox"),
        new("c-brave", "Brave", "Browsers", "Browser that blocks ads and trackers", "Brave.Brave"),
        new("c-chrome", "Google Chrome", "Browsers", "Google's browser", "Google.Chrome"),
        new("c-vlc", "VLC media player", "Media", "Plays almost any video or audio file", "VideoLAN.VLC"),
        new("c-spotify", "Spotify", "Media", "Music and podcasts", "Spotify.Spotify"),
        new("c-audacity", "Audacity", "Media", "Record and edit audio", "Audacity.Audacity"),
        new("c-obs", "OBS Studio", "Media", "Screen recording and streaming", "OBSProject.OBSStudio"),
        new("c-vscode", "Visual Studio Code", "Development", "Code editor", "Microsoft.VisualStudioCode"),
        new("c-git", "Git", "Development", "Version control", "Git.Git"),
        new("c-terminal", "Windows Terminal", "Development", "Tabs for PowerShell, Command Prompt and WSL", "Microsoft.WindowsTerminal"),
        new("c-pwsh", "PowerShell 7", "Development", "The current PowerShell", "Microsoft.PowerShell"),
        new("c-node", "Node.js LTS", "Development", "JavaScript runtime", "OpenJS.NodeJS.LTS"),
        new("c-python", "Python 3.12", "Development", "Python runtime", "Python.Python.3.12"),
        new("c-steam", "Steam", "Gaming", "PC games store and launcher", "Valve.Steam"),
        new("c-epic", "Epic Games Launcher", "Gaming", "Epic Games store", "EpicGames.EpicGamesLauncher"),
        new("c-discord", "Discord", "Gaming", "Voice and text chat", "Discord.Discord"),
        new("c-7zip", "7-Zip", "Utilities", "Open and make archives", "7zip.7zip"),
        new("c-everything", "Everything", "Utilities", "Instant file name search", "voidtools.Everything"),
        new("c-powertoys", "PowerToys", "Utilities", "Extra tools for Windows from Microsoft", "Microsoft.PowerToys"),
        new("c-sharex", "ShareX", "Utilities", "Screenshots and screen recording", "ShareX.ShareX"),
        new("c-keepass", "KeePassXC", "Utilities", "Offline password manager", "KeePassXCTeam.KeePassXC"),
        new("c-notepadpp", "Notepad++", "Utilities", "Text and code editor", "Notepad++.Notepad++"),
        new("c-sumatra", "SumatraPDF", "Utilities", "Small, fast PDF reader", "SumatraPDF.SumatraPDF"),
    ];

    public static readonly IReadOnlyList<CatalogPreset> Presets =
    [
        new("lite", "Lite", "A browser, a media player and an archiver.", ["c-firefox", "c-vlc", "c-7zip"]),
        new("dev", "Developer", "Editor, Git, terminal and runtimes.", ["c-vscode", "c-git", "c-terminal", "c-pwsh", "c-node", "c-python", "c-powertoys"]),
        new("gaming", "Gaming", "Game stores and voice chat.", ["c-steam", "c-epic", "c-discord"]),
    ];

    public static Entry? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);
}
