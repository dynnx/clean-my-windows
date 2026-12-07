# Windows11-Optimizer-Debloater — feature inventory

Source: https://github.com/vukilis/Windows11-Optimizer-Debloater at ff54975 (MIT, © 2023 Vuk Lekić). Config JSON copied beside this file under the MIT license; keep `LICENSE` with any reuse.

Column **Plan** says where the item lands in Clean My Windows (see ../../FEATURES.md). `—` = left out, with the reason.


## Tweaks (93) — `tweaks.json`

| Id | Name | What it does | Plan |
|---|---|---|---|
| `DblSystemRestore` | System Restore Point | Creating system restore point before applying tweaks. | Built in: automatic before every run |
| `DblDisableBitLocker` | Disable BitLocker | Disables BitLocker encryption on the system drive. | Expert only, red warning |
| `DblDisableDeliveryOptimization` | Disable Delivery Optimization | Stops Windows from using your bandwidth to upload updates to other PCs on the internet or local network. |  |
| `DblTelemetry` | Disable Telemetry | Disables Windows telemetry and data collection services. |  |
| `DblAH` | Disable Activity History | This erases recent docs, clipboard, and run history. |  |
| `DblExplorerAutoDiscovery` | Disable Explorer Auto Folder Discovery | Windows Explorer automatically tries to guess the type of the folder based on its contents, slowing down the browsing experience. |  |
| `DblPowershell7` | PowerShell 5 -> PowerShell 7 | This will edit the config file of the Windows Terminal replacing PowerShell 5 with PowerShell 7 and installing PS7 if necessary |  |
| `DblRecallOff` | Disable Recall | Turn Recall off |  |
| `DblIntelMM` | Disable Intel MM (vPro LMS) | Disables Intel Management Engine (ME) vPro LMS service, removes driver packages, and deletes LMS executable files. |  |
| `DblRazer` | Disable Razer Software Auto-Install | Blocks ALL Razer Software installations. The hardware works fine without any software. |  |
| `DblLogitech` | Disable Logitech Download Assistant Auto-Install | Blocks the Logi Download Assistant that Windows Update keeps reinstalling with Logitech device drivers. Logitech hardware keeps working without it. |  |
| `DblWarningForUnsignedRdp` | Disable RDP Unsigned File Warnings | Disables warnings shown when launching unsigned RDP files introduced with the latest Windows 10 and 11 updates. |  |
| `DblWindowsAI` | Disable & Remove WindowsAI | Removes and disables all AI features/packages. |  |
| `DblLaptopHibernation` | Set Hibernation as default (laptops) | Most modern laptops have connected standby enabled which drains the battery, this sets hibernation as default which will not drain the battery. |  |
| `DblStoreSearch` | Disable Microsoft Store Recommended | Will not display recommended Microsoft Store apps when searching for apps in the Start menu. |  |
| `DblDebloatEdge` | Debloat Microsoft Edge | Disables various telemetry options, popups, and other annoyances in Edge. |  |
| `DblDeleteTempFiles` | Delete Temporary Files | Deletes temporary files from the system. |  |
| `DblRecycleBin` | Empty Recycle Bin | Deletes all files in the Recycle Bin. |  |
| `DblDiskCleanup` | Run Disk Cleanup | Runs Disk Cleanup on Drive C: and removes old Windows Updates. |  |
| `DblLocTrack` | Disable Location Tracking | Disables location tracking... :( |  |
| `DblStorage` | Disable Storage Sense | Storage Sense deletes temp files automatically. |  |
| `DblHiber` | Disable Hibernation | Hibernation is really meant for laptops as it saves what's in memory before turning the pc off. It really should never be used, but some people are… |  |
| `DblAutoAdjustVolume` | Disable Auto Adjust Volume | Disables the automatic adjustment of volume levels for applications. |  |
| `DblSearchIndexer` | Disable Windows Search Indexer | Disables the Windows Search Indexer, which can improve performance but may slow down file searches. |  |
| `DblDeviceMetadata` | Prevent Device Companion Apps | Stops Windows from downloading device metadata and companion apps from the internet when you plug in a device (e.g. ads when you plug in a monitor). |  |
| `DblWPBT` | Disable Windows Platform Binary Table (WPBT) | Stops Windows from running programs that your PC vendor stores in the firmware (WPBT) at boot, such as anti-theft software, drivers or software ins… |  |
| `DblPS7Telemetry` | Disable PowerShell 7 Telemetry | Disables telemetry in PowerShell 7, which can help protect your privacy. |  |
| `DblConsumerFeatures` | Disable ConsumerFeatures | Windows 10 will not automatically install any games, third-party apps, or application links from the Windows Store for the signed-in user. Some def… |  |
| `DblAdobeNetworkBlock` | Adobe Network Block | Reduce user interruptions by selectively blocking connections to Adobe's activation and telemetry servers. Credit: Ruddernation-Designs. |  |
| `DblDisableTeredo` | Disable Teredo | Teredo network tunneling is a ipv6 feature that can cause additional latency, but may cause problems with some games |  |
| `DblIPv46` | Prefer IPv4 over IPv6 | To set the IPv4 preference can have latency and security benefits on private networks where IPv6 is not configured. |  |
| `DblIPv6` | Disable IPv6 | Disables IPv6 protocol on the system. |  |
| `DblRightClickMenu` | Classic Right-Click Menu | Great Windows 11 tweak to bring back good context menus when right clicking things in explorer. |  |
| `DblUTC` | Time UTC (Dual Boot) | Essential for computers that are dual booting. Fixes the time sync with Linux Systems. |  |
| `DblToggleCopilot` | Disable Microsoft Copilot | Disables MS Copilot AI built into Windows since 23H2. |  |
| `DblRemoveCortana` | Remove Cortana (deprecated) | Cortana, as a standalone app and in certain Microsoft products, has been retired in late 2023. While Cortana is still present in Windows 10 and old… |  |
| `DblBackgroundApps` | Disable Background Apps | Disables all Microsoft Store apps from running in the background, which has to be done individually since Win11 |  |
| `DblRemoveHome` | Remove Home from Explorer | Removes the Home from Explorer and sets This PC as default |  |
| `DblRemoveGallery` | Remove Gallery from Explorer | Removes the Gallery  from Explorer and sets This PC as default |  |
| `DblFullscreenOptimizations` | Disable Fullscreen Optimizations | Disables FSO in all applications. NOTE: This will disable Color Management in Exclusive Fullscreen |  |
| `DblDebloatBrave` | Debloat Brave Browser | Disables Brave Rewards, Leo AI, Crypto Wallet, VPN, News, Talk and Tor windows, and turns off Brave's usage statistics and telemetry. |  |
| `DblReservedStorage` | Disable Reserved Storage | Disables Windows Reserved Storage (7-10 GB held for updates and temporary files). Recommended only on small drives. Re-enable it before major Windo… |  |
| `DblSvcHostSplit` | Disable svchost.exe Splitting | Disables service-host splitting to reduce the number of svchost.exe processes and modestly lower memory overhead. Recommended for low-performance s… |  |
| `DblOneDrive` | Remove OneDrive | Denies permission to remove OneDrive user files, then uses its own uninstaller to remove it and restores the original permission afterward. |  |
| `DblPower` | Disable Power Throttling | This is mainly for Laptops, It disables Power Throttling and will use more battery. |  |
| `DblDisplay` | Visual Effects - Set to Best Performance | Turns off animations, fades and shadows, like 'Adjust for best performance' in Performance Options, but keeps smooth screen fonts and thumbnails. A… |  |
| `DblDisableUAC` | Disable UAC | Disables User Account Control (UAC) prompts | Expert only, red warning |
| `DblCoreIsolation` | Disable Core Isolation | Core Isolation is a security feature that uses virtualization to protect critical processes from malware. Disabling it may reduce security but can … | Expert only, red warning |
| `DblDisableNotifications` | Disable System Tray Notifications and Calendar | Disables all Notifications INCLUDING Calendar |  |
| `DblClassicAltTab` | Classic Alt+Tab | Reverts Alt+Tab to the classic behavior: it shows only open windows, without Microsoft Edge tabs. |  |
| `DblGameBar` | Disable Game Bar | Disables the Game Bar, which is used for capturing gameplay and broadcasting. |  |
| `DblWindowsSound` | Disable Windows Sounds | Disables all system sounds in Windows. |  |
| `DblPersonalize` | Personalization Settings | Hide search icon, show transparency effects, color adjustments, lock screen adjustments and turn off the display to 20min.. |  |
| `DblModernCursorDark` | Modern Cursor Dark | Amazing modern dark cursor concept by jepriCreations. | — third-party cursor art, licence unclear |
| `DblModernCursorLight` | Modern Cursor Light | Amazing modern light cursor concept by jepriCreations. | — third-party cursor art, licence unclear |
| `UltimatePerformance` | Ultimate Performance Plan | Add and Activate Ultimate Performance Profile |  |
| `DblRestartPC` | Restart Computer | Restarting the computer is recommended after applying tweaks to ensure they take effect. | Built in: restart prompt after a run |
| `ToggleBingSearchMenu` | Bing Search in Start Menu | Disables Bing search results in the Start Menu. |  |
| `ToggleDarkMode` | Dark Theme For Windows | Enables dark mode for Windows, changing the system theme to dark. |  |
| `ToggleNumLock` | NumLock on Startup | Enables Num Lock to be on by default when starting Windows. |  |
| `ToggleExt` | Show File Extensions | Enables file extensions to be visible in File Explorer. |  |
| `ToggleMouseAcceleration` | Mouse Acceleration | Disables mouse acceleration for a more consistent pointer movement. |  |
| `ToggleHiddenFiles` | Show Hidden Files | Enables the visibility of hidden files and folders in File Explorer. |  |
| `ToggleSearch` | Search Button in Taskbar | If Enebled Search Button will be on the taskbar. |  |
| `ToggleSnapWindow` | Snap Assist Window | If enabled you can align windows by dragging them. / Relogin Required |  |
| `ToggleSnapFlyout` | Snap Assist Flyout | If enabled then Snap preview is disabled when maximize button is hovered. |  |
| `ToggleSnapBar` | Snap Assist Bar | If enabled then Snap Assist Bar is shown when dragging a window to the top of the screen. |  |
| `ToggleSnapSuggestion` | Snap Assist Suggestion | If enabled then you will get suggestions to snap other applications in the left over spaces. |  |
| `ToggleVerboseLogon` | Verbose Logon Messages | Enables detailed logon messages during the startup process. |  |
| `ToggleSticky` | Sticky Keys | Disables Sticky Keys feature in Windows. |  |
| `ToggleEndTask` | Enable End Task | Enables option to end task when right clicking a program in the taskbar |  |
| `ToggleCenterTaskbar` | Center Taskbar Items | Centers the taskbar items in the taskbar. |  |
| `ToggleDetailedBSoD` | Enabled Detailed BSoD | If Enabled then you will see a detailed Blue Screen of Death (BSOD) with more information. |  |
| `TogglePasswordReveal` | Password Reveal Button | Enables the password reveal button on login screens. |  |
| `ToggleTaskbarWidgets` | Widgets Button in Taskbar | If Enabled then Widgets Button in Taskbar will be shown. |  |
| `ToggleStartMenuRecommendations` | Recommendations in Start Menu | If disabled then you will not see recommendations in the Start Menu. / Enables 'iseducationenvironment' / Relogin Required. / WARNING: This will al… |  |
| `ToggleHideSettingsHome` | Settings Home Page | Removes the Home page in the Windows Settings app. |  |
| `ComboMultiplaneOverlay` | Multiplane Overlay | Multiplane Overlay (MPO) composes multiple image layers, which can sometimes cause issues with graphics cards. Your choice applies as soon as you p… |  |
| `ToggleNewOutlook` | New Outlook | If disabled it removes the toggle for new Outlook, disables the new Outlook migration and makes sure the Outlook Application actually uses the old … |  |
| `ToggleTaskView` | Task View Button in Taskbar | If Enabled then Task View Button in Taskbar will be shown. |  |
| `ToggleS0Sleep` | S0 Sleep Network Connectivity | Toggles network connectivity during S0 Sleep which is low power idle in modern laptops. |  |
| `ToggleS3Sleep` | S3 Sleep | Toggles between Modern Standby and S3 sleep. |  |
| `ToggleCrossDeviceResume` | Cross-Device Resume | This tweak controls the Resume function in Windows 11 24H2 and later, which allows you to resume an activity from a mobile device and vice-versa. |  |
| `ToggleClipboardHistory` | Disable Clipboard History | The clipboard is used to copy data between applications. Windows can store the history of the last contents of the clipboard. To rule out potential… |  |
| `ToggleLoginBlur` | Logon Screen Acrylic Blur | Toggles the acrylic blur effect on login screen background. |  |
| `ToggleScrollbars` | Scrollbars Always Visible | If enabled, scrollbars will always be visible. If disabled, Windows will automatically hide scrollbars when not in use. |  |
| `ToggleBatteryPercentage` | System Tray Battery Percentage | Shows numeric battery percentage next to the battery icon in the system tray. |  |
| `ToggleLongPaths` | Enable Long Paths | Lets apps that support it use file paths longer than 260 characters. File Explorer and older apps still keep the 260-character limit. |  |
| `ToggleGameMode` | Game Mode | Turns Game Mode on or off. Game Mode optimizes system resources for gaming. Windows turns it on by default. |  |
| `ToggleLockScreen` | Disable Lock Screen | Skips the lock screen entirely and goes directly to the sign-in screen on boot and wake. |  |
| `DblServicesSmart` | Services - Smart Startup | Sets some services to Manual startup and adjusts the SvcHostSplitThresholdInKB registry value to better match system memory, which can significantl… |  |
| `DblServicesManual` | Services - Set to Manual | Sets services to Manual startup to reduce automatic background processes and improve system performance. |  |
| `DblServicesDefault` | Services - Default | Restores services to their Windows factory default startup types. |  |

## Windows features (12) — `feature.json`

| Id | Name | What it does | Plan |
|---|---|---|---|
| `FeaturesDotnet` | All .Net Framework (2,3,4) | .NET and .NET Framework is a developer platform made up of tools, programming languages, and libraries for building many different types of applica… |  |
| `FeaturesHyperv` | HyperV Virtualization | Hyper-V is a hardware virtualization product developed by Microsoft that allows users to create and manage virtual machines. |  |
| `FeaturesLegacymedia` | Legacy Media (WMP, DirectPlay) | Enables legacy programs from previous versions of windows |  |
| `FeatureWsl` | Windows Subsystem for Linux | Windows Subsystem for Linux is an optional feature of Windows that allows Linux programs to run natively on Windows without the need for a separate… |  |
| `FeatureSandbox` | Windows Sandbox | Windows Sandbox is a lightweight virtual machine that provides a temporary desktop environment to safely run applications and programs in isolation. |  |
| `FeatureNfs` | NFS - Network File System | Network File System (NFS) is a mechanism for storing files on a network. |  |
| `FeatureEnableSearchSuggestions` | Enable Search Box Web Suggestions | Enables web suggestions when searching using Windows Search. |  |
| `FeatureDisableSearchSuggestions` | Disable Search Box Web Suggestions | Disables web suggestions when searching using Windows Search. |  |
| `FeatureRegBackup` | Enable Daily Registry Backup 12:30am | Enables daily registry backup, previously disabled by Microsoft in Windows 10 1803. |  |
| `FeatureEnableLegacyRecovery` | Enable Legacy F8 Boot Recovery | Enables Advanced Boot Options screen that lets you start Windows in advanced troubleshooting modes. |  |
| `FeatureDisableLegacyRecovery` | Disable Legacy F8 Boot Recovery | Disables Advanced Boot Options screen that lets you start Windows in advanced troubleshooting modes. |  |
| `FeatureInstall` | Install Features | Installs selected Windows Features. A reboot is required after installation. |  |

## Config / fixes / panels (30) — `configuration.json`

| Id | Name | What it does | Plan |
|---|---|---|---|
| `PanelControl` | Control Panel | Open Windows Control Panel. |  |
| `PanelPnF` | Programs-Features | Open Programs and Features to uninstall or modify apps. |  |
| `PanelNetwork` | Network Connections | Manage network adapters and connections. |  |
| `PanelPower` | Power Plan | Open Power Options to manage power plans. |  |
| `PanelRegion` | Region | Open Region settings. |  |
| `PanelSound` | Sound Settings | Open Sound settings. |  |
| `PanelSystem` | System Properties | Open System Properties window. |  |
| `PanelUser` | User Accounts | Manage user accounts. |  |
| `PanelWindowsFirewall` | Windows Firewall | Open Windows Firewall settings. |  |
| `PanelTimedate` | Time and Date | Open Date & Time settings. |  |
| `PanelDeviceManager` | Device Manager | Open Device Manager. |  |
| `PanelExplorerOption` | File Explorer Options | Open File Explorer Options. |  |
| `PanelRegedit` | Registry Editor | Open Windows Registry Editor (regedit). |  |
| `PanelScheduler` | Task Scheduler | Open Task Scheduler. |  |
| `PanelResourceMonitor` | Resource Monitor | Open Resource Monitor. |  |
| `PanelSysConf` | System Configuration | Open System Configuration (msconfig). |  |
| `PanelEvent` | Event Viewer | Open Event Viewer. |  |
| `PanelSysInfo` | System Info | Open System Information window. |  |
| `PanelDiskManagement` | Disk Management | Open Disk Management utility. |  |
| `PanelComputer` | Computer Management | Open Computer Management console. |  |
| `ShortcutApp` | Create Win11Deb Shortcut | Creates a desktop shortcut to launch Win11Deb as administrator. | — their own shortcut |
| `FixesNetwork` | Reset Network | Resets various network configurations. |  |
| `FixesSound` | Reset Sound | Resets sound service. |  |
| `RegistryBackup` | Create Registry Backup | Recommended to backup registry before tweaking. |  |
| `PanelAutologin` | Set Up Autologin | Set up automatic login for a specific user account. |  |
| `WingetConfig` | Set Winget Settings | Set progress bar to rainbow, default langauge to english, default install location for portable packages to [C:/Users/winget/Packages, C:/Program F… |  |
| `FixesADB` | Set ADB Environment | Sets ADB environment variables for easier use of ADB commands. |  |
| `VsCodeMenu` | Add VSCode Context Menu | Adds 'Open with VS Code' to right-click menu for files and folders. |  |
| `VsCodeMenuRemove` | Remove VSCode Context Menu | Removes 'Open with VS Code' from right-click menu |  |
| `ActivateWindows` | Run Microsoft Activation Scripts (MAS) | A Windows and Office activator using HWID / Ohook / KMS38 / Online KMS activation methods, with a focus on open-source code and fewer antivirus det… | — piracy tool (MAS); never shipped |

## Presets — `preset.json`

- **fastPresetButton** (14 tweaks): `DblDisableDeliveryOptimization`, `DblTelemetry`, `DblAH`, `DblExplorerAutoDiscovery`, `DblRecallOff`, `DblDeleteTempFiles`, `DblRecycleBin`, `DblDiskCleanup`, `DblLocTrack`, `DblAutoAdjustVolume`, `DblWPBT`, `DblConsumerFeatures`, `DblClassicAltTab`, `DblServicesManual`
- **megaPresetButton** (25 tweaks): `DblDisableDeliveryOptimization`, `DblTelemetry`, `DblAH`, `DblExplorerAutoDiscovery`, `DblPowershell7`, `DblRecallOff`, `DblDeleteTempFiles`, `DblRecycleBin`, `DblDiskCleanup`, `DblLocTrack`, `DblHiber`, `DblAutoAdjustVolume`, `DblWPBT`, `DblPS7Telemetry`, `DblConsumerFeatures`, `DblRightClickMenu`, `DblRemoveHome`, `DblRemoveGallery`, `DblOneDrive`, `DblDisplay`, `DblDisableUAC`, `DblClassicAltTab`, `DblWindowsSound`, `DblModernCursorLight`, `DblServicesManual`
- **ultraPresetButton** (37 tweaks): `DblDisableDeliveryOptimization`, `DblTelemetry`, `DblAH`, `DblExplorerAutoDiscovery`, `DblPowershell7`, `DblRecallOff`, `DblWarningForUnsignedRdp`, `DblStoreSearch`, `DblDebloatEdge`, `DblDeleteTempFiles`, `DblRecycleBin`, `DblDiskCleanup`, `DblLocTrack`, `DblHiber`, `DblAutoAdjustVolume`, `DblSearchIndexer`, `DblDeviceMetadata`, `DblWPBT`, `DblPS7Telemetry`, `DblConsumerFeatures`, `DblDisableTeredo`, `DblIPv6`, `DblRightClickMenu`, `DblUTC`, `DblToggleCopilot`, `DblRemoveHome`, `DblRemoveGallery`, `DblDebloatBrave`, `DblOneDrive`, `DblDisplay`, `DblDisableUAC`, `DblDisableNotifications`, `DblClassicAltTab`, `DblGameBar`, `DblWindowsSound`, `DblModernCursorLight`, `DblServicesManual`

## Store apps it removes (32) — `msAppxDebloat.json`

- `Clipchamp.Clipchamp`
- `Microsoft.BingNews`
- `Microsoft.BingSearch`
- `Microsoft.BingWeather`
- `Microsoft.Copilot`
- `Microsoft.GamingApp`
- `Microsoft.GetHelp`
- `Microsoft.MicrosoftOfficeHub`
- `Microsoft.MicrosoftSolitaireCollection`
- `Microsoft.MicrosoftStickyNotes`
- `Microsoft.OutlookForWindows`
- `Microsoft.Paint`
- `Microsoft.PowerAutomateDesktop`
- `Microsoft.ScreenSketch`
- `Microsoft.Todos`
- `Microsoft.Windows.Photos`
- `Microsoft.WindowsAlarms`
- `Microsoft.WindowsCalculator`
- `Microsoft.WindowsCamera`
- `Microsoft.WindowsFeedbackHub`
- `Microsoft.WindowsNotepad`
- `Microsoft.WindowsSoundRecorder`
- `Microsoft.WindowsTerminal`
- `Microsoft.Xbox.TCUI`
- `Microsoft.XboxGamingOverlay`
- `Microsoft.XboxIdentityProvider`
- `Microsoft.XboxSpeechToTextOverlay`
- `Microsoft.YourPhone`
- `Microsoft.ZuneMusic`
- `MicrosoftCorporationII.QuickAssist`
- `MicrosoftWindows.Client.WebExperience`
- `MicrosoftWindows.CrossDevice`

## App install presets — `appPreset.json`

- **litePresetButton** (26 apps)
- **devPresetButton** (43 apps)
- **gamingPresetButton** (27 apps)

Install catalog: `applications.json` upstream (283 apps, winget/choco ids) — not copied; we install by winget id directly.

