/* App Installer (brief 2): a searchable, categorised grid of apps. Each card shows the app's real icon
   (assets/art/apps/<catalogId>.png, the owner's call; credits in assets/art/apps/SOURCES.md). Click cards to select
   them (a glowing check), then the floating "Install Selected (X)" installs them one at a time through winget,
   silently, with each app's own progress. Mirrors src/Spruce.App/Pages/InstallerPage.cs over InstallerViewModel and
   src/Spruce.Client/Catalog/InstallCatalog.cs: the same 52 apps, ids, winget ids, descriptions (Strings.resw) and
   presets. The prototype has no winget, so the progress is simulated here; the App shows winget's real progress. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* catalog order; hue = InstallerPage.CategoryHues[index]: amber, green, blue, pink, cyan, violet */
const CATS = [
  { id: 'tweak', name: 'Tweaking & hardware', hue: '#F59E0B' },
  { id: 'gaming', name: 'Gaming launchers & chat', hue: '#22C55E' },
  { id: 'browsers', name: 'Browsers', hue: '#3B82F6' },
  { id: 'media', name: 'Media & essentials', hue: '#EC4899' },
  { id: 'runtimes', name: 'Runtimes & drivers', hue: '#06B6D4' },
  { id: 'dev', name: 'Development & other', hue: '#8B5CF6' }
];
/* InstallCatalog.Presets */
const PRESETS = [
  { name: 'Essentials', desc: 'A browser, media player, archiver, file search, screenshots and a text editor.', ids: ['c-firefox', 'c-vlc', 'c-7zip', 'c-everything', 'c-sharex', 'c-notepadpp'] },
  { name: 'Gaming', desc: 'Steam, Discord, the Visual C++ and DirectX runtimes, Afterburner and RivaTuner.', ids: ['c-steam', 'c-discord', 'c-vcredist-x64', 'c-vcredist-x86', 'c-directx', 'c-afterburner', 'c-rtss'] },
  { name: 'Tweaking', desc: 'Startup and uninstall tools, hardware details and sensors, and PowerToys.', ids: ['c-autoruns', 'c-revo', 'c-hwinfo', 'c-cpuz', 'c-gpuz', 'c-crystaldiskinfo', 'c-powertoys'] },
  { name: 'Developer', desc: 'Editor, Git, terminal and runtimes.', ids: ['c-vscode', 'c-git', 'c-terminal', 'c-pwsh', 'c-node', 'c-python', 'c-powertoys'] }
];
/* InstallCatalog.Apps: [catalog id, name, winget id, description, download size (demo), installed on the demo PC?] */
const APPS = {
  tweak: [
    ["c-autoruns", "Autoruns", "Microsoft.Sysinternals.Autoruns", "Microsoft Sysinternals: every program, service and driver that starts with Windows, and where it is set.", "3 MB"],
    ["c-revo", "Revo Uninstaller", "RevoUninstaller.RevoUninstaller", "Uninstaller that also looks for the files and registry entries an app leaves behind.", "25 MB"],
    ["c-nvidia-profile-inspector", "NVIDIA Profile Inspector", "Orbmu2k.nvidiaProfileInspector", "Edits NVIDIA driver profiles, including settings the NVIDIA control panel doesn't show. NVIDIA cards only.", "1 MB"],
    ["c-afterburner", "MSI Afterburner", "Guru3D.Afterburner", "Graphics card clocks, fan curves and an in-game monitor. Works with most cards, not only MSI's.", "54 MB"],
    ["c-rtss", "RivaTuner Statistics Server", "Guru3D.RTSS", "Frame rate limiter and the on-screen display MSI Afterburner uses.", "48 MB"],
    ["c-cpuz", "CPU-Z", "CPUID.CPU-Z", "Processor, motherboard and memory details, including memory timings.", "3 MB"],
    ["c-gpuz", "GPU-Z", "TechPowerUp.GPU-Z", "Graphics card model, clocks, sensors and BIOS version.", "10 MB"],
    ["c-hwinfo", "HWiNFO64", "REALiX.HWiNFO", "Detailed hardware report and live sensors: temperatures, voltages and fan speeds.", "12 MB"],
    ["c-crystaldiskinfo", "CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", "Each drive's S.M.A.R.T. health data and temperature.", "6 MB", true],
    ["c-ddu", "Display Driver Uninstaller", "Wagnardsoft.DisplayDriverUninstaller", "Removes graphics drivers completely before a clean reinstall. Best run in Safe Mode.", "2 MB"],
    ["c-processlasso", "Process Lasso", "BitSum.ProcessLasso", "Sets process priorities and CPU affinity automatically, and keeps them that way.", "9 MB"],
    ["c-parkcontrol", "ParkControl", "BitSum.ParkControl", "Bitsum's tool for the power plan's core parking and processor performance settings.", "4 MB"],
    ["c-winaero", "Winaero Tweaker", "winaero.tweaker", "Hundreds of Windows settings in one place, many of them hidden. Each change can be reset.", "4 MB"],
    ["c-powertoys", "PowerToys", "Microsoft.PowerToys", "Extra tools for Windows from Microsoft", "260 MB"],
    ["c-explorerpatcher", "ExplorerPatcher", "valinet.ExplorerPatcher", "Brings back the Windows 10 taskbar and Start menu on Windows 11. It patches Explorer, so a Windows update can break it.", "5 MB"],
    ["c-windhawk", "Windhawk", "RamenSoftware.Windhawk", "Installs small community mods for Windows and apps. Read what a mod does before turning it on.", "30 MB"]
  ],
  gaming: [
    ["c-steam", "Steam", "Valve.Steam", "PC games store and launcher", "3 MB", true],
    ["c-epic", "Epic Games Launcher", "EpicGames.EpicGamesLauncher", "Epic Games store", "180 MB"],
    ["c-battlenet", "Battle.net", "Blizzard.BattleNet", "Blizzard's launcher and store.", "5 MB"],
    ["c-eaapp", "EA app", "ElectronicArts.EADesktop", "Electronic Arts' launcher and store (it replaced Origin).", "250 MB"],
    ["c-ubisoft", "Ubisoft Connect", "Ubisoft.Connect", "Ubisoft's launcher and store.", "120 MB"],
    ["c-gog", "GOG Galaxy", "GOG.Galaxy", "GOG's launcher. It can also list games from other stores.", "210 MB"],
    ["c-discord", "Discord", "Discord.Discord", "Voice and text chat", "96 MB"],
    ["c-obs", "OBS Studio", "OBSProject.OBSStudio", "Screen recording and streaming", "140 MB"],
    ["c-parsec", "Parsec", "Parsec.Parsec", "Low-latency remote desktop for playing or working on another PC.", "14 MB"]
  ],
  browsers: [
    ["c-brave", "Brave", "Brave.Brave", "Browser that blocks ads and trackers", "120 MB"],
    ["c-chrome", "Google Chrome", "Google.Chrome", "Google's browser", "110 MB"],
    ["c-firefox", "Firefox", "Mozilla.Firefox", "Fast, private browser from Mozilla", "68 MB"],
    ["c-zen", "Zen Browser", "Zen-Team.Zen-Browser", "Firefox-based browser with vertical tabs and a minimal layout.", "80 MB"],
    ["c-vivaldi", "Vivaldi", "Vivaldi.Vivaldi", "Chromium-based browser with many tab and layout options.", "105 MB"]
  ],
  media: [
    ["c-vlc", "VLC media player", "VideoLAN.VLC", "Plays almost any video or audio file", "42 MB"],
    ["c-7zip", "7-Zip", "7zip.7zip", "Open and make archives", "2 MB", true],
    ["c-nanazip", "NanaZip", "M2Team.NanaZip", "7-Zip with the Windows 11 context menu built in.", "8 MB"],
    ["c-everything", "Everything", "voidtools.Everything", "Instant file name search", "2 MB"],
    ["c-sharex", "ShareX", "ShareX.ShareX", "Screenshots and screen recording", "9 MB"],
    ["c-notepadpp", "Notepad++", "Notepad++.Notepad++", "Text and code editor", "5 MB"],
    ["c-qbittorrent", "qBittorrent", "qBittorrent.qBittorrent", "Open-source BitTorrent client without ads.", "35 MB"],
    ["c-spotify", "Spotify", "Spotify.Spotify", "Music and podcasts", "95 MB"]
  ],
  runtimes: [
    ["c-vcredist-x64", "Visual C++ 2015-2022 (x64)", "Microsoft.VCRedist.2015+.x64", "Microsoft Visual C++ 2015-2022 runtime (64-bit). Many games need it. There is no official all-in-one; older versions are separate.", "25 MB", true],
    ["c-vcredist-x86", "Visual C++ 2015-2022 (x86)", "Microsoft.VCRedist.2015+.x86", "The same Visual C++ runtime for 32-bit apps and games. 64-bit Windows usually needs both.", "14 MB"],
    ["c-directx", "DirectX End-User Runtime", "Microsoft.DirectX", "Microsoft's DirectX End-User Runtime: the older DirectX 9-11 files some games still need.", "95 MB"],
    ["c-dotnet-desktop-8", ".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", "Microsoft .NET Desktop Runtime 8 (long-term support), for Windows apps built on .NET 8.", "55 MB"],
    ["c-dotnet-desktop-9", ".NET Desktop Runtime 9", "Microsoft.DotNet.DesktopRuntime.9", "Microsoft .NET Desktop Runtime 9, for Windows apps built on .NET 9.", "56 MB"]
  ],
  dev: [
    ["c-vscode", "Visual Studio Code", "Microsoft.VisualStudioCode", "Code editor", "98 MB"],
    ["c-git", "Git", "Git.Git", "Version control", "64 MB"],
    ["c-terminal", "Windows Terminal", "Microsoft.WindowsTerminal", "Tabs for PowerShell, Command Prompt and WSL", "30 MB", true],
    ["c-pwsh", "PowerShell 7", "Microsoft.PowerShell", "The current PowerShell", "105 MB"],
    ["c-node", "Node.js LTS", "OpenJS.NodeJS.LTS", "JavaScript runtime", "30 MB"],
    ["c-python", "Python 3.12", "Python.Python.3.12", "Python runtime", "27 MB"],
    ["c-keepass", "KeePassXC", "KeePassXCTeam.KeePassXC", "Offline password manager", "40 MB"],
    ["c-sumatra", "SumatraPDF", "SumatraPDF.SumatraPDF", "Small, fast PDF reader", "7 MB"],
    ["c-audacity", "Audacity", "Audacity.Audacity", "Record and edit audio", "40 MB"]
  ]
};
const ALL = [];
CATS.forEach(c => APPS[c.id].forEach(([id, name, wid, desc, size, installed]) => ALL.push({ cat: c.id, id, name, wid, desc, size, installed: !!installed, state: installed ? 'installed' : 'idle', p: 0 })));

