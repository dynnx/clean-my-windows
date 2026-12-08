using Spruce.Presentation.Models;

namespace Spruce.Presentation.Demo;

/// <summary>Believable demo data: real Windows paths, real app names, plausible sizes. Shown with a "Demo data" mark.</summary>
internal static class DemoData
{
    public const string User = "Alex";
    public static readonly string Home = $@"C:\Users\{User}";
    public static readonly string Local = $@"C:\Users\{User}\AppData\Local";
    public static readonly string Roaming = $@"C:\Users\{User}\AppData\Roaming";

    private const long KB = 1_000, MB = 1_000_000, GB = 1_000_000_000;

    // ---------- scan ticker ----------

    public static readonly string[] TickerRoots =
    [
        $@"{Local}\Temp\",
        @"C:\Windows\Temp\",
        @"C:\Windows\SoftwareDistribution\Download\",
        @"C:\Windows\Logs\CBS\",
        @"C:\ProgramData\Microsoft\Windows\WER\ReportQueue\",
        $@"{Local}\Microsoft\Edge\User Data\Default\Cache\Cache_Data\",
        $@"{Local}\Google\Chrome\User Data\Default\Cache\Cache_Data\",
        $@"{Local}\Mozilla\Firefox\Profiles\k3x9q2la.default-release\cache2\entries\",
        $@"{Local}\Microsoft\Windows\Explorer\",
        $@"{Local}\D3DSCache\",
        $@"{Local}\NVIDIA\DXCache\",
        $@"{Roaming}\discord\Cache\Cache_Data\",
        $@"{Roaming}\Spotify\Storage\",
        @"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache\",
        $@"{Home}\Downloads\",
        @"C:\Program Files (x86)\Steam\steamapps\downloading\",
    ];

    public static readonly string[] TickerFiles =
    [
        "f_00a3c1", "data_1", "index", "thumbcache_256.db", "iconcache_32.db", "CBS.log", "DISM.log",
        "Report.wer", "MpCmdRun.log", "setupapi.dev.log", "msedge_installer.log", "chrome_shutdown_ms.txt",
        "4F8E2C1D.tmp", "~DF3A71.tmp", "TCD5A2.tmp", "dd_vcredist_amd64_20261128.log", "WindowsUpdate.20261203.etl",
        "a7c2e1b9d04f", "cache2.entries.6B1F", "shader_7d3e.bin", "0ae3f8.pck", "MicrosoftEdgeUpdate.log",
    ];

    public static string Ticker(Random r) => TickerRoots[r.Next(TickerRoots.Length)] + TickerFiles[r.Next(TickerFiles.Length)];

    // ---------- cleanup ----------

    public static IReadOnlyList<ReviewCategory> CleanupCategories(string cardJunk = "junk", string cardBrowsers = "browsers", string cardRecycle = "recycle")
    {
        var d = DemoNow;
        return
        [
            new("usertemp", "User temporary files", cardJunk,
            [
                new("ut-1", $@"{Local}\Temp\VSFeedbackIntelliCodeLogs", "Visual Studio logs", 412 * MB, d.AddDays(-12)),
                new("ut-2", $@"{Local}\Temp\msedge_url_fetcher_4120", "Edge installer leftovers", 186 * MB, d.AddDays(-34)),
                new("ut-3", $@"{Local}\Temp\NVIDIA Corporation\NV_Cache", "Driver install files", 742 * MB, d.AddDays(-61)),
                new("ut-4", $@"{Local}\Temp\Zoom\installer", "Zoom setup files", 94 * MB, d.AddDays(-20)),
                new("ut-5", $@"{Local}\Temp\chrome_drag1832_9921", "Temporary drag files", 23 * MB, d.AddDays(-3)),
                new("ut-6", $@"{Local}\Temp\*.tmp (1,284 files)", "Loose temporary files", 318 * MB, d.AddDays(-1)),
            ], IconKey: "folder"),
            new("wintemp", "System temporary files", cardJunk,
            [
                new("wt-1", @"C:\Windows\Temp\MpCmdRun.log", "Defender command log", 12 * MB, d.AddDays(-2)),
                new("wt-2", @"C:\Windows\Temp\*.tmp (402 files)", "Loose temporary files", 288 * MB, d.AddDays(-5)),
            ], IconKey: "windows-folder"),
            new("wu", "Windows Update leftovers", cardJunk,
            [
                new("wu-1", @"C:\Windows\SoftwareDistribution\Download", "Downloaded update files already installed", 2_140 * MB, d.AddDays(-9)),
                new("wu-2", "Component store cleanup", "Superseded components (DISM /StartComponentCleanup)", 1_310 * MB, null),
                new("wu-3", @"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", "Delivery Optimization cache", 860 * MB, d.AddDays(-4)),
            ], Note: "Already installed updates only. Windows Update keeps working.", IconKey: "update"),
            new("caches", "Thumbnail and icon caches", cardJunk,
            [
                new("tc-1", $@"{Local}\Microsoft\Windows\Explorer\thumbcache_*.db", "Rebuilt when needed", 214 * MB, d.AddDays(-1)),
                new("tc-2", $@"{Local}\Microsoft\Windows\Explorer\iconcache_*.db", "Rebuilt when needed", 18 * MB, d.AddDays(-1)),
            ], IconKey: "image"),
            new("logs", "Crash dumps and logs", cardJunk,
            [
                new("lg-1", @"C:\Windows\Minidump\120326-11203-01.dmp", "Crash dump from 3 December", 2_400 * KB, d.AddDays(-4)),
                new("lg-2", @"C:\ProgramData\Microsoft\Windows\WER\ReportArchive", "Windows Error Reporting (36 reports)", 148 * MB, d.AddDays(-14)),
                new("lg-3", @"C:\Windows\Logs\CBS", "Servicing logs", 96 * MB, d.AddDays(-9)),
                new("lg-4", @"C:\Windows\Logs\DISM\dism.log", "Image servicing log", 31 * MB, d.AddDays(-9)),
            ], IconKey: "doc"),
            new("shaders", "Graphics shader caches", cardJunk,
            [
                new("sh-1", $@"{Local}\D3DSCache", "DirectX shader cache", 512 * MB, d.AddDays(-2)),
                new("sh-2", $@"{Local}\NVIDIA\DXCache", "NVIDIA shader cache", 1_020 * MB, d.AddDays(-2)),
            ], Note: "Games rebuild these on next launch; the first few loads may be slower.", IconKey: "gpu"),
            new("edge", "Microsoft Edge", cardBrowsers,
            [
                new("br-1", $@"{Local}\Microsoft\Edge\User Data\Default\Cache", "Cache only. Cookies and passwords stay.", 642 * MB, d.AddHours(-3)),
                new("br-2", $@"{Local}\Microsoft\Edge\User Data\Default\Code Cache", "Script cache", 118 * MB, d.AddHours(-3)),
            ], IconKey: "browser"),
            new("chrome", "Google Chrome", cardBrowsers,
            [
                new("br-3", $@"{Local}\Google\Chrome\User Data\Default\Cache", "Cache only. Cookies and passwords stay.", 1_180 * MB, d.AddHours(-1)),
                new("br-4", $@"{Local}\Google\Chrome\User Data\Default\Service Worker\CacheStorage", "Offline site data cache", 342 * MB, d.AddHours(-1)),
            ], IconKey: "browser"),
            new("firefox", "Mozilla Firefox", cardBrowsers,
            [
                new("br-5", $@"{Local}\Mozilla\Firefox\Profiles\k3x9q2la.default-release\cache2", "Cache only", 286 * MB, d.AddDays(-6)),
            ], IconKey: "browser"),
            new("recycle", "Recycle Bin", cardRecycle,
            [
                new("rb-1", "Recycle Bin on C:", "214 items", 3_870 * MB, d.AddDays(-2)),
                new("rb-2", "Recycle Bin on D:", "12 items", 640 * MB, d.AddDays(-30)),
            ], IconKey: "bin"),
            new("winold", "Previous Windows installation", cardJunk,
            [
                new("wo-1", @"C:\Windows.old", "From the 24H2 → 25H2 upgrade. Removing it means you can't go back.", 18_400 * MB, d.AddDays(-23), Risk.Moderate, Selected: false),
            ], IconKey: "windows-folder"),
        ];
    }

