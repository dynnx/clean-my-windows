// Run: python3 -m http.server 18431 --bind 127.0.0.1 from the REPO ROOT in one shell (icons come from ../assets), then
//   node mockup/tests/qa.js <outDir>
// Needs playwright-core (npm i -D playwright-core, or set PLAYWRIGHT_CORE to its folder) and Chrome (set CHROME
// to its executable if it isn't in the default macOS place).
// Spruce mockup v2 — headless QA walk.
// node qa.js <outDir> [phase,...]
const { chromium } = (() => {
  const mod = process.env.PLAYWRIGHT_CORE || 'playwright-core';
  try { return require(mod); } catch (e) {
    if (e.code !== 'MODULE_NOT_FOUND') throw e;
    console.error(`playwright-core not found (${mod}). Install it (npm i -D playwright-core) or set PLAYWRIGHT_CORE to its folder.`);
    process.exit(1);
  }
})();
const fs = require('fs');
const OUT = process.argv[2] || __dirname + '/qa';
const PHASES = (process.argv[3] || 'modules,chrome,holiday,rm,small,leak,file').split(',');
const BASE = process.env.BASE || 'http://127.0.0.1:18431/mockup/index.html';
fs.mkdirSync(OUT, { recursive: true });
// brief 2: Space Lens is a sidebar page again; My Activity is a bottom utility; tweaks opens from a My Tools card.
const MODS = ['smart', 'cleanup', 'protection', 'performance', 'applications', 'clutter', 'lens', 'tweaks', 'tools', 'installer', 'activity'];
const errs = [], lint = [], external = [];
let shotN = 0;

const LINT = () => {
  // Visible text leaves inside the window: clipped without ellipsis, outside the window, overlapping other text.
  const win = document.getElementById('win'); const W = win.getBoundingClientRect();
  const out = [];
  const vis = el => { for (let e = el; e && e !== document.body; e = e.parentElement) { const cs = getComputedStyle(e); if (cs.display === 'none' || cs.visibility === 'hidden' || +cs.opacity < .2) return false; } return true; };
  const clipRect = el => { // intersection with every overflow-clipping ancestor
    let r = el.getBoundingClientRect(); let L = r.left, T = r.top, R = r.right, B = r.bottom;
    for (let e = el.parentElement; e && e !== document.body; e = e.parentElement) {
      const cs = getComputedStyle(e); if (cs.overflow === 'visible' && cs.overflowX === 'visible' && cs.overflowY === 'visible') continue;
      const a = e.getBoundingClientRect(); L = Math.max(L, a.left); T = Math.max(T, a.top); R = Math.min(R, a.right); B = Math.min(B, a.bottom);
    }
    return { L, T, R, B };
  };
  const name = el => (el.className && el.className.baseVal == null ? '.' + String(el.className).trim().split(/\s+/).join('.') : el.tagName.toLowerCase()) + ' "' + el.textContent.trim().slice(0, 40) + '"';
  const leaves = [];
  // a modal sheet covers the window: only its own text counts. Floating layers (toasts, popovers) sit over the page by
  // design, so they are not compared with what is under them.
  const modal = win.querySelector('#sheetHost .sheet');
  const FLOAT = '.toasts,#popLayer,#sheetHost,.gp-bar'; // .gp-bar: App Installer's floating capsule sits over the grid by design
  win.querySelectorAll('*').forEach(el => {
    if (el.closest('svg') || el.closest('canvas')) return;
    if (modal && !el.closest('#sheetHost')) return;
    const own = [...el.childNodes].some(n => n.nodeType === 3 && n.textContent.trim());
    if (!own) return;
    const r = el.getBoundingClientRect(); if (r.width < 2 || r.height < 2) return;
    if (!vis(el)) return;
    const c = clipRect(el); if (c.R - c.L < 2 || c.B - c.T < 2) return; // scrolled out of view
    leaves.push({ el, r, c });
    const cs = getComputedStyle(el);
    if (el.scrollWidth > el.clientWidth + 2 && cs.overflow !== 'visible' && cs.textOverflow !== 'ellipsis' && el.tagName !== 'INPUT') out.push('clipped-x ' + name(el));
    if ((r.right > W.right + 1 || r.left < W.left - 1 || r.bottom > W.bottom + 1) && !el.closest('.rv-list,.scroll,[data-scroll]')) out.push('outside-window ' + name(el));
    // partially clipped by an ancestor (cut text), ignoring scroll lists' edges where >60% hidden
    const vh = c.B - c.T, vw = c.R - c.L;
    if ((vh < r.height - 3 && vh > r.height * .3) && !el.closest('.rv-list,.scroll,[data-scroll]')) out.push('cut-y ' + name(el));
    if ((vw < r.width - 3 && vw > r.width * .3) && cs.textOverflow !== 'ellipsis') out.push('cut-x ' + name(el));
  });
  for (let i = 0; i < leaves.length; i++) for (let j = i + 1; j < leaves.length; j++) {
    const a = leaves[i], b = leaves[j];
    if (a.el.contains(b.el) || b.el.contains(a.el)) continue;
    if (!!a.el.closest(FLOAT) !== !!b.el.closest(FLOAT)) continue;
    const ix = Math.min(a.c.R, b.c.R) - Math.max(a.c.L, b.c.L), iy = Math.min(a.c.B, b.c.B) - Math.max(a.c.T, b.c.T);
    if (ix > 3 && iy > 3) {
      const area = ix * iy, sm = Math.min((a.c.R - a.c.L) * (a.c.B - a.c.T), (b.c.R - b.c.L) * (b.c.B - b.c.T));
      if (area > sm * .15) out.push('overlap ' + name(a.el) + ' <> ' + name(b.el));
    }
  }
  return [...new Set(out)];
};

