/* Spruce prototype v2: Tweaks (screens-c lane)
   No scan. A settings-style page inside the module colour: group sub-nav on the left,
   rows of switches on the right, a Suggested card, Expert mode, search across groups and a
   pending-changes bar with Undo all / Apply. Tweak names follow the vukilis catalogue
   (MIT) and FEATURES.md section 8. All demo data. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* ------------------------------------------------------------ catalogue
   [id, group, title, description, risk, currentlyOn, recommendedOn, needs]
   needs: 'explorer' (Explorer restarts) | 'signout' | 'restart' | '' */
const T = [
  // Taskbar
  ['ToggleCenterTaskbar', 'taskbar', 'Center taskbar items', 'Keep app icons in the middle. Turn off to line them up on the left like Windows 10.', 'safe', 1, 1, 'explorer'],
  ['ToggleSearch', 'taskbar', 'Search button on the taskbar', 'Show the search icon next to Start. Win+S opens search either way.', 'safe', 1, 0, 'explorer'],
  ['ToggleTaskView', 'taskbar', 'Task View button', 'Show the virtual desktops button. Win+Tab still works when hidden.', 'safe', 1, 0, 'explorer'],
  ['ToggleTaskbarWidgets', 'taskbar', 'Widgets button', 'Show the weather and news board in the corner of the taskbar.', 'safe', 1, 0, 'explorer'],
  ['ToggleEndTask', 'taskbar', 'End task in the taskbar menu', 'Right-click an app on the taskbar to close it, even when it stops responding.', 'safe', 0, 1, ''],
  ['TbSeconds', 'taskbar', 'Show seconds in the clock', 'Add seconds to the taskbar clock. Uses a little more power on laptops.', 'safe', 0, 0, 'explorer'],
  ['ToggleBatteryPercentage', 'taskbar', 'Battery percentage in the tray', 'Show the number next to the battery icon, not only the bar.', 'safe', 0, 1, 'explorer'],
  ['TbCombine', 'taskbar', 'Never combine taskbar buttons', 'Show one labelled button per window instead of grouping them by app.', 'safe', 0, 0, 'explorer'],
  ['TbBadges', 'taskbar', 'Badges on taskbar apps', 'Show unread counts on app icons, such as new mail.', 'safe', 1, 1, ''],
  ['TbFlash', 'taskbar', 'Flashing taskbar apps', 'Let apps flash their taskbar button to get your attention.', 'safe', 1, 1, ''],
  ['TbAllDisplays', 'taskbar', 'Taskbar on all displays', 'Show the taskbar on every monitor, not only the main one.', 'safe', 1, 1, 'explorer'],
  ['TbCopilotKey', 'taskbar', 'Copilot button', 'Show the Copilot button on the taskbar.', 'safe', 1, 0, 'explorer'],
  // Start
  ['ToggleStartMenuRecommendations', 'start', 'Recommendations in Start', 'Show the "Recommended" section with files and suggested apps.', 'moderate', 1, 0, 'signout'],
  ['StartRecentApps', 'start', 'Recently added apps', 'List apps you installed recently at the top of All apps.', 'safe', 1, 0, ''],
  ['StartMostUsed', 'start', 'Most used apps', 'Show the apps you open most in Start.', 'safe', 0, 0, ''],
  ['StartRecentFiles', 'start', 'Recent files in Start and jump lists', 'Show files you opened recently in Start, jump lists and File Explorer.', 'safe', 1, 1, ''],
  ['ToggleBingSearchMenu', 'start', 'Bing results in Start search', 'Search the web from Start. Turn off to search only this PC.', 'safe', 1, 0, 'explorer'],
  ['DblStoreSearch', 'start', 'Store suggestions in search', 'Show Microsoft Store apps you have not installed when you search.', 'safe', 1, 0, ''],
  ['StartAccountNotes', 'start', 'Account notifications in Start', 'Show reminders about your Microsoft account in the Start menu.', 'safe', 1, 0, ''],
  ['StartMorePins', 'start', 'More pins layout', 'Give pinned apps more room and make Recommended smaller.', 'safe', 0, 1, ''],
  ['FeatureDisableSearchSuggestions', 'start', 'Web suggestions in the search box', 'Suggest web searches as you type in Windows Search.', 'safe', 1, 0, 'explorer'],
  ['StartPhoneLink', 'start', 'Phone companion in Start', 'Show the side panel for your phone next to Start.', 'safe', 1, 0, ''],
  // Explorer
  ['ToggleExt', 'explorer', 'Show file extensions', 'See .exe, .pdf, .jpg at the end of file names. Helps spot fake files.', 'safe', 0, 1, 'explorer'],
  ['ToggleHiddenFiles', 'explorer', 'Show hidden files', 'Show hidden files and folders, such as AppData.', 'safe', 0, 1, 'explorer'],
  ['ExpProtected', 'explorer', 'Show protected system files', 'Show files Windows hides to keep them safe. Easy to delete the wrong thing.', 'moderate', 0, 0, 'explorer'],
  ['DblRemoveHome', 'explorer', 'Home in the navigation pane', 'Show Home at the top of File Explorer. Turn off to open to This PC.', 'safe', 1, 0, 'explorer'],
  ['DblRemoveGallery', 'explorer', 'Gallery in the navigation pane', 'Show the Gallery photo view in File Explorer.', 'safe', 1, 0, 'explorer'],
  ['ExpThisPC', 'explorer', 'Open File Explorer to This PC', 'Start in This PC with your drives, not Home.', 'safe', 0, 1, ''],
  ['DblExplorerAutoDiscovery', 'explorer', 'Folder type auto discovery', 'Explorer guesses each folder\'s type from its files, which makes big folders slow to open.', 'safe', 1, 0, 'explorer'],
  ['ExpCompact', 'explorer', 'Compact view', 'Tighter spacing between files and folders.', 'safe', 0, 1, ''],
  ['ExpFullPath', 'explorer', 'Full path in the title bar', 'Show C:\\Users\\Alex\\Documents instead of only "Documents".', 'safe', 0, 1, 'explorer'],
  ['ExpSyncAds', 'explorer', 'Sync provider notifications', 'OneDrive and Microsoft 365 offers inside File Explorer.', 'safe', 1, 0, 'explorer'],
  ['ExpCheckboxes', 'explorer', 'Item check boxes', 'Show a check box on each file for selecting with the mouse.', 'safe', 0, 0, ''],
  ['ToggleLongPaths', 'explorer', 'Long paths', 'Let apps that support it use paths longer than 260 characters.', 'moderate', 0, 0, 'restart'],
  ['ExpQuickRecent', 'explorer', 'Recent files in Quick access', 'Show files you opened recently under Quick access.', 'safe', 1, 1, ''],
  // Right-click menu
  ['DblRightClickMenu', 'context', 'Classic right-click menu', 'Bring back the full menu so you never need "Show more options".', 'safe', 0, 1, 'explorer'],
  ['CtxTakeOwn', 'context', 'Add "Take ownership"', 'Take control of a file or folder that says access is denied.', 'moderate', 0, 0, ''],
  ['CtxRestartExplorer', 'context', 'Add "Restart Explorer" to the desktop menu', 'Restart the taskbar and File Explorer when they stop responding.', 'safe', 0, 1, ''],
  ['CtxTerminalAdmin', 'context', 'Add "Open in Terminal (Admin)"', 'Open an elevated Terminal in the folder you right-clicked.', 'safe', 0, 0, ''],
  ['VsCodeMenu', 'context', 'Add "Open with Code"', 'Open files and folders in Visual Studio Code from the menu.', 'safe', 0, 0, ''],
  ['CtxShare', 'context', '"Share" in the menu', 'Show the Windows share sheet entry in the file menu.', 'safe', 1, 0, 'explorer'],
  ['CtxClipchamp', 'context', '"Edit with Clipchamp" in the menu', 'Show the video editor entry on media files.', 'safe', 1, 0, 'explorer'],
  ['CtxFavorites', 'context', '"Add to Favorites" in the menu', 'Show the pin-to-Favorites entry on files.', 'safe', 1, 0, 'explorer'],
  ['CtxCopyPath', 'context', '"Copy as path" in the main menu', 'Copy the full path of a file without holding Shift.', 'safe', 1, 1, ''],
  // Look
  ['ToggleDarkMode', 'look', 'Dark mode', 'Use the dark theme for Windows and for apps that follow it.', 'safe', 0, 0, ''],
  ['LookTransparency', 'look', 'Transparency effects', 'See-through Start, taskbar and window backgrounds.', 'safe', 1, 1, ''],
  ['LookAccentBars', 'look', 'Accent colour on title bars', 'Paint window title bars and borders in your accent colour.', 'safe', 0, 0, ''],
  ['ToggleLoginBlur', 'look', 'Blur on the sign-in screen', 'Blur the background picture behind the password box.', 'safe', 1, 1, ''],
  ['ToggleScrollbars', 'look', 'Scroll bars always visible', 'Keep scroll bars on screen instead of hiding them when idle.', 'safe', 0, 0, ''],
  ['LookAnimations', 'look', 'Animation effects', 'Animate windows and menus as they open and close.', 'safe', 1, 1, ''],
  ['DblDisplay', 'look', 'Visual effects for best performance', 'Turn off fades and shadows, keep smooth fonts and thumbnails.', 'moderate', 0, 0, 'signout'],
  ['DblPersonalize', 'look', 'Screen off after 20 minutes', 'Turn the display off after 20 minutes idle when plugged in.', 'safe', 0, 0, ''],
  // Input
  ['ToggleMouseAcceleration', 'input', 'Enhance pointer precision', 'Mouse acceleration. Turn off for the same movement at any speed, as gamers prefer.', 'safe', 1, 0, ''],
  ['ToggleSticky', 'input', 'Sticky Keys shortcut', 'Press Shift five times to turn on Sticky Keys.', 'safe', 1, 0, ''],
  ['InFilterKeys', 'input', 'Filter Keys shortcut', 'Hold right Shift for 8 seconds to turn on Filter Keys.', 'safe', 1, 0, ''],
  ['ToggleNumLock', 'input', 'Num Lock on at startup', 'Turn Num Lock on when Windows starts.', 'safe', 0, 1, 'restart'],
  ['ToggleClipboardHistory', 'input', 'Clipboard history', 'Keep the last 25 things you copied. Win+V opens it.', 'safe', 1, 1, ''],
  ['InTypingInsights', 'input', 'Typing insights', 'Collect statistics about your typing for the Settings app.', 'safe', 1, 0, ''],
  ['InTextSuggest', 'input', 'Text suggestions on the hardware keyboard', 'Suggest words as you type.', 'safe', 0, 0, ''],
  // Windows Update
  ['WuPause', 'update', 'Pause updates for 5 weeks', 'Hold off updates for up to 35 days. Security updates resume afterwards.', 'moderate', 0, 0, ''],
  ['WuEarly', 'update', 'Get the latest updates as soon as they are ready', 'Receive optional feature updates before the general rollout.', 'safe', 1, 0, ''],
  ['WuDrivers', 'update', 'Driver updates from Windows Update', 'Let Windows replace drivers. Turn off if a vendor driver keeps being swapped.', 'moderate', 1, 1, ''],
  ['DblDisableDeliveryOptimization', 'update', 'Share updates with other PCs', 'Delivery Optimization uploads updates to PCs on the internet or your network.', 'safe', 1, 0, ''],
  ['WuDefer', 'update', 'Delay feature updates by a year', 'Stay on the current Windows version for 365 days. Security updates still install.', 'moderate', 0, 0, ''],
  ['WuRestartNotify', 'update', 'Tell me before a restart', 'Show a notice when an update needs a restart.', 'safe', 0, 1, ''],
  ['WuMetered', 'update', 'Download updates over metered connections', 'Use mobile data for updates. Can cost money.', 'safe', 0, 0, ''],
  ['WuActiveHours', 'update', 'Set active hours automatically', 'Learn when you use the PC and avoid restarting then.', 'safe', 1, 1, ''],
  // Notifications & sound
  ['NoTips', 'notify', 'Tips and suggestions', 'Suggestions about using Windows, shown as notifications.', 'safe', 1, 0, ''],
  ['NoWelcome', 'notify', 'Windows welcome experience', 'The full-screen "what\'s new" after updates.', 'safe', 1, 0, ''],
  ['NoFinishSetup', 'notify', 'Suggest ways to finish setting up', 'Reminders to set up OneDrive, Microsoft 365 and Phone Link.', 'safe', 1, 0, ''],
  ['DblDisableNotifications', 'notify', 'Notifications and calendar flyout', 'All app notifications and the calendar under the clock.', 'moderate', 1, 1, 'signout'],
  ['NoDndAuto', 'notify', 'Do not disturb while gaming', 'Silence notifications while a game runs full screen.', 'safe', 0, 1, ''],
  ['NoStartupSound', 'notify', 'Startup sound', 'Play the Windows sound when the PC starts.', 'safe', 1, 1, ''],
  ['DblWindowsSound', 'notify', 'Windows sounds', 'Sounds for errors, notifications and device changes.', 'safe', 1, 1, ''],
  ['DblAutoAdjustVolume', 'notify', 'Lower other sounds during calls', 'Windows turns other apps down by 80% while you are on a call.', 'safe', 1, 0, ''],
  // Snap
  ['ToggleSnapWindow', 'snap', 'Snap windows', 'Drag a window to an edge or corner to fill that part of the screen.', 'safe', 1, 1, 'signout'],
  ['ToggleSnapFlyout', 'snap', 'Snap layouts on the maximize button', 'Hover the maximize button to pick a layout.', 'safe', 1, 1, ''],
  ['ToggleSnapBar', 'snap', 'Snap bar at the top of the screen', 'Drag a window to the top to see layouts.', 'safe', 1, 1, ''],
  ['ToggleSnapSuggestion', 'snap', 'Show what I can snap next', 'After snapping one window, suggest others for the space left.', 'safe', 1, 1, ''],
  ['SnapGroups', 'snap', 'Snap groups on the taskbar', 'Hover an app to return to the group it was snapped in.', 'safe', 1, 1, ''],
  ['SnapDragMax', 'snap', 'Drag to the top to maximize', 'Maximize a window by dragging its title bar to the top edge.', 'safe', 1, 1, ''],
  // Privacy
  ['DblAH', 'privacy', 'Activity history', 'Keep a history of apps, files and sites you used on this PC.', 'safe', 1, 0, ''],
  ['PrivAdId', 'privacy', 'Advertising ID', 'Let apps show ads based on your use of other apps.', 'safe', 1, 0, ''],
  ['PrivTailored', 'privacy', 'Tailored experiences', 'Use diagnostic data to personalise tips and offers.', 'safe', 1, 0, ''],
  ['DblTelemetry', 'privacy', 'Optional diagnostic data', 'Send optional usage data to Microsoft. Required data is always sent.', 'safe', 1, 0, ''],
  ['DblLocTrack', 'privacy', 'Location services', 'Let Windows and apps use your location. Maps and weather need it.', 'moderate', 1, 1, ''],
  ['DblRecallOff', 'privacy', 'Recall snapshots', 'Save a snapshot of your screen every few seconds on Copilot+ PCs.', 'safe', 0, 0, ''],
  ['DblToggleCopilot', 'privacy', 'Copilot', 'The Copilot app and its keyboard shortcut.', 'moderate', 1, 0, 'signout'],
  ['PrivSpeech', 'privacy', 'Online speech recognition', 'Send your voice to Microsoft for dictation.', 'safe', 0, 0, ''],
  ['ToggleCrossDeviceResume', 'privacy', 'Cross-device resume', 'Continue on this PC what you started on your phone.', 'safe', 1, 0, ''],
  ['DblConsumerFeatures', 'privacy', 'Suggested apps installed for you', 'Windows installs games and app links in Start without asking.', 'safe', 1, 0, ''],
  ['DblDeviceMetadata', 'privacy', 'Device companion apps', 'Download helper apps when you plug in a device, such as a monitor.', 'safe', 1, 0, ''],
  ['DblWindowsAI', 'privacy', 'Remove Windows AI packages', 'Uninstall Recall, Click to Do and AI components. Comes back only by reinstalling them.', 'expert', 0, 0, 'restart'],
  // Performance
  ['ToggleGameMode', 'perf', 'Game Mode', 'Give games priority and pause updates while you play.', 'safe', 1, 1, ''],
  ['PerfHags', 'perf', 'Hardware-accelerated GPU scheduling', 'The graphics card manages its own memory. Lower latency on recent GPUs.', 'moderate', 0, 1, 'restart'],
  ['DblFullscreenOptimizations', 'perf', 'Fullscreen optimizations', 'Windows layers itself over full-screen games. Turning off disables colour management there.', 'moderate', 1, 1, ''],
  ['DblPower', 'perf', 'Power throttling', 'Slow down background apps to save battery.', 'moderate', 1, 1, 'restart'],
  ['DblSearchIndexer', 'perf', 'Search indexing', 'Index files for fast search. Turning off makes search slower.', 'moderate', 1, 1, ''],
  ['DblBackgroundApps', 'perf', 'Store apps run in the background', 'Let Store apps keep running when closed.', 'safe', 1, 0, ''],
  ['PerfStartupDelay', 'perf', 'Startup delay for apps', 'Windows waits about 10 seconds before starting your startup apps.', 'safe', 1, 0, ''],
  ['DblSvcHostSplit', 'perf', 'Split services into separate processes', 'One svchost.exe per service. Turning off saves memory on PCs under 8 GB.', 'moderate', 1, 1, 'restart'],
  ['UltimatePerformance', 'perf', 'Ultimate Performance power plan', 'Never slow the processor down. Uses more power, even on desktops.', 'moderate', 0, 0, ''],
  ['DblHiber', 'perf', 'Hibernation', 'Keeps hiberfil.sys (13 GB on this PC). Fast startup needs it.', 'moderate', 1, 1, 'restart'],
  ['DblDisableTeredo', 'perf', 'Teredo tunnelling', 'An IPv6 bridge that can add latency. Some multiplayer games need it.', 'moderate', 1, 1, 'restart'],
  ['DblReservedStorage', 'perf', 'Turn off Reserved Storage', 'Frees about 7 GB set aside for updates. Updates may fail when the disk is full.', 'expert', 0, 0, 'restart'],
  ['ComboMultiplaneOverlay', 'perf', 'Turn off multiplane overlay', 'Fixes flicker on some graphics cards, but costs performance on others.', 'expert', 0, 0, 'restart'],
  ['DblIPv6', 'perf', 'Turn off IPv6', 'Some networks and Windows features need IPv6 and break without it.', 'expert', 0, 0, 'restart'],
  // Other
  ['ToggleVerboseLogon', 'other', 'Detailed sign-in messages', 'Show what Windows is doing while it starts and signs in.', 'safe', 0, 0, ''],
  ['ToggleDetailedBSoD', 'other', 'Detailed stop-error screen', 'Show the technical details on a blue screen.', 'safe', 0, 1, 'restart'],
  ['DblUTC', 'other', 'Hardware clock in UTC', 'For dual boot with Linux so the clock stays right on both.', 'moderate', 0, 0, 'restart'],
  ['DblClassicAltTab', 'other', 'Classic Alt+Tab', 'Show only open windows in Alt+Tab, not browser tabs.', 'safe', 0, 1, ''],
  ['DblGameBar', 'other', 'Game Bar', 'Win+G overlay for recording and performance graphs.', 'safe', 1, 1, ''],
  ['ToggleLockScreen', 'other', 'Skip the lock screen', 'Go straight to the password box on start and wake.', 'safe', 0, 0, ''],
  ['TogglePasswordReveal', 'other', 'Password reveal button', 'Show the eye button that reveals what you typed.', 'safe', 1, 1, ''],
  ['ToggleHideSettingsHome', 'other', 'Settings Home page', 'Open Settings on Home with its cards and offers.', 'safe', 1, 0, ''],
  ['ToggleNewOutlook', 'other', 'New Outlook switch', 'Show the "Try the new Outlook" toggle in classic Outlook.', 'safe', 1, 0, ''],
  ['DblWarningForUnsignedRdp', 'other', 'Warnings for unsigned RDP files', 'Warn before opening Remote Desktop files without a signature.', 'moderate', 1, 1, ''],
  ['FeatureEnableLegacyRecovery', 'other', 'F8 boot menu', 'Open Advanced Boot Options with F8 during startup. Startup is slightly slower.', 'safe', 0, 0, 'restart'],
  ['FeatureRegBackup', 'other', 'Daily registry backup', 'Back up the registry every night at 12:30 AM to C:\\Windows\\System32\\config\\RegBack.', 'safe', 0, 1, ''],
  ['DblDisableUAC', 'other', 'Turn off User Account Control', 'Apps get admin rights without asking. Malware can change anything.', 'expert', 0, 0, 'restart'],
  ['DblCoreIsolation', 'other', 'Turn off memory integrity', 'Core isolation blocks malicious drivers. Some old games and anti-cheat need it off.', 'expert', 0, 0, 'restart'],
  ['DblDisableBitLocker', 'other', 'Turn off BitLocker on C:', 'Decrypts the system drive. Anyone with the disk can read your files.', 'expert', 0, 0, ''],
  ['DblWPBT', 'other', 'Run vendor programs from firmware', 'WPBT lets the PC maker install software from the BIOS at every boot.', 'moderate', 1, 0, 'restart']
];
const GROUPS = [
  ['suggested', 'Suggested', 'M12 3.2l2.6 5.5 6 .7-4.4 4.1 1.2 5.9L12 16.5l-5.4 2.9 1.2-5.9-4.4-4.1 6-.7z'],
  ['taskbar', 'Taskbar', 'M3.5 16.5h17v3h-17z M6.5 18h.01 M10 18h4'],
  ['start', 'Start', 'M4.5 4.5h6.5v6.5H4.5z M13 4.5h6.5v6.5H13z M4.5 13h6.5v6.5H4.5z M13 13h6.5v6.5H13z'],
  ['explorer', 'Explorer', 'folder'],
  ['context', 'Right-click menu', 'M5 3.5l11 8.4-5 .7 3 6-2.2 1.1-3-6-3.8 3.4z'],
  ['look', 'Look', 'M12 3.5a8.5 8.5 0 1 0 0 17a8.5 8.5 0 1 0 0-17z M12 3.5v17 M12 3.5a8.5 8.5 0 0 1 0 17z'],
  ['input', 'Input', 'M3.5 7h17v10h-17z M7 10.5h.01 M10.5 10.5h.01 M14 10.5h.01 M17.5 10.5h.01 M8 14h8'],
  ['update', 'Windows Update', 'refresh'],
  ['notify', 'Notifications & sound', 'bell'],
  ['snap', 'Snap', 'M4 5h7v14H4z M13 5h7v6.5h-7z M13 13.5h7V19h-7z'],
  ['privacy', 'Privacy', 'lock'],
  ['perf', 'Performance', 'performance'],
  ['other', 'Other', 'more']
];
const GNAME = Object.fromEntries(GROUPS.map(g => [g[0], g[1]]));
const SUGGESTED = ['ToggleExt', 'DblRightClickMenu', 'ToggleBingSearchMenu', 'ToggleStartMenuRecommendations', 'DblExplorerAutoDiscovery', 'ToggleEndTask', 'NoTips', 'DblConsumerFeatures'];
const POPULAR = ['ToggleHiddenFiles', 'ExpThisPC', 'DblClassicAltTab', 'ToggleTaskbarWidgets', 'ToggleMouseAcceleration', 'PrivAdId', 'DblAH', 'DblStoreSearch', 'ExpFullPath', 'ToggleBatteryPercentage'];
const NEEDS = { explorer: ['Explorer', 'refresh', 'Restarts Explorer'], signout: ['Sign out', 'user', 'Sign out needed'], restart: ['Restart', 'power', 'Restart needed'] };
const EXPERT_INFO = {
  DblDisableUAC: ['Every app you run gets full administrator rights without asking, including anything that arrives in a download or an email attachment.', 'Sets EnableLUA = 0 under HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System.'],
  DblCoreIsolation: ['Memory integrity stops unsigned or vulnerable drivers from loading into the Windows kernel.', 'Sets HypervisorEnforcedCodeIntegrity\\Enabled = 0 under HKLM\\SYSTEM\\CurrentControlSet\\Control\\DeviceGuard\\Scenarios.'],
  DblDisableBitLocker: ['C: is decrypted. Decryption runs in the background and can take an hour or more on a 1 TB drive.', 'Runs manage-bde -off C: and keeps your recovery key in the journal.'],
  DblWindowsAI: ['Recall, Click to Do and the on-device AI packages are removed for every user on this PC.', 'Removes the Windows AI Appx packages and sets the policy that blocks reinstalling them.'],
  DblReservedStorage: ['About 7 GB that Windows keeps for updates becomes free space. Big updates can fail if the disk fills up.', 'Runs DISM /Online /Set-ReservedStorageState /State:Disabled.'],
  ComboMultiplaneOverlay: ['Can fix flicker and black screens on some NVIDIA and AMD setups, but raises GPU load on others.', 'Sets OverlayTestMode = 5 under HKLM\\SOFTWARE\\Microsoft\\Windows\\Dwm.'],
  DblIPv6: ['Windows components such as HomeGroup, DirectAccess and some VPNs stop working.', 'Sets DisabledComponents = 0xFF under HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tcpip6\\Parameters.']
};

