/* My Tools (2026-12-08 brief): a searchable grid of tool cards (3 columns at the default width, 2 when narrow), each
   opening a panel (or another page). Mirrors src/Spruce.App/Pages/ToolsPage.cs over ToolsViewModel /
   ISystemToolsService (ToolsContracts.cs): the same 15 cards in the same order, with the same glyphs, colours, titles,
   descriptions and "New" flags (CPU Parker, Windows 11 layout & debloat, DNS & network, Check & optimize drive).
   Brief 2 card: a 36 px 3D hexagon/shield badge (S.badge3d) in the card's hue, a magenta "New" pill above it, a white
   rounded-rectangle button; the drive card has a "C:\ ⌄" drive pill bottom left. The timer is not a card of
   its own: CPU Parker shows the timer resolution and, in Expert mode only, removes a forced HPET boot setting.
   Safety rules shown here are the App's: Expert tools (registry cleaner, shadow copies, the HPET removal) need Expert
   mode, show a red warning and ask a second time; every change is undoable or says plainly that it is not; system
   changes make a restore point first. Everything is demo data; nothing runs. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* glyph names from core.js's ICONS; 'start' is Icons.cs's four-tile Start glyph (core.js has none) */
const IC = {
  tweaks: 'tweaks', cpu: 'cpu', start: 'M4.5 4.5h6.5v6.5H4.5z M13 4.5h6.5v6.5H13z M4.5 13h6.5v6.5H4.5z M13 13h6.5v6.5H13z',
  globe: 'globe', shield: 'shield', startup: 'startup', undo: 'undo', file: 'file', archive: 'archive', disk: 'disk',
  power: 'power', trash: 'trash', game: 'game', performance: 'performance'
};

/* ToolsViewModel's cards, in grid order (titles and descriptions are the App's strings) */
const TOOLS = [
  { id: 'tweaks', ic: IC.tweaks, hue: '#8B5CF6', title: 'Windows settings', desc: 'Every Windows setting Clean My Windows can change: taskbar, Start, File Explorer, privacy and more. Each change can be undone.', btn: 'Open', go: 'tweaks' },
  { id: 'cpu', ic: IC.cpu, hue: '#F97316', title: 'CPU Parker', desc: 'See which processor cores Windows has parked, unpark them, and pick a high-performance power plan.', btn: 'Open', isNew: true },
  { id: 'layout', ic: IC.start, hue: '#3B82F6', title: 'Windows 11 layout & debloat', desc: 'Presets that apply sets of Windows settings in one go: a classic layout, or a quieter Windows without ads and tips.', btn: 'Open', isNew: true },
  { id: 'dns', ic: IC.globe, hue: '#06B6D4', title: 'DNS & network', desc: 'See the DNS each network adapter uses, switch to Cloudflare, Google or Quad9, flush DNS or reset the network stack.', btn: 'Open', isNew: true },
  { id: 'repair', ic: IC.shield, hue: '#22C55E', title: 'System Repair', desc: 'Run System File Checker and DISM to find and repair damaged Windows files, with their output as it happens.', btn: 'Open' },
  { id: 'drive', ic: IC.disk, hue: '#10B981', title: 'Check & optimize drive', desc: 'Optimize a drive the way Windows does (TRIM on an SSD, defragment on a hard disk) with live output, or have Windows check it for errors at the next restart.', btn: 'Scan', isNew: true, drive: true },
  { id: 'startup', ic: IC.startup, hue: '#EAB308', title: 'Startup items', desc: 'Choose which apps start with Windows. Opens Performance › Optimization.', btn: 'Open', go: 'performance' },
  { id: 'restore', ic: IC.undo, hue: '#14B8A6', title: 'Restore point', desc: 'Make a System Restore point now, so you can take Windows back to this moment.', btn: 'Open' },
  { id: 'hosts', ic: IC.file, hue: '#6366F1', title: 'Hosts file', desc: 'View and edit the hosts file: add, remove or switch off entries. Every save can be undone.', btn: 'Open' },
  { id: 'registry', ic: IC.archive, hue: '#EF4444', title: 'Registry cleaner', desc: 'Removes only uninstall entries for programs that are gone and App Paths that point at missing files. A .reg backup is made first.', btn: 'Scan', expert: true },
  { id: 'shadow', ic: 'clock', hue: '#EC4899', title: 'Shadow copies', desc: 'See the shadow copies on each drive and delete all but the newest to free space. This can\'t be undone.', btn: 'Open', expert: true },
  { id: 'autoruns', ic: IC.power, hue: '#0EA5E9', title: 'Autoruns', desc: 'Microsoft Sysinternals tool that lists everything set to start automatically: services, drivers, scheduled tasks and more.', ext: 'Microsoft.Sysinternals.Autoruns', installed: true },
  { id: 'revo', ic: IC.trash, hue: '#F43F5E', title: 'Revo Uninstaller', desc: 'Third-party uninstaller that removes programs and looks for files and registry entries they leave behind.', ext: 'RevoUninstaller.RevoUninstaller' },
  { id: 'npi', ic: IC.game, hue: '#84CC16', title: 'NVIDIA Profile Inspector', desc: 'Community tool that shows and edits NVIDIA driver profile settings, including ones the NVIDIA app doesn\'t show.', ext: 'Orbmu2k.nvidiaProfileInspector' },
  { id: 'park', ic: IC.performance, hue: '#F59E0B', title: 'ParkControl', desc: 'Free tool from Bitsum for core parking and power plans. Installs the Bitsum Highest Performance plan.', ext: 'BitSum.ParkControl' }
];
TOOLS.forEach(t => { if (t.ext) t.btn = t.installed ? 'Launch' : 'Install'; });

let root = null, view = 'grid', query = '', timers = [], raf = 0, panel = null;
const later = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
const every = (fn, ms) => { const t = setInterval(fn, ms); timers.push(t); return t; };
const stopTimers = () => { timers.forEach(t => { clearTimeout(t); clearInterval(t); }); timers = []; cancelAnimationFrame(raf); };
const expertOn = () => !!(S.store.get('prefs', {}) || {}).expert;
const rm = () => S.state.reduceMotion;
const lbl = (b, t) => { (b.querySelector('span') || b).textContent = t; };

