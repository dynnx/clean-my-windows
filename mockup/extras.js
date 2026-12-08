/* Spruce prototype v2: extras.js (shell lane)
   First-run onboarding, holiday greeting, Settings sheet (with Undo history), tray "Menu" flyout,
   Windows-style notification demo. Uses only window.S from core.js. */
(function () {
'use strict';
const S = window.S;
const $ = id => document.getElementById(id);
const rnd = (a, b) => a + Math.random() * (b - a);
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const DAY = 86400000;

/* =========================================================== undo history (demo data + live runs) */
const now = () => S.now().getTime();
const SEED = [
  { id: 'r5', module: 'smart', title: 'Smart Care', when: now() - 2 * DAY - 3.2 * 3600000, summary: 'Freed 3.86 GB, turned off 3 startup apps, changed 2 privacy settings',
    changes: [['Removed 14,208 temporary files', '2.41 GB'], ['Emptied the Recycle Bin', '1.12 GB'], ['Cleared Microsoft Edge cache', '338 MB'], ['Startup: Spotify set to off', 'HKCU\\...\\Run'], ['Startup: Steam Client Bootstrapper set to off', 'HKCU\\...\\Run'], ['Startup: Microsoft Teams set to off', 'StartupApproved'], ['Advertising ID turned off', 'AdvertisingInfo\\Enabled 1 \u2192 0'], ['Tailored experiences turned off', 'Privacy\\TailoredExperiences 1 \u2192 0']] },
  { id: 'r4', module: 'performance', title: 'Performance: balanced preset', when: now() - 9 * DAY, summary: 'Changed 6 services and the power plan',
    changes: [['Power plan: Balanced \u2192 Spruce Balanced', 'powercfg'], ['Connected User Experiences (DiagTrack): Automatic \u2192 Manual', 'Service'], ['Windows Search indexing paused on battery', 'Policy'], ['SysMain: unchanged (recommended on HDD only)', '\u2014'], ['Xbox Accessory Management: Manual \u2192 Disabled', 'Service'], ['Fax: Manual \u2192 Disabled', 'Service']] },
  { id: 'r3', module: 'applications', title: 'Applications: removed built-in apps', when: now() - 16 * DAY, summary: 'Removed 4 built-in apps (can be reinstalled from the Store)',
    changes: [['Removed Microsoft.BingNews', 'Appx package'], ['Removed Microsoft.GetHelp', 'Appx package'], ['Removed Clipchamp.Clipchamp', 'Appx package'], ['Removed Microsoft.MicrosoftSolitaireCollection', 'Appx package']] },
  { id: 'r2', module: 'cleanup', title: 'Cleanup', when: now() - 31 * DAY, summary: 'Freed 6.72 GB including Windows Update leftovers',
    changes: [['Component store cleanup (DISM /StartComponentCleanup)', '4.18 GB'], ['Delivery Optimization cache', '1.94 GB'], ['DirectX shader cache', '604 MB']] }
];
let history = S.store.get('history', null);
if (!Array.isArray(history)) history = SEED;
const saveHistory = () => S.store.set('history', history.slice(0, 30));
S.history = () => history.slice();
/* My Activity's Undo (the same journal the Settings sheet shows): resolves true once the run is put back */
S.undoRun = id => new Promise(res => {
  const r = history.find(x => x.id === id);
  if (!r || r.undone) { res(false); return; }
  setTimeout(() => { r.undone = true; saveHistory(); S.sfx.sweep(); S.ui.toast(`Undid \u201c${r.title}\u201d. ${(r.changes || []).length} changes put back.`, { kind: 'ok' }); res(true); }, 900);
});
S.recordRun = (r) => {
  const stats = (r.stats || []).map(s => `${s.value} ${String(s.label || '').toLowerCase()}`).join(', ');
  history.unshift({ id: 'r' + Date.now(), module: r.module || S.current, title: r.title || 'Run', when: now(), summary: stats || 'Applied your selections',
    changes: r.changes || (r.stats || []).map(s => [`${s.label}`, String(s.value)]) });
  saveHistory();
};

/* =========================================================== settings sheet */
const SECTIONS = [
  ['general', 'General', 'gear'], ['appearance', 'Appearance', 'M12 3.5a8.5 8.5 0 1 0 0 17a8.5 8.5 0 1 0 0-17z M12 3.5v17 M12 3.5a8.5 8.5 0 0 1 0 17z'],
  ['schedule', 'Scheduled care', 'calendar'], ['undo', 'Undo history', 'undo'], ['ignore', 'Ignore list', 'ban'], ['about', 'About', 'info']
];
function srow(icon, title, sub, control) {
  const r = S.h(`<div class="srow"><span class="si">${S.icon(icon)}</span><div class="st"><b>${S.esc(title)}</b>${sub ? `<span>${S.esc(sub)}</span>` : ''}</div></div>`);
  if (control) (Array.isArray(control) ? control : [control]).forEach(c => r.appendChild(c));
  return r;
}
function dd(label, options, onPick) {
  let cur = label;
  const b = S.h(`<button type="button" class="dd"><span>${S.esc(cur)}</span>${S.icon('chevD')}</button>`);
  b.addEventListener('click', () => S.ui.menu(b, options.map(o => ({ label: o, checked: o === cur, onClick: () => { cur = o; b.querySelector('span').textContent = o; if (onPick) onPick(o); } })), { align: 'end' }));
  return b;
}
const prefs = Object.assign({ launch: true, tray: true, expert: false, lang: 'English (United States)', schedule: 'weekly', day: 'Sunday', time: '7:00 PM', notifyOnly: true, onBattery: false, holdDays: '7 days' }, S.store.get('prefs', {}));
const savePrefs = () => S.store.set('prefs', prefs);
let ignore = S.store.get('ignore', null) || [
  ['C:\\Users\\Alex\\Projects\\node-cache', 'Folder, added 12 days ago'],
  ['C:\\Users\\Alex\\AppData\\Local\\JetBrains', 'Folder, added last month'],
  ['Steam download cache', 'Cleanup item, added last month'],
  ['Discord (startup item)', 'Performance item, added in October']
];

const pages = {
  general(m) {
    m.appendChild(S.h('<h2>General</h2>'));
    const g = S.h('<div class="sgroup"></div>');
    g.append(
      srow('power', 'Open Clean My Windows when I sign in', 'Starts quietly in the tray. The scan still waits for you.', S.ui.toggle(prefs.launch, v => { prefs.launch = v; savePrefs(); })),
      srow('M4 18.5h16 M7 15.5h10', 'Show Clean My Windows in the system tray', 'Live CPU, memory, disk and network in the Menu flyout.', S.ui.toggle(prefs.tray, v => { prefs.tray = v; savePrefs(); })),
      srow('warn', 'Expert mode', 'Shows Expert items (UAC, Core Isolation, Reserved Storage). Each one asks again before it runs.', [S.ui.badge('Expert', 'expert'), S.ui.toggle(prefs.expert, v => { prefs.expert = v; savePrefs(); if (v) S.ui.toast('Expert items are now visible. Each one asks you to confirm first.', { kind: 'warn' }); })]),
      srow('globe', 'Language', null, dd(prefs.lang, ['English (United States)', 'English (United Kingdom)', 'Deutsch', 'Espa\u00f1ol', 'Fran\u00e7ais', 'Portugu\u00eas (Brasil)'], v => { prefs.lang = v; savePrefs(); })),
      srow('clock', 'Keep cleaned files for', 'Cleaned files (not caches) wait in a holding folder so you can undo.', dd(prefs.holdDays, ['3 days', '7 days', '14 days', '30 days'], v => { prefs.holdDays = v; savePrefs(); }))
    );
    m.appendChild(g);
    m.appendChild(S.h('<h3>Getting started</h3>'));
    const g2 = S.h('<div class="sgroup"></div>');
    g2.append(srow('refresh', 'Show onboarding again', 'Walk through the welcome, the helper and your theme choices.', S.ui.button('Show', { kind: 'secondary', size: 's', onClick: () => { sheet && sheet.close(); setTimeout(() => S.showOnboarding(true), 220); } })),
      srow('bell', 'Preview a notification', 'This is how scheduled care tells you what it found.', S.ui.button('Preview', { kind: 'secondary', size: 's', onClick: () => S.notify() })));
    m.appendChild(g2);
  },
  appearance(m) {
    m.appendChild(S.h('<h2>Appearance</h2>'));
    const g = S.h('<div class="sgroup"></div>');
    const snowT = S.ui.toggle(S.state.snow, v => S.set('snow', v));
    g.append(
      srow('tree', 'Holiday theme', 'Automatic turns it on from 1 December to 6 January: snow, lights, holiday colours and sleigh bells.', S.ui.segmented([{ value: 'auto', label: 'Automatic' }, { value: 'on', label: 'Always' }, { value: 'off', label: 'Off' }], S.state.holidayMode, v => S.set('holidayMode', v))),
      srow('snow', 'Falling snow', 'Keep the holiday colours but stop the snow.', snowT),
      srow('speaker', 'Sound', 'Short, quiet sounds on scan, results and finish. Never on hover.', S.ui.toggle(S.state.soundOn, v => { S.set('soundOn', v); S.applyTheme(); if (v) S.sfx.toggle(true); })),
      srow('M4 12h3l2-6 4 12 2-6h5', 'Follow Windows animation effects', 'When Windows has animations off, Clean My Windows stops snow, drift and twinkle.', S.ui.toggle(S.state.motionFollowsSystem, v => { S.set('motionFollowsSystem', v); rmRow.style.display = v ? 'none' : ''; })),
    );
    const rmRow = srow('pause' in S.icons ? 'pause' : 'M8 5v14 M16 5v14', 'Reduce motion in Clean My Windows', 'Cross-fades only.', S.ui.toggle(S.state.reduceMotionPref, v => S.set('reduceMotionPref', v)));
    rmRow.style.display = S.state.motionFollowsSystem ? 'none' : '';
    g.appendChild(rmRow);
    m.appendChild(g);
    m.appendChild(S.h(`<p class="note">Holiday theme is ${S.state.holiday ? 'on' : 'off'} right now. Sounds and art are original to Clean My Windows.</p>`));
  },
  schedule(m) {
    m.appendChild(S.h('<h2>Scheduled care</h2>'));
    const g = S.h('<div class="sgroup"></div>');
    const next = S.h('<p class="note"></p>');
    const paintNext = () => {
      if (prefs.schedule === 'off') { next.textContent = 'Scheduled care is off.'; return; }
      const d = S.now(), days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'], target = days.indexOf(prefs.day);
      const n = new Date(d); n.setDate(d.getDate() + ((target - d.getDay() + 7) % 7 || 7));
      if (prefs.schedule === 'monthly') { n.setMonth(d.getMonth() + 1); n.setDate(1); }
      next.textContent = `Next check: ${n.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' })} at ${prefs.time}. ${prefs.notifyOnly ? 'Clean My Windows will tell you what it found and wait.' : 'Clean My Windows will clean safe items on its own.'}`;
    };
    g.append(
      srow('calendar', 'Run Smart Care', 'A scan in the background, then a notification.', S.ui.segmented([{ value: 'off', label: 'Off' }, { value: 'weekly', label: 'Weekly' }, { value: 'monthly', label: 'Monthly' }], prefs.schedule, v => { prefs.schedule = v; savePrefs(); paintNext(); })),
      srow('clock', 'Day and time', null, [dd(prefs.day, ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'], v => { prefs.day = v; savePrefs(); paintNext(); }), dd(prefs.time, ['8:00 AM', '12:00 PM', '5:00 PM', '7:00 PM', '9:00 PM'], v => { prefs.time = v; savePrefs(); paintNext(); })]),
      srow('bell', 'Only notify, never clean on its own', 'Recommended. You review everything before it runs.', S.ui.toggle(prefs.notifyOnly, v => { prefs.notifyOnly = v; savePrefs(); paintNext(); })),
      srow('battery', 'Also run on battery', 'Off by default so a laptop is not slowed down unplugged.', S.ui.toggle(prefs.onBattery, v => { prefs.onBattery = v; savePrefs(); }))
    );
    m.append(g, next); paintNext();
  },
  undo(m) {
    m.appendChild(S.h('<h2>Undo history</h2>'));
    m.appendChild(S.h('<p class="note" style="margin:-8px 0 14px">Every run is written to a journal with the old value of each setting. A restore point is made before each run (Windows keeps one per day).</p>'));
    const list = S.h('<div class="hist"></div>');
    /* grouped by when, with the clock time Windows would show */
    const day0 = new Date(S.now()); day0.setHours(0, 0, 0, 0);
    const bucket = w => w >= day0.getTime() ? 'Today' : w >= day0.getTime() - DAY ? 'Yesterday' : w >= day0.getTime() - 6 * DAY ? 'Earlier this week' : w >= day0.getTime() - 30 * DAY ? 'Earlier this month' : 'Older';
    const when = w => { const d = new Date(w), b = bucket(w), t = d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }); return b === 'Today' || b === 'Yesterday' ? t : b === 'Earlier this week' ? d.toLocaleDateString('en-US', { weekday: 'long' }) + ', ' + t : d.toLocaleDateString('en-US', { month: 'short', day: 'numeric' }) + ', ' + t; };
    let lastB = '';
    const rp = history.find(r => !r.undone);
    if (rp) list.appendChild(S.h(`<div class="hrp">${S.icon('shield')}<span><b>Restore point</b> Before ${S.esc(rp.title)}, ${S.esc(when(rp.when))}</span><em>Windows keeps one a day</em></div>`));
    history.forEach(r => {
      const b = bucket(r.when);
      if (b !== lastB) { list.appendChild(S.h(`<div class="hgrp">${b}</div>`)); lastB = b; }
      const mod = S.module(r.module) || S.modules[0], c = S.colors(mod.id);
      const el = S.h(`<div class="hrun${r.undone ? ' undone' : ''}"><div class="hrun-h"><span class="hi" style="background:linear-gradient(150deg,${c[2]},${c[1]})">${S.icon(mod.icon)}</span>
        <div class="ht"><b>${S.esc(r.title)}</b><span>${S.esc(when(r.when))} \u00b7 ${S.esc(r.summary)}</span></div><button type="button" class="exp" aria-label="Show changes">${S.icon('chevD')}</button></div>
        <ul>${(r.changes || []).map(ch => `<li><span>${S.esc(ch[0])}</span><span>${S.esc(ch[1] || '')}</span></li>`).join('')}</ul></div>`);
      const btn = S.ui.button(r.undone ? 'Undone' : 'Undo', { kind: 'secondary', size: 's', icon: r.undone ? 'check' : 'undo', onClick: () => {
        if (r.undone) return;
        btn.disabled = true; btn.querySelector('span').textContent = 'Undoing\u2026';
        setTimeout(() => { r.undone = true; saveHistory(); el.classList.add('undone'); btn.querySelector('span').textContent = 'Undone'; btn.innerHTML = S.icon('check') + '<span>Undone</span>'; S.sfx.sweep(); S.ui.toast(`Undid \u201c${r.title}\u201d. ${(r.changes || []).length} changes put back.`, { kind: 'ok' }); }, 900);
      } });
      if (r.undone) btn.disabled = true;
      el.querySelector('.hrun-h').insertBefore(btn, el.querySelector('.exp'));
      el.querySelector('.exp').addEventListener('click', () => { el.classList.toggle('open'); S.sfx.tock(); });
      list.appendChild(el);
    });
    if (!history.length) list.appendChild(S.ui.empty('smart', 'Nothing to undo yet', 'Runs show up here with every change they made.'));
    m.appendChild(list);
  },
  ignore(m) {
    m.appendChild(S.h('<h2>Ignore list</h2>'));
    m.appendChild(S.h('<p class="note" style="margin:-8px 0 14px">Clean My Windows never scans, suggests or changes these.</p>'));
    const g = S.h('<div class="sgroup"></div>');
    const paint = () => {
      g.innerHTML = '';
      ignore.forEach((it, i) => {
        const r = S.h(`<div class="ign">${S.icon(/^[A-Z]:\\/.test(it[0]) ? 'folder' : 'ban')}<span>${S.esc(it[0])}</span><em>${S.esc(it[1])}</em><button type="button" aria-label="Remove">${S.icon('x')}</button></div>`);
        r.querySelector('button').addEventListener('click', () => { ignore.splice(i, 1); S.store.set('ignore', ignore); S.sfx.poof(); paint(); });
        g.appendChild(r);
      });
      if (!ignore.length) g.appendChild(S.h('<p class="note">Nothing is ignored.</p>'));
    };
    paint();
    const add = S.ui.button('Add folder', { kind: 'secondary', size: 's', icon: 'plus', onClick: () => {
      const picks = ['C:\\Users\\Alex\\Videos\\OBS recordings', 'D:\\Games\\SteamLibrary', 'C:\\Users\\Alex\\Documents\\Taxes 2025'];
      const p = picks.find(x => !ignore.some(i => i[0] === x)); if (!p) return;
      ignore.unshift([p, 'Folder, added just now']); S.store.set('ignore', ignore); S.sfx.select(); paint();
    } });
    add.style.marginTop = '12px';
    m.append(g, add);
  },
  about(m) {
    m.appendChild(S.h(`<div class="about"><span class="am">${S.mark()}</span><div><b>Clean My Windows</b><span>PC care for Windows \u00b7 Prototype 0.2 (demo data)</span><span>Windows 10 22H2 and Windows 11 23H2 to 25H2</span></div></div>`));
    m.appendChild(S.h('<h3>Open-source credits</h3>'));
    m.appendChild(S.h(`<div class="credit"><b>Windows11-Optimizer-Debloater</b><br>Copyright \u00a9 2023 Vuk Leki\u0107. Licensed under the MIT License. Clean My Windows\u2019s tweak catalogue starts from its configuration files.</div>`));
    m.appendChild(S.h(`<div class="credit"><b>Illustrations and sounds</b><br>Original to Clean My Windows. Sounds are synthesised in this prototype; the app ships recorded versions.</div>`));
    m.appendChild(S.h('<p class="note">Clean My Windows is not affiliated with Microsoft. Windows is a trademark of the Microsoft group of companies.</p>'));
  }
};
let sheet = null;
S.openSettings = (section) => {
  if (sheet) { sheet.close(); }
  const box = S.h(`<div class="set"><nav class="set-nav"><div class="set-ttl"><span class="tb-mark">${S.mark()}</span>Settings</div></nav><div class="set-main"></div></div>`);
  const nav = box.querySelector('.set-nav'), main = box.querySelector('.set-main');
  const show = id => {
    nav.querySelectorAll('button').forEach(b => b.classList.toggle('on', b.dataset.id === id));
    main.innerHTML = ''; pages[id](main); main.scrollTop = 0;
    main.animate && !S.state.reduceMotion && main.animate([{ opacity: 0, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }], { duration: 260, easing: 'cubic-bezier(.22,1,.36,1)' });
  };
  SECTIONS.forEach(([id, label, ic]) => {
    const b = S.h(`<button type="button" data-id="${id}">${S.icon(ic)}<span>${S.esc(label)}</span></button>`);
    b.addEventListener('click', () => { if (!b.classList.contains('on')) { S.sfx.tock(); show(id); } });
    nav.appendChild(b);
  });
  sheet = S.ui.sheet({ cls: 'settings', body: box, bare: true, silent: true, onClose: () => { sheet = null; } });
  const x = S.h(`<button type="button" class="sheet-x" aria-label="Close">${S.icon('x')}</button>`); x.addEventListener('click', () => sheet && sheet.close()); sheet.el.appendChild(x);
  show(pages[section] ? section : 'general');
  return sheet;
};

/* =========================================================== onboarding */
S.showOnboarding = (force) => {
  if (!force && S.store.get('onboarded', false)) return null;
  let step = 0, helper = 'idle';
  const box = S.h(`<div style="position:relative;display:flex;flex-direction:column;height:100%"><div class="onb-bg"></div><div class="onb-in"></div>
    <div class="onb-f"><button type="button" class="btn ghost onb-skip">Skip</button><div class="onb-dots"><i></i><i></i><i></i></div><span class="sp"></span><button type="button" class="btn secondary onb-back">Back</button><button type="button" class="btn primary onb-next" style="margin-left:8px;min-width:120px">Continue</button></div></div>`);
  const inn = box.querySelector('.onb-in'), dots = [...box.querySelectorAll('.onb-dots i')], next = box.querySelector('.onb-next'), back = box.querySelector('.onb-back');
  const s1 = S.h(`<div class="onb-step"><div class="onb-art">${S.art('smart', { state: 'idle', size: 220 })}</div><h2>Welcome to Clean My Windows</h2>
    <p>Care for your PC the calm way: one scan finds junk, privacy leaks, slow startup and stale apps. You see everything before anything changes, and every change can be undone.</p>
    <div class="onb-pts">
      <div class="onb-pt">${S.icon('eye')}<b>Review first</b><span>Nothing is removed without showing you the files.</span></div>
      <div class="onb-pt">${S.icon('undo')}<b>Undo anything</b><span>Each run is journaled, with a restore point before it.</span></div>
      <div class="onb-pt">${S.icon('lock')}<b>Stays on your PC</b><span>No account, no uploads. Fixed rules, checked locally.</span></div></div></div>`);
  const s2 = S.h(`<div class="onb-step hide-r"><div class="onb-art">${S.art('helper-lock', { state: 'idle', size: 220 })}</div><h2>Install the Clean My Windows helper</h2>
    <p>Some care needs administrator rights, like Windows Update leftovers and services. The helper is a small Windows service that does that work, so you are not asked for permission every time.</p>
    <div class="onb-pts">
      <div class="onb-pt">${S.icon('shield')}<b>A fixed list</b><span>It accepts only known actions, never free-form commands.</span></div>
      <div class="onb-pt">${S.icon('file')}<b>Signed journal</b><span>Every change is written down with its old value.</span></div>
      <div class="onb-pt">${S.icon('trash')}<b>Easy to remove</b><span>Uninstalling Clean My Windows removes the helper too.</span></div></div>
    <div class="helper-prog"></div></div>`);
  const s3 = S.h(`<div class="onb-step hide-r"><div class="onb-art" style="width:170px;height:170px">${S.art('gift', { state: 'idle', size: 170 })}</div><h2>Make it yours</h2>
    <p>Clean My Windows dresses up for the holidays from 1 December to 6 January. Change this any time in Settings.</p><div class="onb-opts"></div></div>`);
  const opts = s3.querySelector('.onb-opts');
  const o1 = S.h('<div class="onb-opt"><div class="st"><b>Holiday theme</b><span>Snow, lights, holiday colours and sleigh bells</span></div></div>');
  o1.appendChild(S.ui.segmented([{ value: 'auto', label: 'Automatic' }, { value: 'on', label: 'Always' }, { value: 'off', label: 'Off' }], S.state.holidayMode, v => { S.set('holidayMode', v); refreshArt(); }));
  const o2 = S.h('<div class="onb-opt"><div class="st"><b>Sound</b><span>Short, quiet sounds when a scan starts and finishes</span></div></div>');
  o2.appendChild(S.ui.toggle(S.state.soundOn, v => { S.set('soundOn', v); S.applyTheme(); if (v) { S.sfx.unlock(); S.sfx.found(); } }));
  const o3 = S.h('<div class="onb-opt"><div class="st"><b>Falling snow</b><span>Only while the holiday theme is on</span></div></div>');
  o3.appendChild(S.ui.toggle(S.state.snow, v => S.set('snow', v)));
  opts.append(o1, o2, o3);
  const refreshArt = () => { s1.querySelector('.onb-art').innerHTML = S.art('smart', { state: 'idle', size: 220 }); s3.querySelector('.onb-art').innerHTML = S.art('gift', { state: 'idle', size: 170 }); };
  const steps = [s1, s2, s3];
  inn.append(s1, s2, s3);
  const paint = () => {
    steps.forEach((s, i) => { s.classList.toggle('hide-l', i < step); s.classList.toggle('hide-r', i > step); s.setAttribute('aria-hidden', String(i !== step)); });
    dots.forEach((d, i) => d.classList.toggle('on', i === step));
    back.style.visibility = step ? 'visible' : 'hidden';
    next.textContent = step === 1 ? (helper === 'done' ? 'Continue' : helper === 'busy' ? 'Installing\u2026' : 'Install helper') : step === 2 ? 'Get started' : 'Continue';
    next.disabled = helper === 'busy';
  };
  const installHelper = () => {
    helper = 'busy'; paint();
    const prog = s2.querySelector('.helper-prog'); prog.innerHTML = ''; prog.classList.add('on');
    const m = S.ui.meter(0, { label: 'Installing Clean My Windows Helper service' }); prog.appendChild(m);
    let f = 0; const t = setInterval(() => {
      f = Math.min(1, f + rnd(.08, .2)); m.set(f);
      if (f >= 1) { clearInterval(t); setTimeout(() => { prog.innerHTML = `<span class="helper-ok">${S.icon('check')}Helper installed and running</span>`; helper = 'done'; S.sfx.found(); paint(); }, 300); }
    }, 220);
  };
  const finish = () => { S.store.set('onboarded', true); sh.close(); setTimeout(() => S.maybeGreet(), 500); };
  next.addEventListener('click', () => {
    if (step === 1 && helper === 'idle') { installHelper(); return; }
    if (step === 2) { S.sfx.done(); if (S.state.holiday) S.confetti(); finish(); return; }
    step++; S.sfx.tock(); paint();
  });
  back.addEventListener('click', () => { if (step) { step--; S.sfx.tock(); paint(); } });
  box.querySelector('.onb-skip').addEventListener('click', () => finish());
  const sh = S.ui.sheet({ cls: 'onb', body: box, bare: true, dismissable: false });
  /* holiday: a light snowfall behind the welcome (miniSnow stops when the sheet closes) */
  if (S.state.holiday) { const cv = S.h('<canvas class="onb-snow"></canvas>'); box.querySelector('.onb-bg').appendChild(cv); setTimeout(() => miniSnow(cv, 46, () => cv.isConnected), 60); }
  paint();
  return sh;
};

/* =========================================================== holiday greeting (first open in the season) */
S.maybeGreet = (force) => {
  const d = S.now(), season = d.getMonth() === 0 ? d.getFullYear() - 1 : d.getFullYear();
  if (!force && (!S.state.holiday || !S.isHolidaySeason() || S.store.get('greeted', 0) === season)) return null;
  S.store.set('greeted', season);
  const box = S.h(`<div style="position:relative"><div class="onb-bg"></div><div class="greet-in"><canvas></canvas><div class="greet-art">${S.art('tree', { state: 'idle', size: 190 })}</div>
    <h2>Happy holidays from Clean My Windows</h2><p>Clean My Windows is dressed up until 6 January: snow, lights and a few sleigh bells. Prefer it plain? Switch it off in Settings, Appearance.</p></div></div>`);
  const sh = S.ui.sheet({ cls: 'greet', body: box, bare: true, actions: [
    { label: 'Turn off', kind: 'secondary', onClick: () => { S.set('holidayMode', 'off'); S.ui.toast('Holiday theme is off. Turn it back on in Settings.', { kind: 'info' }); } },
    { label: 'Lovely, thanks', kind: 'primary', onClick: () => { S.sfx.found(); } }] });
  const cv = box.querySelector('canvas'); miniSnow(cv, 40, () => sh.el.isConnected);
  return sh;
};

/* small snow painter used by the greeting card and the tray header */
function miniSnow(cv, n, alive) {
  if (S.state.reduceMotion) return;
  const dpr = (window.devicePixelRatio || 1) * (S._scale || 1);
  let W = 0, H = 0, fl = [];
  const size = () => { W = cv.offsetWidth || 300; H = cv.offsetHeight || 90; cv.width = W * dpr; cv.height = H * dpr; };
  const c = cv.getContext('2d');
  requestAnimationFrame(() => {
    size(); c.setTransform(dpr, 0, 0, dpr, 0, 0);
    for (let i = 0; i < n; i++) fl.push({ x: rnd(0, W), y: rnd(0, H), r: rnd(.6, 2.2), v: rnd(10, 30), p: rnd(0, 6) });
    let last = performance.now();
    const f = t => {
      if (!alive() || !S.state.holiday) { c.clearRect(0, 0, W, H); return; }
      const dt = Math.min(.05, (t - last) / 1000); last = t; c.clearRect(0, 0, W, H);
      fl.forEach(s => { s.y += s.v * dt; s.p += dt; s.x += Math.sin(s.p) * 8 * dt + 4 * dt; if (s.y > H + 3) { s.y = -3; s.x = rnd(0, W); } if (s.x > W + 3) s.x = -3;
        c.globalAlpha = .55 + s.r / 5; c.beginPath(); c.arc(s.x, s.y, s.r, 0, 6.283); c.fillStyle = '#fff'; c.fill(); });
      requestAnimationFrame(f);
    };
    requestAnimationFrame(f);
  });
}

/* =========================================================== tray "Menu" flyout */
const sys = {
  cpu: Array.from({ length: 40 }, () => rnd(8, 22)), mem: Array.from({ length: 40 }, () => rnd(60, 64)), down: Array.from({ length: 40 }, () => rnd(.2, 4)), up: Array.from({ length: 40 }, () => rnd(.05, .6)),
  memTotal: 16, diskFree: 142.6, diskTotal: 476.3, batt: 78
};
function stepSys() {
  const last = a => a[a.length - 1];
  const push = (a, v) => { a.push(v); a.shift(); };
  push(sys.cpu, clamp(last(sys.cpu) + rnd(-7, 7) + (Math.random() < .08 ? rnd(15, 35) : 0) - (last(sys.cpu) > 40 ? 8 : 0), 3, 96));
  push(sys.mem, clamp(last(sys.mem) + rnd(-.6, .6), 35, 92));
  push(sys.down, clamp(last(sys.down) * rnd(.6, 1.4) + (Math.random() < .1 ? rnd(4, 18) : 0), .05, 48));
  push(sys.up, clamp(last(sys.up) * rnd(.6, 1.4) + (Math.random() < .06 ? rnd(1, 4) : 0), .02, 12));
}
function spark(a, max, color) {
  const w = 160, h = 38, n = a.length, pts = a.map((v, i) => [i / (n - 1) * w, h - 3 - (v / max) * (h - 8)]);
  const line = pts.map((p, i) => (i ? 'L' : 'M') + p[0].toFixed(1) + ' ' + p[1].toFixed(1)).join(' ');
  const id = 'sp' + color.replace('#', '');
  return `<svg class="spark" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none"><defs><linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${color}" stop-opacity=".38"/><stop offset="1" stop-color="${color}" stop-opacity="0"/></linearGradient></defs><path d="${line} L ${w} ${h} L 0 ${h} Z" fill="url(#${id})"/><path d="${line}" fill="none" stroke="${color}" stroke-width="1.5" vector-effect="non-scaling-stroke" stroke-linejoin="round"/></svg>`;
}
const fmtRate = mb => mb >= 1 ? mb.toFixed(1) + ' MB/s' : Math.round(mb * 1024) + ' KB/s';
let tray = null;
S.openTray = () => {
  if (tray) { tray.close(); return; }
  closeNotif();
  const el = S.h(`<div class="tray" role="dialog" aria-label="Clean My Windows menu">
    <div class="tray-h"><canvas></canvas><div class="tray-hr"><span class="tb-mark">${S.mark()}</span><div><b>Clean My Windows</b><span>Last Smart Care ${S.esc(S.machine.lastSmartCare())}</span></div><button type="button" class="side-ico" title="Settings">${S.icon('gear')}</button></div>
      <div class="tray-status"><i></i><span>Your PC is in good shape. ${S.fmt.bytes(S.data.machine.junk)} can be cleaned.</span></div></div>
    <div class="tray-tiles">
      <div class="tile" data-k="cpu"><div class="tile-k">${S.icon('cpu')}CPU</div><div class="tile-v"></div><div class="tile-s">Core i7-12700H \u00b7 2.3 GHz</div></div>
      <div class="tile" data-k="mem"><div class="tile-k">${S.icon('memory')}Memory</div><div class="tile-v"></div><div class="tile-s"></div></div>
      <div class="tile" data-k="disk"><div class="tile-k">${S.icon('disk')}Disk</div><div class="tile-v"></div><div class="tile-s">Local Disk (C:) \u00b7 of ${Math.round(S.machine.drive('C:').total / 1073741824)} GB</div></div>
      <div class="tile" data-k="net"><div class="tile-k">${S.icon('net')}Network</div><div class="tile-v"></div><div class="tile-s"></div></div></div>
    <div class="tray-batt"><span class="bi"><i></i></span><b></b><span class="bt"></span></div>
    <div class="tray-act"></div>
    <div class="tray-f"><span>Demo data \u00b7 updates every second</span><button type="button">Open Clean My Windows</button></div></div>`);
  const T = k => el.querySelector(`.tile[data-k=${k}]`);
  const act = el.querySelector('.tray-act');
  const ram = S.ui.button('Free up RAM', { kind: 'secondary', icon: 'memory', onClick: () => {
    ram.disabled = true; S.sfx.sweep(); const before = sys.mem[sys.mem.length - 1];
    let i = 0; const t = setInterval(() => { sys.mem.push(clamp(sys.mem[sys.mem.length - 1] - rnd(2, 4), 38, 92)); sys.mem.shift(); paint(); if (++i >= 5) { clearInterval(t); const freed = (before - sys.mem[sys.mem.length - 1]) / 100 * sys.memTotal; ram.querySelector('span').textContent = `Freed ${freed.toFixed(1)} GB`; S.sfx.found(); setTimeout(() => { if (ram.isConnected) { ram.disabled = false; ram.querySelector('span').textContent = 'Free up RAM'; } }, 2400); } }, 160);
  } });
  const care = S.ui.button('Smart Care', { kind: 'primary', icon: 'smart', onClick: () => { tray.close(); S.go('smart'); S.sfx.tock(); setTimeout(() => { const o = document.querySelector('#screen .orb'); if (o) o.click(); }, 450); } });
  act.append(ram, care);
  el.querySelector('.tray-hr .side-ico').addEventListener('click', () => { tray.close(); S.openSettings(); });
  el.querySelector('.tray-f button').addEventListener('click', () => { tray.close(); S.sfx.tock(); });
  const paint = () => {
    const L = a => a[a.length - 1];
    T('cpu').querySelector('.tile-v').innerHTML = `${Math.round(L(sys.cpu))}<small>%</small>`;
    T('cpu').querySelectorAll('svg.spark').forEach(s => s.remove()); T('cpu').insertAdjacentHTML('beforeend', spark(sys.cpu, 100, '#7FD3FF'));
    const used = L(sys.mem) / 100 * sys.memTotal;
    T('mem').querySelector('.tile-v').innerHTML = `${used.toFixed(1)}<small>GB</small>`;
    T('mem').querySelector('.tile-s').textContent = `${(sys.memTotal - used).toFixed(1)} GB free of ${sys.memTotal} GB`;
    T('mem').querySelectorAll('svg.spark').forEach(s => s.remove()); T('mem').insertAdjacentHTML('beforeend', spark(sys.mem, 100, '#B69CFF'));
    const dc = S.machine.drive('C:'); sys.diskFree = dc.free / 1073741824; sys.diskTotal = dc.total / 1073741824;
    T('disk').querySelector('.tile-v').innerHTML = `${sys.diskFree.toFixed(1)}<small>GB free</small>`;
    if (!T('disk').querySelector('.meter-t')) T('disk').insertAdjacentHTML('beforeend', `<div class="meter-t"><div class="meter-f" style="background:linear-gradient(90deg,#5BE0A2,#3FCF89)"></div></div>`);
    T('disk').querySelector('.meter-f').style.transform = `scaleX(${1 - sys.diskFree / sys.diskTotal})`;
    T('net').querySelector('.tile-v').innerHTML = `${fmtRate(L(sys.down)).replace(/ (\S+)$/, '<small>$1</small>')}`;
    T('net').querySelector('.tile-s').textContent = `\u2191 ${fmtRate(L(sys.up))} \u00b7 Wi-Fi, 5 GHz`;
    T('net').querySelectorAll('svg.spark').forEach(s => s.remove()); T('net').insertAdjacentHTML('beforeend', spark(sys.down, Math.max(8, ...sys.down), '#5BE0A2'));
    const b = el.querySelector('.tray-batt'); b.querySelector('i').style.width = sys.batt + '%'; b.querySelector('b').textContent = Math.round(sys.batt) + '%';
    const mins = Math.round(sys.batt * 2.06); b.querySelector('.bt').textContent = `${Math.floor(mins / 60)} h ${mins % 60} min remaining`;
  };
  paint();
  const timer = setInterval(() => { stepSys(); sys.batt = Math.max(5, sys.batt - .01); paint(); }, 1000);
  $('deskLayer').appendChild(el);
  $('trayBtn').classList.add('open');
  if (S.state.holiday) miniSnow(el.querySelector('.tray-h canvas'), 34, () => el.isConnected);
  S.sfx.open();
  const onDown = e => { if (!el.contains(e.target) && !$('trayBtn').contains(e.target)) tray && tray.close(); };
  setTimeout(() => document.addEventListener('pointerdown', onDown, true), 0);
  tray = {
    el, close() {
      clearInterval(timer); document.removeEventListener('pointerdown', onDown, true); $('trayBtn').classList.remove('open');
      el.classList.add('closing'); setTimeout(() => el.remove(), 180); tray = null; S.sfx.close();
    }
  };
  return tray;
};

/* =========================================================== Windows-style notification */
let notif = null;
function closeNotif() { if (notif) { const n = notif; notif = null; n.classList.add('out'); setTimeout(() => n.remove(), 260); } }
S.notify = (o) => {
  o = o || {};
  if (tray) tray.close();
  closeNotif();
  const el = S.h(`<div class="notif" role="alert"><div class="notif-h"><span class="tb-mark">${S.mark()}</span><span>Clean My Windows</span><span style="color:rgba(255,255,255,.45)">\u00b7 now</span><button type="button" class="x" aria-label="Dismiss">${S.icon('x')}</button></div>
    <div class="notif-b"><span class="na">${S.art('cleanup', { state: 'idle', size: 48 })}</span><div><b>${S.esc(o.title || S.fmt.bytes(S.data.machine.junk) + ' can be cleaned')}</b><span>${S.esc(o.body || `Weekly Smart Care found system junk, ${S.data.machine.startupHigh} high-impact startup apps and ${S.data.machine.updates} app updates. Nothing has been changed yet.`)}</span></div></div>
    <div class="notif-a"></div></div>`);
  const a = el.querySelector('.notif-a');
  a.append(S.ui.button(o.primary || 'Review', { kind: 'primary', onClick: () => { closeNotif(); S.go(o.module || 'smart'); } }), S.ui.button('Later', { kind: 'secondary', onClick: () => closeNotif() }));
  el.querySelector('.x').addEventListener('click', () => closeNotif());
  el.querySelectorAll('.btn.primary').forEach(b => { b.style.background = 'linear-gradient(180deg,var(--acc),var(--acc2))'; b.style.color = 'var(--acc-ink)'; });
  el.querySelectorAll('.btn.secondary').forEach(b => { b.style.background = 'rgba(255,255,255,.08)'; });
  $('deskLayer').appendChild(el); notif = el;
  S.sfx.found();
  setTimeout(() => { if (notif === el) closeNotif(); }, o.ms || 9000);
  return { close: closeNotif, el };
};
S.closeDesk = () => { if (tray) { tray.close(); return true; } if (notif) { closeNotif(); return true; } return false; };

/* =========================================================== boot hook */
S.extrasBoot = () => {
  $('trayBtn').addEventListener('click', () => S.openTray());
  $('tkSpruce').addEventListener('click', () => S.ui.toast('Clean My Windows is already open.', { kind: 'info' }));
  const q = S.query;
  if (q.get('skipintro') === '1' || q.get('intro') === '0') return;
  setTimeout(() => { if (!S.showOnboarding(false)) S.maybeGreet(); }, 600);
};
})();