async function snap(p, name, opts = {}) {
  shotN++;
  const file = `${OUT}/${String(shotN).padStart(3, '0')}-${name}.png`;
  await p.screenshot({ path: file });
  const l = await p.evaluate(LINT).catch(e => ['lint failed ' + e.message]);
  if (l.length) lint.push({ shot: name, issues: l });
  return file;
}
const wait = (p, ms) => p.waitForTimeout(ms);
const flowState = p => p.evaluate(() => { const f = [...document.querySelectorAll('.flow')].find(x => x.offsetParent); return f ? f.dataset.state : null; });
async function waitState(p, st, ms = 30000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) { if (await flowState(p) === st) return true; await wait(p, 150); }
  errs.push(`[${p._mod}] timed out waiting for state ${st}`); return false;
}
async function clickOrb(p) { await p.evaluate(() => { const f = [...document.querySelectorAll('.flow')].find(x => x.offsetParent); f.querySelector('.orb').click(); }); }
async function open(p, q, hash) { await p.goto(`${BASE}?skipintro=1&sound=0&date=2026-12-07&${q}#${hash}`); await wait(p, 900); }
async function closeTop(p) { await p.keyboard.press('Escape'); await wait(p, 450); }

async function exploreTabs(p, prefix, depth = 0) {
  // click every segmented option inside the visible module view, snap each
  const segs = await p.evaluate(() => {
    const root = document.querySelector('#screen .mod-root'); if (!root) return [];
    const out = [];
    root.querySelectorAll('.seg').forEach((s, si) => { if (!s.offsetParent) return; s.querySelectorAll('button').forEach((b, bi) => out.push([si, bi, b.textContent.trim()])); });
    return out;
  });
  for (const [si, bi, label] of segs) {
    const ok = await p.evaluate(([si, bi]) => { const s = [...document.querySelectorAll('#screen .mod-root .seg')][si]; if (!s || !s.offsetParent) return false; const b = s.querySelectorAll('button')[bi]; if (!b || b.classList.contains('on')) return false; b.click(); return true; }, [si, bi]);
    if (ok) { await wait(p, 500); await snap(p, `${prefix}-seg-${label.replace(/[^a-z0-9]+/gi, '_').slice(0, 24).toLowerCase()}`); }
  }
}

async function reviews(p, id) {
  const n = await p.evaluate(() => document.querySelectorAll('#screen .card-r').length);
  for (let i = 0; i < n; i++) {
    const key = await p.evaluate(i => { const b = document.querySelectorAll('#screen .card-r')[i]; if (!b || !b.offsetParent) return null; const k = b.closest('.card').dataset.key; b.click(); return k; }, i);
    if (!key) continue;
    await wait(p, 900);
    const where = await p.evaluate(() => ({ rv: !!document.querySelector('#reviewLayer .rv'), sheet: !!document.querySelector('#sheetHost .sheet'), tool: (document.querySelector('#screen .mtool button.on') || {}).textContent || '' }));
    await snap(p, `${id}-review-${key}`);
    if (where.rv) {
      // click second category, open sort, toggle first item
      await p.evaluate(() => { const c = document.querySelectorAll('#reviewLayer .rv-cat'); if (c[1]) c[1].click(); });
      await wait(p, 450);
      await snap(p, `${id}-review-${key}-cat2`);
      const hasSort = await p.evaluate(() => { const s = document.querySelector('#reviewLayer .rv-sort'); if (s && s.offsetParent) { s.click(); return true; } return false; });
      if (hasSort) { await wait(p, 300); await snap(p, `${id}-review-${key}-sortmenu`); await closeTop(p); }
      await closeTop(p);
    } else if (where.sheet || await p.evaluate(() => S._stack.length > 0)) {
      await closeTop(p);
    } else if (where.tool && !/overview/i.test(where.tool)) {
      await exploreTabs(p, `${id}-review-${key}`);
      await p.evaluate(() => { const b = document.querySelector('#screen .mtool button'); b && b.click(); });
      await wait(p, 600);
    }
    await wait(p, 300);
    const st = await flowState(p);
    if (st !== 'results') errs.push(`[${id}] after review ${key} flow state = ${st}`);
  }
}