/* phase: 'browse' (pick apps), 'run' (installing), 'done' (finished, until Done) */
let root = null, cat = 'all', query = '', timers = [], phase = 'browse', cancelled = false, els = null, run = [];
const sel = new Set();
const later = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
const rm = () => S.state.reduceMotion;

/* the app's own icon, from the repo's assets (the App ships the same files next to the exe) */
const icon = a => `<img class="gc-app" src="../assets/art/apps/${S.esc(a.id)}.png" alt="" draggable="false">`;
const installing = () => phase === 'run';

function render() {
  root.innerHTML = '';
  const el = S.h(`<div class="gp inst-gp"><div class="gp-head"><div class="gp-ht"><h1>App Installer</h1><p>Pick the apps you want and install them in one go.</p></div></div>
    <div class="gp-chips" role="tablist"></div><div class="gp-presets"><span>Presets</span></div><div class="gp-scroll" data-scroll></div>
    <div class="gp-bar"><span class="gp-bar-t"></span><span class="gp-bar-m" hidden><i></i></span><button type="button" class="gp-bar-go" data-primary="1"></button><button type="button" class="gp-bar-x" hidden>Cancel</button></div></div>`);
  const search = S.h(`<label class="gp-search">${S.icon('M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.3 15.3L20 20')}<input type="text" spellcheck="false" placeholder="Search..." aria-label="Search apps"><button type="button" class="x" aria-label="Clear">${S.icon('x')}</button></label>`);
  el.querySelector('.gp-head').appendChild(search);
  const inp = search.querySelector('input'); inp.value = query; search.classList.toggle('has', !!query);
  const setQ = v => { query = v; inp.value = v; search.classList.toggle('has', !!v); paint(); };
  inp.addEventListener('input', () => setQ(inp.value));
  inp.addEventListener('keydown', e => { if (e.key === 'Escape' && inp.value) { e.stopPropagation(); setQ(''); } });
  search.querySelector('.x').addEventListener('click', e => { e.preventDefault(); setQ(''); inp.focus(); });
  const chips = el.querySelector('.gp-chips');
  [{ id: 'all', name: 'All' }].concat(CATS).forEach(c => {
    const b = S.h(`<button type="button" class="gp-chip" role="tab" data-id="${c.id}">${c.hue ? `<i style="background:${c.hue}"></i>` : ''}${S.esc(c.name)}</button>`);
    b.addEventListener('click', () => { if (cat === c.id) return; S.sfx.tock(); cat = c.id; paintChips(); paint(); el.querySelector('.gp-scroll').scrollTop = 0; });
    chips.appendChild(b);
  });
  const paintChips = () => chips.querySelectorAll('.gp-chip').forEach(b => { b.classList.toggle('on', b.dataset.id === cat); b.setAttribute('aria-selected', b.dataset.id === cat); });
  paintChips();
  const pre = el.querySelector('.gp-presets');
  PRESETS.forEach(ps => {
    const b = S.h(`<button type="button" class="gp-preset" title="${S.esc(ps.desc)}">${S.esc(ps.name)}</button>`);
    b.addEventListener('click', () => { if (installing()) return; ALL.forEach(a => { if (ps.ids.includes(a.id) && a.state === 'idle') sel.add(a.id); }); S.sfx.select(); paint(); });
    pre.appendChild(b);
  });
  const clear = S.h('<button type="button" class="gp-preset ghost">Clear</button>');
  clear.addEventListener('click', () => { if (installing()) return; sel.clear(); S.sfx.select(); paint(); });
  pre.appendChild(clear);
  /* one button changes role like the App's three pills: Install Selected (n) while browsing, Done when finished */
  el.querySelector('.gp-bar-go').addEventListener('click', () => { if (phase === 'done') finish(); else install(); });
  el.querySelector('.gp-bar-x').addEventListener('click', () => { if (!installing() || cancelled) return; cancelled = true; S.sfx.tock(); paintBar(); });
  root.appendChild(el);
  els = { el, pre, scroll: el.querySelector('.gp-scroll'), bar: el.querySelector('.gp-bar'), barT: el.querySelector('.gp-bar-t'), go: el.querySelector('.gp-bar-go'), x: el.querySelector('.gp-bar-x'), m: el.querySelector('.gp-bar-m'), cards: new Map() };
  paint();
}

