/* Spruce prototype v3: Tweaks in the CleanMyMac flow, like every other module (mirrors the app's TweaksPage).
   Landing (art, title, three feature rows, the round Scan button) → a scan that reads every setting → results
   ("8 recommended changes", one card per area, Apply or Review) → a two-column review (groups with colour tiles and
   "n of m" on the left; the group's switches with risk chips on the right; Recommended / All / Changed; search;
   Expert mode; Discard and "Apply n") → applying → done. The scan stages the suggested changes as pending, as the
   other modules pre-select their safe items; nothing changes until Apply. Tweak names follow the vukilis catalogue
   (MIT) and FEATURES.md section 8. All demo data. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* ------------------------------------------------------------ catalogue
   [id, group, title, description, risk, currentlyOn, recommendedOn, needs]
   needs: 'explorer' (Explorer restarts) | 'signout' | 'restart' | ''
   recommendedOn only counts for the ids in REC (the rest have no suggestion). */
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

/* The scan suggests these (as the app's catalogue presets do); the first eight differ from this PC. */
const REC = ['ToggleExt', 'DblRightClickMenu', 'ToggleBingSearchMenu', 'ToggleStartMenuRecommendations', 'DblExplorerAutoDiscovery', 'ToggleEndTask', 'NoTips', 'DblConsumerFeatures',
  'TbBadges', 'ToggleSnapWindow', 'LookTransparency', 'ToggleClipboardHistory', 'ToggleGameMode', 'StartRecentFiles'];

/* group: [id, name, icon path, subtitle, tile hue, area] (same glyphs and hues as the app's TweakGroups) */
const IC = {
  taskbar: 'M3.5 4.5h17v15h-17z M3.5 15.5h17 M10 17.5h4',
  start: 'M4.5 4.5h6.5v6.5H4.5z M13 4.5h6.5v6.5H13z M4.5 13h6.5v6.5H4.5z M13 13h6.5v6.5H13z',
  snap: 'M4 5h7v14H4z M13 5h7v6.5h-7z M13 13.5h7V19h-7z',
  pointer: 'M5.5 3.5l11 8.4-5 .7 3 6-2.2 1.1-3-6-3.8 3.4z',
  palette: 'M12 3.5a8.5 8.5 0 1 0 0 17c1.2 0 1.8-.8 1.8-1.7 0-1.3-1.2-1.6-1.2-2.8 0-1 .8-1.7 1.9-1.7h2.2a3.8 3.8 0 0 0 3.8-3.8C20.5 6.6 16.7 3.5 12 3.5z M6.8 11.5a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M9 7.8a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M13.5 7.3a1 1 0 1 0 2 0a1 1 0 1 0-2 0',
  keyboard: 'M3 6.5h18v11H3z M6.5 10h1 M10 10h1 M13.5 10h1 M17 10h1 M8 14h8',
  more: 'M4 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0 M10.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0 M17 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0'
};
const GROUPS = [
  ['taskbar', 'Taskbar', IC.taskbar, 'Buttons and the clock', '#3D7BF0', 'layout'],
  ['start', 'Start', IC.start, 'Recommendations and search', '#4F63E6', 'layout'],
  ['snap', 'Snap', IC.snap, 'Window layouts', '#2F9BD6', 'layout'],
  ['explorer', 'File Explorer', 'folder', 'Files, panes and views', '#E2A23B', 'explorer'],
  ['context', 'Right-click menu', IC.pointer, 'Menu entries and layout', '#D9793A', 'explorer'],
  ['look', 'Look', IC.palette, 'Theme, colour and effects', '#B65FD6', 'look'],
  ['notify', 'Notifications & sound', 'bell', 'Tips, alerts and sounds', '#E2574C', 'look'],
  ['input', 'Input', IC.keyboard, 'Mouse, keyboard and typing', '#6C7A8C', 'system'],
  ['update', 'Windows Update', 'refresh', 'When and how updates install', '#2E9E6B', 'system'],
  ['privacy', 'Privacy', 'eye', 'Tracking, ads and history', '#7C5CD6', 'system'],
  ['perf', 'Performance', 'performance', 'Games, power and services', '#2FA37A', 'system'],
  ['other', 'Other', IC.more, 'Everything else', '#7A7F8E', 'system']
];
const AREAS = [['layout', 'Taskbar and Start', IC.taskbar], ['explorer', 'File Explorer', 'folder'], ['look', 'Look and sound', IC.palette], ['system', 'System', 'gear']];
const G = Object.fromEntries(GROUPS.map(g => [g[0], { id: g[0], name: g[1], icon: g[2], sub: g[3], hue: g[4], area: g[5] }]));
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
const rows = T.map(([id, g, t, d, risk, on, rec, needs]) => ({ id, g, t, d, risk, orig: !!on, on: !!on, rec: REC.includes(id) ? !!rec : null, needs }));
let expert = S.store.get('tweaks.expert', false);
const visible = r => expert || r.risk !== 'expert';
const pending = () => rows.filter(r => r.on !== r.orig);
const areaOf = r => G[r.g].area;
let recCount = 0;