    // ---------- protection ----------

    public static IReadOnlyList<PrivacyItem> PrivacyItems =>
    [
        new("telemetry", "Diagnostic data to minimum", "Send only the required diagnostic data to Microsoft.", Risk.Safe, false, true, "Diagnostics"),
        new("activity", "Activity history", "Stop Windows from keeping a timeline of apps and files you open.", Risk.Safe, false, true, "Diagnostics"),
        new("adid", "Advertising ID", "Stop apps from using an ID to show you personalised ads.", Risk.Safe, true, true, "Ads and suggestions"),
        new("tailored", "Tailored experiences", "No tips and offers based on your diagnostic data.", Risk.Safe, false, true, "Ads and suggestions"),
        new("consumer", "Suggested apps in Start", "Stop Windows from installing promoted apps and games.", Risk.Safe, false, true, "Ads and suggestions"),
        new("bing", "Web results in Start search", "Search only your PC from the Start menu.", Risk.Safe, false, true, "Search"),
        new("recall", "Recall snapshots", "Turn off Recall and delete its saved snapshots.", Risk.Safe, true, true, "Search"),
        new("location", "Location tracking", "Turn off location for Windows and apps.", Risk.Moderate, false, false, "Location"),
        new("copilot", "Copilot in the taskbar", "Remove the Copilot button and its key shortcut.", Risk.Moderate, false, false, "Windows features"),
        new("edge-debloat", "Edge pop-ups and shopping", "Turn off Edge shopping, sidebar suggestions and first-run pages.", Risk.Moderate, false, false, "Browsers"),
        new("ps7", "PowerShell 7 telemetry", "Opt out of PowerShell 7 usage data.", Risk.Safe, false, true, "Diagnostics"),
        new("wpbt", "Firmware-installed software", "Stop the PC's firmware from installing vendor apps.", Risk.Moderate, false, false, "Windows features"),
        new("uac-off", "User Account Control off", "Apps can make admin changes without asking. Any malware can, too.", Risk.Expert, false, false, "Security"),
        new("coreiso-off", "Core Isolation off", "Turns off memory integrity. Some old drivers need this; it weakens protection.", Risk.Expert, false, false, "Security"),
    ];

    // ---------- apps ----------

    public static IReadOnlyList<InstalledApp> InstalledApps
    {
        get
        {
            var d = DemoNow;
            return
            [
                new("app-chrome", "Google Chrome", "Google LLC", "131.0.6778.109", 612 * MB, d.AddHours(-1), AppSource.Win32, "chrome"),
                new("app-vscode", "Visual Studio Code", "Microsoft Corporation", "1.96.0", 398 * MB, d.AddHours(-5), AppSource.Win32, "vscode"),
                new("app-spotify", "Spotify", "Spotify AB", "1.2.52.442", 412 * MB, d.AddDays(-1), AppSource.Store, "spotify"),
                new("app-discord", "Discord", "Discord Inc.", "1.0.9173", 486 * MB, d.AddDays(-2), AppSource.Win32, "discord"),
                new("app-steam", "Steam", "Valve Corporation", "2.10.91.91", 1_240 * MB, d.AddDays(-4), AppSource.Win32, "steam"),
                new("app-zoom", "Zoom Workplace", "Zoom Video Communications", "6.3.0", 302 * MB, d.AddDays(-58), AppSource.Win32, "zoom"),
                new("app-teams", "Microsoft Teams (classic)", "Microsoft Corporation", "1.7.00.13456", 1_020 * MB, d.AddDays(-212), AppSource.Win32, "teams"),
                new("app-vlc", "VLC media player", "VideoLAN", "3.0.21", 168 * MB, d.AddDays(-19), AppSource.Winget, "vlc"),
                new("app-7zip", "7-Zip 24.08 (x64)", "Igor Pavlov", "24.08", 6 * MB, d.AddDays(-7), AppSource.Winget, "zip"),
                new("app-obs", "OBS Studio", "OBS Project", "31.0.0", 452 * MB, d.AddDays(-96), AppSource.Win32, "obs"),
                new("app-gimp", "GIMP 2.10.38", "The GIMP Team", "2.10.38", 412 * MB, d.AddDays(-301), AppSource.Win32, "gimp"),
                new("app-notion", "Notion", "Notion Labs, Inc.", "4.2.0", 356 * MB, d.AddDays(-3), AppSource.Win32, "notion"),
                new("app-acrobat", "Adobe Acrobat Reader", "Adobe Inc.", "24.005.20320", 864 * MB, d.AddDays(-40), AppSource.Win32, "pdf"),
                new("app-epic", "Epic Games Launcher", "Epic Games, Inc.", "17.2.0", 520 * MB, d.AddDays(-187), AppSource.Win32, "games"),
                new("app-nvapp", "NVIDIA App", "NVIDIA Corporation", "11.0.1.163", 730 * MB, d.AddDays(-6), AppSource.Win32, "gpu"),
                new("app-mcafee", "McAfee WebAdvisor", "McAfee, LLC", "4.1.1.858", 88 * MB, null, AppSource.Win32, "shield"),
                new("app-python", "Python 3.12.8 (64-bit)", "Python Software Foundation", "3.12.8", 128 * MB, d.AddDays(-12), AppSource.Winget, "code"),
                new("app-git", "Git", "The Git Development Community", "2.47.1", 342 * MB, d.AddHours(-6), AppSource.Winget, "code"),
            ];
        }
    }

