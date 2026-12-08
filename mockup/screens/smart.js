/* Spruce prototype v2: Smart Care screen (lane screens-a).
   One scan across Cleanup, Protection, Performance, Applications and My Clutter.
   Uses S.data.cleanup and S.data.protection (from cleanup.js / protection.js) when present. Demo data only. */
(function () {
'use strict';
const S = window.S;
const KB = 1024, MB = 1048576, GB = 1073741824, DAY = 86400000;
const U = 'C:\\Users\\Alex', LA = U + '\\AppData\\Local', RA = U + '\\AppData\\Roaming';
const ago = d => new Date(S.now().getTime() - d * DAY);
function rng(seed) { let a = seed >>> 0 || 1; return () => { a = (a + 0x6D2B79F5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
const IMPACT = { high: { text: 'High impact', kind: 'expert' }, med: { text: 'Medium impact', kind: 'moderate' }, low: { text: 'Low impact', kind: 'safe' } };

/* ------------------------------------------------------------- performance data */
function perf() {
  const st = [
    ['Microsoft Teams', 'Microsoft Corporation, Run key HKCU', 'high', 2.9, true],
    ['Adobe Creative Cloud', 'Adobe Inc., Startup folder', 'high', 3.2, true],
    ['Steam Client Bootstrapper', 'Valve Corporation, Run key HKCU', 'high', 2.6, true],
    ['Discord', 'Discord Inc., Run key HKCU', 'high', 2.1, true],
    ['Spotify', 'Spotify AB, Run key HKCU', 'high', 1.8, true],
    ['Corsair iCUE', 'Corsair Memory, Inc., service + Run key', 'high', 1.9, false],
    ['Epic Games Launcher', 'Epic Games, Inc., Run key HKCU', 'med', 1.4, false],
    ['EA app', 'Electronic Arts, Run key HKLM', 'med', 1.3, false],
    ['Razer Synapse 3', 'Razer Inc., scheduled task at logon', 'med', 1.1, false],
    ['Logi Options+', 'Logitech, Run key HKLM', 'med', .9, false],
    ['Zoom Workplace', 'Zoom Video Communications, Run key HKCU', 'med', .8, false],
    ['Microsoft OneDrive', 'Microsoft Corporation, Run key HKCU', 'low', .6, false],
    ['Google Updater', 'Google LLC, scheduled task at logon', 'low', .3, false],
    ['Realtek Audio Console', 'Realtek Semiconductor, Run key HKLM', 'low', .2, false],
    ['Windows Security notification icon', 'Microsoft Corporation, Run key HKLM', 'low', .1, false],
    ['NVIDIA Broadcast', 'NVIDIA Corporation, Run key HKLM', 'high', 1.7, false],
    ['Docker Desktop', 'Docker Inc., Run key HKCU', 'high', 2.4, false],
    ['Slack', 'Slack Technologies, Run key HKCU', 'med', 1.0, false],
    ['Dropbox', 'Dropbox, Inc., Run key HKCU', 'med', .9, false],
    ['Ubisoft Connect', 'Ubisoft, Run key HKCU', 'med', .7, false],
    ['ShareX', 'ShareX Team, Startup folder', 'low', .4, false],
    ['Greenshot', 'Greenshot, Run key HKCU', 'low', .3, false],
    ['Microsoft Edge Update', 'Microsoft Corporation, scheduled task at logon', 'low', .2, false],
    ['Java Update Scheduler', 'Oracle Corporation, Run key HKLM', 'low', .2, false]
  ].map(([n, d, imp, s, sel], i) => ({ id: 'st' + i, name: n, detail: d, meta: `+${s.toFixed(1)} s at sign-in`, impact: s, badge: IMPACT[imp], icon: S.artIcon(n, null, 28), selected: sel }));
  const bg = [
    ['Phone Link', 'Runs in the background to sync your phone, 84 MB RAM', true], ['Xbox', 'Keeps a background broker for party chat, 61 MB RAM', true],
    ['Microsoft News', 'Refreshes tiles and notifications, 38 MB RAM', true], ['Weather', 'Refreshes the live tile every 30 min, 22 MB RAM', false],
    ['Microsoft To Do', 'Syncs reminders, 41 MB RAM', false], ['Clipchamp', 'Prefetches templates, 55 MB RAM', false],
    ['Microsoft Photos', 'Indexes OneDrive photos, 120 MB RAM', false], ['Copilot', 'Keeps a web view warm, 96 MB RAM', false]
  ].map(([n, d, sel], i) => ({ id: 'bg' + i, name: n, detail: d, meta: sel ? 'Running now' : 'Idle', icon: S.artIcon(n, null, 28), selected: sel }));
  const mt = [
    ['Free up RAM', 'Empties the standby list: 3.2 GB of cached memory', 'about 2 s', true, 'memory'],
    ['Flush DNS cache', '1,204 cached names, last flushed 19 days ago', 'instant', true, 'net'],
    ['Rebuild icon and thumbnail cache', 'Fixes blank or wrong icons; restarts File Explorer', 'about 10 s', true, 'photo'],
    ['Optimize drives', 'TRIM for the NVMe SSD (C:), last run 41 days ago', 'about 1 min', true, 'disk'],
    ['Back up the registry', 'Saves SYSTEM, SOFTWARE and your user hive to %ProgramData%\\Spruce\\RegBackup', 'about 20 s', true, 'archive'],
    ['Clear the Windows Update cache', 'Resets SoftwareDistribution when updates get stuck', 'about 30 s', true, 'refresh'],
    ['Check system files', 'sfc /scannow, repairs damaged Windows files', 'about 15 min', false, 'shield'],
    ['Repair the Windows image', 'DISM /Online /Cleanup-Image /RestoreHealth', 'about 20 min', false, 'gear'],
    ['Reset the network stack', 'Winsock and TCP/IP reset; restart needed', 'restart', false, 'globe'],
    ['Check the disk on next restart', 'chkdsk C: /f before Windows starts', 'restart', false, 'warn']
  ].map(([n, d, t, sel, ic], i) => ({ id: 'mt' + i, name: n, detail: d, meta: t, icon: ic, selected: sel }));
  return [
    { id: 'startup', name: 'Startup items', icon: 'startup', note: '24 items add about 21 s to sign-in', items: st },
    { id: 'background', name: 'Background apps', icon: 'cpu', note: 'Store apps allowed to run when closed', items: bg },
    { id: 'maint', name: 'Maintenance tasks', icon: 'gear', note: 'One-off jobs Clean My Windows runs for you', items: mt }
  ];
}

/* ------------------------------------------------------------- applications data */
function apps() {
  const up = [
    ['7-Zip', 'Igor Pavlov', '7zip.7zip', '24.07', '24.08', 1.6, true],
    ['Notepad++', 'Notepad++ Team', 'Notepad++.Notepad++', '8.7.1', '8.7.4', 4.8, true],
    ['VLC media player', 'VideoLAN', 'VideoLAN.VLC', '3.0.20', '3.0.21', 42, true],
    ['Git', 'The Git Development Community', 'Git.Git', '2.46.2', '2.47.1', 66, true],
    ['Microsoft PowerToys', 'Microsoft Corporation', 'Microsoft.PowerToys', '0.86.0', '0.87.1', 248, true],
    ['Zoom Workplace', 'Zoom Video Communications', 'Zoom.Zoom', '6.2.5', '6.3.0', 92, true],
    ['Microsoft Visual C++ 2015-2022 Redistributable (x64)', 'Microsoft Corporation', 'Microsoft.VCRedist.2015+.x64', '14.40.33810', '14.42.34433', 25, true],
    ['Audacity', 'Audacity Team', 'Audacity.Audacity', '3.6.4', '3.7.1', 38, true],
    ['WinSCP', 'Martin Prikryl', 'WinSCP.WinSCP', '6.3.5', '6.3.6', 11, true],
    ['PuTTY', 'Simon Tatham', 'PuTTY.PuTTY', '0.81', '0.82', 3.6, false],
    ['Node.js LTS', 'OpenJS Foundation', 'OpenJS.NodeJS.LTS', '20.18.0', '22.12.0', 30, false, 'Major version'],
    ['Python 3', 'Python Software Foundation', 'Python.Python.3.13', '3.12.7', '3.13.1', 27, false, 'Major version'],
    ['OBS Studio', 'OBS Project', 'OBSProject.OBSStudio', '30.2.3', '31.0.0', 146, false, 'Major version'],
    ['GIMP', 'The GIMP Team', 'GIMP.GIMP', '2.10.36', '2.10.38', 312, false],
    ['HandBrake', 'The HandBrake Team', 'HandBrake.HandBrake', '1.8.2', '1.9.0', 24, false],
    ['Discord', 'Discord Inc.', 'Discord.Discord', '1.0.9171', '1.0.9173', 92, true],
    ['ShareX', 'ShareX Team', 'ShareX.ShareX', '16.1.0', '17.0.0', 18, false, 'Major version'],
    ['Greenshot', 'Greenshot', 'Greenshot.Greenshot', '1.2.10', '1.3.290', 4.1, false]
  ].map(([n, pub, id, a, b, mb, sel, warn], i) => ({ id: 'up' + i, name: n, detail: `${pub}, winget ${id}`, meta: `${a} → ${b}`, size: Math.round(mb * MB), icon: S.artIcon(n, null, 28), selected: sel, badge: warn ? { text: warn, kind: 'moderate' } : undefined }));
  return [
    { id: 'updates', name: 'Updates', icon: 'download', note: 'Found with winget. Apps that update themselves are left out.', items: up.filter(i => !i.badge) },
    { id: 'major', name: 'Major versions', icon: 'warn', note: 'New major versions can change how an app works. Not chosen for you.', items: up.filter(i => i.badge) }
  ];
}

/* ------------------------------------------------------------- clutter data */
function clutter() {
  const R = rng(31);
  const f = (n, p, s, d, ic, b) => ({ id: 'cf' + (++cid), name: n, detail: S.fmt.mid(p, 62), size: Math.round(s), date: ago(d), icon: ic, selected: false, badge: b });
  let cid = 0;
  const large = [
    f('Win11_24H2_English_x64.iso', U + '\\Downloads', 5.81 * GB, 402, 'archive'), f('ubuntu-24.04.1-desktop-amd64.iso', U + '\\Downloads', 5.72 * GB, 371, 'archive'),
    f('Davinci Resolve project cache', U + '\\Videos\\Resolve\\CacheClip', 4.42 * GB, 214, 'video'), f('GH010442.MP4', 'D:\\GoPro\\2026-10 Trip', 3.91 * GB, 52, 'video'),
    f('Pixel 7 backup 2025-08.zip', U + '\\Documents\\Backups', 3.2 * GB, 486, 'archive'), f('Forza Horizon 5 clips', U + '\\Videos\\Captures', 2.84 * GB, 160, 'video'),
    f('old-laptop-image.vhdx', 'D:\\VMs', 2.61 * GB, 610, 'disk'), f('Lightroom catalog previews.lrdata', U + '\\Pictures\\Lightroom', 2.12 * GB, 288, 'photo'),
    f('node-v18 portable', U + '\\Tools\\node-v18.20.4-win-x64', 1.08 * GB, 530, 'code'), f('Zoom recording 2025-03-14.mp4', U + '\\Documents\\Zoom', 912 * MB, 633, 'video'),
    f('android-studio-2024.1.1.12-windows.exe', U + '\\Downloads', 1.21 * GB, 470, 'download'), f('Adobe_Premiere_Pro_2024_Setup.zip', U + '\\Downloads', 2.04 * GB, 391, 'archive'),
    f('Steam backup (Cyberpunk 2077)', 'D:\\Backups\\Steam', 3.48 * GB, 700, 'game'), f('Wedding raw photos.zip', U + '\\Pictures', 1.74 * GB, 820, 'photo'),
    f('Lo-fi set (stems).wav', U + '\\Music\\Projects', 1.12 * GB, 266, 'music'), f('Visual Studio 2022 layout', 'C:\\VSLayout', 3.84 * GB, 512, 'code')
  ];
  const dl = [];
  ['vlc-3.0.20-win64.exe', 'Discord_Setup_1.0.9175.exe', 'ChromeSetup.exe', 'SteamSetup.exe', 'npp.8.6.9.Installer.x64.exe', '7z2407-x64.exe', 'PowerToysUserSetup-0.86.0-x64.exe', 'ZoomInstallerFull.msi', 'python-3.12.7-amd64.exe', 'Git-2.46.2-64-bit.exe', 'OBS-Studio-30.2.3-Windows-Installer.exe', 'EpicInstaller-17.2.0.msi', 'GoogleDriveSetup.exe', 'Spotify.exe', 'audacity-win-3.6.4-64bit.exe', 'WinSCP-6.3.5-Setup.exe', 'NVIDIA_app_v11.0.1.163.exe', 'Figma Setup.exe']
    .forEach((n, i) => dl.push(f(n, U + '\\Downloads\\' + n, (4 + R() * 180) * MB, 60 + Math.floor(R() * 400), 'download', { text: 'Already installed', kind: 'info' })));
  const dup = [];
  [['IMG_4471.HEIC', 'Pictures\\iPhone import', 3.2], ['IMG_4480.MOV', 'Pictures\\iPhone import', 96], ['Taxes 2024.pdf', 'Documents\\Finance', 2.1], ['Resume 2025.docx', 'Documents', .2], ['wallpaper-4k-mountains.jpg', 'Pictures\\Wallpapers', 8.4], ['setup-guide.pdf', 'Downloads', 12.6], ['DSC_0192.NEF', 'Pictures\\Camera\\2025-06', 28.4], ['DSC_0193.NEF', 'Pictures\\Camera\\2025-06', 27.9], ['Q3 board deck v7.pptx', 'OneDrive\\Work', 38.4], ['song-final-final.mp3', 'Music\\Projects', 9.1], ['family-reunion.mp4', 'Videos', 412], ['logo@2x.png', 'Projects\\portfolio-site\\assets', 1.4]]
    .forEach(([n, p, m], i) => dup.push(f(n.replace(/(\.[^.]+)$/, ' (1)$1'), U + '\\' + p + '\\' + n.replace(/(\.[^.]+)$/, ' (1)$1'), m * MB, 20 + i * 17, 'file', { text: 'Copy', kind: 'info' })));
  return [
    { id: 'large', name: 'Large and old files', icon: 'archive', note: 'Over 1 GB, or not opened in a year', items: large },
    { id: 'downloads', name: 'Installers in Downloads', icon: 'download', note: 'Setups for apps that are already installed', items: dl },
    { id: 'dups', name: 'Duplicates', icon: 'file', note: 'Exact copies. The newest copy is kept.', items: dup }
  ];
}

/* ------------------------------------------------------------- shared rows */
function metaRow(it) {
  return S.h(`<div class="smart-row"><div class="smart-rt"><b>${S.esc(it.name)}</b><span title="${S.esc(it.detail || '')}">${S.esc(it.detail || '')}</span></div><div class="smart-meta">${S.esc(it.meta || '')}</div></div>`);
}

S.css(`
.smart-flow .card{height:190px;padding-top:14px}
.smart-flow .card .card-ok{top:12px;right:12px;width:26px;height:26px}
.smart-flow .card .smart-dial{right:14px;top:auto;bottom:41px}
.smart-flow .card .smart-dial .rl{font-size:10.5px!important}
.smart-flow .card .card-d b{display:none}
.smart-flow .card .card-d{height:40px;align-items:center;margin-top:0;padding-right:50px}
.smart-flow .card.smart-off .smart-dial{opacity:.5}
.smart-flow .card.active .smart-dial{opacity:0;transition:opacity .2s}
.smart-flow .card .card-ok svg{width:14px;height:14px}
.smart-flow .card-v{font-size:27px;margin-top:7px}
.smart-flow .card-s{-webkit-line-clamp:2;margin-top:5px;line-height:1.25}
.smart-reco{position:absolute;left:28px;right:28px;top:424px;display:flex;gap:8px;align-items:stretch;opacity:0;pointer-events:none}
.flow[data-state=results] .smart-reco{opacity:1;pointer-events:auto}
.flow.smart-flow[data-state=landing] .fl-cards,.flow.smart-flow[data-state=scanning] .fl-cards{opacity:0}
.smart-rh{display:flex;flex-direction:column;justify-content:center;gap:2px;width:104px;flex:none;padding-left:4px;font-size:11.5px;color:var(--t3);line-height:1.25}
.smart-rh b{display:flex;align-items:center;gap:6px;font-size:12.5px;color:#fff;font-weight:600}
.smart-rh b i{width:20px;height:20px;border-radius:7px;display:grid;place-items:center;background:linear-gradient(160deg,#FFE08A,#F5A524);flex:none}
.smart-rh b i svg{width:13px;height:13px;fill:none;stroke:#5A3200;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.smart-tip{flex:1 1 0;min-width:0;display:flex;align-items:center;gap:9px;height:52px;padding:0 10px 0 8px;border-radius:14px;text-align:left;
  background:linear-gradient(180deg,rgba(0,0,0,.14),rgba(0,0,0,.22));box-shadow:inset 0 0 0 1px rgba(255,255,255,.11),inset 0 1px 0 rgba(255,255,255,.06);
  transition:background .2s,transform .3s var(--spring);animation:smartUp .55s var(--out) both;animation-delay:var(--dl)}
.smart-tip:hover{background:linear-gradient(180deg,rgba(255,255,255,.08),rgba(255,255,255,.03))}
.smart-tip:active{transform:scale(.97)}
@keyframes smartUp{from{opacity:0;transform:translateY(10px)}to{opacity:1;transform:none}}
.smart-ti{width:32px;height:32px;border-radius:10px;flex:none;display:grid;place-items:center;box-shadow:inset 0 1px 0 rgba(255,255,255,.35),0 4px 10px -4px rgba(0,0,0,.4)}
.smart-ti svg{width:17px;height:17px;fill:none;stroke:#fff;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.smart-tt{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.smart-tt b{font-size:12.5px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
/* Each tip keeps its whole title: it wraps onto a second line when the row is narrow (the detail line stays under it
   and is also in the tooltip). The App wraps its tip titles the same way (SmartCarePage.Tips). */
.smart-tt b{white-space:normal;text-overflow:clip;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;line-height:1.22}
.smart-tt span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.smart-tt span em{font-style:normal;color:var(--t1);font-weight:600}
.smart-tip > svg{width:12px;height:12px;flex:none;fill:none;stroke:var(--t3);stroke-width:2;stroke-linecap:round;stroke-linejoin:round;transition:transform .25s var(--spring)}
.smart-tip:hover > svg{transform:translateX(2px);stroke:#fff}
.smart-row{display:flex;align-items:center;gap:14px;min-width:0}
.smart-rt{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.smart-rt b{font-size:13px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.smart-rt span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.smart-meta{flex:none;font-size:12px;color:var(--t2);font-variant-numeric:tabular-nums;white-space:nowrap}
.rm .smart-tip{animation:none}
`);

/* ------------------------------------------------------------- state */
let flow = null, D = null, cards = null;
const DC = () => S.data && S.data.cleanup, DP = () => S.data && S.data.protection;
function fresh() {
  return {
    clean: DC() ? DC().build() : [],
    priv: DP() ? DP().privacy() : [],
    perf: perf(), apps: apps(), clutter: clutter()
  };
}
const selItems = cats => cats.reduce((a, c) => a.concat(c.items.filter(i => i.selected)), []);
const allItems = cats => cats.reduce((a, c) => a.concat(c.items), []);
const bytes = items => items.reduce((a, i) => a + (typeof i.size === 'number' ? i.size : 0), 0);
const gbVal = b => { let v = +(b / GB).toFixed(2); if (Math.round(v * 100) % 10 === 0) v = +(v + .01).toFixed(2); return v; };

function makeCards() {
  const cleanB = bytes(selItems(D.clean)), privN = selItems(D.priv.filter(c => c.group === 'win')).length, trN = selItems(D.priv.filter(c => c.group === 'traces')).length;
  const perfN = selItems(D.perf).length, upN = selItems(D.apps).length, upAll = allItems(D.apps).length;
  const clB = bytes(selItems(D.clutter)), clAll = bytes(allItems(D.clutter));
  const c = [
    { key: 'cleanup', label: 'Cleanup', icon: 'cleanup', value: gbVal(cleanB), unit: 'GB', sub: `C: is ${Math.round(S.machine.pctUsed('C:') * 100)}% full`, dial: S.machine.pctUsed('C:'), detail: `<span>Disk C: used</span><b>${Math.round(S.machine.pctUsed('C:') * 100)}%</b>`, review: () => review('cleanup') },
    { key: 'protection', label: 'Protection', icon: 'protection', text: 'No threats', doneText: 'Protected', sub: `${privN + trN} privacy fixes`, dial: 1, dialLabel: 'On', detail: '<span>Real-time</span><b>On</b>', review: () => review('protection'), skip: !(privN + trN) },
    { key: 'performance', label: 'Performance', icon: 'performance', value: perfN, unit: perfN === 1 ? 'task' : 'tasks', sub: `${S.data.machine.startup} startup apps`, dial: S.data.machine.memPct / 100, detail: `<span>Memory in use</span><b>${S.data.machine.memPct}%</b>`, review: () => review('performance'), skip: !perfN },
    { key: 'applications', label: 'Applications', icon: 'applications', value: upN, unit: upN === 1 ? 'update' : 'updates', sub: `${S.data.machine.apps - upAll} of ${S.data.machine.apps} apps current`, dial: (S.data.machine.apps - upAll) / S.data.machine.apps, detail: `<span>Apps up to date</span><b>${Math.round((S.data.machine.apps - upAll) / S.data.machine.apps * 100)}%</b>`, review: () => review('applications'), skip: !upN },
    clB ? { key: 'clutter', label: 'My Clutter', icon: 'clutter', value: gbVal(clB), unit: 'GB', sub: 'Moved to Recycle Bin', dial: clB / clAll, detail: `<span>Selected</span><b>${Math.round(clB / clAll * 100)}%</b>`, review: () => review('clutter') }
      : { key: 'clutter', label: 'My Clutter', icon: 'clutter', text: S.fmt.bytes(clAll), doneText: S.fmt.bytes(clAll), sub: 'Review to choose files', dial: 0, dialLabel: '–', detail: '<span>Selected</span><b>none</b>', review: () => review('clutter'), skip: true }
  ];
  if (!cleanB) { c[0].text = 'Clean'; c[0].doneText = 'Clean'; delete c[0].value; c[0].skip = true; }
  if (c[0].value != null && c[0].value < 1) { c[0].value = Math.round(cleanB / MB); c[0].unit = 'MB'; }
  return c;
}
function totals() {
  const freed = bytes(selItems(D.clean)) + bytes(selItems(D.clutter));
  const tasks = selItems(D.perf).length + selItems(D.priv).length;
  return { freed, tasks, updates: selItems(D.apps).length };
}
function resultsTitle() { const t = totals(); return { title: `${S.fmt.bytes(t.freed)} to free, ${t.tasks + t.updates} things to do`, total: S.fmt.bytes(t.freed) }; }

function refresh() {
  if (!flow || flow.state !== 'results') return;
  const next = makeCards();
  next.forEach((f, i) => {
    Object.keys(cards[i]).forEach(k => delete cards[i][k]); Object.assign(cards[i], f);
    const el = flow.el.querySelector(`.card[data-key="${f.key}"]`); if (!el) return;
    el.querySelector('.card-v').innerHTML = f.text != null ? `<span class="cv">${S.esc(f.text)}</span>` : `<span class="cv">${f.unit === 'GB' ? f.value.toFixed(2) : f.value}</span><small>${S.esc(f.unit)}</small>`;
    el.querySelector('.card-s').textContent = f.sub;
    el.classList.toggle('smart-off', !!f.skip);
    paintDial(el, f);
    const cd = el.querySelector('.card-d'); if (cd && f.detail) cd.innerHTML = f.detail;
  });
  const rt = resultsTitle();
  flow.el.querySelector('.fl-title').textContent = rt.title;
  flow.setOrb('Run', rt.total);
  paintRecos();
}

function paintDial(el, c) {
  let r = el.querySelector('.ring');
  if (r && r.dataset.lab !== String(c.dialLabel)) { r.remove(); r = null; }
  if (!r) { r = S.ui.ring(c.dial || 0, { size: 40, stroke: 4, label: c.dialLabel }); r.dataset.lab = String(c.dialLabel); r.classList.add('smart-dial'); el.appendChild(r); }
  else r.set(c.dial || 0);
}

/* ------------------------------------------------------------- reviews */
function review(key) {
  const back = () => refresh();
  const footer = { label: 'Run', onRun: () => { refresh(); setTimeout(() => flow.run(), 60); } };
  if (key === 'cleanup' && DC()) return DC().review(D.clean, { title: 'Cleanup details', back, footer });
  if (key === 'protection' && DP()) return DP().openPrivacyReview(D.priv, { title: 'Protection details', back, footer });
  if (key === 'performance') return S.ui.review({ title: 'Performance details', categories: D.perf, columns: [], renderItem: metaRow, sort: [{ value: 'impact', label: 'Impact' }, { value: 'name', label: 'Name' }], back, footer });
  if (key === 'applications') return S.ui.review({ title: 'App updates', categories: D.apps, columns: ['size'], renderItem: metaRow, back, footer: { label: 'Update', onRun: footer.onRun } });
  if (key === 'clutter') return S.ui.review({ title: 'My Clutter', categories: D.clutter, columns: ['size', 'date'], back, footer });
}

/* ------------------------------------------------------------- recommendations (fixed rules) */
function rules() {
  const out = [];
  const dl = D.clutter.find(c => c.id === 'downloads'), dlB = 38.4 * GB;
  if (dlB > 10 * GB) out.push({ mod: 'clutter', icon: 'folder', title: 'Downloads is 38.4 GB', sub: `<em>${dl.items.length}</em> old installers`, act: 'My Clutter' });
  const st = D.perf.find(c => c.id === 'startup');
  if (st && st.items.length > 10) out.push({ mod: 'performance', icon: 'startup', title: `${st.items.length} startup apps`, sub: 'Add <em>21 s</em> at sign-in', act: 'Performance' });
  out.push({ mod: 'lens', icon: 'disk', title: `C: is ${Math.round(S.machine.pctUsed('C:') * 100)}% full`, sub: `<em>${S.fmt.bytes(S.machine.drive('C:').free)}</em> free of ${Math.round(S.machine.drive('C:').total / GB)} GB`, act: 'Space Lens' });
  const ad = D.priv.length ? allItems(D.priv).find(i => /Advertising ID/.test(i.name)) : null;
  if (ad) out.push({ mod: 'protection', sub2: 'privacy', icon: 'eye', title: 'Advertising ID is on', sub: 'Apps can track you', act: 'Privacy' });
  out.push({ mod: 'tweaks', icon: 'refresh', title: 'Restart pending', sub: 'For <em>KB5048667</em>, Dec 2026', act: 'Tweaks' });
  return out.slice(0, 4);
}
function paintRecos() {
  let box = flow.el.querySelector('.smart-reco');
  if (!box) { box = S.h('<div class="smart-reco"></div>'); flow.el.appendChild(box); }
  const list = rules();
  box.innerHTML = '';
  list.forEach((r, i) => {
    const c = S.colors(r.mod);
    const b = S.h(`<button type="button" class="smart-tip" style="--dl:${640 + i * 70}ms" title="${S.esc(String(r.sub).replace(/<[^>]+>/g, ''))}. Open ${S.esc(r.act)}"><span class="smart-ti" style="background:linear-gradient(150deg,${c[2]},${c[1]})">${S.icon(r.icon)}</span><span class="smart-tt"><b>${S.esc(r.title)}</b><span>${r.sub}</span></span>${S.icon('chevR')}</button>`);
    b.addEventListener('click', () => { S.sfx.tock(); S.go(r.mod, r.sub2); });
    box.appendChild(b);
  });
}

/* ------------------------------------------------------------- ticker */
const TR = rng(77);
const TICKS = [
  () => DC() ? DC().ticker() : 'C:\\Windows\\Temp\\',
  () => ['C:\\Windows\\System32\\svchost.exe', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', 'C:\\Program Files\\Windows Defender\\MsMpEng.exe', 'HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection'][Math.floor(TR() * 4)],
  () => ['Startup: Microsoft Teams', 'Startup: Steam Client Bootstrapper', 'Service: SysMain', 'Task: \\Microsoft\\Windows\\Defrag\\ScheduledDefrag', 'Background app: Phone Link'][Math.floor(TR() * 5)],
  () => 'winget upgrade: ' + ['7zip.7zip', 'Notepad++.Notepad++', 'VideoLAN.VLC', 'Git.Git', 'Microsoft.PowerToys', 'Zoom.Zoom', 'OBSProject.OBSStudio'][Math.floor(TR() * 7)],
  () => U + ['\\Downloads\\', '\\Videos\\Captures\\', '\\Documents\\Backups\\', '\\Pictures\\iPhone import\\'][Math.floor(TR() * 4)] + ['Win11_24H2_English_x64.iso', 'IMG_4471.HEIC', 'Forza clip 2026-11-02.mp4', 'setup.exe'][Math.floor(TR() * 4)]
];
let tickStep = 0;
const ticker = () => TICKS[Math.min(TICKS.length - 1, tickStep)]();

/* ------------------------------------------------------------- screen */
S.register('smart', {
  mount(root) {
    D = fresh();
    let t0 = 0;
    flow = S.flow(root, {
      art: 'smart',
      title: 'Smart Care',
      chips: () => [['clock', `Last Smart Care <b>${S.machine.lastSmartCare()}</b>`], ['disk', `C: <b>${S.machine.freeText('C:')}</b>`], ['shield', 'Defender <b>On</b>']],
      sub: 'One scan checks junk, threats, speed and app updates. Then one button runs the safe fixes.',
      scan: { ms: 5600, ticker: () => { if (!t0) t0 = performance.now(); tickStep = Math.floor((performance.now() - t0) / 1120); return ticker(); }, steps: ['Cleanup', 'Protection', 'Performance', 'Applications', 'My Clutter'] },
      scanningTitle: 'Checking your PC…',
      results: () => {
        t0 = 0; tickStep = 0;
        cards = makeCards();
        const rt = resultsTitle();
        return { title: rt.title, sub: 'Run takes care of the safe items. Open <b>Review details</b> on any card to choose.', total: rt.total, cards };
      },
      runLabel: 'Run', runningTitle: 'Taking care of your PC…',
      run: { perCardMs: 950, ticker: () => { const c = flow.el.querySelector('.card.active'); const k = c ? ['cleanup', 'protection', 'performance', 'applications', 'clutter'].indexOf(c.dataset.key) : 0; tickStep = Math.max(0, k); return ticker(); } },
      onResults: () => {
        cards.forEach(c => { const el = flow.el.querySelector(`.card[data-key="${c.key}"]`); if (el) { el.classList.toggle('smart-off', !!c.skip); paintDial(el, c); } });
        paintRecos();
        const t = totals(); S.setNavMeta('smart', S.fmt.bytes(t.freed));
        if (DC()) S.setNavMeta('cleanup', S.fmt.bytes(bytes(selItems(D.clean))));
      },
      done: () => {
        const t = totals(), gb = t.freed / GB;
        S.setNavMeta('smart', ''); S.setNavMeta('cleanup', '');
        return {
          sub: 'Your PC is cleaner, quieter at sign-in and up to date. A restore point was made first.',
          stats: [{ value: gb >= 1 ? gb.toFixed(2) + ' GB' : Math.round(t.freed / MB) + ' MB', label: 'Freed' }, { value: String(t.tasks), label: 'Tasks run' }, { value: String(t.updates), label: 'Apps updated' }],
          historyTitle: 'Smart Care',
          disk: S.machine.disk(bytes(selItems(D.clean)), 'C:'),
          changes: [['Cleanup', S.fmt.bytes(bytes(selItems(D.clean))) + ' removed'], ['Privacy', selItems(D.priv).length + ' settings changed'], ['Startup items', selItems([D.perf[0]]).map(i => i.name).join(', ') + ' turned off'], ['Maintenance', selItems([D.perf[2]]).map(i => i.name).join(', ')], ['Updates', selItems(D.apps).map(i => i.name + ' ' + i.meta.split(' → ')[1]).join(', ')]]
        };
      },
      onDone: () => { D = fresh(); }
    });
    flow.el.classList.add('smart-flow');
  },
  unmount() { flow = null; }
});
})();