function paint() {
  const q = query.trim().toLowerCase();
  const match = a => !q || (a.name + ' ' + a.desc + ' ' + a.wid).toLowerCase().includes(q);
  els.scroll.innerHTML = ''; els.cards.clear();
  let n = 0;
  CATS.filter(c => cat === 'all' || c.id === cat).forEach(c => {
    const list = ALL.filter(a => a.cat === c.id && match(a)); if (!list.length) return;
    n += list.length;
    els.scroll.appendChild(S.h(`<div class="gp-sec"><i style="background:${c.hue}"></i>${S.esc(c.name)}<em>${list.length}</em></div>`));
    const g = S.h('<div class="gp-grid"></div>');
    list.forEach(a => g.appendChild(card(a)));
    els.scroll.appendChild(g);
  });
  if (!n) els.scroll.appendChild(S.h(`<div class="gp-empty"><b>No apps match “${S.esc(query)}”</b>Try another name, or pick All.</div>`));
  paintBar();
}

function card(a) {
  const c = S.h(`<div class="gc pick" role="checkbox" tabindex="0" data-id="${S.esc(a.id)}"><span class="gc-check">${S.icon('check')}</span><div class="gc-top">${icon(a)}</div><h3>${S.esc(a.name)}</h3><p>${S.esc(a.desc)}</p>
    <div class="gc-foot"><span class="gc-meta">${S.esc(a.wid)}</span><span class="gc-state"></span></div><div class="gc-prog"><i></i></div></div>`);
  c.querySelector('h3').style.paddingRight = '26px';
  const toggle = () => {
    if (installing() || a.state === 'installed' || a.state === 'done') { if (a.state === 'installed') S.ui.toast(`${a.name} is already installed.`, { kind: 'info' }); return; }
    sel.has(a.id) ? sel.delete(a.id) : sel.add(a.id); S.sfx.select(); paintCard(a); paintBar();
  };
  c.addEventListener('click', toggle);
  c.addEventListener('keydown', e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); toggle(); } });
  els.cards.set(a.id, c);
  paintCard(a);
  return c;
}

