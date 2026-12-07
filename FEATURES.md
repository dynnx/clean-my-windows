# Clean My Windows — features by module

Source tags:
- **[V]** taken from Windows11-Optimizer-Debloater. MIT, so the data can be reused. The vukilis id is given in backticks.
- **[W]** covered by Winhance (idea only). We write our own from Microsoft's docs because of its PolyForm Shield licence.
- **[M]** a CleanMyMac feature with no equivalent in either tool, built from scratch.

Risk: **S** = Safe (in Smart Care and presets), **M** = Moderate (opt-in), **E** = Expert (hidden until Expert mode is on, red warning).

Full lists: `references/windows11-optimizer-debloater/INVENTORY.md` (135 items) and `references/winhance/INVENTORY.md` (539 setting ids).

---

## 1. Smart Care [M]

- One Scan runs, in parallel: the Cleanup junk scan, the Defender status + quick check, Performance (startup items, background apps, pending maintenance), Applications (updates waiting via winget), and the size of Clutter.
- The results show one card per module, each with its own "Review".
- Run applies only **S** items, plus anything the user ticked in Review.
- **Scheduled Smart Care:** weekly or monthly, as a notification ("4.1 GB can be cleaned"). It never runs a clean on its own unless the user turned that on.

## 2. Cleanup

| Item | Source | Risk |
|---|---|---|
| User and system temp folders | [V] `DblDeleteTempFiles` | S |
| Recycle Bin | [V] `DblRecycleBin` | S (shown, ticked) |
| Windows Update leftovers (component store cleanup, `DISM /StartComponentCleanup`) | [V] `DblDiskCleanup` | S |
| Old Windows install (`Windows.old`), upgrade logs, `$WINDOWS.~BT` | [V] `DblDiskCleanup` | M |
| Delivery Optimization cache | [V] related `DblDisableDeliveryOptimization` | S |
| Thumbnail and icon caches | [W] | S |
| Crash dumps, Windows Error Reporting queue, CBS/DISM logs | [M] | S |
| DirectX / GPU shader caches (NVIDIA, AMD, Intel, D3DSCache) | [M] | S |
| Browser caches: Edge, Chrome, Brave, Firefox, Opera (caches only; never cookies or passwords) | [M] | S |
| App caches: Teams, Discord, Spotify, Steam download cache, npm/pip/NuGet caches | [M] | M |
| Storage Sense settings (turn on, frequency, Downloads age) | [W] `gaming-storage-sense*` · [V] `DblStorage` | S |
| Reserved Storage off (frees 7–10 GB) | [V] `DblReservedStorage` | E |
| Hibernation file off (frees GBs; desktops only) | [V] `DblHiber` | M |

## 3. Protection

**Malware (Microsoft Defender):** status (on/off, definitions date), Quick or Full scan, threats found + remove/quarantine, and an "Update definitions" button. [M]

**Privacy** (each item ticks and undoes on its own):

| Item | Source | Risk |
|---|---|---|
| Telemetry and diagnostic data to minimum | [V] `DblTelemetry` · [W] privacy | S |
| Activity history | [V] `DblAH` | S |
| Location tracking | [V] `DblLocTrack` | M |
| Advertising ID, tailored experiences, tips & suggestions | [W] `privacy-advertising-id`, `privacy-ads-promotional-master` | S |
| Silent app installs / consumer features (games auto-installed in Start) | [V] `DblConsumerFeatures` · [W] `privacy-silent-installed-apps` | S |
| Recall off | [V] `DblRecallOff` · [W] | S |
| Copilot off | [V] `DblToggleCopilot` · [W] `taskbar-copilot` | M |
| Windows AI packages removed | [V] `DblWindowsAI` | E |
| Bing results in Start search | [V] `ToggleBingSearchMenu` · [W] `start-disable-bing-search-results` | S |
| Edge debloat (telemetry, pop-ups, shopping) | [V] `DblDebloatEdge` | M |
| Brave debloat (Rewards, Leo, Wallet, VPN) | [V] `DblDebloatBrave` | M |
| PowerShell 7 telemetry | [V] `DblPS7Telemetry` | S |
| Device companion app auto-download | [V] `DblDeviceMetadata` | S |
| Firmware-installed software (WPBT) | [V] `DblWPBT` | M |
| Razer / Logitech auto-installers | [V] `DblRazer`, `DblLogitech` | M |
| Adobe telemetry hosts block | [V] `DblAdobeNetworkBlock` | M |
| Browser traces: history, cookies, form data, per browser | [M] | M (never ticked by default) |
| App permissions review (camera, mic, location by app) | [M] | — (view + links) |
| Security items: UAC off, Core Isolation off, BitLocker off | [V] `DblDisableUAC`, `DblCoreIsolation`, `DblDisableBitLocker` | E |