function badge(t, size) {
  return S.badge3d(t.ic || 'gear', t.hue, { size: size || 36, cls: 'gc-b3' });
}
/* the drive the drive card works on (ToolDrive list: C: SSD, D: hard disk on the demo PC) */
let drive = 'C:';
const driveInfo = id => (S.data.machine.drives || []).find(d => d.id === id) || { id, label: 'Local Disk', media: 'SSD', total: 0, free: 0 };
const FOLDER = '<svg class="fold" viewBox="0 0 14 11" aria-hidden="true"><path d="M0 1.6C0 .7.7 0 1.6 0h3.2l1.4 1.5h6.2c.9 0 1.6.7 1.6 1.6v6.3c0 .9-.7 1.6-1.6 1.6H1.6C.7 11 0 10.3 0 9.4z" fill="#3B9BFF"/><path d="M0 3.6h14v5.8c0 .9-.7 1.6-1.6 1.6H1.6C.7 11 0 10.3 0 9.4z" fill="#6CB8FF"/></svg>';
function drivePill(onPick) {
  const b = S.h(`<button type="button" class="gc-drive" aria-haspopup="true" title="Drive">${FOLDER}<span>${S.esc(drive)}\\</span>${S.icon('chevD', 'cv')}</button>`);
  b.addEventListener('click', e => {
    e.stopPropagation();
    S.ui.menu(b, (S.data.machine.drives || []).map(d => ({ label: `${d.id}\\  ${d.label} · ${d.media}`, checked: d.id === drive, onClick: () => { drive = d.id; b.querySelector('span').textContent = drive + '\\'; if (onPick) onPick(d.id); } })), { side: 'bottom', align: 'start' });
  });
  return b;
}

/* ------------------------------------------------------------------ grid */
function renderGrid() {
  stopTimers(); panel = null; view = 'grid';
  root.innerHTML = '';
  const el = S.h(`<div class="gp tools-gp"><div class="gp-head"><div class="gp-ht"><h1>My Tools</h1><p>Quick tools for repairs, network and power, plus the Windows settings.</p></div></div><div class="gp-scroll" data-scroll><div class="gp-grid"></div></div></div>`);
  const search = S.h(`<label class="gp-search">${S.icon('M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.3 15.3L20 20')}<input type="text" spellcheck="false" placeholder="Search..." aria-label="Search tools"><button type="button" class="x" aria-label="Clear">${S.icon('x')}</button></label>`);
  const inp = search.querySelector('input'); inp.value = query; search.classList.toggle('has', !!query);
  const grid = el.querySelector('.gp-grid');
  const paint = () => {
    const q = query.trim().toLowerCase();
    const list = TOOLS.filter(t => !q || (t.title + ' ' + t.desc).toLowerCase().includes(q));
    grid.innerHTML = '';
    if (!list.length) { grid.appendChild(S.h(`<div class="gp-empty" style="grid-column:1/-1"><b>No tools match “${S.esc(query)}”</b>Try another word.</div>`)); return; }
    list.forEach(t => grid.appendChild(card(t)));
  };
  inp.addEventListener('input', () => { query = inp.value; search.classList.toggle('has', !!query); paint(); });
  inp.addEventListener('keydown', e => { if (e.key === 'Escape' && inp.value) { e.stopPropagation(); inp.value = ''; query = ''; search.classList.remove('has'); paint(); } });
  search.querySelector('.x').addEventListener('click', e => { e.preventDefault(); inp.value = ''; query = ''; search.classList.remove('has'); paint(); inp.focus(); });
  el.querySelector('.gp-head').appendChild(search);
  root.appendChild(el);
  paint();
}

function card(t) {
  const pills = (t.isNew ? '<span class="gc-pill new">New</span>' : '') + (t.expert ? '<span class="gc-pill expert">Expert</span>' : '');
  const meta = t.ext ? (t.installed ? 'Installed' : 'winget') : (t.go ? 'Opens ' + (t.go === 'tweaks' ? 'Tweaks' : 'Performance') : '');
  const c = S.h(`<div class="gc" data-id="${t.id}"><div class="gc-top"><div class="gc-flags">${pills}</div>${badge(t)}</div><h3>${S.esc(t.title)}</h3><p>${S.esc(t.desc)}</p>
    <div class="gc-foot"><span class="gc-meta">${S.esc(meta)}</span><button type="button" class="gc-btn">${S.esc(t.btn)}</button></div><div class="gc-prog"><i></i></div></div>`);
  const btn = c.querySelector('.gc-btn');
  btn.addEventListener('click', () => { S.sfx.tock(); activate(t, c); });
  if (t.drive) c.querySelector('.gc-meta').replaceWith(drivePill());
  return c;
}

function activate(t, c) {
  if (t.go) { S.go(t.go); return; }
  if (t.ext) { if (t.installed) { S.ui.toast(`${t.title} opened.`, { kind: 'ok' }); return; } installExt(t, c); return; }
  openPanel(t.id);
}

/* a third-party tool: installed through winget like the App Installer, then it can be launched */
function installExt(t, c) {
  const btn = c.querySelector('.gc-btn'), meta = c.querySelector('.gc-meta'), bar = c.querySelector('.gc-prog i');
  btn.disabled = true; c.classList.add('busy');
  let p = 0;
  const step = () => {
    if (!root || !c.isConnected) return;
    p = Math.min(1, p + .06 + Math.random() * .08);
    bar.style.transform = `scaleX(${p})`;
    meta.textContent = p < .7 ? `Downloading ${Math.round(p / .7 * 100)}%` : 'Installing…';
    if (p < 1) { later(step, rm() ? 60 : 220); return; }
    t.installed = true; t.btn = 'Launch';
    c.classList.remove('busy'); btn.disabled = false; btn.textContent = 'Launch'; meta.textContent = 'Installed';
    S.sfx.done(); S.ui.toast(`${t.title} is installed (winget ${t.ext}).`, { kind: 'ok' });
  };
  later(step, 120);
}