    public static IReadOnlyList<AppLeftover> LeftoversFor(InstalledApp app)
    {
        var name = app.Name.Split(' ')[0];
        return
        [
            new($"{app.Id}-lo-1", "App data", $@"{Roaming}\{name}", app.SizeBytes / 6),
            new($"{app.Id}-lo-2", "Cache", $@"{Local}\{name}\Cache", app.SizeBytes / 9),
            new($"{app.Id}-lo-3", "Registry key", $@"HKEY_CURRENT_USER\Software\{app.Publisher.Split(' ')[0]}\{name}", 4 * KB),
            new($"{app.Id}-lo-4", "Start menu shortcut", $@"{Roaming}\Microsoft\Windows\Start Menu\Programs\{app.Name}.lnk", 2 * KB),
            new($"{app.Id}-lo-5", "Scheduled task", $@"\{name}UpdateTaskMachineUA", 0, Selected: false),
        ];
    }

    public static IReadOnlyList<AppUpdate> Updates =>
    [
        new("Google.Chrome", "Google Chrome", "131.0.6778.86", "131.0.6778.109", 112 * MB, "Google LLC"),
        new("Microsoft.VisualStudioCode", "Visual Studio Code", "1.95.3", "1.96.0", 98 * MB, "Microsoft Corporation"),
        new("Discord.Discord", "Discord", "1.0.9172", "1.0.9173", 94 * MB, "Discord Inc."),
        new("Notion.Notion", "Notion", "4.1.2", "4.2.0", 141 * MB, "Notion Labs, Inc."),
        new("Git.Git", "Git", "2.47.0", "2.47.1", 66 * MB, "The Git Development Community"),
        new("Python.Python.3.12", "Python 3.12", "3.12.7", "3.12.8", 27 * MB, "Python Software Foundation"),
        new("Nvidia.GeForceExperience", "NVIDIA App", "11.0.1.160", "11.0.1.163", 158 * MB, "NVIDIA Corporation"),
    ];

    public static IReadOnlyList<BuiltInApp> BuiltIn =>
    [
        new("bingnews", "News", "Microsoft.BingNews", true, true, "Headlines from Microsoft Start"),
        new("bingweather", "Weather", "Microsoft.BingWeather", true, false, "Forecasts from Microsoft Start"),
        new("clipchamp", "Clipchamp", "Clipchamp.Clipchamp", true, true, "Video editor"),
        new("solitaire", "Solitaire & Casual Games", "Microsoft.MicrosoftSolitaireCollection", true, true, "Card games with ads"),
        new("xboxoverlay", "Xbox Game Bar plugins", "Microsoft.XboxGamingOverlay", true, false, "In-game overlay"),
        new("phonelink", "Phone Link", "Microsoft.YourPhone", true, false, "Connect an Android phone or iPhone"),
        new("getstarted", "Tips", "Microsoft.Getstarted", true, true, "Windows tips"),
        new("feedback", "Feedback Hub", "Microsoft.WindowsFeedbackHub", true, true, "Send feedback to Microsoft"),
        new("people", "People", "Microsoft.People", false, true, "Contacts"),
        new("maps", "Maps", "Microsoft.WindowsMaps", true, true, "Offline maps"),
        new("todo", "Microsoft To Do", "Microsoft.Todos", true, false, "Lists and tasks"),
        new("copilot", "Copilot", "Microsoft.Copilot", true, false, "Chat assistant app"),
        new("officehub", "Microsoft 365 (Office)", "Microsoft.MicrosoftOfficeHub", true, true, "Office launcher"),
        new("skype", "Skype", "Microsoft.SkypeApp", false, true, "Calls and chat"),
    ];

