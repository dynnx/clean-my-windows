using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Client.Catalog;

/// <summary>App Installer: well-known apps by their public winget package id, in category order. Names and ids are
/// facts (every id was checked against microsoft/winget-pkgs on 2026-12-08); descriptions and categories are ours
/// (Strings.resw). Ids (c-…) are stable: the My Tools page and history entries refer to them. The presets follow the
/// idea of vukilis's lite/dev/gaming app presets (MIT), not its list.</summary>
/// <remarks>Not listed: NVIDIA App (not in the winget community repository), and an "all Visual C++ runtimes" package
/// (Microsoft publishes none; the 2015-2022 runtime is listed for x64 and x86, the older ones are separate).</remarks>
public static class InstallCatalog
{
    public sealed record Entry(string Id, string Name, string Category, string Description, string WingetId);

    public static IReadOnlyList<Entry> Apps
    {
        get
        {
            string tweaking = L.T("InstallCatTweaking"), gaming = L.T("InstallCatGaming"), browsers = L.T("InstallCatBrowsers"),
                media = L.T("InstallCatMedia"), runtimes = L.T("InstallCatRuntimes"), dev = L.T("InstallCatDevelopment");
            return
            [
                // Tweaking & hardware
                new("c-autoruns", "Autoruns", tweaking, L.T("InstallDescAutoruns"), "Microsoft.Sysinternals.Autoruns"),
                new("c-revo", "Revo Uninstaller", tweaking, L.T("InstallDescRevo"), "RevoUninstaller.RevoUninstaller"),
                new("c-nvidia-profile-inspector", "NVIDIA Profile Inspector", tweaking, L.T("InstallDescNvidiaInspector"), "Orbmu2k.nvidiaProfileInspector"),
                new("c-afterburner", "MSI Afterburner", tweaking, L.T("InstallDescAfterburner"), "Guru3D.Afterburner"),
                new("c-rtss", "RivaTuner Statistics Server", tweaking, L.T("InstallDescRtss"), "Guru3D.RTSS"),
                new("c-cpuz", "CPU-Z", tweaking, L.T("InstallDescCpuz"), "CPUID.CPU-Z"),
                new("c-gpuz", "GPU-Z", tweaking, L.T("InstallDescGpuz"), "TechPowerUp.GPU-Z"),
                new("c-hwinfo", "HWiNFO64", tweaking, L.T("InstallDescHwinfo"), "REALiX.HWiNFO"),
                new("c-crystaldiskinfo", "CrystalDiskInfo", tweaking, L.T("InstallDescCrystalDiskInfo"), "CrystalDewWorld.CrystalDiskInfo"),
                new("c-ddu", "Display Driver Uninstaller", tweaking, L.T("InstallDescDdu"), "Wagnardsoft.DisplayDriverUninstaller"),
                new("c-processlasso", "Process Lasso", tweaking, L.T("InstallDescProcessLasso"), "BitSum.ProcessLasso"),
                new("c-parkcontrol", "ParkControl", tweaking, L.T("InstallDescParkControl"), "BitSum.ParkControl"),
                new("c-winaero", "Winaero Tweaker", tweaking, L.T("InstallDescWinaero"), "winaero.tweaker"),
                new("c-powertoys", "PowerToys", tweaking, L.T("InstallDescPowertoys"), "Microsoft.PowerToys"),
                new("c-explorerpatcher", "ExplorerPatcher", tweaking, L.T("InstallDescExplorerPatcher"), "valinet.ExplorerPatcher"),
                new("c-windhawk", "Windhawk", tweaking, L.T("InstallDescWindhawk"), "RamenSoftware.Windhawk"),
                // Gaming launchers & chat
                new("c-steam", "Steam", gaming, L.T("InstallDescSteam"), "Valve.Steam"),
                new("c-epic", "Epic Games Launcher", gaming, L.T("InstallDescEpic"), "EpicGames.EpicGamesLauncher"),
                new("c-battlenet", "Battle.net", gaming, L.T("InstallDescBattlenet"), "Blizzard.BattleNet"),
                new("c-eaapp", "EA app", gaming, L.T("InstallDescEaApp"), "ElectronicArts.EADesktop"),
                new("c-ubisoft", "Ubisoft Connect", gaming, L.T("InstallDescUbisoft"), "Ubisoft.Connect"),
                new("c-gog", "GOG Galaxy", gaming, L.T("InstallDescGog"), "GOG.Galaxy"),
                new("c-discord", "Discord", gaming, L.T("InstallDescDiscord"), "Discord.Discord"),
                new("c-obs", "OBS Studio", gaming, L.T("InstallDescObs"), "OBSProject.OBSStudio"),
                new("c-parsec", "Parsec", gaming, L.T("InstallDescParsec"), "Parsec.Parsec"),
                // Browsers
                new("c-brave", "Brave", browsers, L.T("InstallDescBrave"), "Brave.Brave"),
                new("c-chrome", "Google Chrome", browsers, L.T("InstallDescChrome"), "Google.Chrome"),
                new("c-firefox", "Firefox", browsers, L.T("InstallDescFirefox"), "Mozilla.Firefox"),
                new("c-zen", "Zen Browser", browsers, L.T("InstallDescZen"), "Zen-Team.Zen-Browser"),
                new("c-vivaldi", "Vivaldi", browsers, L.T("InstallDescVivaldi"), "Vivaldi.Vivaldi"),
                // Media & essentials
                new("c-vlc", "VLC media player", media, L.T("InstallDescVlc"), "VideoLAN.VLC"),
                new("c-7zip", "7-Zip", media, L.T("InstallDescSevenZip"), "7zip.7zip"),
                new("c-nanazip", "NanaZip", media, L.T("InstallDescNanazip"), "M2Team.NanaZip"),
                new("c-everything", "Everything", media, L.T("InstallDescEverything"), "voidtools.Everything"),
                new("c-sharex", "ShareX", media, L.T("InstallDescSharex"), "ShareX.ShareX"),
                new("c-notepadpp", "Notepad++", media, L.T("InstallDescNotepadpp"), "Notepad++.Notepad++"),
                new("c-qbittorrent", "qBittorrent", media, L.T("InstallDescQbittorrent"), "qBittorrent.qBittorrent"),
                new("c-spotify", "Spotify", media, L.T("InstallDescSpotify"), "Spotify.Spotify"),
                // Runtimes & drivers
                new("c-vcredist-x64", "Visual C++ 2015-2022 (x64)", runtimes, L.T("InstallDescVcredistX64"), "Microsoft.VCRedist.2015+.x64"),
                new("c-vcredist-x86", "Visual C++ 2015-2022 (x86)", runtimes, L.T("InstallDescVcredistX86"), "Microsoft.VCRedist.2015+.x86"),
                new("c-directx", "DirectX End-User Runtime", runtimes, L.T("InstallDescDirectx"), "Microsoft.DirectX"),
                new("c-dotnet-desktop-8", ".NET Desktop Runtime 8", runtimes, L.T("InstallDescDotnet8"), "Microsoft.DotNet.DesktopRuntime.8"),
                new("c-dotnet-desktop-9", ".NET Desktop Runtime 9", runtimes, L.T("InstallDescDotnet9"), "Microsoft.DotNet.DesktopRuntime.9"),
                // Development & other
                new("c-vscode", "Visual Studio Code", dev, L.T("InstallDescVscode"), "Microsoft.VisualStudioCode"),
                new("c-git", "Git", dev, L.T("InstallDescGit"), "Git.Git"),
                new("c-terminal", "Windows Terminal", dev, L.T("InstallDescTerminal"), "Microsoft.WindowsTerminal"),
                new("c-pwsh", "PowerShell 7", dev, L.T("InstallDescPwsh"), "Microsoft.PowerShell"),
                new("c-node", "Node.js LTS", dev, L.T("InstallDescNode"), "OpenJS.NodeJS.LTS"),
                new("c-python", "Python 3.12", dev, L.T("InstallDescPython"), "Python.Python.3.12"),
                new("c-keepass", "KeePassXC", dev, L.T("InstallDescKeepass"), "KeePassXCTeam.KeePassXC"),
                new("c-sumatra", "SumatraPDF", dev, L.T("InstallDescSumatra"), "SumatraPDF.SumatraPDF"),
                new("c-audacity", "Audacity", dev, L.T("InstallDescAudacity"), "Audacity.Audacity"),
            ];
        }
    }

    public static IReadOnlyList<CatalogPreset> Presets =>
    [
        new("essentials", L.T("InstallPresetEssentials"), L.T("InstallPresetEssentialsDesc"),
            ["c-firefox", "c-vlc", "c-7zip", "c-everything", "c-sharex", "c-notepadpp"]),
        new("gaming", L.T("InstallPresetGaming"), L.T("InstallPresetGamingDesc"),
            ["c-steam", "c-discord", "c-vcredist-x64", "c-vcredist-x86", "c-directx", "c-afterburner", "c-rtss"]),
        new("tweaking", L.T("InstallPresetTweaking"), L.T("InstallPresetTweakingDesc"),
            ["c-autoruns", "c-revo", "c-hwinfo", "c-cpuz", "c-gpuz", "c-crystaldiskinfo", "c-powertoys"]),
        new("dev", L.T("InstallPresetDev"), L.T("InstallPresetDevDesc"), ["c-vscode", "c-git", "c-terminal", "c-pwsh", "c-node", "c-python", "c-powertoys"]),
    ];

    public static Entry? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);
}