## 4. Performance

**Optimization**
- Startup items: Run keys, Startup folder, scheduled tasks at logon, services set to auto. Each has a toggle, a publisher and a measured startup impact. [M] [W] `gaming-performance-autostart-delay`
- Background apps off [V] `DblBackgroundApps`
- Heavy consumers: live list of the apps using the most CPU/RAM, with "Quit". [M]
- Power plan: Balanced / High / **Ultimate Performance** [V] `UltimatePerformance` · [W] power plan picker; laptop hibernate default [V] `DblLaptopHibernation`; power throttling [V] `DblPower` (M)
- Visual effects for best performance [V] `DblDisplay` (M)
- Gaming: Game Mode, GPU scheduling, fullscreen optimizations [V] `DblFullscreenOptimizations` · [W] gaming 122 items (we keep the 20 with documented effect)
- Network: Teredo [V] `DblDisableTeredo`, prefer IPv4 [V] `DblIPv46` (M), IPv6 off [V] `DblIPv6` (E)
- Search indexer off [V] `DblSearchIndexer` (M), svchost split [V] `DblSvcHostSplit` (M)

**Maintenance** (each a "Run" row, as in CleanMyMac)
- Free up RAM (empty standby list) [M]
- Flush DNS cache [M]
- Reset network stack [V] `FixesNetwork`
- Restart sound service [V] `FixesSound`
- Rebuild icon cache, restart Explorer [W] context-menu ideas
- System file check (`sfc /scannow`) and image repair (`DISM /RestoreHealth`) [W]
- Optimise drives (TRIM SSD / defrag HDD) [M]
- Repair Windows Update (reset components) [V] updates
- Registry backup now + daily registry backup [V] `RegistryBackup`, `FeatureRegBackup`
- Run disk check on next restart (`chkdsk`) [W]

**Presets** (the vukilis Fast/Mega/Ultra, renamed and with the **E** items removed)
- **Gentle** = vukilis `fastPresetButton` minus E items
- **Balanced** = `megaPresetButton` minus E items
- **Thorough** = `ultraPresetButton` minus E items; restart prompt after

## 5. Applications

| Tool | What it does | Source |
|---|---|---|
| **Uninstaller** | Every Win32 app, Store app and winget package in one list, with size, last used and publisher. Removes the app, then offers the leftovers (AppData folders, registry keys, shortcuts, services, tasks) | [M] · [W] |
| **Built-in apps** | Remove Windows apps, preset list from vukilis (32 apps: Bing News/Weather, Clipchamp, Solitaire, Xbox overlays, Phone Link, Copilot…) with a "Reinstall" for each | [V] `msAppxDebloat.json` · [W] |
| **OneDrive** | Uninstall and unlink, keeping the user's files | [V] `DblOneDrive` (M) |
| **Updater** | `winget upgrade` list with version from→to and "Update all" | [M] · [W] |
| **Install** | Catalogue by category (browsers, media, dev, gaming, utilities…) with presets Lite / Developer / Gaming | [V] `appPreset.json`, `applications.json` · [W] |
| **Windows features** | WSL, Sandbox, Hyper-V, .NET 3.5, legacy media, NFS | [V] `feature.json` · [W] optional features |
| **Extensions** | Browser extensions per browser, with enable/remove | [M] |