    /// <summary>The App Installer catalogue: the same ids, names, categories and winget ids as the real one
    /// (Spruce.Client InstallCatalog; a Client test keeps them equal), with some apps marked installed. The tour ticks
    /// c-firefox, c-audacity and c-powertoys, so those stay not installed.</summary>
    public static IReadOnlyList<CatalogApp> Catalog
    {
        get
        {
            static string T(string key) => Spruce.Presentation.Infrastructure.L.T(key);
            string tweaking = T("InstallCatTweaking"), gaming = T("InstallCatGaming"), browsers = T("InstallCatBrowsers"),
                media = T("InstallCatMedia"), runtimes = T("InstallCatRuntimes"), dev = T("InstallCatDevelopment");
            return
            [
                new("c-autoruns", "Autoruns", tweaking, T("InstallDescAutoruns"), true, "Microsoft.Sysinternals.Autoruns"),
                new("c-revo", "Revo Uninstaller", tweaking, T("InstallDescRevo"), false, "RevoUninstaller.RevoUninstaller"),
                new("c-nvidia-profile-inspector", "NVIDIA Profile Inspector", tweaking, T("InstallDescNvidiaInspector"), false, "Orbmu2k.nvidiaProfileInspector"),
                new("c-afterburner", "MSI Afterburner", tweaking, T("InstallDescAfterburner"), true, "Guru3D.Afterburner"),
                new("c-rtss", "RivaTuner Statistics Server", tweaking, T("InstallDescRtss"), true, "Guru3D.RTSS"),
                new("c-cpuz", "CPU-Z", tweaking, T("InstallDescCpuz"), true, "CPUID.CPU-Z"),
                new("c-gpuz", "GPU-Z", tweaking, T("InstallDescGpuz"), false, "TechPowerUp.GPU-Z"),
                new("c-hwinfo", "HWiNFO64", tweaking, T("InstallDescHwinfo"), false, "REALiX.HWiNFO"),
                new("c-crystaldiskinfo", "CrystalDiskInfo", tweaking, T("InstallDescCrystalDiskInfo"), false, "CrystalDewWorld.CrystalDiskInfo"),
                new("c-ddu", "Display Driver Uninstaller", tweaking, T("InstallDescDdu"), false, "Wagnardsoft.DisplayDriverUninstaller"),
                new("c-processlasso", "Process Lasso", tweaking, T("InstallDescProcessLasso"), false, "BitSum.ProcessLasso"),
                new("c-parkcontrol", "ParkControl", tweaking, T("InstallDescParkControl"), false, "BitSum.ParkControl"),
                new("c-winaero", "Winaero Tweaker", tweaking, T("InstallDescWinaero"), false, "winaero.tweaker"),
                new("c-powertoys", "PowerToys", tweaking, T("InstallDescPowertoys"), false, "Microsoft.PowerToys"),
                new("c-explorerpatcher", "ExplorerPatcher", tweaking, T("InstallDescExplorerPatcher"), false, "valinet.ExplorerPatcher"),
                new("c-windhawk", "Windhawk", tweaking, T("InstallDescWindhawk"), false, "RamenSoftware.Windhawk"),
                new("c-steam", "Steam", gaming, T("InstallDescSteam"), true, "Valve.Steam"),
                new("c-epic", "Epic Games Launcher", gaming, T("InstallDescEpic"), true, "EpicGames.EpicGamesLauncher"),
                new("c-battlenet", "Battle.net", gaming, T("InstallDescBattlenet"), false, "Blizzard.BattleNet"),
                new("c-eaapp", "EA app", gaming, T("InstallDescEaApp"), false, "ElectronicArts.EADesktop"),
                new("c-ubisoft", "Ubisoft Connect", gaming, T("InstallDescUbisoft"), false, "Ubisoft.Connect"),
                new("c-gog", "GOG Galaxy", gaming, T("InstallDescGog"), false, "GOG.Galaxy"),
                new("c-discord", "Discord", gaming, T("InstallDescDiscord"), true, "Discord.Discord"),
                new("c-obs", "OBS Studio", gaming, T("InstallDescObs"), true, "OBSProject.OBSStudio"),
                new("c-parsec", "Parsec", gaming, T("InstallDescParsec"), false, "Parsec.Parsec"),
                new("c-brave", "Brave", browsers, T("InstallDescBrave"), false, "Brave.Brave"),
                new("c-chrome", "Google Chrome", browsers, T("InstallDescChrome"), true, "Google.Chrome"),
                new("c-firefox", "Firefox", browsers, T("InstallDescFirefox"), false, "Mozilla.Firefox"),
                new("c-zen", "Zen Browser", browsers, T("InstallDescZen"), false, "Zen-Team.Zen-Browser"),
                new("c-vivaldi", "Vivaldi", browsers, T("InstallDescVivaldi"), false, "Vivaldi.Vivaldi"),
                new("c-vlc", "VLC media player", media, T("InstallDescVlc"), true, "VideoLAN.VLC"),
                new("c-7zip", "7-Zip", media, T("InstallDescSevenZip"), true, "7zip.7zip"),
                new("c-nanazip", "NanaZip", media, T("InstallDescNanazip"), false, "M2Team.NanaZip"),
                new("c-everything", "Everything", media, T("InstallDescEverything"), false, "voidtools.Everything"),
                new("c-sharex", "ShareX", media, T("InstallDescSharex"), false, "ShareX.ShareX"),
                new("c-notepadpp", "Notepad++", media, T("InstallDescNotepadpp"), false, "Notepad++.Notepad++"),
                new("c-qbittorrent", "qBittorrent", media, T("InstallDescQbittorrent"), false, "qBittorrent.qBittorrent"),
                new("c-spotify", "Spotify", media, T("InstallDescSpotify"), true, "Spotify.Spotify"),
                new("c-vcredist-x64", "Visual C++ 2015-2022 (x64)", runtimes, T("InstallDescVcredistX64"), true, "Microsoft.VCRedist.2015+.x64"),
                new("c-vcredist-x86", "Visual C++ 2015-2022 (x86)", runtimes, T("InstallDescVcredistX86"), true, "Microsoft.VCRedist.2015+.x86"),
                new("c-directx", "DirectX End-User Runtime", runtimes, T("InstallDescDirectx"), false, "Microsoft.DirectX"),
                new("c-dotnet-desktop-8", ".NET Desktop Runtime 8", runtimes, T("InstallDescDotnet8"), true, "Microsoft.DotNet.DesktopRuntime.8"),
                new("c-dotnet-desktop-9", ".NET Desktop Runtime 9", runtimes, T("InstallDescDotnet9"), false, "Microsoft.DotNet.DesktopRuntime.9"),
                new("c-vscode", "Visual Studio Code", dev, T("InstallDescVscode"), true, "Microsoft.VisualStudioCode"),
                new("c-git", "Git", dev, T("InstallDescGit"), true, "Git.Git"),
                new("c-terminal", "Windows Terminal", dev, T("InstallDescTerminal"), false, "Microsoft.WindowsTerminal"),
                new("c-pwsh", "PowerShell 7", dev, T("InstallDescPwsh"), false, "Microsoft.PowerShell"),
                new("c-node", "Node.js LTS", dev, T("InstallDescNode"), false, "OpenJS.NodeJS.LTS"),
                new("c-python", "Python 3.12", dev, T("InstallDescPython"), true, "Python.Python.3.12"),
                new("c-keepass", "KeePassXC", dev, T("InstallDescKeepass"), false, "KeePassXCTeam.KeePassXC"),
                new("c-sumatra", "SumatraPDF", dev, T("InstallDescSumatra"), false, "SumatraPDF.SumatraPDF"),
                new("c-audacity", "Audacity", dev, T("InstallDescAudacity"), false, "Audacity.Audacity"),
            ];
        }
    }

    public static IReadOnlyList<CatalogPreset> CatalogPresets
    {
        get
        {
            static string T(string key) => Spruce.Presentation.Infrastructure.L.T(key);
            return
            [
                new("essentials", T("InstallPresetEssentials"), T("InstallPresetEssentialsDesc"),
                    ["c-firefox", "c-vlc", "c-7zip", "c-everything", "c-sharex", "c-notepadpp"]),
                new("gaming", T("InstallPresetGaming"), T("InstallPresetGamingDesc"),
                    ["c-steam", "c-discord", "c-vcredist-x64", "c-vcredist-x86", "c-directx", "c-afterburner", "c-rtss"]),
                new("tweaking", T("InstallPresetTweaking"), T("InstallPresetTweakingDesc"),
                    ["c-autoruns", "c-revo", "c-hwinfo", "c-cpuz", "c-gpuz", "c-crystaldiskinfo", "c-powertoys"]),
                new("dev", T("InstallPresetDev"), T("InstallPresetDevDesc"), ["c-vscode", "c-git", "c-terminal", "c-pwsh", "c-node", "c-python", "c-powertoys"]),
            ];
        }
    }

    public static IReadOnlyList<OptionalFeature> Features =>
    [
        new("wsl", "Windows Subsystem for Linux", "Run Linux tools and distributions.", false, true),
        new("sandbox", "Windows Sandbox", "A throwaway desktop for trying unknown apps.", false, true),
        new("hyperv", "Hyper-V", "Run virtual machines. Not available on Home editions.", false, true),
        new("netfx3", ".NET Framework 3.5", "Needed by some older apps and games.", true, false),
        new("media", "Legacy media components", "Windows Media Player and DirectPlay for old games.", false, false),
        new("nfs", "Services for NFS", "Connect to NFS network shares.", false, false),
        new("telnet", "Telnet client", "Old command-line network client.", false, false),
    ];

    // ---------- performance ----------