async function toolbarTools(p, id) {
  const tools = await p.evaluate(() => [...document.querySelectorAll('#screen .mtool button')].map(b => b.dataset.id));
  for (const t of tools.slice(1)) {
    await p.evaluate(t => document.querySelector(`#screen .mtool button[data-id="${t}"]`).click(), t);
    await wait(p, 900);
    await snap(p, `${id}-tool-${t}`);
    await exploreTabs(p, `${id}-tool-${t}`);
  }
  if (tools.length) { await p.evaluate(t => document.querySelector(`#screen .mtool button[data-id="${t}"]`).click(), tools[0]); await wait(p, 700); }
}

async function walkTweaks(p, tag, q) {
  p._mod = 'tweaks';
  await open(p, q, 'tweaks');
  await snap(p, `tweaks-${tag}landing`);
  if (tag) return;
  await p.evaluate(() => document.querySelector('#screen .orb').click()); await wait(p, 1200); await snap(p, 'tweaks-scanning');
  await wait(p, 2600); await snap(p, 'tweaks-results');
  await p.evaluate(() => document.querySelector('#screen .tw-all').click()); await wait(p, 900); await snap(p, 'tweaks-review');
  const groups = await p.evaluate(() => [...document.querySelectorAll('#reviewLayer .rv-cat')].length);
  for (let i = 1; i < groups; i++) {
    await p.evaluate(i => document.querySelectorAll('#reviewLayer .rv-cat')[i].click(), i); await wait(p, 400);
    await snap(p, `tweaks-group-${i}`);
  }
  await p.evaluate(() => document.querySelectorAll('#reviewLayer .seg button')[1].click()); await wait(p, 500); await snap(p, 'tweaks-review-all');
  await p.evaluate(() => [...document.querySelectorAll('#reviewLayer .tw-r .tgl')].filter(x => x.offsetParent).slice(0, 3).forEach(x => x.click()));
  await wait(p, 500); await snap(p, 'tweaks-pending');
  await p.evaluate(() => { const i = document.querySelector('#reviewLayer .search input'); if (i) { i.value = 'taskbar'; i.dispatchEvent(new Event('input', { bubbles: true })); } }); await wait(p, 600); await snap(p, 'tweaks-search');
  await p.evaluate(() => { const t = document.querySelector('#reviewLayer .tw-ex .tgl'); t && t.click(); }); await wait(p, 700); await snap(p, 'tweaks-expert');
  await closeTop(p); await wait(p, 300);
  await p.evaluate(() => { const b = document.querySelector('#reviewLayer .rv-run'); b && b.click(); });
  await wait(p, 1500); await snap(p, 'tweaks-applying');
  await wait(p, 8000); await snap(p, 'tweaks-applied');
}