function paintCard(a) {
  const c = els && els.cards.get(a.id); if (!c) return;
  const st = c.querySelector('.gc-state'), on = sel.has(a.id);
  c.classList.toggle('sel', on && a.state !== 'done');
  c.classList.toggle('installed', a.state === 'installed');
  c.classList.toggle('done', a.state === 'done');
  c.classList.toggle('busy', a.state === 'down' || a.state === 'inst' || a.state === 'wait');
  c.setAttribute('aria-checked', String(on));
  st.className = 'gc-state';
  st.textContent = ({ idle: a.size, installed: 'Installed', wait: 'Waiting', down: `Downloading ${Math.round(a.p * 100)}%`, inst: 'Installing…', done: 'Installed', err: 'Failed' })[a.state] || '';
  if (a.state === 'idle' || a.state === 'installed' || a.state === 'wait') st.style.color = 'var(--t3)'; else st.style.color = '';
  if (a.state === 'done') st.classList.add('ok');
  if (a.state === 'err') st.classList.add('err');
  c.querySelector('.gc-prog i').style.transform = `scaleX(${a.state === 'inst' ? .96 : a.state === 'down' ? a.p * .9 : 0})`;
}

function paintBar() {
  if (!els) return;
  const picked = ALL.filter(a => sel.has(a.id));
  const n = picked.length;
  els.pre.querySelectorAll('button').forEach(b => { b.disabled = phase !== 'browse'; });
  els.x.hidden = phase !== 'run';
  els.x.disabled = cancelled; els.x.textContent = 'Cancel';
  if (phase === 'run') {
    const done = run.filter(a => a.state === 'done').length, cur = run.find(a => a.state === 'down' || a.state === 'inst');
    els.barT.textContent = cancelled ? 'Stopping. A download stops now; an app that is already installing finishes first.'
      : `Installing ${Math.min(run.length, done + (cur ? 1 : 0)) || 1} of ${run.length}` + (cur ? ` · ${cur.name}` : '');
    const frac = run.reduce((t, a) => t + (a.state === 'done' ? 1 : a.state === 'inst' ? .95 : a.state === 'down' ? a.p * .9 : 0), 0) / Math.max(1, run.length);
    els.m.hidden = false; els.m.firstChild.style.transform = `scaleX(${frac})`;
    els.go.hidden = true;
    return;
  }
  els.m.hidden = true; els.go.hidden = false; els.go.disabled = false;
  if (phase === 'done') {
    const ok = run.filter(a => a.state === 'done').length, skipped = run.length - ok;
    els.barT.textContent = `${ok} ${ok === 1 ? 'app' : 'apps'} installed` + (skipped ? `, ${skipped} cancelled` : '') + '. Installing can’t be undone here. Remove an app again in Applications, Uninstaller.';
    els.go.textContent = 'Done';
    return;
  }
  els.barT.textContent = n ? `${n} ${n === 1 ? 'app' : 'apps'} selected · Apps install silently with winget. Apps that install for every user ask for administrator permission themselves.`
    : 'Pick apps to install, or start from a preset.';
  els.go.disabled = !n; els.go.textContent = `Install Selected (${n})`;
}