    public static IReadOnlyList<StartupItem> StartupItems =>
    [
        new("su-teams", "Microsoft Teams (classic)", "Microsoft Corporation", @"HKCU\...\Run", StartupImpact.High, true),
        new("su-steam", "Steam Client Bootstrapper", "Valve Corporation", @"HKCU\...\Run", StartupImpact.High, true),
        new("su-discord", "Discord", "Discord Inc.", @"HKCU\...\Run", StartupImpact.Medium, true),
        new("su-spotify", "Spotify", "Spotify AB", "Startup folder", StartupImpact.Medium, true),
        new("su-epic", "Epic Games Launcher", "Epic Games, Inc.", @"HKCU\...\Run", StartupImpact.High, true),
        new("su-onedrive", "Microsoft OneDrive", "Microsoft Corporation", @"HKCU\...\Run", StartupImpact.Medium, true),
        new("su-nv", "NVIDIA App", "NVIDIA Corporation", "Scheduled task at logon", StartupImpact.Low, true),
        new("su-acrobat", "Adobe Acrobat Update Service", "Adobe Inc.", "Service (automatic)", StartupImpact.Low, true),
        new("su-zoom", "Zoom Workplace", "Zoom Video Communications", @"HKCU\...\Run", StartupImpact.Medium, true),
        new("su-sec", "Windows Security notification icon", "Microsoft Corporation", @"HKLM\...\Run", StartupImpact.Low, true),
        new("su-realtek", "Realtek HD Audio Universal Service", "Realtek Semiconductor", "Service (automatic)", StartupImpact.Low, true),
        new("su-edge", "Microsoft Edge (startup boost)", "Microsoft Corporation", "Scheduled task at logon", StartupImpact.Medium, true),
        new("su-mcafee", "McAfee WebAdvisor", "McAfee, LLC", "Service (automatic)", StartupImpact.Medium, false),
    ];

    public static IReadOnlyList<HeavyConsumer> HeavyConsumers =>
    [
        new(14820, "Google Chrome", 18.4, 2_310 * MB),
        new(9032, "Microsoft Teams (classic)", 6.1, 1_140 * MB),
        new(21044, "Discord", 3.2, 612 * MB),
        new(4412, "Antimalware Service Executable", 2.8, 288 * MB),
        new(17760, "Visual Studio Code", 2.1, 880 * MB),
        new(6620, "Spotify", 1.4, 402 * MB),
    ];

    public static IReadOnlyList<MaintenanceTask> MaintenanceTasks
    {
        get
        {
            var d = DemoNow;
            return
            [
                new("m-ram", "Free up RAM", "Empty the standby memory list.", d.AddDays(-2), Recommended: true),
                new("m-dns", "Flush DNS cache", "Fixes sites that moved but still open the old address.", d.AddDays(-30), Recommended: true),
                new("m-icons", "Rebuild icon cache", "Fixes blank or wrong icons; restarts Explorer.", null),
                new("m-sfc", "Check system files", "Runs sfc /scannow to find and repair damaged Windows files.", d.AddDays(-90), Recommended: true),
                new("m-dism", "Repair the Windows image", "Runs DISM /RestoreHealth.", null),
                new("m-trim", "Optimise drives", "TRIM for SSDs, defragment for hard disks.", d.AddDays(-8)),
                new("m-net", "Reset network stack", "Resets Winsock and TCP/IP. Restart needed.", null, RequiresRestart: true),
                new("m-sound", "Restart sound service", "Fixes sound that stopped working.", null),
                new("m-wu", "Repair Windows Update", "Resets the update components. Use only if updates fail.", null),
                new("m-reg", "Back up the registry", "Saves a copy of the registry now.", d.AddDays(-14), Recommended: true),
                new("m-chk", "Check disk at next restart", "Runs chkdsk on C: when Windows starts.", null, RequiresRestart: true),
            ];
        }
    }

    public static IReadOnlyList<PerformancePreset> Presets =>
    [
        new("gentle", "Gentle", "Small, safe changes: background apps, tips, telemetry minimum.", ["bg-apps", "tips", "telemetry", "consumer"], false),
        new("balanced", "Balanced", "Gentle plus visual effects, Game Mode and power plan tuning.", ["bg-apps", "tips", "telemetry", "consumer", "visual-fx", "game-mode", "power-high", "teredo"], false),
        new("thorough", "Thorough", "Balanced plus search indexer off and service tuning. Restart needed.", ["bg-apps", "tips", "telemetry", "consumer", "visual-fx", "game-mode", "power-ultimate", "teredo", "indexer", "svchost-split", "fso"], true),
    ];

    // ---------- tweaks ----------