async function walkTools(p) {
  p._mod = 'tools';
  await open(p, 'holiday=off', 'tools');
  await p.evaluate(() => S.store.set('prefs', Object.assign({}, S.store.get('prefs', {}), { expert: false })));
  await snap(p, 'tools-grid');
  // the App's 15 cards (the timer lives in CPU Parker), New on CPU Parker, layout & debloat, DNS and the drive card
  { const g = await p.evaluate(() => ({ ids: [...document.querySelectorAll('#screen .gc')].map(c => c.dataset.id), news: [...document.querySelectorAll('#screen .gc')].filter(c => /New/.test(c.querySelector('.gc-top').textContent)).map(c => c.dataset.id),
      cols: getComputedStyle(document.querySelector('#screen .gp-grid')).gridTemplateColumns.split(' ').length }));
    if (g.ids.length !== 15 || g.ids.includes('timer')) errs.push('[tools] cards = ' + g.ids.join(','));
    if (g.news.join(',') !== 'cpu,layout,dns,drive') errs.push('[tools] New pills on ' + g.news.join(','));
    if (g.cols < 1 || g.cols > 3) errs.push('[tools] grid columns = ' + g.cols); }
  await p.evaluate(() => { const s = document.querySelector('#screen .gp-scroll'); s.scrollTop = s.scrollHeight; }); await wait(p, 300); await snap(p, 'tools-grid-end');
  await p.fill('#screen .gp-search input', 'dns'); await wait(p, 300); await snap(p, 'tools-search');
  await p.fill('#screen .gp-search input', 'zzz'); await wait(p, 300); await snap(p, 'tools-search-empty');
  await p.fill('#screen .gp-search input', ''); await wait(p, 300);
  // Windows settings card opens Tweaks; its back pill returns to the grid
  await p.evaluate(() => document.querySelector('#screen .gc[data-id="tweaks"] .gc-btn').click()); await wait(p, 900);
  if (await p.evaluate(() => S.current) !== 'tweaks') errs.push('[tools] Windows settings card did not open Tweaks');
  await snap(p, 'tools-tweaks');
  await p.evaluate(() => document.querySelector('#screen .tw-back').click()); await wait(p, 900);
  if (await p.evaluate(() => S.current) !== 'tools') errs.push('[tools] Tweaks back pill did not return to My Tools');
  // an expert panel with Expert mode off
  await p.evaluate(() => S.screenDef('tools')._open('registry')); await wait(p, 500); await snap(p, 'tools-registry-expert-off');
  await p.evaluate(() => S.store.set('prefs', Object.assign({}, S.store.get('prefs', {}), { expert: true })));
  for (const id of ['cpu', 'layout', 'dns', 'drive', 'restore', 'hosts', 'registry', 'shadow']) {
    await p.evaluate(id => S.screenDef('tools')._open(id), id); await wait(p, 900); await snap(p, `tools-panel-${id}`);
  }
  await p.evaluate(() => S.screenDef('tools')._open('cpu')); await wait(p, 500);
  // CPU Parker's Timer section: Remove (forced HPET) works in Expert mode only, behind a second confirmation
  { const rem = await p.evaluate(() => { const b = [...document.querySelectorAll('#screen .tp-body .btn.danger')].find(x => /Remove/.test(x.textContent)); return b ? !b.disabled : null; });
    if (rem !== true) errs.push('[tools] CPU Parker HPET Remove (Expert on) = ' + rem); }
  await p.evaluate(() => [...document.querySelectorAll('#screen .tp-body .btn.danger')].find(x => /Remove/.test(x.textContent)).click()); await wait(p, 700); await snap(p, 'tools-cpu-hpet-confirm'); await closeTop(p);
  await p.evaluate(() => document.querySelectorAll('#screen .seg button')[2].click()); await wait(p, 300);
  await p.evaluate(() => [...document.querySelectorAll('#screen .btn.primary')].find(b => /Apply/.test(b.textContent)).click()); await wait(p, 1500); await snap(p, 'tools-cpu-applied');
  await p.evaluate(() => S.screenDef('tools')._open('registry')); await wait(p, 400);
  await p.evaluate(() => [...document.querySelectorAll('#screen .tp-body .btn.primary')][0].click()); await wait(p, 2400); await snap(p, 'tools-registry-found');
  await p.evaluate(() => [...document.querySelectorAll('#screen .tp-body .btn.danger')][0].click()); await wait(p, 700); await snap(p, 'tools-registry-confirm');
  await p.evaluate(() => document.querySelector('#sheetHost .sheet-f .btn.danger').click()); await wait(p, 700); await snap(p, 'tools-registry-done');
  await p.evaluate(() => S.screenDef('tools')._open('repair')); await wait(p, 400);
  await p.evaluate(() => S.screenDef('tools')._panel().runJob('sfc')); await wait(p, 4000); await snap(p, 'tools-repair-running');
  await wait(p, 6500); await snap(p, 'tools-repair-done');
  await p.evaluate(() => document.querySelector('#screen .rp-job[data-id="net"]').click()); await wait(p, 700); await snap(p, 'tools-repair-net-confirm'); await closeTop(p);
  await p.evaluate(() => document.querySelector('#screen .tp-back').click()); await wait(p, 600);
  await p.evaluate(() => document.querySelector('#screen .gc[data-id="revo"] .gc-btn').click()); await wait(p, 1500); await snap(p, 'tools-ext-installing');
  await p.evaluate(() => S.store.set('prefs', Object.assign({}, S.store.get('prefs', {}), { expert: false })));
}