/* ------------------------------------------------------------------ panels */
function openPanel(id) {
  const t = TOOLS.find(x => x.id === id); if (!t || t.go || t.ext) { renderGrid(); return; }
  stopTimers(); view = id;
  root.innerHTML = '';
  const el = S.h(`<div class="tp" data-tool="${id}"><button type="button" class="tp-back">${S.icon('chevL')}<span>My Tools</span></button>
    <div class="tp-head">${badge(t, 48)}<div class="tp-ht"><h1>${S.esc(t.title)}${t.expert ? '<span class="gc-pill expert">Expert</span>' : ''}</h1><p>${S.esc(t.desc)}</p></div><div class="tp-acts"></div></div>
    <div class="tp-body" data-scroll></div></div>`);
  el.querySelector('.tp-back').addEventListener('click', () => { S.sfx.tock(); renderGrid(); });
  root.appendChild(el);
  panel = { el, body: el.querySelector('.tp-body'), acts: el.querySelector('.tp-acts'), t };
  if (t.expert) expertWarn(panel);
  (PANELS[id] || (() => {}))(panel);
}

function expertWarn(p) {
  const on = expertOn();
  const w = S.h(`<div class="tp-warn">${S.icon('warn')}<div><b>${on ? 'Expert tool: read before you go on' : 'Expert mode is off'}</b>${S.esc(on ? WARN[p.t.id] : 'This tool can change parts of Windows that are hard to put back. Turn on Expert mode in Settings to use it; it will still ask a second time before anything runs.')}</div></div>`);
  if (!on) w.appendChild(S.ui.button('Settings', { kind: 'secondary', size: 's', onClick: () => S.openSettings && S.openSettings('general') }));
  p.body.appendChild(w);
  p.expertBlocked = !on;
}
const WARN = {
  registry: 'Only two kinds of entries are listed: uninstall entries for apps that are no longer on disk, and App Paths that point to a missing file. Nothing else in the registry is read for removal. A .reg backup of every key is saved first.',
  shadow: 'Older shadow copies are deleted for good. Restore points and File History versions stored in them go too. The newest copy on each drive is always kept. This cannot be undone.'
};

/* a second confirmation for Expert and not-undoable actions */
function confirm2(o) {
  const body = S.h(`<div class="tp-confirm"><div class="tp-warn" style="margin:0 0 10px">${S.icon('warn')}<div><b>${S.esc(o.head)}</b>${S.esc(o.text)}</div></div>${o.extra ? `<p class="tp-note" style="margin:0">${S.esc(o.extra)}</p>` : ''}</div>`);
  S.sfx.open();
  S.ui.sheet({ title: o.title, body, width: 460, actions: [{ label: 'Cancel', kind: 'secondary' }, { label: o.go, kind: 'danger', onClick: () => { o.onGo(); } }] });
}

const row = (title, sub, right) => { const r = S.h(`<div class="tp-row"><div class="tl"><b>${S.esc(title)}</b>${sub ? `<span>${S.esc(sub)}</span>` : ''}</div></div>`); [].concat(right || []).forEach(x => r.appendChild(typeof x === 'string' ? S.h(x) : x)); return r; };
const cardEl = (title) => S.h(`<div class="tp-card">${title ? `<h4>${S.esc(title)}</h4>` : ''}</div>`);

/* CPU Parker's Timer section (ToolsPage.Panels: ToolCpuTimer*, ToolCpuHpet*): the resolution is only shown, never set;
   the one change offered is removing a forced HPET (bcdedit /deletevalue useplatformclock), Expert mode only, behind a
   red warning and a second confirmation; a restore point is made first and Undo puts the setting back. */
function timerCard() {
  const c = cardEl('Timer'); c.style.marginTop = '12px';
  c.appendChild(S.h('<p class="tp-note" style="margin:0 0 10px">Timer resolution: <span class="num">15.625</span> ms now (finest <span class="num">0.500</span> ms, coarsest <span class="num">15.625</span> ms).</p>'));
  const on = expertOn();
  const tag = S.h('<span class="tp-tag red">Forced on</span>');
  const rem = S.ui.button('Remove', { kind: 'danger', size: 's', onClick: () => confirm2({
    title: 'Remove the forced platform clock?', head: 'Changes a boot setting',
    text: 'This deletes the useplatformclock boot option so Windows picks its own timer again, which is the default. A restart is needed. A restore point is made first and you can undo this in Settings › Undo history.',
    go: 'Remove', onGo: () => {
      S.sfx.done(); rem.disabled = true; tag.className = 'tp-tag ok'; tag.textContent = 'Windows default';
      r.querySelector('.tl b').textContent = 'The platform clock is Windows’ default.';
      S.ui.toast('The forced platform clock was removed; you can undo this in Settings › Undo history.', { kind: 'ok' });
      if (S.recordRun) S.recordRun({ module: 'tools', title: 'CPU Parker', stats: [], changes: [['Platform clock (useplatformclock)', 'Forced to Windows default']] });
    }
  }) });
  rem.disabled = !on;
  const r = row('The platform clock (HPET) is forced at startup.', on ? 'An old tweak guide usually set this; Windows does not.' : 'Removing the forced platform clock needs Expert mode.', [tag, rem]);
  c.appendChild(r);
  return c;
}

