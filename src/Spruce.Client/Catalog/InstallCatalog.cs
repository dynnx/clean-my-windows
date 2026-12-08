using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Client.Catalog;

/// <summary>Applications → Install: well-known apps by their public winget package id. Names and ids are facts;
/// descriptions and categories are ours (Strings.resw). The presets follow the idea of vukilis's lite/dev/gaming app presets (MIT), not its list.</summary>
public static class InstallCatalog
{
    public sealed record Entry(string Id, string Name, string Category, string Description, string WingetId);

    public static IReadOnlyList<Entry> Apps =>
    [
        new("c-firefox", "Firefox", L.T("InstallCatBrowsers"), L.T("InstallDescFirefox"), "Mozilla.Firefox"),
        new("c-brave", "Brave", L.T("InstallCatBrowsers"), L.T("InstallDescBrave"), "Brave.Brave"),
        new("c-chrome", "Google Chrome", L.T("InstallCatBrowsers"), L.T("InstallDescChrome"), "Google.Chrome"),
        new("c-vlc", "VLC media player", L.T("InstallCatMedia"), L.T("InstallDescVlc"), "VideoLAN.VLC"),
        new("c-spotify", "Spotify", L.T("InstallCatMedia"), L.T("InstallDescSpotify"), "Spotify.Spotify"),
        new("c-audacity", "Audacity", L.T("InstallCatMedia"), L.T("InstallDescAudacity"), "Audacity.Audacity"),
        new("c-obs", "OBS Studio", L.T("InstallCatMedia"), L.T("InstallDescObs"), "OBSProject.OBSStudio"),
        new("c-vscode", "Visual Studio Code", L.T("InstallCatDevelopment"), L.T("InstallDescVscode"), "Microsoft.VisualStudioCode"),
        new("c-git", "Git", L.T("InstallCatDevelopment"), L.T("InstallDescGit"), "Git.Git"),
        new("c-terminal", "Windows Terminal", L.T("InstallCatDevelopment"), L.T("InstallDescTerminal"), "Microsoft.WindowsTerminal"),
        new("c-pwsh", "PowerShell 7", L.T("InstallCatDevelopment"), L.T("InstallDescPwsh"), "Microsoft.PowerShell"),
        new("c-node", "Node.js LTS", L.T("InstallCatDevelopment"), L.T("InstallDescNode"), "OpenJS.NodeJS.LTS"),
        new("c-python", "Python 3.12", L.T("InstallCatDevelopment"), L.T("InstallDescPython"), "Python.Python.3.12"),
        new("c-steam", "Steam", L.T("InstallCatGaming"), L.T("InstallDescSteam"), "Valve.Steam"),
        new("c-epic", "Epic Games Launcher", L.T("InstallCatGaming"), L.T("InstallDescEpic"), "EpicGames.EpicGamesLauncher"),
        new("c-discord", "Discord", L.T("InstallCatGaming"), L.T("InstallDescDiscord"), "Discord.Discord"),
        new("c-7zip", "7-Zip", L.T("InstallCatUtilities"), L.T("InstallDescSevenZip"), "7zip.7zip"),
        new("c-everything", "Everything", L.T("InstallCatUtilities"), L.T("InstallDescEverything"), "voidtools.Everything"),
        new("c-powertoys", "PowerToys", L.T("InstallCatUtilities"), L.T("InstallDescPowertoys"), "Microsoft.PowerToys"),
        new("c-sharex", "ShareX", L.T("InstallCatUtilities"), L.T("InstallDescSharex"), "ShareX.ShareX"),
        new("c-keepass", "KeePassXC", L.T("InstallCatUtilities"), L.T("InstallDescKeepass"), "KeePassXCTeam.KeePassXC"),
        new("c-notepadpp", "Notepad++", L.T("InstallCatUtilities"), L.T("InstallDescNotepadpp"), "Notepad++.Notepad++"),
        new("c-sumatra", "SumatraPDF", L.T("InstallCatUtilities"), L.T("InstallDescSumatra"), "SumatraPDF.SumatraPDF"),
    ];

    public static IReadOnlyList<CatalogPreset> Presets =>
    [
        new("lite", L.T("InstallPresetLite"), L.T("InstallPresetLiteDesc"), ["c-firefox", "c-vlc", "c-7zip"]),
        new("dev", L.T("InstallPresetDev"), L.T("InstallPresetDevDesc"), ["c-vscode", "c-git", "c-terminal", "c-pwsh", "c-node", "c-python", "c-powertoys"]),
        new("gaming", L.T("InstallPresetGaming"), L.T("InstallPresetGamingDesc"), ["c-steam", "c-epic", "c-discord"]),
    ];

    public static Entry? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);
}