async function walkInstaller(p) {
  p._mod = 'installer';
  await open(p, 'holiday=off', 'installer');
  await snap(p, 'installer-grid');
  const chips = await p.evaluate(() => [...document.querySelectorAll('#screen .gp-chip')].map(b => b.dataset.id));
  for (const c of chips.slice(1)) { await p.evaluate(c => document.querySelector(`#screen .gp-chip[data-id="${c}"]`).click(), c); await wait(p, 400); await snap(p, `installer-cat-${c}`); }
  await p.evaluate(() => document.querySelector('#screen .gp-chip[data-id="all"]').click()); await wait(p, 300);
  await p.fill('#screen .gp-search input', 'fire'); await wait(p, 300); await snap(p, 'installer-search');
  await p.fill('#screen .gp-search input', ''); await wait(p, 300);
  for (const id of ['c-afterburner', 'c-hwinfo', 'c-cpuz', 'c-discord']) await p.evaluate(id => document.querySelector(`#screen .gc[data-id="${id}"]`).click(), id);
  await wait(p, 500); await snap(p, 'installer-selected');
  const label = await p.evaluate(() => document.querySelector('#screen .gp-bar-go').textContent);
  if (label !== 'Install Selected (4)') errs.push('[installer] bar label = ' + label);
  await p.evaluate(() => document.querySelector('#screen .gp-bar-go').click()); await wait(p, 2500); await snap(p, 'installer-installing');
  const t0 = Date.now(); while (Date.now() - t0 < 40000 && await p.evaluate(() => !!document.querySelector('#screen .gc.busy'))) await wait(p, 400);
  await wait(p, 1200); await snap(p, 'installer-done');
  const done = await p.evaluate(() => document.querySelectorAll('#screen .gc.done').length);
  if (done !== 4) errs.push('[installer] installed cards = ' + done);
  // the bar stays: Done goes back to picking, with an empty selection
  if (await p.evaluate(() => document.querySelector('#screen .gp-bar-go').textContent) !== 'Done') errs.push('[installer] finished bar has no Done');
  await p.evaluate(() => document.querySelector('#screen .gp-bar-go').click()); await wait(p, 400);
  { const b = await p.evaluate(() => { const g = document.querySelector('#screen .gp-bar-go'); const r = document.querySelector('#screen .gp-bar').getBoundingClientRect(); return { t: g.textContent, off: g.disabled, h: r.height }; });
    if (b.t !== 'Install Selected (0)' || !b.off || b.h < 20) errs.push('[installer] idle bar = ' + JSON.stringify(b)); }
  // a preset ticks its apps
  await p.evaluate(() => [...document.querySelectorAll('#screen .gp-preset')].find(b => b.textContent === 'Essentials').click()); await wait(p, 400); await snap(p, 'installer-preset');
  if (!/^Install Selected \([1-9]/.test(await p.evaluate(() => document.querySelector('#screen .gp-bar-go').textContent))) errs.push('[installer] preset selected nothing');
}

async function walkActivity(p) {
  p._mod = 'activity';
  await open(p, 'holiday=off', 'activity');
  await snap(p, 'activity');
  const n = await p.evaluate(() => ({ recs: document.querySelectorAll('#screen .act-rec').length, runs: document.querySelectorAll('#screen .act-run').length }));
  if (!n.recs || !n.runs) errs.push('[activity] recommendations/history = ' + JSON.stringify(n));
  await p.evaluate(() => document.querySelector('#screen .act-exp').click()); await wait(p, 300);
  await p.evaluate(() => { const s = document.querySelector('#screen .gp-scroll'); s.scrollTop = s.scrollHeight; }); await wait(p, 300); await snap(p, 'activity-history');
  await p.evaluate(() => document.querySelector('#screen .act-undo:not([disabled])').click()); await wait(p, 1400); await snap(p, 'activity-undone');
  await p.fill('#screen .gp-search input', 'zzz'); await wait(p, 300); await snap(p, 'activity-search-empty');
  await p.fill('#screen .gp-search input', ''); await wait(p, 300);
  await p.evaluate(() => document.querySelector('#screen .act-rec .gc-btn').click()); await wait(p, 600);
  if (await p.evaluate(() => S.current) === 'activity') errs.push('[activity] recommendation button did not open its module');
}

async function walkModule(p, id, tag, q) {
  if (id === 'tweaks') return walkTweaks(p, tag, q);
  if (id === 'tools') return tag ? null : walkTools(p);
  if (id === 'installer') return tag ? null : walkInstaller(p);
  if (id === 'activity') return tag ? null : walkActivity(p);
  p._mod = id;
  await open(p, q, id);
  await snap(p, `${id}-${tag}landing`);
  if (tag) { /* holiday subset */ }
  await toolbarTools(p, id + '-' + tag);
  await clickOrb(p); await wait(p, 1300);
  await snap(p, `${id}-${tag}scanning`);
  await waitState(p, 'results'); await wait(p, 1400);
  await snap(p, `${id}-${tag}results`);
  if (!tag) {
    await exploreTabs(p, `${id}-results`);
    // custom results: click role=tab buttons inside fl-custom
    const tabs = await p.evaluate(() => [...document.querySelectorAll('#screen .fl-custom [role=tab]')].filter(b => b.offsetParent).map((b, i) => i));
    for (const i of tabs.slice(1)) {
      await p.evaluate(i => [...document.querySelectorAll('#screen .fl-custom [role=tab]')].filter(b => b.offsetParent)[i].click(), i);
      await wait(p, 600); await snap(p, `${id}-results-tab${i}`); await exploreTabs(p, `${id}-results-tab${i}`);
    }
    if (tabs.length > 1) { await p.evaluate(() => [...document.querySelectorAll('#screen .fl-custom [role=tab]')].filter(b => b.offsetParent)[0].click()); await wait(p, 400); }
    await reviews(p, id);
    await module_specific(p, id);
  }
  // run
  const st = await flowState(p);
  if (st === 'results') {
    const orbVisible = await p.evaluate(() => { const f = [...document.querySelectorAll('.flow')].find(x => x.offsetParent); const o = f.querySelector('.orb'); const r = o.getBoundingClientRect(); const e = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2); return !!e && (e === o || o.contains(e)); });
    if (orbVisible) await clickOrb(p);
    else await p.evaluate(() => { const b = [...document.querySelectorAll('#screen .fl-custom button.primary')].find(x => x.offsetParent); if (b) b.click(); });
    await wait(p, 1200);
    if (await p.evaluate(() => !!document.querySelector('#sheetHost .sheet'))) { await snap(p, `${id}-${tag}confirm`); await p.evaluate(() => { const b = document.querySelector('#sheetHost .sheet-f button.primary, #sheetHost .sheet-f button.danger'); b && b.click(); }); await wait(p, 900); }
    if (await p.evaluate(() => !!document.querySelector('#reviewLayer .rv'))) { await snap(p, `${id}-${tag}run-review`); await p.evaluate(() => document.querySelector('#reviewLayer .rv-run').click()); await wait(p, 1000); }
    if (await flowState(p) === 'running') await snap(p, `${id}-${tag}running`);
    if (await waitState(p, 'done', 40000)) {
      await wait(p, 1700);
      if (tag) await p.evaluate(() => S.snowcaps && S.snowcaps.fill());
      await snap(p, `${id}-${tag}done`);
      await p.evaluate(() => { const b = document.querySelector('#screen .fl-donebar .btn.primary'); b && b.click(); });
      await wait(p, 700);
      const st2 = await flowState(p); if (st2 !== 'landing') errs.push(`[${id}] Done did not return to landing (${st2})`);
    }
  } else errs.push(`[${id}] not in results before run (${st})`);
}