## 6. My Clutter [M]

- Large & old files (over 100 MB / not opened in 1 year), grouped by kind
- Duplicates: size → partial hash → full hash (xxHash3), and "keep newest / keep in Pictures"
- Similar photos: perceptual hash (dHash), grouped, best shot suggested by sharpness
- Downloads: installers already installed, old archives, and anything older than 90 days
- Everything is moved to the Recycle Bin, never deleted outright

## 7. Space Lens [M]

- A sunburst of the selected drive. Click a ring to zoom in, see the size beside each ring, and select items to review → remove
- Elevated runs read the NTFS master file table (very fast). Non-elevated runs walk the folders

## 8. Tweaks [W] [V]

Grouped like Windows Settings. Each switch reads its real current state on open.

- **Taskbar:** alignment [V] `ToggleCenterTaskbar`, search box, Task View, widgets, End Task, clock seconds [W] taskbar 31 items
- **Start:** recommendations [V] `ToggleStartMenuRecommendations`, recent items, Bing results, layout [W] start 20 items
- **Explorer:** file extensions [V] `ToggleExt`, hidden files [V] `ToggleHiddenFiles`, remove Home/Gallery [V] `DblRemoveHome`, `DblRemoveGallery`, open to This PC, folder auto-discovery [V] `DblExplorerAutoDiscovery` [W] explorer 83 items
- **Right-click menu:** classic menu [V] `DblRightClickMenu`, add Take ownership / Restart Explorer / Open in Terminal [W] context menu 26 items
- **Look:** dark mode [V] `ToggleDarkMode`, accent colour, transparency [W] theme
- **Input:** mouse acceleration [V] `ToggleMouseAcceleration`, Sticky Keys [V] `ToggleSticky`, NumLock at startup [V] `ToggleNumLock`
- **Windows Update:** pause up to 5 weeks, security-only, drivers off [V] updates · [W] updates 12 items
- **Notifications & sound:** tips, welcome experience, startup sound [W] notifications 17 + sound 7; Windows sounds off [V] `DblWindowsSound`
- **Snap:** assist, flyout, bar, suggestions [V] `ToggleSnap*`
- **Other:** verbose logon, detailed BSoD, UTC time for dual boot [V] `DblUTC`, classic Alt+Tab [V] `DblClassicAltTab`, Game Bar [V] `DblGameBar`
- **Shortcuts to Windows tools:** Control Panel, Device Manager, Disk Management, Event Viewer… [V] `configuration.json` Panel* (20)

## 9. Menu (tray) [M]

CPU, memory, disk, network and battery tiles; free RAM; a Smart Care shortcut; a notice when the Recycle Bin is over 5 GB or the disk is over 90% full; Defender status.

## 10. Recommendations [M]

Fixed rules, shown as up to five cards on Smart Care's results. Examples:
- Downloads over 10 GB → My Clutter
- Over 10 startup items → Performance
- Defender definitions older than 3 days → Protection
- Disk under 10% free → Space Lens
- Restart pending for updates → a banner

## 11. Profiles (export / import)

Save the ticked items as a `.spruce` file (JSON), import on another PC, apply. vukilis has the same idea (`-Config config.json`), and so does Winhance (config files).

## Not included (and why)

| Item | Reason |
|---|---|
| Windows/Office activation (vukilis `ActivateWindows`, MAS) | Piracy |
| Modern cursors (vukilis `DblModernCursorDark/Light`) | Third-party art, licence unclear |
| Autounattend builder, WIMUtil ISO builder (Winhance) | A different product. Possible later as "Spruce Setup", written from scratch |
| Registry "cleaners" | No measurable benefit, and real risk of breaking things |
| RAM "boosters" that run in the background | They make things slower. Free RAM is a one-off manual button only |
