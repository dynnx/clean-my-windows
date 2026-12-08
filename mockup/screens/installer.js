/* App Installer (2026-12-08 brief): a searchable, categorised grid of apps. Click cards to select them (check badge),
   then "Install Selected (X)" installs them one at a time through winget, silently, with each app's own progress.
   Mirrors src/Spruce.App/Pages/InstallerPage.cs over InstallerViewModel and the Install catalog (winget ids are
   public facts; descriptions and categories are ours). Monogram badges on the category's colour, never logos
   (InstallerPage.CategoryHues, catalog order); chips carry the same colour as a dot, the chosen chip is white 20%;
   presets and Clear sit under the chips; the bar along the bottom is always there (InstallerPage.Bar over
   ModulePage.FooterBar). The prototype has no winget, so the progress is simulated here; the App shows winget's real
   progress. */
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
const HUE = Object.fromEntries(CATS.map(c => [c.id, c.hue]));
/* InstallCatalog.Presets, by winget id (the ones this prototype's list has) */
const PRESETS = [
  { name: 'Essentials', desc: 'A browser, media player, archiver, file search, screenshots and a text editor.', ids: ['Mozilla.Firefox', 'VideoLAN.VLC', '7zip.7zip', 'voidtools.Everything', 'ShareX.ShareX', 'Notepad++.Notepad++'] },
  { name: 'Gaming', desc: 'Steam, Discord, the Visual C++ and DirectX runtimes, Afterburner and RivaTuner.', ids: ['Valve.Steam', 'Discord.Discord', 'Microsoft.VCRedist.2015+.x64', 'Microsoft.DirectX', 'Guru3D.Afterburner'] },
  { name: 'Tweaking', desc: 'Startup and uninstall tools, hardware details and sensors, and PowerToys.', ids: ['REALiX.HWiNFO', 'CPUID.CPU-Z', 'TechPowerUp.GPU-Z', 'CrystalDewWorld.CrystalDiskInfo', 'Microsoft.PowerToys'] },
  { name: 'Developer', desc: 'Editor, Git, terminal and runtimes.', ids: ['Microsoft.VisualStudioCode', 'Git.Git', 'Microsoft.WindowsTerminal', 'Microsoft.PowerShell', 'OpenJS.NodeJS.LTS', 'Python.Python.3.12', 'Microsoft.PowerToys'] }
];
/* [name, monogram, (unused: was a per-app hue), winget id, description, size, installed?] */
const APPS = {
  tweak: [
    ['MSI Afterburner', 'Ab', 2, 'Guru3D.Afterburner', 'Graphics card overclocking, fan curves and an in-game frame rate overlay.', '54 MB'],
    ['HWiNFO', 'Hw', 210, 'REALiX.HWiNFO', 'Every sensor in the PC: temperatures, clocks, voltages and fan speeds.', '12 MB'],
    ['CPU-Z', 'Cz', 255, 'CPUID.CPU-Z', 'Processor, memory and motherboard details at a glance.', '3 MB'],
    ['GPU-Z', 'Gz', 130, 'TechPowerUp.GPU-Z', 'Graphics card details, live clocks and BIOS information.', '10 MB'],
    ['CrystalDiskInfo', 'Cd', 190, 'CrystalDewWorld.CrystalDiskInfo', 'Drive health and S.M.A.R.T. status for every disk.', '6 MB', true],
    ['Display Driver Uninstaller', 'Du', 350, 'Wagnardsoft.DisplayDriverUninstaller', 'Removes graphics drivers completely before a clean install.', '2 MB']
  ],
  gaming: [
    ['Steam', 'St', 215, 'Valve.Steam', 'The biggest PC game store and launcher, with friends and chat.', '3 MB', true],
    ['Epic Games Launcher', 'Eg', 0, 'EpicGames.EpicGamesLauncher', 'Epic’s store, weekly free games and Unreal Engine.', '180 MB'],
    ['Discord', 'Dc', 238, 'Discord.Discord', 'Voice, video and text chat for groups and gaming.', '96 MB'],
    ['GOG Galaxy', 'Gg', 280, 'GOG.Galaxy', 'DRM-free games and one library across stores.', '210 MB'],
    ['EA app', 'Ea', 8, 'ElectronicArts.EADesktop', 'EA’s launcher for its PC games.', '250 MB'],
    ['Ubisoft Connect', 'Uc', 222, 'Ubisoft.Connect', 'Ubisoft’s launcher, rewards and cloud saves.', '120 MB']
  ],
  browsers: [
    ['Firefox', 'Ff', 22, 'Mozilla.Firefox', 'Mozilla’s open-source browser with tracking protection on by default.', '68 MB'],
    ['Brave', 'Br', 14, 'Brave.Brave', 'A Chromium browser that blocks ads and trackers out of the box.', '120 MB'],
    ['Google Chrome', 'Gc', 140, 'Google.Chrome', 'Google’s browser, synced with your Google account.', '110 MB'],
    ['Vivaldi', 'Vi', 355, 'Vivaldi.Vivaldi', 'A browser you can rearrange: tab stacks, side panels, mail.', '105 MB'],
    ['LibreWolf', 'Lw', 205, 'LibreWolf.LibreWolf', 'A Firefox build with privacy settings turned up.', '75 MB']
  ],
  media: [
    ['VLC media player', 'Vl', 28, 'VideoLAN.VLC', 'Plays nearly every video and audio file without extra codecs.', '42 MB'],
    ['Spotify', 'Sp', 145, 'Spotify.Spotify', 'Music and podcasts streaming.', '95 MB'],
    ['7-Zip', '7z', 195, '7zip.7zip', 'Opens and makes zip, 7z, rar and most other archives.', '2 MB', true],
    ['Notepad++', 'N+', 100, 'Notepad++.Notepad++', 'A fast text and code editor with tabs and syntax colours.', '5 MB'],
    ['ShareX', 'Sx', 200, 'ShareX.ShareX', 'Screenshots and screen recordings with quick annotations.', '9 MB'],
    ['OBS Studio', 'Ob', 260, 'OBSProject.OBSStudio', 'Record and stream your screen, camera and games.', '140 MB'],
    ['Everything', 'Ev', 30, 'voidtools.Everything', 'Finds any file by name the moment you type.', '2 MB'],
    ['PowerToys', 'Pt', 225, 'Microsoft.PowerToys', 'Microsoft’s extra tools: FancyZones, PowerRename, colour picker.', '260 MB']
  ],
  runtimes: [
    ['.NET Desktop Runtime 8', '.N', 265, 'Microsoft.DotNet.DesktopRuntime.8', 'Needed by many Windows apps built with .NET 8.', '55 MB'],
    ['Visual C++ Redistributable', 'C+', 250, 'Microsoft.VCRedist.2015+.x64', 'The 2015–2022 runtime most games and apps expect.', '25 MB', true],
    ['DirectX End-User Runtime', 'Dx', 120, 'Microsoft.DirectX', 'Older DirectX 9–11 parts that some games still need.', '95 MB'],
    ['Eclipse Temurin JRE 21', 'Jv', 15, 'EclipseAdoptium.Temurin.21.JRE', 'A free Java runtime, for Minecraft mods and Java apps.', '45 MB'],
    ['WebView2 Runtime', 'Wv', 205, 'Microsoft.EdgeWebView2Runtime', 'Lets apps show web content; usually already on Windows 11.', '170 MB', true]
  ],
  dev: [
    ['Visual Studio Code', 'Vs', 208, 'Microsoft.VisualStudioCode', 'A free code editor with extensions for every language.', '98 MB'],
    ['Git', 'Gt', 12, 'Git.Git', 'Version control, with Git Bash.', '64 MB'],
    ['Windows Terminal', 'Wt', 220, 'Microsoft.WindowsTerminal', 'Tabs for PowerShell, Command Prompt and WSL.', '30 MB', true],
    ['PowerShell 7', 'Ps', 215, 'Microsoft.PowerShell', 'The current, cross-platform PowerShell.', '105 MB'],
    ['Node.js LTS', 'Nd', 110, 'OpenJS.NodeJS.LTS', 'JavaScript runtime with npm.', '30 MB'],
    ['Python 3.12', 'Py', 48, 'Python.Python.3.12', 'Python with pip and the py launcher.', '27 MB']
  ]
};
const ALL = [];
CATS.forEach(c => APPS[c.id].forEach(([name, mono, , id, desc, size, installed]) => ALL.push({ cat: c.id, name, mono, id, desc, size, installed: !!installed, state: installed ? 'installed' : 'idle', p: 0 })));

