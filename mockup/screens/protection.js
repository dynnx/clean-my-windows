/* Spruce prototype v2: Protection screen (lane screens-a).
   Two segments: Malware (Microsoft Defender status and scans) and Privacy (settings + browser traces).
   Exposes S.data.protection for Smart Care. Demo data only. */
(function () {
'use strict';
const S = window.S;
const KB = 1024, MB = 1048576, DAY = 86400000;
const U = 'C:\\Users\\Alex', LA = U + '\\AppData\\Local', RA = U + '\\AppData\\Roaming';
function rng(seed) { let a = seed >>> 0 || 1; return () => { a = (a + 0x6D2B79F5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
const ago = (d, h) => new Date(S.now().getTime() - d * DAY - (h || 0) * 3600000);
const RISK = { safe: { text: 'Safe', kind: 'safe', r: 0 }, moderate: { text: 'Moderate', kind: 'moderate', r: 1 }, expert: { text: 'Expert', kind: 'expert', r: 2 } };

/* ------------------------------------------------------------- privacy data */
let pid = 0;
function set(name, detail, risk, from, to, extra) {
  return Object.assign({ id: 'pv' + (++pid), name, detail, risk: RISK[risk].r, rank: 2 - RISK[risk].r, badge: { text: RISK[risk].text, kind: RISK[risk].kind }, from, to, selected: risk === 'safe' }, extra || {});
}
function privacy() {
  pid = 0;
  const cats = [
    { id: 'telemetry', group: 'win', name: 'Windows telemetry', icon: 'net', note: 'What Windows sends to Microsoft about this PC', items: [
      set('Diagnostic data', 'Send only required diagnostic data. HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection AllowTelemetry', 'safe', 'Optional', 'Required'),
      set('Connected User Experiences and Telemetry', 'The DiagTrack service that uploads diagnostic data', 'safe', 'Running', 'Stopped'),
      set('Feedback frequency', 'How often Windows asks for feedback', 'safe', 'Automatic', 'Never'),
      set('Improve inking and typing', 'Sends samples of what you type and write', 'safe', 'On', 'Off'),
      set('Diagnostic data viewer storage', 'Keeps a local copy of uploaded events (up to 1 GB)', 'safe', 'On', 'Off'),
      set('PowerShell 7 telemetry', 'POWERSHELL_TELEMETRY_OPTOUT environment variable', 'safe', 'On', 'Off'),
      set('Device companion app downloads', 'Stops Windows fetching vendor apps and metadata for new devices', 'safe', 'On', 'Off'),
      set('Online speech recognition', 'Voice typing and Narrator dictation stop working offline only', 'moderate', 'On', 'Off'),
      set('Windows Error Reporting upload', 'Crash reports stay on this PC instead of being sent', 'moderate', 'Send', 'Keep local')
    ] },
    { id: 'activity', group: 'win', name: 'Activity history', icon: 'clock', note: 'Apps, files and sites Windows keeps a record of', items: [
      set('Store my activity history on this device', 'Settings > Privacy > Activity history. 1,842 entries kept', 'safe', 'On', 'Off'),
      set('Send my activity history to Microsoft', 'Syncs the timeline to your Microsoft account', 'safe', 'On', 'Off'),
      set('Search history on this device', 'Keeps searches from Start to improve results', 'safe', 'On', 'Off'),
      set('Cloud content search', 'Shows OneDrive and Outlook results in Start search', 'moderate', 'On', 'Off'),
      set('Clipboard history across devices', 'Uploads what you copy to sync with other PCs', 'moderate', 'On', 'Off'),
      set('Recent files in Start, Jump Lists and File Explorer', 'Hides recently opened files everywhere', 'moderate', 'Shown', 'Hidden')
    ] },
    { id: 'ads', group: 'win', name: 'Advertising and suggestions', icon: 'bell', note: 'Ads, tips and apps Windows adds on its own', items: [
      set('Advertising ID', 'Lets apps show personalised ads using a per-user ID', 'safe', 'On', 'Off'),
      set('Tailored experiences', 'Tips and offers based on your diagnostic data', 'safe', 'On', 'Off'),
      set('Tips and suggestions in notifications', 'Get tips and suggestions when using Windows', 'safe', 'On', 'Off'),
      set('Suggested content in Settings', 'Promotions shown at the top of Settings pages', 'safe', 'On', 'Off'),
      set('Silently installed apps', 'Games and apps Windows adds to Start for this account', 'safe', 'Allowed', 'Blocked'),
      set('Recommendations in Start', 'Tips, shortcuts and new apps in the Start menu', 'safe', 'On', 'Off'),
      set('Microsoft Store suggestions in search', 'Store apps recommended when you search in Start', 'safe', 'On', 'Off'),
      set('Lock screen fun facts and tips', 'Text and ads drawn over the lock screen picture', 'safe', 'On', 'Off'),
      set('Welcome experience after updates', 'Full-screen "Let\'s finish setting up" pages', 'safe', 'On', 'Off'),
      set('Edge shopping, pop-ups and telemetry', 'Shopping assistant, follow prompts and Edge diagnostics', 'moderate', 'On', 'Off')
    ] },
    { id: 'location', group: 'win', name: 'Location', icon: 'globe', note: 'Which apps can find where this PC is', items: [
      set('Location services', 'Used by Maps, Weather and 6 other apps', 'moderate', 'On', 'Off'),
      set('Location history', 'Keeps where this PC has been for 24 hours', 'safe', 'On', 'Cleared'),
      set('Let desktop apps access your location', 'Chrome, Zoom and Teams asked in the last 30 days', 'moderate', 'Allowed', 'Blocked'),
      set('Find my device', 'Needed to locate a lost laptop', 'moderate', 'On', 'Off')
    ] },
    { id: 'ai', group: 'win', name: 'Copilot and Recall', icon: 'eye', note: 'Assistants that read what is on screen', items: [
      set('Recall snapshots', 'Takes snapshots of your screen every few seconds. 3.1 GB stored', 'safe', 'On', 'Off'),
      set('Click to Do', 'Reads the screen to suggest actions', 'safe', 'On', 'Off'),
      set('Bing results in Start search', 'Sends what you type in Start to Bing', 'safe', 'On', 'Off'),
      set('Copilot in Windows', 'Taskbar button and Win+C shortcut', 'moderate', 'On', 'Off'),
      set('Copilot in the Edge sidebar', 'Reads the open page when asked', 'moderate', 'On', 'Off'),
      set('Remove Windows AI packages', 'Uninstalls the on-device AI components. Restart needed', 'expert', 'Installed', 'Removed')
    ] }
  ];
  /* one glyph per setting, so long lists scan by shape as well as by name */
  const GLYPH = [[/diagnostic|telemetry|DiagTrack|Error Reporting/i, 'pulse'], [/feedback/i, 'chat'], [/inking|typing/i, 'pen'], [/speech|voice/i, 'mic'], [/PowerShell/i, 'term'],
    [/companion|device/i, 'mouse'], [/activity|timeline|history/i, 'clock'], [/search/i, 'search'], [/clipboard/i, 'cards'], [/recent files/i, 'tile'], [/advertising|tailored/i, 'bag'],
    [/tips|suggest|fun facts|welcome|recommend/i, 'help'], [/installed apps|store/i, 'download'], [/shopping|edge/i, 'globe'], [/location/i, 'map'], [/find my/i, 'phone'],
    [/recall|snapshot|click to do/i, 'camera'], [/bing/i, 'search'], [/copilot/i, 'chat'], [/AI packages/i, 'box']];
  cats.forEach(c => c.items.forEach(i => { const g = GLYPH.find(([re]) => re.test(i.name)); i.icon = S.artGlyph(g ? g[1] : 'gear', 28); }));
  /* browser traces: never ticked by default */
  const R = rng(99);
  const tr = (browser, profiles) => {
    const items = [];
    profiles.forEach(([p, k]) => {
      const n = v => Math.round(v * k * (0.8 + R() * 0.4));
      const h = n(4200), c = n(1250), d = n(320), f = n(480);
      items.push(set(`History, ${p}`, `${S.fmt.num(h)} pages visited since ${ago(n(240) + 30).toLocaleDateString('en-US', { month: 'short', year: 'numeric' })}`, 'moderate', `${S.fmt.num(h)} pages`, 'Cleared', { selected: false }));
      items.push(set(`Cookies, ${p}`, `${S.fmt.num(c)} cookies from ${S.fmt.num(Math.round(c / 6))} sites. You will be signed out of sites`, 'moderate', `${S.fmt.num(c)} cookies`, 'Cleared', { selected: false }));
      items.push(set(`Downloads list, ${p}`, `${S.fmt.num(d)} entries. The files themselves stay`, 'safe', `${S.fmt.num(d)} entries`, 'Cleared', { selected: false }));
      items.push(set(`Form data, ${p}`, `${S.fmt.num(f)} autofill entries. Saved passwords stay`, 'moderate', `${S.fmt.num(f)} entries`, 'Cleared', { selected: false }));
    });
    return items;
  };
  const ic = n => S.artIcon(n, null, 30);
  cats.push({ id: 'tr-edge', group: 'traces', name: 'Microsoft Edge traces', icon: ic('Edge'), note: 'Profiles: Alex (Default), Work', items: tr('Edge', [['Alex', 1], ['Work', .45]]) });
  cats.push({ id: 'tr-chrome', group: 'traces', name: 'Google Chrome traces', icon: ic('Chrome'), note: 'Profiles: Alex, Work, School', items: tr('Chrome', [['Alex', 1.3], ['Work', .6], ['School', .25]]) });
  cats.push({ id: 'tr-firefox', group: 'traces', name: 'Mozilla Firefox traces', icon: ic('Firefox'), note: 'Profile: default-release', items: tr('Firefox', [['default-release', .4]]) });
  cats.push({ id: 'tr-brave', group: 'traces', name: 'Brave traces', icon: ic('Brave'), note: 'Profile: Default', items: tr('Brave', [['Default', .3]]) });
  cats.forEach(c => c.items.forEach(i => { if (!i.icon) i.icon = c.icon; }));
  return cats;
}

const PGROUPS = [
  { key: 'telemetry', label: 'Telemetry', icon: 'net', cats: ['telemetry'] },
  { key: 'activity', label: 'Activity, location', icon: 'clock', cats: ['activity', 'location'] },
  { key: 'ads', label: 'Ads and tips', icon: 'bell', cats: ['ads'] },
  { key: 'ai', label: 'Copilot, Recall', icon: 'eye', cats: ['ai'] },
  { key: 'traces', label: 'Browser traces', icon: 'globe', cats: ['tr-edge', 'tr-chrome', 'tr-firefox', 'tr-brave'] }
];

function renderPrivacyItem(it) {
  return S.h(`<div class="protection-row"><div class="protection-rt"><b>${S.esc(it.name)}</b><span title="${S.esc(it.detail)}">${S.esc(it.detail)}</span></div>
    <div class="protection-st"><span>${S.esc(it.from)}</span>${S.icon('chevR')}<b>${S.esc(it.to)}</b></div></div>`);
}
function openPrivacyReview(cats, opts) {
  return S.ui.review(Object.assign({
    title: 'Privacy details', categories: cats, columns: [],
    sort: [{ value: 'rank', label: 'Recommended' }, { value: 'risk', label: 'Risk' }, { value: 'name', label: 'Name' }],
    renderItem: renderPrivacyItem
  }, opts));
}

/* Defender history (review content) */
const extraHistory = [];
function defenderHistory() {
  const R = rng(4242);
  const blocked = [
    ['PUA:Win32/Presenoker', 'C:\\Users\\Alex\\Downloads\\FreePDFConverter_setup.exe', 'Quarantined', 41, 'moderate'],
    ['Trojan:Script/Wacatac.B!ml', 'C:\\Users\\Alex\\Downloads\\invoice_88213.js', 'Removed', 57, 'expert'],
    ['PUA:Win32/CandyOpen', 'C:\\Users\\Alex\\AppData\\Local\\Temp\\7zS4F21\\setup.exe', 'Removed', 88, 'moderate'],
    ['Behavior:Win32/Persistence.A!ml', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\\Updater', 'Blocked', 112, 'expert'],
    ['Controlled folder access blocked', 'C:\\Program Files\\OldTool\\tool.exe tried to change Documents', 'Blocked', 9, 'safe'],
    ['SmartScreen blocked a download', 'crack-tool-2026.zip from an unknown site', 'Blocked', 23, 'moderate'],
    ['Exploit protection: Edge', 'msedge.exe, mitigation CFG, no action needed', 'Audited', 31, 'safe'],
    ['PUA:Win32/Softcnapp', 'C:\\Users\\Alex\\Downloads\\driver_booster_setup.exe', 'Quarantined', 140, 'moderate']
  ].map(([n, d, st, days, r], i) => ({ id: 'dh' + i, name: n, detail: d, date: ago(days, i * 3), badge: { text: st, kind: r }, icon: 'shield', selected: false }));
  extraHistory.forEach((h, i) => blocked.unshift(Object.assign({ id: 'dx' + i, selected: false, icon: 'shield' }, h)));
  const scans = [];
  for (let i = 0; i < 22; i++) {
    const full = i % 7 === 3, d = i === 0 ? 0 : i * 1.6 + R();
    const items = full ? 1800000 + Math.floor(R() * 200000) : 180000 + Math.floor(R() * 60000);
    scans.push({ id: 'sc' + i, name: (full ? 'Full scan' : i % 3 === 1 ? 'Scheduled quick scan' : 'Quick scan') + ', no threats', detail: `${S.fmt.num(items)} items in ${full ? 48 + Math.floor(R() * 30) + ' min' : Math.floor(2 + R() * 4) + ' min ' + Math.floor(R() * 59) + ' s'}, definitions 1.421.${300 - i * 2}.0`, date: ago(d, 4), icon: 'check', selected: false });
  }
  const excl = [
    ['C:\\Users\\Alex\\Projects', 'Folder exclusion, added by you'], ['C:\\Program Files (x86)\\Steam\\steamapps', 'Folder exclusion, added by you'],
    ['node.exe', 'Process exclusion, added by Visual Studio'], ['.vhdx', 'File type exclusion, added by Hyper-V'], ['D:\\VMs', 'Folder exclusion, added by you']
  ].map(([n, d], i) => ({ id: 'ex' + i, name: n, detail: d, icon: 'ban', selected: false, badge: { text: 'Not scanned', kind: 'moderate' } }));
  return [
    { id: 'blocked', name: 'Protection history', icon: 'shield', note: 'Everything Defender blocked or removed', items: blocked },
    { id: 'scans', name: 'Scan history', icon: 'clock', note: 'Quick, scheduled and full scans', items: scans },
    { id: 'excl', name: 'Exclusions', icon: 'ban', note: 'Places Defender does not scan', items: excl }
  ];
}

S.data = S.data || {};
S.data.protection = { privacy, PGROUPS, openPrivacyReview, renderPrivacyItem, defenderHistory };

/* ------------------------------------------------------------- styles */
S.css(`
.protection-host{position:absolute;inset:0}
.protection-chips{display:flex;flex-wrap:wrap;gap:6px 16px;max-width:410px}
.protection-chip{display:flex;align-items:center;gap:7px;font-size:12.5px;color:var(--t3);white-space:nowrap}
.protection-chip b{color:var(--t2);font-weight:600}
.protection-chip i{width:7px;height:7px;border-radius:50%;background:#5BE39A;box-shadow:0 0 0 2.5px rgba(91,227,154,.2);flex:none}
.protection-chip i.amb{background:#FFC75A;box-shadow:0 0 0 2.5px rgba(255,199,90,.2)}
.protection-chip svg{width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.protection-mode{display:flex}
.protection-mode + .protection-chips,.protection-chips + .protection-mode{margin-top:16px}
.protection-count{position:absolute;left:0;right:0;top:446px;display:flex;justify-content:center;gap:26px;font-size:12px;color:var(--t3);opacity:0;transition:opacity .3s;pointer-events:none}
.flow[data-state=scanning] .protection-count{opacity:1}
.protection-count b{display:block;font-family:var(--font-d);font-size:18px;font-weight:600;color:#fff;font-variant-numeric:tabular-nums;letter-spacing:-.01em;text-align:center}
.protection-count span{text-align:center}
.protection-demo{position:absolute;right:18px;bottom:14px;font-size:11.5px;color:var(--t4);padding:4px 10px;border-radius:6px;opacity:0;pointer-events:none;transition:opacity .3s,color .15s}
.flow[data-state=results] .protection-demo{opacity:1;pointer-events:auto}
.protection-demo:hover{color:var(--t2);background:rgba(255,255,255,.06)}
.flow.protection-threat .fl-cards{opacity:0;transform:translateY(10px);pointer-events:none}
.flow.protection-threat .fl-cards > *{pointer-events:none}
.flow.protection-threat .protection-demo,.flow.protection-threat .protection-comps{opacity:0!important;pointer-events:none}
.protection-comps{position:absolute;left:40px;right:40px;top:414px;display:flex;justify-content:center;flex-wrap:wrap;gap:6px 8px;opacity:0;pointer-events:none;transition:opacity .3s}
.flow[data-state=results] .protection-comps{opacity:1;animation:protectionUp2 .5s .55s var(--out) both}
@keyframes protectionUp2{from{opacity:0;transform:translateY(8px)}to{opacity:1;transform:none}}
.protection-comp{display:inline-flex;align-items:center;gap:7px;height:28px;padding:0 11px 0 10px;border-radius:999px;font-size:11.5px;color:var(--t2);white-space:nowrap;
  background:rgba(0,0,0,.16);box-shadow:inset 0 0 0 1px rgba(255,255,255,.11)}
.protection-comp b{color:#fff;font-weight:600;margin-left:2px}
.protection-comp i{width:7px;height:7px;border-radius:50%;flex:none;background:#5BE39A}
.protection-comp i.k0{background:rgba(255,255,255,.45)}.protection-comp i.k2{background:#FFC75A}
.rm .protection-comps{animation:none!important}
.flow.protection-threat .fl-orbwrap{opacity:.35;pointer-events:none;filter:saturate(.6)}
.protection-tc{position:absolute;left:50%;top:226px;width:700px;margin-left:-350px;border-radius:var(--r-card);padding:18px 18px 16px 20px;display:flex;gap:18px;
  background:linear-gradient(180deg,rgba(40,6,14,.42),rgba(40,6,14,.3));box-shadow:inset 0 0 0 1px rgba(255,150,150,.26),inset 0 1px 0 rgba(255,255,255,.12),0 24px 50px -20px rgba(0,0,0,.6);
  backdrop-filter:blur(24px) saturate(1.2);-webkit-backdrop-filter:blur(24px) saturate(1.2);animation:cardIn .6s var(--spring2) both}
.protection-tc.out{animation:protectionOut .45s var(--ease) both}
@keyframes protectionOut{to{opacity:0;transform:translateY(14px) scale(.98)}}
.protection-ti{width:64px;height:64px;border-radius:18px;flex:none;display:grid;place-items:center;background:linear-gradient(160deg,#FF7A7A,#C4182F);box-shadow:inset 0 1px 0 rgba(255,255,255,.4),0 10px 22px -8px rgba(160,0,20,.7)}
.protection-ti svg{width:34px;height:34px;fill:none;stroke:#fff;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.protection-tb{flex:1;min-width:0}
.protection-th{display:flex;align-items:center;gap:10px}
.protection-th b{font-family:var(--font-d);font-size:18px;font-weight:600;letter-spacing:-.01em}
.protection-tg{display:grid;grid-template-columns:110px 1fr;gap:5px 12px;margin-top:10px;font-size:12.5px}
.protection-tg span{color:var(--t3)}
.protection-tg em{font-style:normal;color:var(--t1);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.protection-ta{display:flex;gap:8px;margin-top:14px;align-items:center}
.protection-ta .protection-prog{flex:1;height:4px;border-radius:4px;background:rgba(255,255,255,.14);overflow:hidden;opacity:0;transition:opacity .2s}
.protection-ta .protection-prog i{display:block;height:100%;width:100%;background:#fff;transform:scaleX(0);transform-origin:0 50%;transition:transform 1.1s var(--out)}
.protection-tc.working .protection-prog{opacity:1}
.protection-tc.working .protection-prog i{transform:none}
.protection-meta{margin-top:auto;display:flex;gap:4px;min-width:0}
.protection-flow .card-s{-webkit-line-clamp:1}
.protection-meta span{display:inline-flex;align-items:center;gap:3px;height:24px;padding:0 10px 0 8px;border-radius:999px;font-size:11.5px;white-space:nowrap;font-weight:600;color:var(--t1);background:rgba(255,255,255,.12)}
.protection-meta svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:2.4;stroke-linecap:round;stroke-linejoin:round}
.protection-meta span.amb{color:#FFE2A0;background:rgba(255,196,60,.16);box-shadow:inset 0 0 0 1px rgba(255,210,110,.24);padding:0 9px}
.card.ok .protection-meta span.amb{display:none}
.protection-risk{margin-top:auto;display:flex;align-items:center;gap:10px;font-size:11.5px;color:var(--t2);font-weight:600;font-variant-numeric:tabular-nums;margin-bottom:6px}
.protection-risk span{display:flex;align-items:center;gap:5px}
.protection-risk i{width:7px;height:7px;border-radius:50%}
.protection-risk .safe i{background:#7DEBB0}.protection-risk .moderate i{background:#FFD36E}.protection-risk .expert i{background:#FF8A84}
.protection-risk em{font-style:normal;font-weight:400;color:var(--t3)}
.protection-risk + .card-r{margin-top:0}
.protection-note{position:absolute;left:50%;top:414px;transform:translateX(-50%);display:flex;align-items:center;gap:12px;height:44px;padding:0 6px 0 8px;border-radius:999px;white-space:nowrap;
  background:linear-gradient(180deg,rgba(0,0,0,.16),rgba(0,0,0,.24));box-shadow:inset 0 0 0 1px rgba(255,255,255,.12);font-size:12.5px;color:var(--t2);opacity:0;pointer-events:none;transition:opacity .3s}
.flow[data-state=results] .protection-note{opacity:1;pointer-events:auto;animation:protectionUp .5s .55s var(--out) both}
@keyframes protectionUp{from{opacity:0;transform:translateX(-50%) translateY(10px)}to{opacity:1;transform:translateX(-50%)}}
.rm .protection-note{animation:none!important}
.protection-note b{color:#fff;font-weight:600;margin-right:6px}
.protection-ni{width:28px;height:28px;border-radius:50%;display:grid;place-items:center;background:rgba(255,196,60,.2);color:#FFD98A}
.protection-ni svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.protection-row{display:flex;align-items:center;gap:14px;min-width:0}
.protection-rt{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.protection-rt b{font-size:13px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.protection-rt span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.protection-st{display:flex;align-items:center;gap:5px;flex:none;font-size:12px;color:var(--t3);font-variant-numeric:tabular-nums}
.protection-st b{color:var(--t1);font-weight:600}
.protection-st svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.rv-row.off .protection-st b{opacity:.5}
.protection-flow .card.protection-dim .card-v{opacity:.62}
.rm .protection-tc{animation:none}
`);

/* ------------------------------------------------------------- malware segment */
const SCAN_PATHS = [
  'C:\\Windows\\System32\\', 'C:\\Windows\\SysWOW64\\', 'C:\\Program Files\\', 'C:\\Program Files (x86)\\', U + '\\Downloads\\', LA + '\\Temp\\',
  RA + '\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\', 'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run\\', 'C:\\ProgramData\\', U + '\\Desktop\\'
];
const FILES = ['ntdll.dll', 'kernel32.dll', 'svchost.exe', 'explorer.exe', 'msedge.exe', 'Discord.exe', 'setup.exe', 'update.exe', 'chrome.dll', 'steam.exe', 'nvcontainer.exe', 'OneDrive.exe', 'Teams.exe', 'python.exe', 'node.exe', 'Code.exe', 'vlc.exe', 'winget.exe', 'mscorlib.ni.dll', 'wininet.dll'];
const TR = rng(55);
const FULLP = ['C:\\Windows\\System32\\ntdll.dll', 'C:\\Windows\\System32\\kernel32.dll', 'C:\\Windows\\System32\\svchost.exe', 'C:\\Windows\\explorer.exe',
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', LA + '\\Discord\\app-1.0.9177\\Discord.exe', 'C:\\Program Files\\Google\\Chrome\\Application\\chrome.dll',
  'C:\\Program Files (x86)\\Steam\\steam.exe', 'C:\\Program Files\\NVIDIA Corporation\\NvContainer\\nvcontainer.exe', LA + '\\Microsoft\\OneDrive\\OneDrive.exe',
  LA + '\\Programs\\Microsoft VS Code\\Code.exe', 'C:\\Program Files\\nodejs\\node.exe', LA + '\\Programs\\Python\\Python313\\python.exe', 'C:\\Program Files\\VideoLAN\\VLC\\vlc.exe',
  'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\clr.dll', 'C:\\Windows\\System32\\wininet.dll', 'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run\\SecurityHealth',
  'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\\Spotify', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\\Discord', U + '\\Downloads\\vlc-3.0.21-win64.exe',
  U + '\\Downloads\\Invoice_2026_118.pdf', U + '\\Downloads\\7z2408-x64.exe', 'C:\\Windows\\System32\\drivers\\nvlddmkm.sys', 'C:\\Windows\\System32\\drivers\\iaStorAC.sys',
  'C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Startup', 'C:\\Windows\\System32\\Tasks\\Microsoft\\Windows\\Defrag\\ScheduledDefrag', 'Memory: process 4812 RuntimeBroker.exe', 'Memory: process 10236 explorer.exe'];
const ptick = () => FULLP[Math.floor(TR() * FULLP.length)];

let host = null, flow = null, seg = 'malware', mode = 'quick', scanned = 0, timers = [], pcats = null, pcards = null;
const T = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };

function mountMalware() {
  scanned = 0;
  const scanCfg = { ms: mode === 'full' ? 7600 : 5200, ticker: () => { scanned += Math.floor(1800 + TR() * (mode === 'full' ? 14000 : 2600)); paintCount(); return ptick(); },
    steps: [] };
  const STEPS = { full: ['Memory', 'Boot sectors', 'Startup locations', 'Registry', 'System files', 'Program files', 'User files', 'Other drives'], quick: ['Memory', 'Startup locations', 'Registry', 'System folders', 'Downloads'] };
  const applyMode = () => { scanCfg.ms = mode === 'full' ? 7600 : 5200; scanCfg.steps = STEPS[mode]; opts.scanningTitle = mode === 'full' ? 'Running a full scan…' : 'Running a quick scan…'; };
  let threatShown = false, threatRemoved = false;
  const opts = {
    art: 'protection',
    title: 'Malware removal',
    sub: 'Microsoft Defender scans this PC. Spruce shows what it finds.',
    scan: scanCfg,
    results: () => ({
      title: 'No threats found', sub: `Defender checked <b>${S.fmt.num(scanned)}</b> items. Your definitions are a day old.`,
      total: 'definitions',
      cards: [
        { key: 'threats', label: 'Threats', icon: 'shield', text: 'None', sub: `${mode === 'full' ? 'Full' : 'Quick'} scan finished`, skip: true },
        { key: 'rtp', label: 'Real-time', icon: 'eye', text: 'On', sub: 'Microsoft Defender', skip: true },
        { key: 'defs', label: 'Definitions', icon: 'download', text: '1 day old', doneText: 'Today', sub: 'Version 1.421.318.0' },
        { key: 'fw', label: 'Firewall', icon: 'lock', text: 'On', sub: 'Windows Firewall', skip: true },
        { key: 'hist', label: 'History', icon: 'clock', text: '8 events', sub: 'Last block 9 days ago', skip: true, review: openHistory }
      ]
    }),
    runLabel: 'Update', runningTitle: 'Updating definitions…', run: { perCardMs: 1600, ticker: () => 'Downloading mpam-fe.exe, ' + (1 + Math.floor(TR() * 61)) + '.4 MB of 62.1 MB' },
    onResults: () => {
      const meta = {
        threats: `<span>${S.icon('check')}${S.fmt.num(scanned)} items</span>`,
        rtp: `<span>${S.icon('check')}Cloud, tamper, PUA</span>`,
        defs: `<span class="amb">Update ready, 62 MB</span>`,
        fw: `<span>${S.icon('check')}All 3 networks</span>`
      };
      Object.keys(meta).forEach(k => { const c = flow.el.querySelector(`.card[data-key="${k}"]`); if (c) c.appendChild(S.h(`<div class="protection-meta">${meta[k]}</div>`)); });
    },
    done: () => ({
      title: threatRemoved ? 'Threat removed' : 'Your PC is protected',
      sub: threatRemoved ? 'The file was removed and Defender is up to date.' : 'No threats, and Defender now has today\'s definitions.',
      stats: [{ value: threatRemoved ? '1' : '0', label: 'Threats removed' }, { value: S.fmt.num(scanned), label: 'Items scanned' }, { value: '1.421.342.0', label: 'Definitions' }],
      historyTitle: 'Malware scan', changes: [['Defender definitions', '1.421.318.0 to 1.421.342.0']].concat(threatRemoved ? [['Removed Trojan:Win32/Wacatac.B!ml', 'SetupFree_Crack.exe, quarantined']] : [])
    }),
    onDone: () => { remountMalware(); }
  };
  applyMode();
  flow = S.flow(host, opts);
  flow.el.classList.add('protection-flow');
  const chips = S.h(`<div class="protection-chips">
    <span class="protection-chip"><i></i><span>Real-time protection <b>On</b></span></span>
    <span class="protection-chip"><i class="amb"></i><span>Definitions <b>1.421.318.0</b>, yesterday 8:02 PM</span></span>
    <span class="protection-chip">${S.icon('clock')}<span>Last quick scan <b>3 days ago</b></span></span>
    <span class="protection-chip">${S.icon('lock')}<span>Firewall <b>On</b></span></span></div>`);
  const md = S.h('<div class="protection-mode"></div>');
  md.appendChild(S.ui.segmented([{ value: 'quick', label: 'Quick scan, about 3 min' }, { value: 'full', label: 'Full scan, about 50 min' }], mode, v => { mode = v; applyMode(); }));
  (flow.extra || flow.el).append(md, chips);
  const cnt = S.h(`<div class="protection-count"><span><b class="pc-n">0</b>Items scanned</span><span><b>0</b>Threats</span><span><b class="pc-t">0:00</b>Elapsed</span></div>`);
  flow.el.appendChild(cnt);
  /* Defender components under the result cards */
  const comps = S.h(`<div class="protection-comps">${[
    ['Cloud-delivered protection', 'On', 1], ['Tamper protection', 'On', 1], ['Controlled folder access', 'Off', 0],
    ['Smart App Control', 'Evaluation', 2]
  ].map(([n, v, k]) => `<span class="protection-comp"><i class="k${k}"></i>${S.esc(n)}<b>${S.esc(v)}</b></span>`).join('')}</div>`);
  flow.el.appendChild(comps);
  /* the threat demo for walkthroughs: a quiet link under the results */
  const demo = S.h('<button type="button" class="protection-demo">Show a demo threat</button>');
  demo.addEventListener('click', () => showThreat());
  flow.el.appendChild(demo);

  function showThreat() {
    if (threatShown) return; threatShown = true;
    S.sfx.error();
    flow.el.classList.add('protection-threat');
    flow.el.querySelector('.fl-title').textContent = '1 threat found';
    flow.el.querySelector('.fl-sub').textContent = 'Demo only. This shows how removal works; your PC is fine.';
    const tc = S.h(`<div class="protection-tc"><div class="protection-ti">${S.icon('warn')}</div><div class="protection-tb">
      <div class="protection-th"><b>Trojan:Win32/Wacatac.B!ml</b></div>
      <div class="protection-tg"><span>File</span><em title="${S.esc(U)}\\Downloads\\SetupFree_Crack.exe">${S.esc(U)}\\Downloads\\SetupFree_Crack.exe</em>
      <span>What it does</span><em>Downloads other programs and changes startup settings</em>
      <span>Detected</span><em>Today at 9:41 AM by Microsoft Defender (machine learning)</em>
      <span>Status</span><em>Active, not running</em></div>
      <div class="protection-ta"></div></div></div>`);
    tc.querySelector('.protection-th').appendChild(S.ui.badge('Severe', 'expert'));
    const ta = tc.querySelector('.protection-ta');
    const prog = S.h('<div class="protection-prog"><i></i></div>');
    const rm = S.ui.button('Remove', { kind: 'danger', icon: 'trash', onClick: () => remove('Removed') });
    const qu = S.ui.button('Quarantine', { kind: 'secondary', icon: 'lock', onClick: () => remove('Quarantined') });
    const al = S.ui.button('Allow on device', { kind: 'ghost', onClick: e => S.ui.menu(e.currentTarget, [{ header: 'Allowing a severe threat is not recommended' }, { label: 'Allow anyway', danger: true, onClick: () => remove('Allowed') }, { label: 'Cancel' }], { side: 'top' }) });
    ta.append(rm, qu, al, prog);
    flow.el.appendChild(tc);
    function remove(how) {
      tc.classList.add('working'); [rm, qu, al].forEach(b => b.disabled = true); S.sfx.sweep();
      T(() => {
        tc.classList.add('out'); S.sfx.found();
        threatRemoved = how !== 'Allowed';
        extraHistory.push({ name: 'Trojan:Win32/Wacatac.B!ml', detail: U + '\\Downloads\\SetupFree_Crack.exe (demo)', date: S.now(), badge: { text: how, kind: how === 'Allowed' ? 'moderate' : 'expert' } });
        T(() => {
          tc.remove(); flow.el.classList.remove('protection-threat');
          flow.el.querySelector('.fl-title').textContent = how === 'Allowed' ? 'Threat allowed' : 'Threat ' + how.toLowerCase();
          flow.el.querySelector('.fl-sub').textContent = how === 'Allowed' ? 'Defender will skip this file. Undo it in Exclusions.' : how === 'Removed' ? 'Defender deleted the file and cleaned its startup entry.' : 'The file is locked away. Restore it from history within 30 days.';
          const th = flow.el.querySelector('.card[data-key="threats"]');
          if (th) { th.querySelector('.cv').textContent = how === 'Allowed' ? '1 allowed' : '0 left'; th.querySelector('.card-s').textContent = '1 ' + how.toLowerCase() + ' just now'; }
          S.ui.toast(how === 'Allowed' ? 'SetupFree_Crack.exe was allowed on this device.' : 'SetupFree_Crack.exe was ' + how.toLowerCase() + '.', { kind: how === 'Allowed' ? 'warn' : 'ok', action: { label: 'History', onClick: openHistory } });
          threatShown = false;
        }, 420);
      }, 1200);
    }
  }
  function openHistory() {
    S.ui.review({ title: 'Defender history', categories: defenderHistory(), columns: ['date'], sort: [{ value: 'date', label: 'Date' }, { value: 'name', label: 'Name' }], footer: { label: 'Clear selected', onRun: sel => S.ui.toast(`${sel.length} history entr${sel.length === 1 ? 'y' : 'ies'} cleared.`, { kind: 'ok' }) }, back: () => {} });
  }
  let t0 = 0;
  function paintCount() {
    if (!t0 || flow.state !== 'scanning') t0 = performance.now();
    const n = cnt.querySelector('.pc-n'), t = cnt.querySelector('.pc-t');
    n.textContent = S.fmt.num(scanned);
    const sec = Math.floor((performance.now() - t0) / 1000) * (mode === 'full' ? 23 : 3) + Math.floor(scanned / 9000);
    t.textContent = Math.floor(sec / 60) + ':' + String(sec % 60).padStart(2, '0');
  }
}
function remountMalware() { host.innerHTML = ''; mountMalware(); }

/* ------------------------------------------------------------- privacy segment */
const PTICK = [
  'HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager',
  'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\location', 'HKCU\\Software\\Policies\\Microsoft\\Windows\\WindowsCopilot', 'HKCU\\Software\\Policies\\Microsoft\\Windows\\WindowsAI',
  LA + '\\Microsoft\\Edge\\User Data\\Default\\History', LA + '\\Google\\Chrome\\User Data\\Default\\Network\\Cookies', LA + '\\Google\\Chrome\\User Data\\Profile 2\\Web Data',
  LA + '\\ConnectedDevicesPlatform\\L.Alex\\ActivitiesCache.db', 'Service DiagTrack (Connected User Experiences and Telemetry)', LA + '\\CoreAIPlatform.00\\UKP\\ukg.db'
];
const ptick2 = () => PTICK[Math.floor(TR() * PTICK.length)];
const selIn = keys => pcats.filter(c => keys.includes(c.id)).reduce((a, c) => a + c.items.filter(i => i.selected).length, 0);
const allIn = keys => pcats.filter(c => keys.includes(c.id)).reduce((a, c) => a + c.items.length, 0);
function pcard(g) {
  const n = selIn(g.cats), all = allIn(g.cats);
  const c = { key: g.key, label: g.label, icon: g.icon, review: () => openReview(g.cats[0]) };
  if (!n) { c.text = g.key === 'traces' ? `${all} found` : 'Fine'; c.sub = g.key === 'traces' ? 'Not selected' : 'Nothing selected'; c.skip = true; c.doneText = c.text; return c; }
  c.value = n; c.unit = n === 1 ? 'fix' : 'fixes'; c.skip = false;
  c.sub = `${n} of ${all} selected`;
  return c;
}
function presults() {
  pcards = PGROUPS.map(pcard);
  const n = pcards.reduce((a, c) => a + (c.value || 0), 0);
  return { title: `${n} privacy fixes ready`, sub: 'Each fix can be undone. Browser traces are never chosen for you.', total: `${n} items`, cards: pcards };
}
function prefresh() {
  if (!flow || flow.state !== 'results') return;
  const fresh = PGROUPS.map(pcard);
  fresh.forEach((f, i) => {
    Object.keys(pcards[i]).forEach(k => delete pcards[i][k]); Object.assign(pcards[i], f);
    const el = flow.el.querySelector(`.card[data-key="${f.key}"]`); if (!el) return;
    el.querySelector('.card-v').innerHTML = f.text != null ? `<span class="cv">${S.esc(f.text)}</span>` : `<span class="cv">${f.value}</span><small>${f.unit}</small>`;
    el.querySelector('.card-s').textContent = f.sub; el.classList.toggle('protection-dim', !!f.skip); paintRisk(el, f.key);
  });
  const n = pcards.reduce((a, c) => a + (c.value || 0), 0);
  flow.el.querySelector('.fl-title').textContent = `${n} privacy fixes ready`;
  flow.setOrb('Protect', `${n} items`);
}
function paintRisk(el, key) {
  const g = PGROUPS.find(x => x.key === key), items = pcats.filter(c => g.cats.includes(c.id)).reduce((a, c) => a.concat(c.items), []);
  const n = k => items.filter(i => i.badge.kind === k).length;
  let m = el.querySelector('.protection-risk'); if (!m) { m = S.h('<div class="protection-risk"></div>'); el.insertBefore(m, el.querySelector('.card-r')); }
  m.innerHTML = [['safe', n('safe')], ['moderate', n('moderate')], ['expert', n('expert')]].filter(x => x[1]).map(([k, v]) => `<span class="${k}"><i></i>${v}</span>`).join('') + `<em>by risk</em>`;
}
function openReview(catId) {
  openPrivacyReview(pcats, { initial: catId, back: prefresh, footer: { label: 'Protect', onRun: () => { prefresh(); setTimeout(() => flow.run(), 60); } } });
}
function mountPrivacy() {
  pcats = privacy();
  flow = S.flow(host, {
    art: 'privacy',
    title: 'Privacy',
    sub: 'Turn off telemetry, ads and tracking in Windows, and clear browser traces when you choose.',
    scan: { ms: 3800, ticker: ptick2, steps: ['Telemetry', 'Activity history', 'Ads and suggestions', 'Location', 'Copilot and Recall', 'Browser traces'] },
    scanningTitle: 'Checking privacy settings…',
    results: presults,
    runLabel: 'Protect', runningTitle: 'Protecting your privacy…', run: { perCardMs: 760, ticker: ptick2 },
    onResults: () => { pcards.forEach(c => { const el = flow.el.querySelector(`.card[data-key="${c.key}"]`); if (!el) return; if (c.skip) el.classList.add('protection-dim'); paintRisk(el, c.key); }); },
    done: () => {
      const sel = pcats.reduce((a, c) => a.concat(c.items.filter(i => i.selected).map(i => [c, i])), []);
      const tr = sel.filter(([c]) => c.group === 'traces').length;
      return {
        title: S.state.holiday ? 'Merry and private!' : 'Privacy protected',
        sub: 'A restore point was made first. Every change is listed in Undo history.',
        stats: [{ value: String(sel.length - tr), label: 'Settings changed' }, { value: String(tr), label: 'Traces cleared' }, { value: 'Created', label: 'Restore point' }],
        historyTitle: 'Privacy', changes: sel.slice(0, 40).map(([, i]) => [i.name, `${i.from} to ${i.to}`])
      };
    },
    onDone: () => { pcats = privacy(); }
  });
  flow.el.classList.add('protection-flow');
  const chips = S.h(`<div class="protection-chips">
    <span class="protection-chip">${S.icon('sliders')}<span><b>35</b> Windows settings</span></span>
    <span class="protection-chip">${S.icon('globe')}<span><b>4</b> browsers, <b>7</b> profiles</span></span>
    <span class="protection-chip">${S.icon('undo')}<span>Every change can be undone</span></span></div>`);
  (flow.extra || flow.el).appendChild(chips);
  const note = S.h(`<div class="protection-note"><span class="protection-ni">${S.icon('eye')}</span><span><b>Recall is on</b>It has saved 3.1 GB of screen snapshots since October.</span></div>`);
  note.appendChild(S.ui.button('Review', { kind: 'secondary', size: 's', onClick: () => openReview('ai') }));
  flow.el.appendChild(note);
}

function mountSeg() {
  host.innerHTML = ''; flow = null;
  if (seg === 'malware') mountMalware(); else mountPrivacy();
}

S.register('protection', {
  mount(root, sub) {
    if (sub === 'privacy' || sub === 'malware') seg = sub;
    host = S.h('<div class="protection-host"></div>');
    root.appendChild(host);
    S.toolbar(root, [{ id: 'malware', label: 'Malware', icon: 'shield', active: seg === 'malware' }, { id: 'privacy', label: 'Privacy', icon: 'eye', active: seg === 'privacy' }].map(x => Object.assign(x, {
      onClick: id => { if (id === seg) return; seg = id; timers.forEach(clearTimeout); timers = []; host.classList.add('protection-swap'); mountSeg(); }
    })));
    mountSeg();
  },
  unmount() { timers.forEach(clearTimeout); timers = []; flow = null; host = null; }
});
})();