    public static IReadOnlyList<TweakInfo> Tweaks =>
    [
        new("tb-center", "Centre taskbar icons", "Put the taskbar buttons in the middle, or on the left as in Windows 10.", "Taskbar", Risk.Safe, true, Source: "ToggleCenterTaskbar"),
        new("tb-search", "Search box on the taskbar", "Show the search box. Off leaves only the Start button.", "Taskbar", Risk.Safe, true),
        new("tb-taskview", "Task View button", "Show the Task View button next to Start.", "Taskbar", Risk.Safe, true),
        new("tb-widgets", "Widgets", "Show the weather and news widgets button.", "Taskbar", Risk.Safe, true, Recommended: false),
        new("tb-endtask", "End task in right-click menu", "Right-click a taskbar app to end it.", "Taskbar", Risk.Safe, false, Recommended: true),
        new("tb-seconds", "Seconds in the clock", "Show seconds in the taskbar clock.", "Taskbar", Risk.Safe, false),
        new("st-recommended", "Recommended section in Start", "Show recently added apps and files in Start.", "Start", Risk.Safe, true, Source: "ToggleStartMenuRecommendations"),
        new("st-recent", "Recent items in Start and Jump Lists", "Show recently opened files.", "Start", Risk.Safe, true),
        new("st-bing", "Web results in search", "Include Bing results when you search from Start.", "Start", Risk.Safe, true, Source: "ToggleBingSearchMenu", Recommended: false),
        new("ex-ext", "Show file name extensions", "Show .exe, .pdf and the rest after every file name.", "File Explorer", Risk.Safe, false, Source: "ToggleExt", Recommended: true),
        new("ex-hidden", "Show hidden files", "Show files and folders that Windows hides.", "File Explorer", Risk.Safe, false, Source: "ToggleHiddenFiles"),
        new("ex-thispc", "Open to This PC", "File Explorer opens to This PC instead of Home.", "File Explorer", Risk.Safe, false),
        new("ex-gallery", "Gallery in the navigation pane", "Show Gallery in File Explorer's left pane.", "File Explorer", Risk.Safe, true, Source: "DblRemoveGallery"),
        new("cm-classic", "Classic right-click menu", "Show the full right-click menu without \"Show more options\".", "Right-click menu", Risk.Moderate, false, RequiresRestart: true, Source: "DblRightClickMenu"),
        new("cm-terminal", "Open in Terminal", "Add Open in Terminal to folder right-click menus.", "Right-click menu", Risk.Safe, true),
        new("lk-dark", "Dark mode", "Use dark mode for Windows and apps.", "Look", Risk.Safe, false, Source: "ToggleDarkMode"),
        new("lk-transparency", "Transparency effects", "Translucent taskbar, Start and windows.", "Look", Risk.Safe, true, Recommended: true),
        new("in-mouseaccel", "Mouse acceleration", "Pointer moves further when you move the mouse fast.", "Input", Risk.Safe, true, Source: "ToggleMouseAcceleration"),
        new("in-sticky", "Sticky Keys shortcut", "Pressing Shift five times turns on Sticky Keys.", "Input", Risk.Safe, true, Source: "ToggleSticky", Recommended: false),
        new("in-numlock", "NumLock on at startup", "Turn NumLock on when Windows starts.", "Input", Risk.Safe, false, Source: "ToggleNumLock"),
        new("wu-drivers", "Drivers through Windows Update", "Let Windows Update install device drivers.", "Windows Update", Risk.Moderate, true),
        new("wu-pause", "Pause updates for 5 weeks", "Delay updates. Security updates resume after.", "Windows Update", Risk.Moderate, false),
        new("nt-tips", "Tips and suggestions", "Show tips and suggestions as notifications.", "Notifications", Risk.Safe, true, Recommended: false),
        new("nt-welcome", "Welcome experience after updates", "Show the \"Let's finish setting up\" screen.", "Notifications", Risk.Safe, true, Recommended: false),
        new("sn-assist", "Snap assist", "Suggest other windows when you snap one.", "Snap", Risk.Safe, true, Recommended: true),
        new("ot-verbose", "Detailed sign-in messages", "Show what Windows is doing during sign-in and shut-down.", "Other", Risk.Safe, false),
        new("ot-utc", "Hardware clock in UTC", "For PCs that also run Linux.", "Other", Risk.Moderate, false, Source: "DblUTC"),
        new("ot-gamebar", "Game Bar", "Win+G overlay for recording and widgets.", "Other", Risk.Safe, true, Source: "DblGameBar"),
        new("ex-uac", "User Account Control", "Ask before apps make admin changes.", "Security", Risk.Expert, true, RequiresRestart: true, Warning: "Turning this off lets any app, including malware, change your PC without asking.", Source: "DblDisableUAC"),
        new("ex-coreiso", "Core Isolation (memory integrity)", "Protects Windows' core from tampering.", "Security", Risk.Expert, true, RequiresRestart: true, Warning: "Turning this off weakens protection against kernel attacks.", Source: "DblCoreIsolation"),
        new("ex-reserved", "Reserved storage", "Space Windows keeps for updates (7–10 GB).", "Security", Risk.Expert, true, Warning: "Without it, large updates can fail on a full disk.", Source: "DblReservedStorage"),
        // The real catalog ids My Tools uses (debloat presets, CPU Parker's power plans and timer fix).
        new("context.classic-menu", "Use the classic right-click menu", "Right-clicking shows the full menu straight away, without “Show more options”.", "Right-click menu", Risk.Safe, false),
        new("taskbar.align-left", "Align taskbar icons to the left", "Moves the Start button and app icons to the left, as in Windows 10.", "Taskbar", Risk.Safe, false),
        new("taskbar.hide-widgets-button", "Hide the Widgets button", "Removes the Widgets button and weather from the taskbar.", "Taskbar", Risk.Safe, false),
        new("taskbar.hide-chat", "Hide the Chat button", "Removes the Microsoft Teams Chat button from the Windows 11 21H2–22H2 taskbar.", "Taskbar", Risk.Safe, true),
        new("taskbar.hide-task-view", "Hide the Task View button", "Removes the Task View button. Win+Tab still opens it.", "Taskbar", Risk.Safe, false),
        new("taskbar.end-task", "Add End task to the taskbar right-click menu", "Right-clicking an app on the taskbar offers End task, which closes it even when it's not responding.", "Taskbar", Risk.Safe, true),
        new("taskbar.search-highlights-off", "Turn off search highlights", "Search stops showing daily illustrations, trending searches and other web content.", "Taskbar", Risk.Safe, false),
        new("start.bing-search-off", "Turn off Bing in Start search", "Start search shows only results from this PC, without Bing web results or cloud content from your accounts.", "Start", Risk.Safe, false),
        new("start.web-suggestions-off", "Turn off web suggestions in the search box", "The Windows search box stops suggesting web searches as you type.", "Start", Risk.Safe, false),
        new("start.more-pins", "Show more pins in Start", "Start shows an extra row of pinned apps and fewer recommendations.", "Start", Risk.Safe, true),
        new("start.tips-recommendations-off", "Hide tips and new-app recommendations in Start", "Start's Recommended section stops suggesting tips, shortcuts and apps to try.", "Start", Risk.Safe, false),
        new("start.account-notifications-off", "Hide account notifications in Start", "Start stops showing reminders about your Microsoft account, such as backup or sign-in prompts.", "Start", Risk.Safe, false),
        new("start.personalized-sites-off", "Hide website recommendations in Start", "Start's Recommended section stops suggesting websites from your browsing history. Set by policy for your account.", "Start", Risk.Safe, true),
        new("privacy.suggested-content", "Turn off suggestions and auto-installed apps", "Stops Windows from showing suggested apps in Start and Settings, tips, lock screen fun facts, and from quietly installing promoted apps for your account.", "Privacy", Risk.Safe, false),
        new("privacy.consumer-features", "Stop automatic installs of promoted apps", "Windows stops installing games and third-party apps from the Store for new accounts and pinning their links to Start.", "Privacy", Risk.Safe, false),
        new("privacy.advertising-id", "Turn off the advertising ID", "Stops apps from using a per-user advertising ID to show you personalised ads.", "Privacy", Risk.Safe, true),
        new("privacy.setup-reminders", "Turn off “finish setting up your device” reminders", "Stops the full-screen page that asks you to set up Microsoft services after updates.", "Privacy", Risk.Safe, false),
        new("privacy.settings-suggestions-off", "Turn off suggested content in Settings", "Settings stops showing suggested apps, features and Microsoft offers on its pages. This is the same switch as Privacy & security > General > Show me suggested content in the Settings app.", "Privacy", Risk.Safe, false),
        new("privacy.settings-online-tips-off", "Turn off online tips in Settings", "Settings stops downloading tips and help content from Microsoft.", "Privacy", Risk.Safe, false),
        new("privacy.lock-screen-tips-off", "Turn off tips and facts on the lock screen", "The lock screen keeps its picture but stops showing fun facts, tips and links on top of it.", "Privacy", Risk.Safe, false),
        new("privacy.spotlight-off", "Turn off Windows Spotlight", "Turns off Spotlight pictures, facts and suggestions on the lock screen and desktop. Enterprise and Education only.", "Privacy", Risk.Safe, true),
        new("power.ultimate-performance", "Add and use the Ultimate Performance power plan", "Adds Microsoft's Ultimate Performance plan (once: running it again reuses the same plan) and switches to it. Uses more power. Undo switches to Balanced.", "Power", Risk.Moderate, false),
        new("power.bitsum-highest-performance", "Use the Bitsum Highest Performance power plan", "Switches to the “Bitsum Highest Performance” plan that Bitsum's ParkControl installs. Skipped on PCs without that plan; Clean My Windows doesn't add it. Uses more power. Undo switches back to the plan you used before (Balanced if that plan has since been deleted).", "Power", Risk.Moderate, false),
        new("gaming.platform-clock-default", "Let Windows choose the system timer", "Removes a forced “use platform clock” boot setting (bcdedit useplatformclock, often added by old guides to force HPET), so Windows picks its timer itself as it does by default. Does nothing when the setting isn't there. Undo puts the setting back as it was.", "Gaming", Risk.Expert, false, Warning: "Changes a boot setting. If BitLocker is on, keep your recovery key at hand: a PC may ask for it after a boot setting changes."),
        // Performance toggles the Tweaks page lists too (brief 2: MMCSS, the four services). The Expert ones (the forced
        // platform clock, SystemResponsiveness 0) are left out of the demo list: the demo keeps its four Expert rows.
        new("performance.multimedia-responsiveness", "Reserve less processor time for background tasks during media", "While music, video or a game registered with the Multimedia Class Scheduler plays, Windows keeps 10% of the processor for background tasks instead of 20%.", "Optimization", Risk.Moderate, false, RequiresRestart: true),
        new("services.sysmain-off", "Turn off SysMain (Superfetch)", "SysMain preloads the apps you use most into memory. That memory is cache Windows hands to any program that needs it, so turning SysMain off doesn't give apps more memory. What changes: less background disk reading while the PC is idle, and slower first launches of your apps, most noticeably on PCs with a hard disk instead of an SSD.", "Services", Risk.Moderate, false),
        new("services.diagtrack-off", "Turn off Connected User Experiences and Telemetry (DiagTrack)", "Stops and disables the service that sends diagnostic data to Microsoft. Only the service: the diagnostic data policy stays as it is (Protection › Privacy has “Turn off telemetry”, which also turns this service off).", "Services", Risk.Safe, false),
        new("services.fax-off", "Turn off the Fax service", "Only needed to send or receive faxes through a fax modem on this PC.", "Services", Risk.Safe, false),
        new("services.print-spooler-off", "Turn off printing (Print Spooler)", "Saves a little memory on a PC that never prints. You can't print, use Microsoft Print to PDF or add printers until you turn this off, and it takes effect after a restart.", "Services", Risk.Moderate, false, RequiresRestart: true),
    ];