async function module_specific(p, id) {
  if (id === 'lens') {
    // drill into first folder, then breadcrumbs/hub back, tick two items, open review
    await p.evaluate(() => { const g = document.querySelector('#screen .fl-custom .go'); g && g.click(); });
    await wait(p, 900); await snap(p, 'lens-drill');
    await p.evaluate(() => { const g = document.querySelector('#screen .fl-custom .go'); g && g.click(); });
    await wait(p, 900); await snap(p, 'lens-drill2');
    await p.evaluate(() => { [...document.querySelectorAll('#screen .fl-custom .chk')].filter(c => c.offsetParent).slice(0, 2).forEach(c => c.click()); });
    await wait(p, 400); await snap(p, 'lens-selected');
    await p.evaluate(() => { const b = [...document.querySelectorAll('#screen .fl-custom .btn.primary')].find(x => x.offsetParent); b && b.click(); });
    await wait(p, 900); await snap(p, 'lens-review');
  }
  if (id === 'performance') {
    await p.evaluate(() => { const b = [...document.querySelectorAll('#screen .fl-custom button')].find(x => /Impact/.test(x.textContent)); b && b.click(); });
    await wait(p, 300); await snap(p, 'performance-sortmenu'); await closeTop(p);
  }
}

(async () => {
  const b = await chromium.launch({ headless: true, executablePath: process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome' });
  const mk = async (vp, extra = {}) => {
    const ctx = await b.newContext(Object.assign({ viewport: vp, deviceScaleFactor: 1.5 }, extra));
    await ctx.route('**/*', r => { const u = r.request().url(); if (u.startsWith(new URL(BASE).origin + '/') || u.startsWith('data:') || u.startsWith('blob:') || u.startsWith('file:')) return r.continue(); external.push(u); return r.abort(); });
    await ctx.addInitScript(() => {
      const live = new Set(); window.__live = live;
      const si = window.setInterval, ci = window.clearInterval;
      window.setInterval = function (f, ms, ...a) { const id = si.call(window, f, ms, ...a); live.add(id); return id; };
      window.clearInterval = function (id) { live.delete(id); return ci.call(window, id); };
    });
    const p = await ctx.newPage();
    p.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') errs.push(`[${p._mod || '-'}] console.${m.type()}: ${m.text()}`); });
    p.on('pageerror', e => errs.push(`[${p._mod || '-'}] pageerror: ${e.message}`));
    return { ctx, p };
  };
  const VP = { width: 1400, height: 900 };

  if (PHASES.includes('modules')) {
    const { ctx, p } = await mk(VP);
    for (const id of (process.env.ONLY ? process.env.ONLY.split(',') : MODS)) {
      try { await walkModule(p, id, '', 'holiday=off'); } catch (e) { errs.push(`[${id}] walk threw: ${e.message.split('\n')[0]}`); }
    }
    await ctx.close();
  }

  if (PHASES.includes('chrome')) {
    const { ctx, p } = await mk(VP); p._mod = 'chrome';
    await open(p, 'holiday=off', 'smart');
    for (const s of ['general', 'appearance', 'schedule', 'undo', 'ignore', 'about']) {
      await p.evaluate(s => S.openSettings(s), s); await wait(p, 700); await snap(p, `settings-${s}`); await closeTop(p);
    }
    await p.evaluate(() => document.querySelector('#screen .fl-cfg').click()); await wait(p, 600); await snap(p, 'configure-scan'); await closeTop(p);
    await p.evaluate(() => document.getElementById('holBtn').click()); await wait(p, 400); await snap(p, 'holiday-menu'); await closeTop(p);
    await p.evaluate(() => document.getElementById('trayBtn').click()); await wait(p, 900); await snap(p, 'tray'); await closeTop(p);
    await p.evaluate(() => { S.ui.toast('3 history entries cleared.', { kind: 'ok', action: { label: 'Undo', onClick() {} } }); S.ui.toast('Restart to finish 2 changes.', { kind: 'info' }); S.ui.toast('Defender real-time protection is off.', { kind: 'warn' }); });
    await wait(p, 600); await snap(p, 'toasts');
    await p.evaluate(() => S.notify({ title: 'Smart Care is ready', body: 'Weekly scan found 4.2 GB of junk and 3 updates.', primary: 'Review', module: 'smart' })); await wait(p, 900); await snap(p, 'notification');
    await wait(p, 5000);
    await p.evaluate(() => S.showOnboarding(true)); await wait(p, 1200); await snap(p, 'onboarding-1');
    for (let i = 2; i <= 6; i++) {
      const more = await p.evaluate(() => { const b = document.querySelector('#sheetHost .sheet [data-primary], #sheetHost .sheet .btn.primary, .onb .btn.primary, .desk-layer .btn.primary'); if (!b) return false; b.click(); return true; });
      if (!more) break; await wait(p, 900); await snap(p, `onboarding-${i}`);
    }
    await closeTop(p); await closeTop(p);
    await p.evaluate(() => S.maybeGreet(true)); await wait(p, 1200); await snap(p, 'greeting'); await closeTop(p);
    // keyboard shortcuts
    await p.keyboard.press('Control+3'); await wait(p, 600); const cur = await p.evaluate(() => S.current); if (cur !== 'protection') errs.push('Ctrl+3 went to ' + cur);
    // mute toggle
    await p.evaluate(() => document.getElementById('muteBtn').click()); await wait(p, 200);
    await ctx.close();
  }

  if (PHASES.includes('holiday')) {
    const { ctx, p } = await mk(VP);
    for (const id of ['smart', 'cleanup', 'protection']) { try { await walkModule(p, id, 'hol-', 'holiday=on'); } catch (e) { errs.push(`[hol ${id}] threw ${e.message.split('\n')[0]}`); } }
    for (const id of ['performance', 'applications', 'clutter', 'lens', 'tweaks', 'tools', 'installer', 'activity']) { p._mod = id; await open(p, 'holiday=on', id); await p.evaluate(() => S.snowcaps && S.snowcaps.fill()); await wait(p, 600); await snap(p, `${id}-hol-landing`); }
    p._mod = 'chrome'; await p.evaluate(() => document.getElementById('trayBtn').click()); await wait(p, 900); await snap(p, 'hol-tray'); await closeTop(p);
    await ctx.close();
  }

  if (PHASES.includes('rm')) {
    const { ctx, p } = await mk(VP, { reducedMotion: 'reduce' });
    p._mod = 'rm';
    await open(p, 'holiday=on&rm=1', 'smart');
    const rm = await p.evaluate(() => ({ rm: S.state.reduceMotion, snowing: document.body.classList.contains('snowing') }));
    if (!rm.rm) errs.push('reduced motion: S.state.reduceMotion false'); if (rm.snowing) errs.push('reduced motion: still snowing');
    await snap(p, 'rm-smart-landing');
    await clickOrb(p); await waitState(p, 'results', 8000); await wait(p, 500); await snap(p, 'rm-smart-results');
    await clickOrb(p); await waitState(p, 'done', 30000); await wait(p, 500); await snap(p, 'rm-smart-done');
    for (const id of ['cleanup', 'lens']) { p._mod = id; await p.evaluate(id => S.go(id), id); await wait(p, 300); await snap(p, `rm-${id}-landing`); }
    await ctx.close();
  }

  if (PHASES.includes('small')) {
    const { ctx, p } = await mk({ width: 1000, height: 700 });
    p._mod = 'small';
    await open(p, 'holiday=off', 'smart');
    const g = await p.evaluate(() => { const w = document.getElementById('win').getBoundingClientRect(); const t = document.getElementById('taskbar').getBoundingClientRect(); return { scale: S._scale, w: [w.left, w.top, w.right, w.bottom], vw: innerWidth, vh: innerHeight, tb: document.body.classList.contains('fill') ? innerHeight : t.top }; });
    if (g.w[0] < 0 || g.w[2] > g.vw || g.w[1] < 0 || g.w[3] > g.tb + 1) errs.push('small viewport: window not fitted ' + JSON.stringify(g));
    await snap(p, 'small-smart-landing');
    await clickOrb(p); await waitState(p, 'results'); await wait(p, 1200); await snap(p, 'small-smart-results');
    await p.evaluate(() => document.querySelector('#screen .card-r').click()); await wait(p, 900); await snap(p, 'small-smart-review'); await closeTop(p);
    await p.evaluate(() => S.openSettings('general')); await wait(p, 700); await snap(p, 'small-settings'); await closeTop(p);
    await p.evaluate(() => document.getElementById('trayBtn').click()); await wait(p, 900); await snap(p, 'small-tray'); await closeTop(p);
    await p.setViewportSize({ width: 1400, height: 900 }); await wait(p, 500);
    const s2 = await p.evaluate(() => S._scale); if (s2 !== 1) errs.push('resize back: scale ' + s2);
    await ctx.close();
  }

  if (PHASES.includes('leak')) {
    const { ctx, p } = await mk(VP);
    p._mod = 'leak';
    await open(p, 'holiday=on', 'smart');
    await wait(p, 500);
    const base = await p.evaluate(() => window.__live.size);
    // start scans and runs and leave mid-way, through every module twice
    for (let round = 0; round < 2; round++) for (const id of MODS) {
      await p.evaluate(id => S.go(id), id); await wait(p, 500);
      if (id === 'tools') { await p.evaluate(() => S.screenDef('tools')._open('cpu')); await wait(p, 1500); continue; }
      await clickOrb(p).catch(() => {}); await wait(p, 700);
    }
    for (let i = 0; i < 3; i++) { await p.evaluate(() => document.getElementById('trayBtn').click()); await wait(p, 1200); await closeTop(p); await p.evaluate(() => S.openSettings('appearance')); await wait(p, 400); await closeTop(p); }
    await p.evaluate(() => S.go('smart')); await wait(p, 6000);
    const after = await p.evaluate(() => window.__live.size);
    if (after > base + 1) errs.push(`interval leak: ${base} live intervals at start, ${after} after 16 module switches`);
    await snap(p, 'leak-final');
    // check other modules' state didn't bleed: smart should be at landing or scanning, not broken
    await ctx.close();
  }

  if (PHASES.includes('file')) {
    // same files from file:// (a different origin, no server)
    const ctx = await b.newContext({ viewport: VP, deviceScaleFactor: 1.5 });
    const p = await ctx.newPage(); p._mod = 'file';
    p.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') errs.push(`[file] console.${m.type()}: ${m.text()}`); });
    p.on('pageerror', e => errs.push(`[file] pageerror: ${e.message}`));
    p.on('request', r => { const u = r.url(); if (!u.startsWith('file:') && !u.startsWith('data:') && !u.startsWith('blob:')) external.push('[file] ' + u); });
    await p.goto('file://' + (process.env.MOCK || require('path').resolve(__dirname, '..')) + '/index.html?skipintro=1&sound=0&holiday=on#smart'); await wait(p, 1000);
    await clickOrb(p); await waitState(p, 'results'); await wait(p, 600);
    for (const id of MODS) { await p.evaluate(id => S.go(id), id); await wait(p, 500); }
    await ctx.close();
  }
  await b.close();
  fs.writeFileSync(OUT + '/report.json', JSON.stringify({ errs, external, lint }, null, 1));
  console.log('shots', shotN, 'errors', errs.length, 'external', external.length, 'lint views', lint.length);
  errs.forEach(e => console.log('ERR', e));
  external.forEach(e => console.log('EXT', e));
})();