/* ------------------------------------------------------------ styles (the review reuses the shared .rv panel) */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.tw-all{position:absolute;left:0;right:0;margin:0 auto;width:max-content;top:414px;opacity:0;pointer-events:none;transition:opacity .3s var(--ease)}
.flow[data-state=results] .tw-all{opacity:1;pointer-events:auto;animation:swapIn .5s .5s var(--out) both}
html.win-short .tw-all{top:374px}
.flow[data-state=running] .tw-all,.flow[data-state=done] .tw-all{opacity:0;pointer-events:none}
.tw-rv .rv-top{gap:12px}
.tw-rv .rv-title{flex:1;min-width:0}
.tw-ex{display:flex;align-items:center;gap:8px;font-size:12.5px;font-weight:600;color:var(--t1);white-space:nowrap}
.tw-ex .tgl{flex:none}
.tw-rv .rv-cats{width:300px;display:flex;flex-direction:column}
.tw-cl{flex:1;min-height:0;overflow:auto}
.tw-rv .rv-cat .ci{box-shadow:inset 0 1px 0 rgba(255,255,255,.3),inset 0 0 0 1px rgba(255,255,255,.16)}
.tw-rv .rv-cat .cs{min-width:44px;text-align:right}
.tw-rv .rv-cat.zero .cs{color:var(--t3);font-weight:500}
.tw-hid{display:flex;align-items:center;gap:10px;margin:4px 0 0;padding:9px 10px;border-radius:10px;font-size:12px;color:var(--t2);text-align:left;line-height:1.35}
.tw-hid:hover{background:rgba(255,255,255,.06);color:#fff}
.tw-hid svg{width:15px;height:15px;flex:none;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.tw-rv .rv-list{padding:2px 8px 10px}
.tw-gh{padding:12px 10px 4px;font-size:12px;font-weight:600;color:var(--t2)}
.tw-r{position:relative;min-height:54px;padding:7px 10px 7px 10px}
.tw-r .ri.line{background:linear-gradient(160deg,rgba(255,255,255,.22),rgba(255,255,255,.08));box-shadow:inset 0 0 0 1px rgba(255,255,255,.12)}
.tw-r .rn b{font-weight:600}
.tw-r .rn span{white-space:normal;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}
.tw-r .rn .wn{color:#FFB3AE;margin-top:2px}
.tw-r .tw-chips{display:flex;gap:6px;flex:none}
.tw-r .tgl{flex:none;margin-left:2px}
.tw-r.pend{background:rgba(255,255,255,.08)}
.tw-r.pend:hover{background:rgba(255,255,255,.12)}
.tw-r.pend::before{content:"";position:absolute;left:0;top:13px;bottom:13px;width:3px;border-radius:0 3px 3px 0;background:#FFD166}
.tw-r.lock .tgl{opacity:.4;pointer-events:none}
.badge.pend{background:rgba(255,209,102,.2);color:#FFE29A;box-shadow:inset 0 0 0 1px rgba(255,209,102,.3)}
.tw-rv .rv-foot{gap:10px}
.tw-rv .rv-sumt b{font-size:13.5px}
.tw-fd{font-size:12px;color:var(--t3);margin-top:3px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.tw-warn{display:flex;flex-direction:column;gap:12px}
.tw-warn .wh{display:flex;gap:14px;align-items:flex-start}
.tw-warn .wi{width:44px;height:44px;border-radius:12px;flex:none;display:grid;place-items:center;background:linear-gradient(160deg,#FF6B6B,#C81E2B);box-shadow:inset 0 1px 0 rgba(255,255,255,.35)}
.tw-warn .wi svg{width:22px;height:22px;fill:none;stroke:#fff;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.tw-warn .wh b{display:block;font-size:14px;color:#fff;font-weight:600;margin-bottom:3px}
.tw-warn .wh p{font-size:12.5px;color:rgba(255,255,255,.75);line-height:1.45}
.tw-warn .wtech{font-family:var(--mono);font-size:11.5px;color:rgba(255,255,255,.7);background:rgba(0,0,0,.25);border-radius:8px;padding:10px 12px;line-height:1.45;box-shadow:inset 0 0 0 1px rgba(255,255,255,.06);word-break:break-all;user-select:text}
.tw-warn ul{list-style:none;display:flex;flex-direction:column;gap:6px;font-size:12.5px;color:rgba(255,255,255,.75)}
.tw-warn li{display:flex;gap:8px;align-items:flex-start}
.tw-warn li svg{width:14px;height:14px;margin-top:2px;fill:none;stroke:var(--acc);stroke-width:2;stroke-linecap:round;stroke-linejoin:round;flex:none}
.tw-warn label{display:flex;align-items:center;gap:10px;padding:10px 12px;border-radius:9px;background:rgba(255,80,80,.12);box-shadow:inset 0 0 0 1px rgba(255,120,120,.25);font-size:12.5px;color:#fff}
.tw-sheet .btn.danger[disabled]{opacity:.4}
@media (max-width:1180px){.tw-rv .rv-cats{width:262px}.tw-rv .rv-mh .search{min-width:150px;width:150px}}
`);
}

/* ------------------------------------------------------------ flow */
let flow = null, rv = null, timers = [], lastRes = null;
const tickNames = () => { const r = rows[(Math.random() * rows.length) | 0]; return `${G[r.g].name} › ${r.t}`; };

function stage() {
  rows.forEach(r => { r.on = r.orig; });
  recCount = 0;
  rows.forEach(r => { if (r.rec !== null && r.rec !== r.on && r.risk !== 'expert') { r.on = r.rec; recCount++; } });
}
function cards() {
  const vis = rows.filter(visible);
  return AREAS.map(([key, label, icon]) => {
    const all = vis.filter(r => areaOf(r) === key).length;
    return all ? { key, label, icon, value: pending().filter(r => areaOf(r) === key).length, unit: 'to change', sub: `of ${all} settings` } : null;
  }).filter(Boolean);
}
/* Card numbers follow the pending changes (they count down from these while applying). */
function refreshCards() {
  const res = flow && flow.state === 'results' ? lastRes : null; if (!res) return;
  const now = cards();
  res.cards.forEach(c => { const n = now.find(x => x.key === c.key); c.value = n ? n.value : 0; const el = flow.el.querySelector(`.card[data-key="${c.key}"] .cv`); if (el) el.textContent = String(c.value); });
  flow.setOrb('Apply', pending().length ? `${pending().length} changes` : '');
}

function mount(root) {
  style();
  stage();
  flow = S.flow(root, {
    art: 'tweaks',
    title: 'Tweaks',
    landing: { title: 'Tweaks', sub: 'Set up Windows the way you like it. Every change can be undone.', feats: [[IC.taskbar, 'Taskbar and Start'], ['folder', 'File Explorer and menus'], ['undo', 'Undo any change']] },
    scan: { ms: 2600, ticker: tickNames, steps: ['Taskbar and Start', 'File Explorer', 'Look and sound', 'System'] },
    scanningTitle: 'Reading your settings…',
    results: () => {
      stage();
      const total = rows.filter(visible).length;
      return lastRes = recCount
        ? { title: `${recCount} recommended changes`, sub: `Apply them now, or review all ${total} settings first.`, cards: cards(), total: `${recCount} changes` }
        : { title: 'Windows is set up well', sub: `Nothing needs changing. Review all ${total} settings to make Windows yours.`, cards: cards() };
    },
    onReview: key => openReview(key),
    runLabel: 'Apply', runningTitle: 'Applying changes…', runningLabel: '0%',
    run: { perCardMs: 700, ticker: () => { const p = pending(); const r = p[(Math.random() * p.length) | 0]; return r ? `${r.on ? 'Turning on' : 'Turning off'}: ${r.t}` : 'Making a restore point'; } },
    done: () => {
      const ch = pending();
      const restart = ch.some(r => r.needs === 'restart'), signout = ch.some(r => r.needs === 'signout');
      ch.forEach(r => { r.orig = r.on; });
      return {
        sub: `${ch.length} setting${ch.length === 1 ? '' : 's'} changed. ${restart ? 'Restart your PC to finish.' : signout ? 'Sign out to finish.' : 'Each one is in Undo history.'}`,
        stats: [{ value: String(ch.length), label: ch.length === 1 ? 'Setting changed' : 'Settings changed' }, (restart || signout) ? { value: restart ? 'Restart' : 'Sign out', label: 'To finish' } : { value: 'None', label: 'Restart needed' }, { value: 'Created', label: 'Restore point' }],
        historyTitle: 'Tweaks', changes: ch.map(r => [r.t, r.on ? 'Turned on' : 'Turned off'])
      };
    },
    onDone: () => { rows.forEach(r => { r.on = r.orig; }); }
  });
  /* Under the cards: review everything, for when no card is the place to start. */
  const all = S.ui.button('Review all settings', { kind: 'secondary', size: 's', onClick: () => openReview(null) });
  all.classList.add('tw-all');
  flow.el.appendChild(all);
  /* Apply with nothing pending opens the review instead of running an empty apply. */
  flow.el.querySelector('.orb').addEventListener('click', e => {
    if (flow.state === 'results' && !pending().length) { e.stopImmediatePropagation(); openReview(null); }
  }, true);
  S.setNavMeta('tweaks', '');
  /* Tweaks opens from a card in My Tools (owner 2026-12-08); this pill goes back there. Uses the tool panels' style. */
  const back = S.h(`<button type="button" class="tp-back tw-back">${S.icon('chevL')}<span>My Tools</span></button>`);
  back.addEventListener('click', () => { S.sfx.tock(); S.go('tools'); });
  root.appendChild(back);
}

/* ------------------------------------------------------------ review */
function openReview(key) {
  if (rv) return;
  const area = AREAS.find(a => a[0] === key);
  const hasRec = rows.some(r => visible(r) && r.rec !== null && (!area || areaOf(r) === area[0]));
  let filter = hasRec ? 'rec' : 'all', q = '', group = null;
  const inFilter = r => visible(r) && (filter === 'rec' ? r.rec !== null : filter === 'changed' ? r.on !== r.orig : true);
  const groupsNow = () => GROUPS.filter(g => rows.some(r => r.g === g[0] && inFilter(r))).map(g => G[g[0]]);
  const pickGroup = () => {
    const gs = groupsNow();
    const inArea = area ? gs.filter(g => g.area === area[0]) : gs;
    group = (inArea.find(g => rows.some(r => r.g === g.id && r.on !== r.orig)) || inArea[0] || gs[0] || {}).id || null;
  };
  pickGroup();

  const el = S.h(`<div class="rv tw-rv" role="region" aria-label="Tweaks">
    <div class="rv-top"><button type="button" class="rv-back">${S.icon('chevL')}<span>Back</span></button><div class="rv-title">Tweaks</div></div>
    <div class="rv-body"><div class="rv-cats"><div class="tw-cl" role="listbox" aria-label="Settings groups"></div></div><div class="rv-main">
      <div class="rv-mh"><div class="rv-ht"><b></b><span></span></div></div>
      <div class="rv-list"></div></div></div>
    <div class="rv-foot"><div class="rv-sum"><div class="rv-sumt"></div><div class="tw-fd"></div></div>
      <button type="button" class="rv-run" data-primary="1"><i>${S.icon('check')}</i><span>Apply</span></button></div></div>`);
  const top = el.querySelector('.rv-top'), cats = el.querySelector('.tw-cl'), list = el.querySelector('.rv-list'), run = el.querySelector('.rv-run');

  /* top right: Expert mode and the filter (the app's Segmented) */
  const ex = S.h('<div class="tw-ex"><span>Expert mode</span></div>');
  const exT = S.ui.toggle(expert, v => {
    if (v) { exT.set(false); confirmMode(() => { expert = true; exT.set(true); S.store.set('tweaks.expert', true); repaint(); }); return; }
    expert = false; S.store.set('tweaks.expert', false);
    rows.forEach(r => { if (r.risk === 'expert') r.on = r.orig; });
    repaint();
  }, { label: 'Expert mode' });
  ex.appendChild(exT);
  const seg = S.ui.segmented([{ value: 'rec', label: 'Recommended' }, { value: 'all', label: 'All' }, { value: 'changed', label: 'Changed' }], filter, v => { filter = v; q = ''; search.input.value = ''; search.classList.remove('has'); if (!groupsNow().some(g => g.id === group)) pickGroup(); repaint(true); });
  top.append(ex, seg);

  const search = S.ui.search('Search tweaks', v => { q = v.trim().toLowerCase(); renderList(true); renderCats(); });
  el.querySelector('.rv-mh').appendChild(search);

  const discard = S.ui.button('Discard', { kind: 'ghost', onClick: () => { rows.forEach(r => { r.on = r.orig; }); S.sfx.close(); repaint(); } });
  el.querySelector('.rv-foot').insertBefore(discard, run);

  const matches = r => !q || (r.t + ' ' + r.d + ' ' + G[r.g].name).toLowerCase().includes(q);

  function renderCats() {
    cats.innerHTML = '';
    groupsNow().forEach(g => {
      const m = rows.filter(r => r.g === g.id && inFilter(r)).length, n = rows.filter(r => r.g === g.id && r.on !== r.orig).length;
      const on = g.id === group && !q;
      const row = S.h(`<div class="rv-cat${on ? ' on' : ''}${n ? '' : ' zero'}" role="option" tabindex="0" aria-selected="${on}"><span class="ci" style="background:linear-gradient(180deg,${S.mixHex(g.hue, '#ffffff', .18)},${S.mixHex(g.hue, '#000000', .12)})">${S.icon(g.icon)}</span><span class="cn"><b>${S.esc(g.name)}</b><span>${S.esc(g.sub)}</span></span><span class="cs">${n} of ${m}</span></div>`);
      const go = () => { q = ''; search.input.value = ''; search.classList.remove('has'); if (group === g.id) { renderCats(); return; } group = g.id; S.sfx.tock(); renderCats(); renderList(true); };
      row.addEventListener('click', go);
      row.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); go(); } });
      cats.appendChild(row);
    });
    const hid = expert ? 0 : rows.filter(r => r.risk === 'expert').length;
    if (hid) {
      const h = S.h(`<button type="button" class="tw-hid">${S.icon('lock')}<span>${hid} Expert tweaks are hidden. Turn on Expert mode to see them.</span></button>`);
      h.addEventListener('click', () => exT.click());
      el.querySelector('.rv-cats').querySelectorAll('.tw-hid').forEach(x => x.remove());
      el.querySelector('.rv-cats').appendChild(h);
    } else el.querySelectorAll('.tw-hid').forEach(x => x.remove());
  }

  function row(r) {
    const needs = NEEDS[r.needs];
    const it = S.h(`<div class="rv-row tw-r${r.on !== r.orig ? ' pend' : ''}${visible(r) ? '' : ' lock'}" data-id="${r.id}"><span class="ri line">${S.icon(G[r.g].icon)}</span>
      <div class="rn"><b>${S.esc(r.t)}</b><span title="${S.esc(r.d)}">${S.esc(r.d)}</span>${r.risk === 'expert' && EXPERT_INFO[r.id] ? `<span class="wn">${S.esc(EXPERT_INFO[r.id][0])}</span>` : ''}</div><span class="tw-chips"></span></div>`);
    const chips = it.querySelector('.tw-chips');
    if (r.risk !== 'safe') chips.appendChild(S.ui.badge(r.risk === 'moderate' ? 'Moderate' : 'Expert', r.risk));
    if (needs && r.needs !== 'explorer') chips.appendChild(S.ui.badge(needs[0], 'info'));
    const pb = S.ui.badge('Pending', 'pend'); pb.style.display = r.on !== r.orig ? '' : 'none'; chips.appendChild(pb);
    const t = S.ui.toggle(r.on, v => {
      if (r.risk === 'expert' && v !== r.orig) { t.set(r.on); confirmExpert(r, () => set(r, v)); return; }
      set(r, v);
    }, { label: r.t });
    it.appendChild(t);
    it._t = t; it._pb = pb;
    return it;
  }
  function set(r, v) {
    r.on = v;
    const it = list.querySelector(`.tw-r[data-id="${r.id}"]`);
    if (it) { it.classList.toggle('pend', r.on !== r.orig); it._t.set(v); it._pb.style.display = r.on !== r.orig ? '' : 'none'; }
    renderCats(); paintHead(); paintFoot();
  }

  function shown() {
    if (q) return rows.filter(r => visible(r) && matches(r));
    return rows.filter(r => r.g === group && inFilter(r));
  }
  function paintHead() {
    const s = shown(), p = s.filter(r => r.on !== r.orig).length;
    el.querySelector('.rv-ht b').textContent = q ? 'Results' : group ? G[group].name : 'Nothing here';
    el.querySelector('.rv-ht span').textContent = q ? `${s.length} setting${s.length === 1 ? '' : 's'} match “${q}”` : `${s.length} setting${s.length === 1 ? '' : 's'}${p ? `, ${p} to change` : ''}`;
  }
  function renderList(anim) {
    list.innerHTML = '';
    const s = shown();
    paintHead();
    if (!s.length) { list.appendChild(S.h(`<div class="rv-none">${q ? 'No settings match “' + S.esc(q) + '”.' : filter === 'changed' ? 'No changes yet. Turn a switch to add one.' : 'No settings here.'}</div>`)); return; }
    const frag = document.createDocumentFragment();
    if (q) GROUPS.forEach(g => { const l = s.filter(r => r.g === g[0]); if (!l.length) return; frag.appendChild(S.h(`<div class="tw-gh">${S.esc(g[1])}</div>`)); l.forEach(r => frag.appendChild(row(r))); });
    else s.forEach(r => frag.appendChild(row(r)));
    list.appendChild(frag);
    if (anim) list.scrollTop = 0;
  }
  function paintFoot() {
    const p = pending();
    const need = p.some(r => r.needs === 'restart') ? 'A restart is needed to finish.' : p.some(r => r.needs === 'signout') ? 'Signing out is needed to finish.' : p.some(r => r.needs === 'explorer') ? 'File Explorer restarts when you apply.' : 'Nothing changes until you apply.';
    el.querySelector('.rv-sumt').innerHTML = p.length ? `<b>${p.length}</b> change${p.length === 1 ? '' : 's'} to apply` : 'No changes';
    el.querySelector('.tw-fd').textContent = need;
    run.querySelector('span').textContent = p.length ? `Apply ${p.length}` : 'Apply';
    run.disabled = !p.length;
    discard.disabled = !p.length; discard.style.opacity = p.length ? '' : '.45';
  }
  function repaint(anim) { renderCats(); renderList(anim); paintFoot(); }

  function confirmMode(ok) {
    S.sfx.open();
    S.ui.sheet({ title: 'Turn on Expert mode?', body: S.h('<p style="font-size:13px;color:rgba(255,255,255,.78);line-height:1.5">Expert items can break features of Windows or other apps. Turn this on only if you know what each change does. Every change can still be undone.</p>'), width: 440,
      actions: [{ label: 'Cancel', kind: 'secondary' }, { label: 'Turn on Expert mode', kind: 'danger', onClick: () => ok() }] });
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


  /* open / close like the shared review: the flow slides away, the panel slides in; Escape closes it */
  const main = document.getElementById('main'), layer = document.getElementById('reviewLayer');
  layer.innerHTML = ''; layer.appendChild(el); main.classList.add('reviewing'); S.sfx.open();
  const item = { kind: 'review', close: () => close() };
  S._stack.push(item);
  let closed = false;
  function close(then) {
    if (closed) return; closed = true;
    const i = S._stack.indexOf(item); if (i >= 0) S._stack.splice(i, 1);
    main.classList.remove('reviewing'); el.classList.add('closing'); setTimeout(() => el.remove(), 300);
    rv = null; refreshCards();
    if (then) setTimeout(then, 160); else S.sfx.close();
  }
  el.querySelector('.rv-back').addEventListener('click', () => close());
  run.addEventListener('click', () => { if (!pending().length) return; close(() => flow && flow.run()); });
  rv = { el, close };
  repaint(false);
  setTimeout(() => el.querySelector('.rv-back').focus({ preventScroll: true }), 60);
}

S.register('tweaks', {
  mount,
  unmount() { timers.forEach(clearTimeout); timers = []; if (rv) rv.close(); flow = null; },
  _review: key => openReview(key)
});
})();