/* one at a time, the way winget runs: download (with a percentage), then the silent install */
function install() {
  const queue = ALL.filter(a => sel.has(a.id) && a.state === 'idle');
  if (!queue.length || installing()) return;
  phase = 'run'; cancelled = false; run = queue; S.sfx.tock();
  queue.forEach(a => { a.state = 'wait'; a.p = 0; paintCard(a); });
  paintBar();
  const next = i => {
    if (!root) return;
    const a = queue[i];
    if (!a || cancelled) {
      queue.forEach(x => { if (x.state === 'wait') { x.state = 'idle'; } });
      phase = 'done';
      const ok = queue.filter(x => x.state === 'done');
      S.sfx.done();
      if (S.recordRun && ok.length) S.recordRun({ module: 'installer', title: 'App Installer', stats: [], changes: ok.map(x => [x.name, 'Installed with winget ' + x.wid]) });
      queue.forEach(x => { sel.delete(x.id); paintCard(x); });
      paintBar();
      return;
    }
    a.state = 'down'; a.p = 0; paintCard(a); paintBar();
    const c = els.cards.get(a.id); if (c && c.scrollIntoView) c.scrollIntoView({ block: 'nearest', behavior: rm() ? 'auto' : 'smooth' });
    const mb = parseFloat(a.size), speed = .9 / Math.max(3, Math.min(14, mb / 12));
    const dl = () => {
      if (!root) return;
      if (cancelled) { a.state = 'idle'; a.p = 0; paintCard(a); paintBar(); next(queue.length); return; }
      a.p = Math.min(1, a.p + speed * (.6 + Math.random() * .8));
      paintCard(a); paintBar();
      if (a.p < 1) { later(dl, rm() ? 40 : 160); return; }
      a.state = 'inst'; paintCard(a); paintBar();
      later(() => { if (!root) return; a.state = 'done'; paintCard(a); S.sfx.tick && S.sfx.tick(); paintBar(); later(() => next(i + 1), 250); }, rm() ? 200 : 900 + mb * 6);
    };
    later(dl, 200);
  };
  next(0);
}

/* "Done": back to picking; installed apps stay marked Installed */
function finish() {
  phase = 'browse'; cancelled = false;
  run.forEach(a => { if (a.state === 'done') a.state = 'installed'; });
  run = []; S.sfx.select(); paint();
}

S.register('installer', {
  mount(r) { root = r; render(); },
  unmount() { timers.forEach(clearTimeout); timers = []; root = null; els = null;
    if (installing()) ALL.forEach(a => { if (a.state === 'wait' || a.state === 'down' || a.state === 'inst') a.state = 'idle'; });
    if (phase !== 'browse') { ALL.forEach(a => { if (a.state === 'done') a.state = 'installed'; }); phase = 'browse'; cancelled = false; run = []; } },
  _select: ids => { ids.forEach(id => sel.add(id)); if (els) paint(); },
  _install: () => install()
});
})();