    // ---------- clutter ----------

    public static IReadOnlyList<ReviewCategory> ClutterCategories(ClutterTab tab)
    {
        var d = DemoNow;
        return tab switch
        {
            ClutterTab.LargeOld =>
            [
                new("lo-video", "Videos", "large",
                [
                    new("lo-1", "Wedding_full_4K.mp4", $@"{Home}\Videos\2023", 14_200 * MB, d.AddDays(-540), Selected: false),
                    new("lo-2", "OBS 2025-06-11 21-04-33.mkv", $@"{Home}\Videos", 6_840 * MB, d.AddDays(-179), Selected: false),
                    new("lo-3", "Screen Recording 2025-02-03.mp4", $@"{Home}\Videos\Captures", 2_110 * MB, d.AddDays(-307), Selected: false),
                ]),
                new("lo-disk", "Disk images and archives", "large",
                [
                    new("lo-4", "Win11_25H2_EnglishInternational_x64.iso", $@"{Home}\Downloads", 7_180 * MB, d.AddDays(-75), Selected: false),
                    new("lo-5", "ubuntu-24.04.1-desktop-amd64.iso", $@"{Home}\Downloads", 6_100 * MB, d.AddDays(-401), Selected: false),
                    new("lo-6", "Photos_backup_2022.zip", $@"{Home}\Documents\Backups", 9_400 * MB, d.AddDays(-702), Selected: false),
                ]),
                new("lo-other", "Other", "large",
                [
                    new("lo-7", "Cyberpunk2077_Setup_part2.bin", @"D:\Installers", 4_300 * MB, d.AddDays(-388), Selected: false),
                    new("lo-8", "pagefile_old.sys.bak", @"D:\", 1_600 * MB, d.AddDays(-620), Selected: false),
                ]),
            ],
            ClutterTab.Duplicates =>
            [
                new("du-1", "IMG_4021.HEIC (3 copies)", "duplicates",
                [
                    new("du-1a", "IMG_4021.HEIC", $@"{Home}\Pictures\iCloud Photos", 3_400 * KB, d.AddDays(-120), Selected: false),
                    new("du-1b", "IMG_4021 (1).HEIC", $@"{Home}\Downloads", 3_400 * KB, d.AddDays(-118)),
                    new("du-1c", "IMG_4021 - Copy.HEIC", $@"{Home}\Desktop", 3_400 * KB, d.AddDays(-90)),
                ]),
                new("du-2", "Invoice_2025_11.pdf (2 copies)", "duplicates",
                [
                    new("du-2a", "Invoice_2025_11.pdf", $@"{Home}\Documents\Taxes", 412 * KB, d.AddDays(-30), Selected: false),
                    new("du-2b", "Invoice_2025_11 (1).pdf", $@"{Home}\Downloads", 412 * KB, d.AddDays(-30)),
                ]),
                new("du-3", "Project_Final_v3.pptx (2 copies)", "duplicates",
                [
                    new("du-3a", "Project_Final_v3.pptx", $@"{Home}\OneDrive\Work", 48 * MB, d.AddDays(-64), Selected: false),
                    new("du-3b", "Project_Final_v3.pptx", $@"{Home}\Desktop\old", 48 * MB, d.AddDays(-64)),
                ]),
                new("du-4", "setup_vlc-3.0.21-win64.exe (2 copies)", "duplicates",
                [
                    new("du-4a", "vlc-3.0.21-win64.exe", $@"{Home}\Downloads", 44 * MB, d.AddDays(-19), Selected: false),
                    new("du-4b", "vlc-3.0.21-win64 (1).exe", $@"{Home}\Downloads", 44 * MB, d.AddDays(-19)),
                ]),
            ],
            ClutterTab.SimilarPhotos =>
            [
                new("sp-1", "Beach, 14 June (5 shots)", "photos",
                [
                    new("sp-1a", "IMG_3310.JPG", "Sharpest: suggested to keep", 4_200 * KB, d.AddDays(-176), Selected: false, IconKey: "photo:3310"),
                    new("sp-1b", "IMG_3311.JPG", $@"{Home}\Pictures\2025\June", 4_100 * KB, d.AddDays(-176), IconKey: "photo:3311"),
                    new("sp-1c", "IMG_3312.JPG", $@"{Home}\Pictures\2025\June", 4_300 * KB, d.AddDays(-176), IconKey: "photo:3312"),
                    new("sp-1d", "IMG_3313.JPG", $@"{Home}\Pictures\2025\June", 4_000 * KB, d.AddDays(-176), IconKey: "photo:3313"),
                    new("sp-1e", "IMG_3314.JPG", $@"{Home}\Pictures\2025\June", 4_250 * KB, d.AddDays(-176), IconKey: "photo:3314"),
                ]),
                new("sp-2", "Mountains, 2 Sept (3 shots)", "photos",
                [
                    new("sp-2a", "DSC_0912.JPG", "Sharpest: suggested to keep", 7_800 * KB, d.AddDays(-96), Selected: false, IconKey: "photo:912"),
                    new("sp-2b", "DSC_0913.JPG", $@"{Home}\Pictures\2025\Hiking", 7_600 * KB, d.AddDays(-96), IconKey: "photo:913"),
                    new("sp-2c", "DSC_0914.JPG", $@"{Home}\Pictures\2025\Hiking", 7_700 * KB, d.AddDays(-96), IconKey: "photo:914"),
                ]),
            ],
            _ =>
            [
                new("dl-inst", "Installers for apps you already have", "downloads",
                [
                    new("dl-1", "ChromeSetup.exe", $@"{Home}\Downloads", 1_300 * KB, d.AddDays(-240)),
                    new("dl-2", "VSCodeUserSetup-x64-1.95.3.exe", $@"{Home}\Downloads", 98 * MB, d.AddDays(-25)),
                    new("dl-3", "SteamSetup.exe", $@"{Home}\Downloads", 2_300 * KB, d.AddDays(-410)),
                    new("dl-4", "DiscordSetup.exe", $@"{Home}\Downloads", 112 * MB, d.AddDays(-150)),
                    new("dl-5", "ZoomInstallerFull.exe", $@"{Home}\Downloads", 88 * MB, d.AddDays(-58)),
                ]),
                new("dl-arch", "Archives already extracted", "downloads",
                [
                    new("dl-6", "fonts-pack-2025.zip", $@"{Home}\Downloads", 240 * MB, d.AddDays(-122)),
                    new("dl-7", "project-assets.7z", $@"{Home}\Downloads", 1_420 * MB, d.AddDays(-201)),
                ]),
                new("dl-old", "Older than 90 days", "downloads",
                [
                    new("dl-8", "Bank_statement_2024_Q3.pdf", $@"{Home}\Downloads", 380 * KB, d.AddDays(-430), Selected: false),
                    new("dl-9", "flight-confirmation-LHR.pdf", $@"{Home}\Downloads", 210 * KB, d.AddDays(-160), Selected: false),
                    new("dl-10", "driver_audio_realtek_6.0.9600.1.zip", $@"{Home}\Downloads", 486 * MB, d.AddDays(-512)),
                ]),
            ],
        };
    }

    // ---------- space lens ----------

    public static SpaceNode SpaceTree(string root)
    {
        static SpaceNode F(string name, string path, params SpaceNode[] kids) => new(name, path, kids.Sum(k => k.SizeBytes), true, kids);
        static SpaceNode L(string name, string path, long size) => SpaceNode.File(name, path, size);
        var r = root.TrimEnd('\\');
        var u = $@"{r}\Users\{User}";
        return F(root, root,
            F("Users", $@"{r}\Users",
                F(User, u,
                    F("AppData", $@"{u}\AppData",
                        F("Local", $@"{u}\AppData\Local",
                            L("Google", $@"{u}\AppData\Local\Google", 6_200 * MB),
                            L("Microsoft", $@"{u}\AppData\Local\Microsoft", 9_800 * MB),
                            L("Temp", $@"{u}\AppData\Local\Temp", 2_100 * MB),
                            L("NVIDIA", $@"{u}\AppData\Local\NVIDIA", 1_300 * MB),
                            L("Packages", $@"{u}\AppData\Local\Packages", 4_400 * MB)),
                        F("Roaming", $@"{u}\AppData\Roaming",
                            L("Spotify", $@"{u}\AppData\Roaming\Spotify", 3_200 * MB),
                            L("discord", $@"{u}\AppData\Roaming\discord", 1_100 * MB),
                            L("Code", $@"{u}\AppData\Roaming\Code", 900 * MB))),
                    F("Videos", $@"{u}\Videos",
                        L("2023", $@"{u}\Videos\2023", 31_000 * MB),
                        L("Captures", $@"{u}\Videos\Captures", 8_900 * MB),
                        L("OBS 2025-06-11 21-04-33.mkv", $@"{u}\Videos\OBS 2025-06-11 21-04-33.mkv", 6_840 * MB)),
                    F("Pictures", $@"{u}\Pictures",
                        L("iCloud Photos", $@"{u}\Pictures\iCloud Photos", 42_000 * MB),
                        L("2025", $@"{u}\Pictures\2025", 12_600 * MB),
                        L("Screenshots", $@"{u}\Pictures\Screenshots", 1_800 * MB)),
                    F("Downloads", $@"{u}\Downloads",
                        L("Win11_25H2_EnglishInternational_x64.iso", $@"{u}\Downloads\Win11_25H2_EnglishInternational_x64.iso", 7_180 * MB),
                        L("ubuntu-24.04.1-desktop-amd64.iso", $@"{u}\Downloads\ubuntu-24.04.1-desktop-amd64.iso", 6_100 * MB),
                        L("project-assets.7z", $@"{u}\Downloads\project-assets.7z", 1_420 * MB),
                        L("Other files (412)", $@"{u}\Downloads\*", 3_900 * MB)),
                    F("Documents", $@"{u}\Documents",
                        L("Backups", $@"{u}\Documents\Backups", 9_400 * MB),
                        L("Work", $@"{u}\Documents\Work", 4_100 * MB),
                        L("Taxes", $@"{u}\Documents\Taxes", 600 * MB))),
                L("Public", $@"{r}\Users\Public", 1_200 * MB)),
            F("Program Files", $@"{r}\Program Files",
                L("NVIDIA Corporation", $@"{r}\Program Files\NVIDIA Corporation", 3_100 * MB),
                L("Microsoft Office", $@"{r}\Program Files\Microsoft Office", 4_800 * MB),
                L("Adobe", $@"{r}\Program Files\Adobe", 2_300 * MB),
                L("Other apps (64)", $@"{r}\Program Files\*", 11_200 * MB)),
            F("Program Files (x86)", $@"{r}\Program Files (x86)",
                L("Steam", $@"{r}\Program Files (x86)\Steam", 148_000 * MB),
                L("Epic Games", $@"{r}\Program Files (x86)\Epic Games", 62_000 * MB),
                L("Other apps (31)", $@"{r}\Program Files (x86)\*", 5_400 * MB)),
            F("Windows", $@"{r}\Windows",
                L("WinSxS", $@"{r}\Windows\WinSxS", 9_800 * MB),
                L("System32", $@"{r}\Windows\System32", 6_400 * MB),
                L("SoftwareDistribution", $@"{r}\Windows\SoftwareDistribution", 2_140 * MB),
                L("Installer", $@"{r}\Windows\Installer", 3_600 * MB),
                L("Other", $@"{r}\Windows\*", 5_100 * MB)),
            L("Windows.old", $@"{r}\Windows.old", 18_400 * MB),
            L("pagefile.sys", $@"{r}\pagefile.sys", 16_000 * MB),
            L("hiberfil.sys", $@"{r}\hiberfil.sys", 12_800 * MB));
    }

    /// <summary>Fixed "now" for relative dates in demo lists: the real clock, so "3 days ago" reads right.</summary>
    public static DateTimeOffset DemoNow => DateTimeOffset.Now;
}