/* phase: 'browse' (pick apps), 'run' (installing), 'done' (finished, until Done) */
let root = null, cat = 'all', query = '', timers = [], phase = 'browse', cancelled = false, els = null, run = [];
const sel = new Set();
const later = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
const rm = () => S.state.reduceMotion;

/* InstallerPage.Monogram: the category colour, 18% lighter at the top and 22% darker at the bottom */
const mix = (hex, to, t) => {
  const n = parseInt(hex.slice(1), 16), c = [n >> 16, (n >> 8) & 255, n & 255];
  return '#' + c.map(v => Math.round(v + (to - v) * t).toString(16).padStart(2, '0')).join('');
};
function badge(a) {
  const h = HUE[a.cat];
  return `<span class="gc-badge mono" style="background:linear-gradient(180deg,${mix(h, 255, .18)},${mix(h, 0, .22)})">${S.esc(a.mono)}</span>`;
}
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
  const match = a => !q || (a.name + ' ' + a.desc + ' ' + a.id).toLowerCase().includes(q);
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
  const c = S.h(`<div class="gc pick" role="checkbox" tabindex="0" data-id="${S.esc(a.id)}"><span class="gc-check">${S.icon('check')}</span><div class="gc-top">${badge(a)}</div><h3>${S.esc(a.name)}</h3><p>${S.esc(a.desc)}</p>
    <div class="gc-foot"><span class="gc-meta">${S.esc(a.id)}</span><span class="gc-state"></span></div><div class="gc-prog"><i></i></div></div>`);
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
      if (S.recordRun && ok.length) S.recordRun({ module: 'installer', title: 'App Installer', stats: [], changes: ok.map(x => [x.name, 'Installed with winget ' + x.id]) });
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