/* ------------------------------------------------------------ state (kept for the session) */
const rows = T.map(([id, g, t, d, risk, on, rec, needs]) => ({ id, g, t, d, risk, orig: !!on, on: !!on, rec: !!rec, needs }));
const byId = Object.fromEntries(rows.map(r => [r.id, r]));
let expert = S.store.get('tweaks.expert', false);
let applied = [];

/* ------------------------------------------------------------ styles */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.tw{position:absolute;inset:0;display:flex;flex-direction:column;padding:14px 22px 0 22px}
.tw-head{display:flex;align-items:center;gap:14px;height:72px;flex:none}
.tw-art{width:64px;height:64px;flex:none;margin:-4px -2px 0 -6px}
.tw-art svg{width:100%;height:100%;overflow:visible}
.tw-ht{flex:1;min-width:0}
.tw-ht h1{font-family:var(--font-d);font-size:26px;font-weight:600;letter-spacing:-.02em;line-height:1.15}
.tw-ht p{font-size:13px;color:var(--t2);margin-top:2px}
.tw-head .search{width:250px}
.tw-ex{display:flex;align-items:center;gap:10px;height:36px;padding:0 6px 0 14px;border-radius:12px;background:rgba(0,0,0,.16);box-shadow:inset 0 0 0 1px rgba(255,255,255,.1);font-size:12.5px;font-weight:600;color:var(--t1)}
.tw-ex span{display:flex;flex-direction:column;line-height:1.15}
.tw-ex em{font-style:normal;font-weight:500;font-size:11px;color:var(--t3)}
.tw-ex.on{background:rgba(220,40,50,.22);box-shadow:inset 0 0 0 1px rgba(255,120,120,.35)}
.tw-ex.on em{color:#FFB3AE}
.tw-ex .tgl{margin-right:4px}
.tw-body{flex:1;min-height:0;display:flex;gap:14px;padding:10px 0 0}
.tw-nav{width:214px;flex:none;display:flex;flex-direction:column;gap:1px;padding:8px;border-radius:16px;overflow:auto;
  background:rgba(0,0,0,.14);box-shadow:inset 0 0 0 1px rgba(255,255,255,.08);align-self:stretch;margin-bottom:18px}
.tw-ni{position:relative;display:flex;align-items:center;gap:10px;height:34px;padding:0 10px 0 10px;border-radius:9px;font-size:13px;color:var(--t2);text-align:left;transition:background .15s,color .15s;flex:none}
.tw-ni svg{width:17px;height:17px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round;flex:none}
.tw-ni span{flex:1;min-width:0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.tw-ni i{font-style:normal;font-size:11px;font-weight:600;color:var(--t3);font-variant-numeric:tabular-nums}
.tw-ni b{width:7px;height:7px;border-radius:50%;background:#FFD166;box-shadow:0 0 0 2px rgba(0,0,0,.15);flex:none}
.tw-ni:hover{background:rgba(255,255,255,.07);color:#fff}
.tw-ni.on{background:linear-gradient(180deg,rgba(255,255,255,.2),rgba(255,255,255,.13));color:#fff;font-weight:600;box-shadow:inset 0 1px 0 rgba(255,255,255,.16)}
.tw-ni.on::before{content:"";position:absolute;left:0;top:9px;bottom:9px;width:3px;border-radius:3px;background:#fff}
.tw-ni.dim{opacity:.4}
.tw-nsep{height:1px;margin:6px 8px;background:rgba(255,255,255,.08);flex:none}
.tw-main{flex:1;min-width:0;position:relative;margin-bottom:18px}
.tw-scroll{position:absolute;inset:0;overflow:auto;padding:0 6px 110px 0;-webkit-mask-image:linear-gradient(to bottom,#000 calc(100% - 28px),transparent);mask-image:linear-gradient(to bottom,#000 calc(100% - 28px),transparent)}
.tw-scroll::-webkit-scrollbar{width:10px}
.tw-scroll::-webkit-scrollbar-thumb{background:rgba(255,255,255,.18);border-radius:10px;border:3px solid transparent;background-clip:content-box}
.tw-page{animation:twIn .34s var(--out) both}
@keyframes twIn{from{opacity:0;transform:translateY(8px)}to{opacity:1;transform:none}}
.tw-gh{display:flex;align-items:flex-end;gap:10px;padding:4px 4px 10px}
.tw-gh h2{font-family:var(--font-d);font-size:19px;font-weight:600;letter-spacing:-.01em}
.tw-gh > span{font-size:12px;color:var(--t3);padding-bottom:2px;flex:1}
.tw-gh .btn{margin-bottom:-2px}
.tw-list{border-radius:14px;overflow:hidden;background:linear-gradient(180deg,rgba(255,255,255,.1),rgba(255,255,255,.05));box-shadow:inset 0 0 0 1px rgba(255,255,255,.11),inset 0 1px 0 rgba(255,255,255,.12);margin-bottom:16px}
.tw-row{position:relative;display:flex;align-items:center;gap:14px;min-height:62px;padding:10px 16px 10px 16px;transition:background .15s}
.tw-row + .tw-row{box-shadow:inset 0 1px 0 rgba(255,255,255,.06)}
.tw-row:hover{background:rgba(255,255,255,.05)}
.tw-row.changed{background:rgba(255,255,255,.08)}
.tw-row.changed::before{content:"";position:absolute;left:0;top:12px;bottom:12px;width:3px;border-radius:0 3px 3px 0;background:#FFD166}
.tw-row.expert{background:linear-gradient(90deg,rgba(255,60,60,.13),rgba(255,60,60,.03))}
.tw-row.expert .tw-rt b{color:#FFD0CC}
.tw-row.hit{animation:twHit 1.2s var(--out)}
@keyframes twHit{0%{background:rgba(255,255,255,.22)}100%{background:transparent}}
.tw-rt{flex:1;min-width:0;line-height:1.3}
.tw-rt b{display:flex;align-items:center;gap:8px;font-size:13.5px;font-weight:600}
.tw-rt p{font-size:12px;color:var(--t2);margin-top:3px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.tw-rt .grp{font-size:11px;font-weight:500;color:var(--t3)}
.tw-chip{display:inline-flex;align-items:center;gap:5px;height:22px;padding:0 9px 0 7px;border-radius:999px;font-size:11px;font-weight:600;color:var(--t2);white-space:nowrap;flex:none;
  background:rgba(0,0,0,.14);box-shadow:inset 0 0 0 1px rgba(255,255,255,.12)}
.tw-chip svg{width:12px;height:12px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.tw-state{width:30px;font-size:12px;color:var(--t3);text-align:right;flex:none;font-weight:500}
.tw-row.changed .tw-state{color:#FFE29A;font-weight:600}
.tw-sug{position:relative;border-radius:18px;padding:18px 18px 16px;margin-bottom:18px;overflow:hidden;
  background:radial-gradient(120% 140% at 0% 0%,rgba(255,255,255,.2),rgba(255,255,255,0) 55%),linear-gradient(160deg,rgba(255,255,255,.16),rgba(255,255,255,.06));
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.16),inset 0 1px 0 rgba(255,255,255,.24),0 20px 44px -26px rgba(0,0,0,.6)}
.tw-sugh{display:flex;align-items:center;gap:14px}
.tw-sugh .ic{width:42px;height:42px;border-radius:12px;display:grid;place-items:center;flex:none;background:linear-gradient(160deg,#FFE28A,#F5A524);box-shadow:inset 0 1px 0 rgba(255,255,255,.6),0 8px 16px -8px rgba(0,0,0,.5)}
.tw-sugh .ic svg{width:22px;height:22px;fill:#fff;stroke:none}
.tw-sugh div{flex:1;min-width:0}
.tw-sugh b{display:block;font-family:var(--font-d);font-size:17px;font-weight:600;letter-spacing:-.01em}
.tw-sugh div span{display:block;font-size:12.5px;color:var(--t2);margin-top:2px}
.tw-sgrid{display:grid;grid-template-columns:repeat(4,1fr);gap:8px;margin-top:14px}
.tw-st{position:relative;display:flex;flex-direction:column;gap:6px;min-height:84px;padding:11px 12px 10px;border-radius:12px;text-align:left;
  background:rgba(0,0,0,.14);box-shadow:inset 0 0 0 1px rgba(255,255,255,.09);transition:background .2s,box-shadow .2s,transform .3s var(--spring)}
.tw-st:hover{background:rgba(0,0,0,.08);transform:translateY(-1px)}
.tw-st .si{width:26px;height:26px;border-radius:8px;display:grid;place-items:center;background:rgba(255,255,255,.14)}
.tw-st .si svg{width:15px;height:15px;fill:none;stroke:#fff;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.tw-st b{font-size:12px;font-weight:600;line-height:1.3}
.tw-st em{position:absolute;right:10px;top:11px;font-style:normal;font-size:10.5px;font-weight:700;height:18px;padding:0 7px;border-radius:999px;display:grid;place-items:center;background:rgba(255,255,255,.12);color:var(--t2)}
.tw-st.done{background:rgba(255,255,255,.16);box-shadow:inset 0 0 0 1px rgba(255,255,255,.28)}
.tw-st.done em{background:#fff;color:var(--ink)}
.tw-st em{right:auto;left:44px;top:15px}
.tw-st .ck{position:absolute;right:10px;top:10px;width:20px;height:20px;border-radius:50%;display:grid;place-items:center;box-shadow:inset 0 0 0 1.5px rgba(255,255,255,.4);transition:background .2s,box-shadow .2s}
.tw-st .ck svg{width:12px;height:12px;fill:none;stroke:var(--acc-ink);stroke-width:2.6;stroke-linecap:round;stroke-linejoin:round;opacity:0;transform:scale(.6);transition:opacity .2s,transform .3s var(--spring)}
.tw-st.done .ck{background:var(--acc);box-shadow:none}
.tw-st.done .ck svg{opacity:1;transform:none}
.tw-hidden{display:flex;align-items:center;gap:10px;padding:12px 16px;border-radius:12px;font-size:12.5px;color:var(--t2);background:rgba(0,0,0,.12);box-shadow:inset 0 0 0 1px rgba(255,255,255,.07);margin:-4px 0 16px}
.tw-hidden svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round;flex:none}
.tw-hidden button{margin-left:auto;font-weight:600;color:#fff;padding:4px 10px;border-radius:7px}
.tw-hidden button:hover{background:rgba(255,255,255,.1)}
.tw-none{padding:70px 20px;text-align:center;color:var(--t2);font-size:13px}
.tw-none b{display:block;font-family:var(--font-d);font-size:18px;color:#fff;margin-bottom:4px}
.tw-bar{position:absolute;left:12px;right:18px;bottom:2px;z-index:6;display:flex;align-items:center;gap:12px;padding:10px 10px 10px 16px;border-radius:16px;color:#fff;overflow:hidden;
  background:var(--dk2);backdrop-filter:blur(40px) saturate(1.6);-webkit-backdrop-filter:blur(40px) saturate(1.6);
  box-shadow:0 0 0 1px rgba(0,0,0,.4),inset 0 0 0 1px rgba(255,255,255,.1),inset 0 1px 0 rgba(255,255,255,.1),0 24px 50px -16px rgba(0,0,0,.7);
  transform:translateY(130%);opacity:0;transition:transform .5s var(--spring2),opacity .25s;pointer-events:none}
.tw-bar.up{transform:none;opacity:1;pointer-events:auto}
.tw-bar .bi{width:34px;height:34px;border-radius:10px;flex:none;display:grid;place-items:center;background:linear-gradient(160deg,#FFE28A,#F5A524);color:#3A2600;font-family:var(--font-d);font-weight:700;font-size:15px;font-variant-numeric:tabular-nums;box-shadow:inset 0 1px 0 rgba(255,255,255,.5)}
.tw-bar .bt{flex:1;min-width:0;line-height:1.3}
.tw-bar .bt b{display:block;font-size:13.5px;font-weight:600}
.tw-bar .bt span{display:block;font-size:11.5px;color:rgba(255,255,255,.6);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.tw-bar .btn{height:34px;border-radius:9px}
.tw-bar .prog{position:absolute;left:0;bottom:0;height:3px;width:100%;transform-origin:0 50%;transform:scaleX(0);background:linear-gradient(90deg,#FFE28A,#fff);transition:transform .25s linear}
.tw-bar.busy .btn{opacity:.4;pointer-events:none}
.tw-warn{display:flex;flex-direction:column;gap:12px}
.tw-warn .wh{display:flex;gap:14px;align-items:flex-start}
.tw-warn .wi{width:44px;height:44px;border-radius:12px;flex:none;display:grid;place-items:center;background:linear-gradient(160deg,#FF6B6B,#C81E2B);box-shadow:inset 0 1px 0 rgba(255,255,255,.35),0 8px 18px -8px rgba(200,0,0,.6)}
.tw-warn .wi svg{width:22px;height:22px;fill:none;stroke:#fff;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.tw-warn .wh b{display:block;font-size:14px;color:#fff;font-weight:600;margin-bottom:3px}
.tw-warn .wh p{font-size:12.5px;color:rgba(255,255,255,.75);line-height:1.45}
.tw-warn .wtech{font-family:var(--mono);font-size:11.5px;color:rgba(255,255,255,.7);background:rgba(0,0,0,.25);border-radius:8px;padding:10px 12px;line-height:1.45;box-shadow:inset 0 0 0 1px rgba(255,255,255,.06);word-break:break-all;user-select:text}
.tw-warn ul{list-style:none;display:flex;flex-direction:column;gap:6px;font-size:12.5px;color:rgba(255,255,255,.75)}
.tw-warn li{display:flex;gap:8px;align-items:flex-start}
.tw-warn li svg{width:14px;height:14px;margin-top:2px;fill:none;stroke:var(--acc);stroke-width:2;stroke-linecap:round;stroke-linejoin:round;flex:none}
.tw-warn label{display:flex;align-items:center;gap:10px;padding:10px 12px;border-radius:9px;background:rgba(255,80,80,.12);box-shadow:inset 0 0 0 1px rgba(255,120,120,.25);font-size:12.5px;color:#fff}
.tw-sheet .btn.danger[disabled]{opacity:.4}
`);
}

/* ------------------------------------------------------------ screen */
let ui = null;
function mount(root) {
  style();
  let group = 'suggested', q = '';
  const el = S.h(`<div class="tw">
    <div class="tw-head"><div class="tw-art"></div><div class="tw-ht"><h1>Tweaks</h1><p>${rows.length} Windows settings, each one logged and undoable.</p></div></div>
    <div class="tw-body"><nav class="tw-nav" aria-label="Tweak groups"></nav><div class="tw-main"><div class="tw-scroll"></div><div class="tw-bar" role="status"><span class="bi">0</span><div class="bt"><b></b><span></span></div><span class="prog"></span></div></div></div></div>`);
  root.appendChild(el);
  const art = el.querySelector('.tw-art'), nav = el.querySelector('.tw-nav'), scroll = el.querySelector('.tw-scroll'), bar = el.querySelector('.tw-bar');
  const paintArt = () => { art.innerHTML = S.art('tweaks', { state: 'idle', size: 64 }); };
  paintArt();
  const search = S.ui.search('Search all tweaks', v => { q = v.trim().toLowerCase(); renderNav(); renderPage(true); scroll.scrollTop = 0; });
  const exWrap = S.h('<div class="tw-ex"><span>Expert mode<em></em></span></div>');
  const exT = S.ui.toggle(expert, v => { expert = v; S.store.set('tweaks.expert', v); paintEx(); renderNav(); renderPage(false); if (v) S.ui.toast(`${rows.filter(r => r.risk === 'expert').length} Expert tweaks are now shown in red. Each one asks again before it changes anything.`, { kind: 'warn', ms: 3600 }); }, { label: 'Expert mode' });
  exWrap.appendChild(exT);
  const paintEx = () => { exWrap.classList.toggle('on', expert); exWrap.querySelector('em').textContent = expert ? 'Showing risky tweaks' : `${rows.filter(r => r.risk === 'expert').length} hidden`; };
  paintEx();
  el.querySelector('.tw-head').append(search, exWrap);

  const undoBtn = S.ui.button('Undo all', { kind: 'ghost', size: 's', icon: 'undo', onClick: () => undoAll() });
  const applyBtn = S.ui.button('Apply', { kind: 'primary', onClick: () => apply() });
  applyBtn.dataset.primary = '1'; applyBtn.style.minWidth = '96px';
  bar.insertBefore(undoBtn, bar.querySelector('.prog')); bar.insertBefore(applyBtn, bar.querySelector('.prog'));

  const visible = r => expert || r.risk !== 'expert';
  const changed = () => rows.filter(r => r.on !== r.orig);
  const matches = r => !q || (r.t + ' ' + r.d + ' ' + GNAME[r.g] + ' ' + r.id).toLowerCase().includes(q);

  function renderNav() {
    nav.innerHTML = '';
    GROUPS.forEach(([id, name, icon], i) => {
      if (i === 1) nav.appendChild(S.h('<div class="tw-nsep"></div>'));
      const list = id === 'suggested' ? SUGGESTED.map(x => byId[x]) : rows.filter(r => r.g === id && visible(r));
      const n = q ? list.filter(matches).length : list.length;
      const dirty = list.some(r => r.on !== r.orig);
      const b = S.h(`<button type="button" class="tw-ni${group === id && !q ? ' on' : ''}${q && !n ? ' dim' : ''}" data-id="${id}">${S.icon(icon)}<span>${S.esc(name)}</span>${dirty ? '<b title="Changes waiting"></b>' : ''}<i>${n}</i></button>`);
      b.addEventListener('click', () => {
        if (q) { search.input.value = ''; search.classList.remove('has'); q = ''; }
        if (group === id) { renderNav(); renderPage(false); return; }
        group = id; S.sfx.tock(); renderNav(); renderPage(true); scroll.scrollTop = 0;
      });
      nav.appendChild(b);
    });
  }

  function row(r, showGroup) {
    const needs = NEEDS[r.needs];
    const el = S.h(`<div class="tw-row${r.risk === 'expert' ? ' expert' : ''}${r.on !== r.orig ? ' changed' : ''}" data-id="${r.id}">
      <div class="tw-rt"><b>${S.esc(r.t)}${showGroup ? `<span class="grp">${S.esc(GNAME[r.g])}</span>` : ''}</b><p title="${S.esc(r.d)}">${S.esc(r.d)}</p></div></div>`);
    if (needs) el.appendChild(S.h(`<span class="tw-chip" title="${S.esc(needs[2])} after you apply">${S.icon(needs[1])}${S.esc(needs[0])}</span>`));
    el.appendChild(S.ui.badge(r.risk === 'safe' ? 'Safe' : r.risk === 'moderate' ? 'Moderate' : 'Expert', r.risk));
    el.appendChild(S.h(`<span class="tw-state">${r.on ? 'On' : 'Off'}</span>`));
    const t = S.ui.toggle(r.on, v => {
      if (r.risk === 'expert' && v && !r.orig) { t.set(false); confirmExpert(r, () => { set(r, true); }); return; }
      set(r, v);
    }, { label: r.t });
    el.appendChild(t);
    el._t = t;
    return el;
  }
  function set(r, v) {
    r.on = v;
    const el = scroll.querySelector(`.tw-row[data-id="${r.id}"]`);
    if (el) { el.classList.toggle('changed', r.on !== r.orig); el._t.set(v); el.querySelector('.tw-state').textContent = v ? 'On' : 'Off'; }
    paintSug(); renderNav(); paintBar();
  }

  function sugCard() {
    const card = S.h(`<div class="tw-sug"><div class="tw-sugh"><span class="ic"><svg viewBox="0 0 24 24"><path d="${GROUPS[0][2]}"/></svg></span><div><b>Suggested for this PC</b><span>The eight changes most people make first. All Safe, all undoable.</span></div></div><div class="tw-sgrid"></div></div>`);
    const all = S.ui.button('Apply all', { kind: 'primary', size: 's', icon: 'check', onClick: () => { SUGGESTED.forEach(id => { const r = byId[id]; if (r.on !== r.rec) set(r, r.rec); }); S.sfx.select(); } });
    card.querySelector('.tw-sugh').appendChild(all);
    const grid = card.querySelector('.tw-sgrid');
    SUGGESTED.forEach(id => {
      const r = byId[id];
      const tile = S.h(`<button type="button" class="tw-st" data-id="${id}"><span class="si">${S.icon(GROUPS.find(g => g[0] === r.g)[2])}</span><b>${S.esc(r.rec ? r.t : r.t.replace(/^(.)/, m => m))}</b><em></em><i class="ck" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg></i></button>`);
      tile.querySelector('b').textContent = sugLabel(r);
      tile.addEventListener('click', () => { set(r, r.on === r.rec ? r.orig : r.rec); if (r.on === r.rec) S.sfx.select(); });
      grid.appendChild(tile);
    });
    card._all = all;
    return card;
  }
  function sugLabel(r) {
    return ({ ToggleExt: 'Show file extensions', DblRightClickMenu: 'Classic right-click menu', ToggleBingSearchMenu: 'No web results in Start', ToggleStartMenuRecommendations: 'Hide Start recommendations', DblExplorerAutoDiscovery: 'Faster big folders', ToggleEndTask: 'End task from the taskbar', NoTips: 'No tips and suggestions', DblConsumerFeatures: 'No apps installed for you' })[r.id] || r.t;
  }
  function paintSug() {
    const card = scroll.querySelector('.tw-sug'); if (!card) return;
    let n = 0;
    card.querySelectorAll('.tw-st').forEach(t => { const r = byId[t.dataset.id]; const ok = r.on === r.rec; if (ok) n++; t.classList.toggle('done', ok); const em = t.querySelector('em'); em.textContent = ok ? (r.on !== r.orig ? 'Pending' : 'Done') : ''; em.style.display = ok ? '' : 'none'; });
    card._all.disabled = n === SUGGESTED.length;
    card._all.querySelector('span').textContent = n === SUGGESTED.length ? 'All set' : `Apply all ${SUGGESTED.length - n}`;
  }

  function renderPage(anim) {
    scroll.innerHTML = '';
    const page = S.h(`<div class="${anim && !S.state.reduceMotion ? 'tw-page' : ''}"></div>`);
    if (q) {
      const hits = rows.filter(r => visible(r) && matches(r));
      const hiddenHits = expert ? 0 : rows.filter(r => r.risk === 'expert' && matches(r)).length;
      page.appendChild(S.h(`<div class="tw-gh"><h2>Results</h2><span>${hits.length} tweak${hits.length === 1 ? '' : 's'} match “${S.esc(q)}”</span></div>`));
      if (!hits.length) page.appendChild(S.h(`<div class="tw-none"><b>No tweaks match</b>Try a word like “taskbar”, “sound” or “privacy”.</div>`));
      GROUPS.slice(1).forEach(([gid, gname]) => {
        const list = hits.filter(r => r.g === gid); if (!list.length) return;
        page.appendChild(S.h(`<div class="tw-gh"><span style="color:var(--t2);font-weight:600;font-size:12.5px">${S.esc(gname)}</span></div>`));
        const box = S.h('<div class="tw-list"></div>'); list.forEach(r => box.appendChild(row(r))); page.appendChild(box);
      });
      if (hiddenHits) page.appendChild(hiddenNote(hiddenHits));
    } else if (group === 'suggested') {
      page.appendChild(sugCard());
      page.appendChild(S.h(`<div class="tw-gh"><h2>Popular</h2><span>Other switches people change often</span></div>`));
      const box = S.h('<div class="tw-list"></div>'); POPULAR.forEach(id => box.appendChild(row(byId[id], true))); page.appendChild(box);
    } else {
      const list = rows.filter(r => r.g === group && visible(r));
      const hid = rows.filter(r => r.g === group && !visible(r)).length;
      const gname = GNAME[group];
      const head = S.h(`<div class="tw-gh"><h2>${S.esc(gname)}</h2><span>${list.length} settings${list.some(r => r.needs === 'explorer') ? ' · some restart Explorer when applied' : ''}</span></div>`);
      head.appendChild(S.ui.button('Recommended', { kind: 'secondary', size: 's', onClick: () => { list.filter(r => r.risk !== 'expert').forEach(r => { if (r.on !== r.rec) set(r, r.rec); }); S.sfx.select(); } }));
      page.appendChild(head);
      const box = S.h('<div class="tw-list"></div>'); list.forEach(r => box.appendChild(row(r))); page.appendChild(box);
      if (hid) page.appendChild(hiddenNote(hid));
    }
    scroll.appendChild(page);
    paintSug();
    if (S.state.holiday) { const c = scroll.querySelector('.tw-sug') || scroll.querySelector('.tw-list'); if (c) setTimeout(() => S.snowcap(c, 'flat'), 300); }
  }
  function hiddenNote(n) {
    const d = S.h(`<div class="tw-hidden">${S.icon('lock')}<span>${n} Expert tweak${n === 1 ? ' is' : 's are'} hidden here. They can weaken security or stop features working.</span><button type="button">Show</button></div>`);
    d.querySelector('button').addEventListener('click', () => exT.click());
    return d;
  }

  function confirmExpert(r, ok) {
    const info = EXPERT_INFO[r.id] || [r.d, ''];
    const body = S.h(`<div class="tw-warn"><div class="wh"><span class="wi">${S.icon('warn')}</span><div><b>${S.esc(r.t)}</b><p>${S.esc(info[0])}</p></div></div>
      ${info[1] ? `<div class="wtech">${S.esc(info[1])}</div>` : ''}
      <ul><li>${S.icon('check')}<span>A restore point is made before this is applied.</span></li><li>${S.icon('check')}<span>The old value is saved in Undo history, so you can turn it back on from Settings.</span></li>${r.needs ? `<li>${S.icon('check')}<span>${S.esc(NEEDS[r.needs][2])} after you apply.</span></li>` : ''}</ul>
      <label></label></div>`);
    let agreed = false;
    const lab = body.querySelector('label');
    const ck = S.ui.check(false, v => { agreed = v; go.disabled = !v; }, { label: 'I understand the risk' });
    lab.append(ck, S.h('<span>I understand this makes my PC less safe or less stable.</span>'));
    lab.addEventListener('click', e => { if (e.target.closest('button')) return; ck.click(); });
    S.sfx.error();
    const sh = S.ui.sheet({ title: 'This is an Expert tweak', body, cls: 'tw-sheet', width: 500, silent: true,
      actions: [{ label: 'Cancel', kind: 'secondary' }, { label: 'Turn on anyway', kind: 'danger', onClick: () => { if (!agreed) return false; ok(); } }] });
    const go = sh.el.querySelector('.btn.danger'); go.disabled = true;
  }

  let busy = false;
  function paintBar() {
    if (busy) return;
    const ch = changed();
    bar.classList.toggle('up', ch.length > 0);
    if (!ch.length) return;
    const need = ch.some(r => r.needs === 'restart') ? 'restart needed' : ch.some(r => r.needs === 'signout') ? 'sign out needed' : ch.some(r => r.needs === 'explorer') ? 'Explorer restarts' : 'no restart needed';
    bar.querySelector('.bi').textContent = ch.length;
    const al = applyBtn.querySelector('span'); if (al) al.textContent = `Apply ${ch.length}`; else applyBtn.textContent = `Apply ${ch.length}`;
    bar.querySelector('.bt b').textContent = `${ch.length} change${ch.length === 1 ? '' : 's'}, ${need}`;
    bar.querySelector('.bt span').textContent = ch.map(r => `${r.t}: ${r.on ? 'on' : 'off'}`).join(' · ');
  }
  function undoAll() {
    rows.forEach(r => { r.on = r.orig; });
    S.sfx.close(); renderNav(); renderPage(false); paintBar();
  }
  function apply() {
    const ch = changed(); if (!ch.length || busy) return;
    busy = true; bar.classList.add('busy'); S.sfx.sweep();
    const prog = bar.querySelector('.prog'), tb = bar.querySelector('.bt b'), ts = bar.querySelector('.bt span');
    const steps = ['Making a restore point'].concat(ch.map(r => `${r.on ? 'Turning on' : 'Turning off'}: ${r.t}`)).concat(ch.some(r => r.needs === 'explorer') ? ['Restarting Explorer'] : []);
    let i = 0;
    const per = S.state.reduceMotion ? 120 : Math.max(220, Math.min(520, 2600 / steps.length));
    const tick = () => {
      if (!el.isConnected) return;
      if (i < steps.length) { tb.textContent = `Applying, step ${i + 1} of ${steps.length}`; ts.textContent = steps[i]; prog.style.transform = `scaleX(${(i + 1) / steps.length})`; S.sfx.tick(1.4); i++; ui.timer = setTimeout(tick, per); return; }
      const restart = ch.some(r => r.needs === 'restart'), signout = ch.some(r => r.needs === 'signout');
      ch.forEach(r => { r.orig = r.on; });
      applied = applied.concat(ch.map(r => r.id));
      busy = false; bar.classList.remove('busy', 'up'); prog.style.transform = 'scaleX(0)';
      S.sfx.found();
      if (S.recordRun) S.recordRun({ module: 'tweaks', title: 'Tweaks', stats: [{ value: String(ch.length), label: 'Settings changed' }], changes: ch.map(r => [r.t, r.on ? 'Turned on' : 'Turned off']) });
      S.ui.toast(`${ch.length} change${ch.length === 1 ? '' : 's'} applied.${restart ? ' Restart to finish.' : signout ? ' Sign out to finish.' : ''}`, { kind: 'ok', action: restart || signout ? { label: restart ? 'Restart later' : 'Sign out later', onClick: () => {} } : { label: 'Undo', onClick: () => { ch.forEach(r => { r.on = !r.on; r.orig = r.on; }); renderNav(); renderPage(false); S.ui.toast('Changes undone.', { kind: 'info', ms: 2200 }); } } });
      renderNav(); renderPage(false);
    };
    tick();
  }

  renderNav(); renderPage(false); paintBar();
  const offTheme = S.on('theme', () => { if (!el.isConnected) { offTheme(); return; } paintArt(); });
  ui = { el, timer: 0, offTheme, go: g => { group = g; renderNav(); renderPage(true); } };
  S.setNavMeta('tweaks', '');
}

S.register('tweaks', {
  mount,
  unmount() { if (ui) { clearTimeout(ui.timer); ui.offTheme(); } ui = null; },
  _go: g => ui && ui.go(g)
});
})();