const PANELS = {
  /* ---------------- CPU Parker: per-core grid, live loads every second */
  cpu(p) {
    /* i7-12700H: 6 P-cores (12 threads) + 8 E-cores = 20 logical processors */
    const N = 20, isE = i => i >= 12;
    let min = 10; // CPMINCORES while plugged in (%)
    /* each core's place in Windows' parking order, so the parked set stays steady while loads move */
    const bias = [0, .9, .2, .7, .5, .35, .95, .1, .6, .3, .8, .15, .45, .05, .65, .25, .85, .4, .55, .75];
    const state = Array.from({ length: N }, (_, i) => ({ i, load: 0, parked: false, bias: bias[i] }));
    const c1 = S.h(`<div class="tp-stats"><div class="tp-stat"><b class="num" data-k="act">0</b><span>Cores active</span></div><div class="tp-stat"><b class="num" data-k="park">0</b><span>Cores parked</span></div><div class="tp-stat"><b class="num" data-k="min">${min}%</b><span>Kept awake (plugged in)</span></div><div class="tp-stat"><b>Balanced</b><span>Active power plan</span></div></div>`);
    p.body.appendChild(c1);
    const gc = cardEl('Logical processors'); gc.style.marginTop = '12px';
    const grid = S.h('<div class="cpk-grid"></div>');
    state.forEach(s => { s.el = S.h(`<div class="cpk${isE(s.i) ? ' e' : ''}"><i></i><b>CPU ${s.i}</b><span>0%</span></div>`); grid.appendChild(s.el); });
    gc.appendChild(grid);
    gc.appendChild(S.h('<div class="cpk-legend"><span><i></i>Active, with its load</span><span><i class="p"></i>Parked by Windows</span><span>E = efficiency core</span></div>'));
    p.body.appendChild(gc);
    const cc = cardEl('Core parking while plugged in');
    const seg = S.ui.segmented([{ value: 10, label: 'Windows default (10%)' }, { value: 50, label: 'Half the cores (50%)' }, { value: 100, label: 'No parking (100%)' }], min, v => { pending = v; apply.disabled = v === min; });
    let pending = min;
    const apply = S.ui.button('Apply', { kind: 'primary', size: 's', onClick: () => {
      const from = min; min = pending; apply.disabled = true;
      c1.querySelector('[data-k="min"]').textContent = min + '%';
      S.sfx.done(); S.ui.toast(`Core parking minimum set to ${min}% on Balanced. Undo it in Settings › Undo history.`, { kind: 'ok', action: { label: 'Undo', onClick: () => { min = from; seg.set(from); pending = from; c1.querySelector('[data-k="min"]').textContent = min + '%'; tick(); } } });
      if (S.recordRun) S.recordRun({ module: 'tools', title: 'CPU Parker', stats: [], changes: [['Core parking minimum (plugged in)', `${from}% to ${min}%`]] });
      tick();
    } });
    apply.disabled = true;
    const r = row('Minimum unparked cores', 'CPMINCORES on the active plan', [seg, apply]);
    cc.appendChild(r);
    cc.appendChild(S.h('<p class="tp-note">Battery settings are not touched, and Undo puts the old value back. Parked cores sleep to save power and wake within milliseconds when work arrives. Keeping every core awake can smooth out short stutters in games, at the cost of a little more power and heat.</p>'));
    p.body.appendChild(cc);
    p.body.appendChild(timerCard());
    function tick() {
      const keep = Math.max(1, Math.round(N * min / 100));
      let act = 0;
      state.forEach((s, k) => {
        const busy = k < 4 ? .25 + Math.random() * .5 : Math.random() * .3;
        s.parked = min < 100 && k >= Math.max(keep, 4) && s.bias < (min >= 50 ? .55 : .8);
        s.load = s.parked ? 0 : Math.round(busy * 100);
        if (!s.parked) act++;
        s.el.classList.toggle('parked', s.parked);
        s.el.querySelector('span').textContent = s.parked ? 'Parked' : s.load + '%';
        s.el.querySelector('i').style.height = s.parked ? '0' : s.load + '%';
      });
      c1.querySelector('[data-k="act"]').textContent = act;
      c1.querySelector('[data-k="park"]').textContent = N - act;
    }
    tick(); every(tick, 1200);
  },

  /* ---------------- System Repair: jobs + a live console */
  repair(p) {
    const JOBS = [
      { id: 'sfc', name: 'System file check', cmd: 'sfc /scannow', sub: 'Checks protected Windows files', ms: 9000 },
      { id: 'dism', name: 'Repair the component store', cmd: 'DISM /Online /Cleanup-Image /RestoreHealth', sub: 'Fixes what SFC depends on', ms: 11000 },
      { id: 'cleanup', name: 'Component cleanup', cmd: 'DISM /Online /Cleanup-Image /StartComponentCleanup', sub: 'Removes superseded updates', ms: 7000 },
      { id: 'flush', name: 'Flush DNS cache', cmd: 'ipconfig /flushdns', sub: 'Forgets cached name lookups', ms: 900 },
      { id: 'net', name: 'Reset network', cmd: 'netsh winsock reset; netsh int ip reset', sub: 'Needs a restart afterwards', ms: 2200, confirm: true }
    ];
    p.body.style.overflow = 'hidden';
    const el = S.h('<div class="rp"><div class="rp-jobs"></div><div class="rp-con"><div class="rp-con-h"><b>Output</b><code>Pick a job to run it</code></div><div class="rp-out" data-scroll></div><div class="rp-foot"></div></div></div>');
    p.body.appendChild(el);
    const jobsEl = el.querySelector('.rp-jobs'), out = el.querySelector('.rp-out'), cmdEl = el.querySelector('.rp-con-h code'), foot = el.querySelector('.rp-foot');
    const meter = S.ui.meter(0); const pct = S.h('<span>Idle</span>');
    const stop = S.ui.button('Stop', { kind: 'secondary', size: 's', onClick: () => cancel() }); stop.disabled = true;
    foot.append(meter, pct, stop);
    out.innerHTML = '<span class="dim">Each job runs as a fixed command in the helper. Its output appears here line by line, as Windows writes it.</span>';
    let running = null;
    JOBS.forEach(j => {
      j.el = S.h(`<button type="button" class="rp-job" data-id="${j.id}"><span class="tl"><b>${S.esc(j.name)}</b><span>${S.esc(j.sub)}</span></span><span class="st">Run</span></button>`);
      j.el.addEventListener('click', () => {
        if (running) { S.ui.toast(`${running.name} is still running.`, { kind: 'info' }); return; }
        if (j.confirm) confirm2({ title: 'Reset the network?', head: 'Wi-Fi passwords stay, custom network settings do not', text: 'Winsock and TCP/IP go back to Windows defaults. VPN adapters and static IP addresses may need setting up again. A restart is needed to finish.', go: 'Reset network', onGo: () => run(j) });
        else run(j);
      });
      jobsEl.appendChild(j.el);
    });
    jobsEl.appendChild(S.h('<p class="tp-note" style="margin:4px 4px 0">Each job is a fixed Windows command run by the helper. Nothing typed here is ever run. SFC and DISM only replace damaged Windows files with Microsoft’s originals.</p>'));
    const line = (txt, cls) => { const cur = out.querySelector('.cur'); if (cur) cur.classList.remove('cur'); const s = S.h(`<div class="${cls || ''} cur"></div>`); s.textContent = txt; out.appendChild(s); out.scrollTop = out.scrollHeight; return s; };
    let cancelled = false;
    function cancel() { if (!running) return; cancelled = true; stopTimers(); line('Stopped. Nothing was left half-done: the job ends at its next safe point.', 'err'); finish(running, false); }
    function finish(j, ok) {
      j.el.querySelector('.st').className = 'st ' + (ok ? 'ok' : ''); j.el.querySelector('.st').textContent = ok ? 'Done' : 'Stopped';
      running = null; stop.disabled = true; pct.textContent = ok ? 'Finished' : 'Stopped';
      if (ok) { S.sfx.done(); if (S.recordRun) S.recordRun({ module: 'tools', title: 'System Repair', stats: [], changes: [[j.name, 'Finished, no changes needed undoing']] }); }
    }
    function run(j) {
      cancelled = false; running = j; stop.disabled = false;
      JOBS.forEach(x => x.el.classList.toggle('on', x === j));
      j.el.querySelector('.st').className = 'st run'; j.el.querySelector('.st').textContent = 'Running';
      cmdEl.textContent = j.cmd; out.innerHTML = ''; meter.set(0); pct.textContent = '0%';
      const script = SCRIPTS[j.id](); let k = 0; const dur = rm() ? j.ms / 3 : j.ms;
      const step = () => {
        if (cancelled || !root) return;
        const s = script[k++];
        if (!s) { meter.set(1); pct.textContent = '100%'; finish(j, true); return; }
        if (s.pct != null) {
          // progress lines update in place, the way the real console redraws them
          const last = out.lastElementChild; const txt = s.t.replace('{p}', s.pct.toFixed(1));
          if (last && last.dataset.prog) last.textContent = txt; else { const l = line(txt); l.dataset.prog = '1'; }
          meter.set(s.pct / 100); pct.textContent = Math.round(s.pct) + '%';
        } else line(s.t, s.c);
        later(step, s.w != null ? s.w * dur / 1000 : 120);
      };
      step();
    }
    const prog = (label, from, to, n, w) => Array.from({ length: n }, (_, i) => ({ t: label, pct: from + (to - from) * (i + 1) / n, w }));
    const SCRIPTS = {
      sfc: () => [{ t: '', w: 40 }, { t: 'Beginning system scan.  This process will take some time.', w: 80 }, { t: '', w: 30 }, { t: 'Beginning verification phase of system scan.', w: 60 },
        ...prog('Verification {p}% complete.', 0, 100, 34, 22), { t: '', w: 40 }, { t: '', w: 10 }, { t: 'Windows Resource Protection did not find any integrity violations.', c: 'ok', w: 10 }],
      dism: () => [{ t: 'Deployment Image Servicing and Management tool', w: 40 }, { t: 'Version: 10.0.26100.1150', w: 40 }, { t: '', w: 20 }, { t: 'Image Version: 10.0.26100.2605', w: 60 }, { t: '', w: 20 },
        ...prog('[==========================  {p}%                          ]', 0, 62.3, 16, 30), { t: 'Downloading repair source from Windows Update…', c: 'dim', w: 60 },
        ...prog('[==========================  {p}%  ==========================]', 62.3, 100, 14, 24), { t: 'The restore operation completed successfully.', c: 'ok', w: 20 }, { t: 'The operation completed successfully.', c: 'ok', w: 10 }],
      cleanup: () => [{ t: 'Deployment Image Servicing and Management tool', w: 40 }, { t: 'Version: 10.0.26100.1150', w: 30 }, { t: '', w: 20 }, { t: 'Image Version: 10.0.26100.2605', w: 40 }, { t: '', w: 20 },
        ...prog('[===========================  {p}%  ==========================]', 0, 100, 24, 34), { t: 'The operation completed successfully.', c: 'ok', w: 10 }],
      flush: () => [{ t: 'Windows IP Configuration', w: 300 }, { t: '', w: 100 }, { t: 'Successfully flushed the DNS Resolver Cache.', c: 'ok', w: 100 }],
      net: () => [{ t: 'Successfully reset the Winsock Catalog.', w: 400 }, { t: 'You must restart the computer in order to complete the reset.', w: 200 }, { t: '', w: 100 },
        { t: 'Resetting Global, OK!', w: 150 }, { t: 'Resetting Interface, OK!', w: 150 }, { t: 'Resetting Unicast Address, OK!', w: 150 }, { t: 'Resetting Neighbor, OK!', w: 150 }, { t: 'Restart the computer to complete this action.', c: 'ok', w: 100 }]
    };
    panel.runJob = id => { const j = JOBS.find(x => x.id === id); if (j) run(j); };
  },

  /* ---------------- Check & optimize drive: Optimize-Volume (TRIM on an SSD, defragment on a hard disk) with live
     output, or "Check at next restart" (fsutil dirty set). The drive pill picks the drive; the card's Scan opens
     this panel and analyses the drive first (read only). */
  drive(p) {
    p.body.style.overflow = 'hidden';
    const el = S.h('<div class="dv"><div class="tp-card dv-info"></div><div class="rp-con"><div class="rp-con-h"><b>Output</b><code></code></div><div class="rp-out" data-scroll></div><div class="rp-foot"></div></div></div>');
    p.body.appendChild(el);
    const info = el.querySelector('.dv-info'), out = el.querySelector('.rp-out'), cmd = el.querySelector('.rp-con-h code'), foot = el.querySelector('.rp-foot');
    const meter = S.ui.meter(0), pct = S.h('<span>Idle</span>');
    foot.append(meter, pct);
    let busy = false;
    const opt = S.ui.button('Optimize', { kind: 'primary', size: 's', onClick: () => run('optimize') });
    const chk = S.ui.button('Check at next restart', { kind: 'secondary', size: 's', onClick: () => {
      const d = driveInfo(drive);
      S.sfx.open();
      S.ui.sheet({ title: `Check ${d.id} at the next restart?`, width: 460, body: S.h(`<p class="tp-note" style="margin:0;font-size:13px;color:var(--t2)">Before Windows starts, it checks the drive's file system and repairs what it finds. On a large drive this can take a while, and the PC can't be used until it finishes.</p>`),
        actions: [{ label: 'Cancel', kind: 'secondary' }, { label: 'Check at next restart', kind: 'primary', onClick: () => { S.sfx.done(); S.ui.toast(`Windows will check ${d.id} for errors at the next restart.`, { kind: 'ok' }); } }] });
    } });
    p.acts.append(drivePill(() => paintInfo(true)), chk, opt);
    const ssd = d => /SSD/.test(d.media);
    function paintInfo(analyse) {
      const d = driveInfo(drive);
      info.innerHTML = '';
      info.appendChild(row(`${d.id}\\  ${d.label}`, `${d.media} · ${S.fmt.bytes(d.free)} free of ${S.fmt.bytes(d.total)}`, S.h(`<span class="tp-tag">${ssd(d) ? 'SSD: TRIM' : 'Hard disk: defragment'}</span>`)));
      lbl(opt, ssd(d) ? 'Optimize (TRIM)' : 'Optimize (defragment)');
      if (analyse && !busy) run('analyze');
    }
    const line = (txt, cls) => { const c0 = out.querySelector('.cur'); if (c0) c0.classList.remove('cur'); const l = S.h(`<div class="${cls || ''} cur"></div>`); l.textContent = txt; out.appendChild(l); out.scrollTop = out.scrollHeight; return l; };
    function run(kind) {
      if (busy) return;
      const d = driveInfo(drive), L = d.id.replace(':', '');
      busy = true; opt.disabled = true; out.innerHTML = ''; meter.set(0);
      const an = kind === 'analyze';
      cmd.textContent = an ? `Optimize-Volume -DriveLetter ${L} -Analyze -Verbose` : `Optimize-Volume -DriveLetter ${L} ${ssd(d) ? '-ReTrim' : '-Defrag'} -Verbose`;
      pct.textContent = an ? 'Analyzing…' : `Optimizing ${d.id}…`;
      const steps = an
        ? [['VERBOSE: Invoking analysis on ' + d.label + ' (' + d.id + ')...', 300], ...[20, 45, 70, 100].map(x => ['VERBOSE: Analysis:  ' + x + '% complete...', 260, x]), ['', 80],
          ['VERBOSE: Post Defragmentation Report:', 120], ['VERBOSE:  Volume Information:', 60], ['VERBOSE:   Volume size                 = ' + S.fmt.bytes(d.total), 50], ['VERBOSE:   Free space                  = ' + S.fmt.bytes(d.free), 50],
          ['VERBOSE:   Total fragmented space      = ' + (ssd(d) ? '0%' : '7%'), 50], ['VERBOSE:   Largest free space size     = ' + S.fmt.bytes(d.free * .62), 50], ['', 40],
          [ssd(d) ? 'VERBOSE:  It is recommended that you run TRIM on this volume (last run 9 days ago).' : 'VERBOSE:  It is recommended that you defragment this volume.', 60, null, 'ok']]
        : ssd(d)
          ? [['VERBOSE: Invoking retrim on ' + d.label + ' (' + d.id + ')...', 300], ...Array.from({ length: 10 }, (_, k) => ['VERBOSE: Retrim:  ' + (k + 1) * 10 + '% complete...', 260, (k + 1) * 10]), ['', 60],
            ['VERBOSE: The operation completed successfully.', 80], ['VERBOSE: Post Defragmentation Report:', 60], ['VERBOSE:  Retrim:', 40], ['VERBOSE:   Backed allocations          = 931', 40], ['VERBOSE:   Allocations trimmed         = 8412', 40], ['VERBOSE:   Total space trimmed         = ' + S.fmt.bytes(d.free * .97), 40], ['', 30], [d.id + ' is optimized.', 40, null, 'ok']]
          : [['VERBOSE: Invoking defragmentation on ' + d.label + ' (' + d.id + ')...', 300], ...Array.from({ length: 14 }, (_, k) => [`VERBOSE: Defragmentation:  ${Math.round((k + 1) / 14 * 100)}% complete...`, 420, (k + 1) / 14 * 100]), ['', 60],
            ['VERBOSE: The operation completed successfully.', 80], ['VERBOSE:   Total fragmented space      = 0%', 40], ['', 30], [d.id + ' is optimized.', 40, null, 'ok']];
      let k = 0;
      const step = () => {
        if (!root || !p.el.isConnected) return;
        const st = steps[k++];
        if (!st) {
          busy = false; opt.disabled = false; meter.set(1);
          pct.textContent = an ? 'Analysis finished' : `${d.id} is optimized.`;
          if (!an) { S.sfx.done(); if (S.recordRun) S.recordRun({ module: 'tools', title: 'Check & optimize drive', stats: [], changes: [[`Optimized ${d.id}`, ssd(d) ? 'TRIM, nothing to undo' : 'Defragmented, nothing to undo']] }); }
          return;
        }
        const [t, w, pc, cls] = st;
        if (pc != null) { const last = out.lastElementChild; if (last && last.dataset.prog) last.textContent = t; else { const l = line(t); l.dataset.prog = '1'; } meter.set(pc / 100); }
        else line(t, cls);
        later(step, rm() ? w / 4 : w);
      };
      step();
    }
    paintInfo(true);
  },

  /* ---------------- Windows 11 layout & debloat */
  layout(p) {
    const c = cardEl('Layout');
    const items = [['Start and taskbar icons on the left', 'Like Windows 10. Takes effect at once.', false], ['Classic right-click menu', 'Shows every option without “Show more options”.', false], ['Hide Widgets', 'Removes the weather and news button from the taskbar.', true], ['Hide the Copilot button', 'The app stays installed; only the button goes.', false], ['Hide “Recommended” in Start', 'Recently added apps and files stop showing.', false]];
    let changes = 0;
    const apply = S.ui.button('Apply', { kind: 'primary', size: 's', onClick: () => { S.sfx.done(); S.ui.toast(`${changes} layout changes applied. A restore point was made first; undo any of them in Settings › Undo history.`, { kind: 'ok' }); changes = 0; apply.disabled = true; } });
    apply.disabled = true;
    items.forEach(([a, b, on]) => c.appendChild(row(a, b, S.ui.toggle(on, () => { changes++; apply.disabled = false; }))));
    p.acts.appendChild(apply);
    p.body.appendChild(c);
    const d = cardEl('Built-in apps');
    d.appendChild(row('17 built-in apps you have not opened', 'Clipchamp, Microsoft News, Solitaire Collection, Teams (personal) and 13 more. Each can be put back from the Microsoft Store.', S.ui.button('Choose apps', { kind: 'secondary', size: 's', onClick: () => S.go('applications', 'builtin') })));
    p.body.appendChild(d);
  },

  /* ---------------- DNS & Network */
  dns(p) {
    const AD = [{ name: 'Wi-Fi', sub: 'Intel Wi-Fi 6E AX211', servers: '192.168.1.1 (from the router)' }, { name: 'Ethernet', sub: 'Realtek PCIe 2.5GbE', servers: '192.168.1.1 (from the router)' }];
    const PROV = { auto: ['Automatic', 'From the router (DHCP)'], cloudflare: ['Cloudflare', '1.1.1.1, 1.0.0.1'], google: ['Google', '8.8.8.8, 8.8.4.4'], quad9: ['Quad9', '9.9.9.9, 149.112.112.112'] };
    let cur = 'auto', pick = 'auto';
    const a = cardEl('Active adapters');
    const rows = AD.map(x => { const r = row(x.name + ' · ' + x.sub, '', S.h(`<span class="tv">${x.servers}</span>`)); a.appendChild(r); return r; });
    const c = cardEl('DNS provider for every adapter (IPv4 and IPv6)');
    const apply = S.ui.button('Apply', { kind: 'primary', size: 's', onClick: () => {
      const from = cur; cur = pick; apply.disabled = true;
      rows.forEach(r => { r.querySelector('.tv').textContent = cur === 'auto' ? '192.168.1.1 (from the router)' : PROV[cur][1]; });
      S.sfx.done(); S.ui.toast(`DNS set to ${PROV[cur][0]} on 2 adapters. Undo it in Settings › Undo history.`, { kind: 'ok' });
      if (S.recordRun) S.recordRun({ module: 'tools', title: 'DNS & Network', stats: [], changes: [['DNS servers', `${PROV[from][0]} to ${PROV[cur][0]}`]] });
    } });
    apply.disabled = true;
    const seg = S.ui.segmented(Object.keys(PROV).map(k => ({ value: k, label: PROV[k][0] })), cur, v => { pick = v; apply.disabled = v === cur; });
    c.appendChild(row('Provider', 'The addresses are fixed in the helper; nothing is typed in.', [seg, apply]));
    const f = cardEl('Cache');
    f.appendChild(row('Flush the DNS cache', 'Helps when a site moved and this PC still looks up its old address.', S.ui.button('Flush', { kind: 'secondary', size: 's', onClick: () => { S.sfx.done(); S.ui.toast('Successfully flushed the DNS Resolver Cache.', { kind: 'ok' }); } })));
    p.body.append(a, c, f);
  },

  /* ---------------- Restore point */
  restore(p) {
    const c = cardEl('');
    const last = row('Last restore point', 'Clean My Windows: before Tweaks · Dec 5, 2026, 7:02 PM', S.h('<span class="tp-tag ok">System Protection on for C:</span>'));
    c.appendChild(last);
    const m = S.ui.meter(0); m.style.flex = '1'; m.style.display = 'none';
    const go = S.ui.button('Create restore point', { kind: 'primary', size: 's', onClick: () => {
      go.disabled = true; m.style.display = ''; let v = 0;
      const step = () => { if (!root) return; v = Math.min(1, v + .07); m.set(v); if (v < 1) { later(step, rm() ? 40 : 180); return; }
        m.style.display = 'none'; go.disabled = false; last.querySelector('.tl span').textContent = 'Clean My Windows: made by hand · Dec 7, 2026, 9:41 AM';
        S.sfx.done(); S.ui.toast('Restore point created.', { kind: 'ok' }); };
      step();
    } });
    const r2 = row('Make one now', 'Windows keeps one restore point per 24 hours; if one was made today it is reused.', [m, go]);
    c.appendChild(r2);
    p.body.appendChild(c);
    p.body.appendChild(S.h('<p class="tp-note">Restore points are made automatically before Tweaks, privacy fixes, maintenance tasks and every My Tools change to Windows settings.</p>'));
  },

  /* ---------------- Hosts file */
  hosts(p) {
    const E = [['127.0.0.1', 'localhost', true, 'Windows default'], ['::1', 'localhost', true, 'Windows default'], ['0.0.0.0', 'telemetry.example-adnetwork.com', true, 'Added by you'], ['0.0.0.0', 'ads.example-tracker.net', true, 'Added by you'], ['192.168.1.20', 'nas.local', false, 'Commented out'], ['10.0.0.5', 'dev.myproject.test', true, 'Added by you']];
    const c = cardEl('C:\\Windows\\System32\\drivers\\etc\\hosts · 6 entries');
    let dirty = 0;
    const save = S.ui.button('Save', { kind: 'primary', size: 's', onClick: () => { dirty = 0; save.disabled = true; S.sfx.done(); S.ui.toast('Hosts file saved. The old file was kept; undo it in Settings › Undo history.', { kind: 'ok' }); } });
    save.disabled = true;
    E.forEach(([ip, host, on, note]) => c.appendChild(row(host, `${ip} · ${note}`, S.ui.toggle(on, () => { dirty++; save.disabled = false; }))));
    p.acts.appendChild(save);
    p.body.appendChild(c);
    p.body.appendChild(S.h('<p class="tp-note">Turning an entry off comments it out (#) instead of deleting it. Blank lines and comments in the file are kept as they are.</p>'));
  },

  /* ---------------- Registry cleaner (Expert, safe subset) */
  registry(p) {
    const c = cardEl('');
    const go = S.ui.button('Scan', { kind: 'primary', size: 's', onClick: () => scan() });
    go.disabled = !!p.expertBlocked;
    c.appendChild(row('Orphaned uninstall entries and broken App Paths', 'Nothing else is looked at.', go));
    p.body.appendChild(c);
    const ISS = [
      ['Orphaned uninstall entry', 'Zoom (removed 2026-09-14)', 'HKCU\\…\\Uninstall\\ZoomUMX — C:\\Users\\Alex\\AppData\\Roaming\\Zoom is gone'],
      ['Orphaned uninstall entry', 'Logitech G HUB 2024.3', 'HKLM\\…\\Uninstall\\{8C6A…} — uninstaller missing'],
      ['Orphaned uninstall entry', 'Java 8 Update 381', 'HKLM\\…\\Uninstall\\{26A24AE4…} — install folder missing'],
      ['Broken App Path', 'winrar.exe', 'App Paths\\winrar.exe — C:\\Program Files\\WinRAR\\WinRAR.exe not found'],
      ['Broken App Path', 'paintdotnet.exe', 'App Paths\\paintdotnet.exe — file not found']
    ];
    let list = null;
    function scan() {
      go.disabled = true; lbl(go, 'Scanning…');
      later(() => {
        if (!root) return;
        lbl(go, 'Scan again'); go.disabled = false;
        if (list) list.remove();
        list = cardEl(`${ISS.length} entries found`);
        const sel = new Set(ISS.map((_, i) => i));
        const fix = S.ui.button(`Remove ${sel.size}`, { kind: 'danger', size: 's', onClick: () => confirm2({
          title: `Remove ${sel.size} registry entries?`, head: 'A backup is saved first',
          text: 'Every removed key is exported to a .reg file first. Double-click that file to put the keys back.',
          extra: 'Backup: Documents\\Clean My Windows\\Backups\\registry-2026-12-07-0941.reg', go: `Remove ${sel.size}`,
          onGo: () => { S.sfx.done(); list.innerHTML = '<h4>Done</h4>'; list.appendChild(row(`${sel.size} entries removed`, 'Backup saved as registry-2026-12-07-0941.reg. Undo puts them back from it.', S.h('<span class="tp-tag ok">Backed up</span>'))); }
        }) });
        ISS.forEach(([kind, name, det], i) => list.appendChild(row(name, `${kind} · ${det}`, S.ui.check(true, on => { on ? sel.add(i) : sel.delete(i); lbl(fix, `Remove ${sel.size}`); fix.disabled = !sel.size; }))));
        const f = S.h('<div style="display:flex;justify-content:flex-end;margin-top:8px"></div>'); f.appendChild(fix); list.appendChild(f);
        p.body.appendChild(list);
      }, rm() ? 300 : 1800);
    }
  },

  /* ---------------- Shadow copies (Expert): delete all but the newest per volume */
  shadow(p) {
    const V = [['C:', [['Dec 7, 2026, 3:00 AM', 'Windows Update', true], ['Dec 1, 2026, 3:00 AM', 'Scheduled', false], ['Nov 24, 2026, 3:00 AM', 'Scheduled', false], ['Nov 12, 2026, 6:41 PM', 'Clean My Windows: before Tweaks', false]]], ['D:', [['Dec 3, 2026, 3:00 AM', 'Scheduled', true], ['Oct 30, 2026, 3:00 AM', 'Scheduled', false]]]];
    const older = V.reduce((a, v) => a + v[1].filter(x => !x[2]).length, 0);
    V.forEach(([vol, list]) => {
      const c = cardEl(`${vol} · ${list.length} shadow copies`);
      list.forEach(([d, why, newest]) => c.appendChild(row(d, why, S.h(newest ? '<span class="tp-tag ok">Newest, kept</span>' : '<span class="tp-tag red">Will be deleted</span>'))));
      p.body.appendChild(c);
    });
    const del = S.ui.button(`Delete ${older} older copies`, { kind: 'danger', size: 's', onClick: () => confirm2({
      title: `Delete ${older} shadow copies?`, head: 'This cannot be undone',
      text: 'Restore points and previous file versions stored in these copies are deleted for good. The newest copy on C: and on D: is kept.',
      go: `Delete ${older}`, onGo: () => { S.sfx.done(); del.disabled = true; p.body.querySelectorAll('.tp-tag.red').forEach(t => { t.textContent = 'Deleted'; }); S.ui.toast(`${older} older shadow copies deleted. About 14.2 GB freed.`, { kind: 'ok' }); }
    }) });
    del.disabled = !!p.expertBlocked;
    p.acts.appendChild(del);
  }
};

S.register('tools', {
  mount(r, sub) {
    root = r;
    if (sub && TOOLS.some(t => t.id === sub && !t.go && !t.ext)) openPanel(sub); else renderGrid();
  },
  unmount() { stopTimers(); root = null; panel = null; },
  _open: id => openPanel(id),
  _panel: () => panel
});
})();
