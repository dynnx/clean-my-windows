// Run: python3 -m http.server 18431 --bind 127.0.0.1 from the REPO ROOT in one shell (the sidebar and App Installer icons
// are read from ../assets; another port: set BASE=http://127.0.0.1:PORT/mockup/index.html), then
//   node mockup/tests/shots.js <outDir>
// Needs playwright-core (npm i -D playwright-core, or set PLAYWRIGHT_CORE to its folder) and Chrome (set CHROME
// to its executable if it isn't in the default macOS place).
// Final screenshot set for mockup/screens/. node shots.js <outDir>
const { chromium } = (() => {
  const mod = process.env.PLAYWRIGHT_CORE || 'playwright-core';
  try { return require(mod); } catch (e) {
    if (e.code !== 'MODULE_NOT_FOUND') throw e;
    console.error(`playwright-core not found (${mod}). Install it (npm i -D playwright-core) or set PLAYWRIGHT_CORE to its folder.`);
    process.exit(1);
  }
})();
const fs = require('fs');
const OUT = process.argv[2];
const BASE = process.env.BASE || 'http://127.0.0.1:18431/mockup/index.html';
const ORIGIN = new URL(BASE).origin + '/';
const errs = [], external = [];
let n = 0, reload = 0;
const wait = (p, ms) => p.waitForTimeout(ms);
const name = s => `${String(++n).padStart(2, '0')}-${s}.png`;
async function shot(p, s, hol) { if (hol) await p.evaluate(() => S.snowcaps && S.snowcaps.fill()); if (hol) await wait(p, 400); const f = name(s); await p.screenshot({ path: `${OUT}/${f}` }); return f; }
const state = p => p.evaluate(() => { const f = [...document.querySelectorAll('.flow')].find(x => x.offsetParent); return f ? f.dataset.state : null; });
async function until(p, st, ms = 40000) { const t = Date.now(); while (Date.now() - t < ms) { if (await state(p) === st) return; await wait(p, 150); } errs.push(`timeout ${st}`); }
async function open(p, hash, q = 'holiday=off') {
  await p.goto(`${BASE}?skipintro=1&sound=0&date=2026-12-07&${q}&r=${++reload}#${hash}`);
  await wait(p, 1000);
  await p.mouse.click(8, 8); // pointer modality, so programmatic focus draws no ring
  await wait(p, 100);
}
const orb = p => p.locator('#screen .flow .orb').first().click();
const click = (p, sel) => p.locator(sel).filter({ visible: true }).first().click();
async function back(p) {
  const b = p.locator('#win .rv-back').filter({ visible: true });
  if (await b.count()) await b.first().click(); else { await p.keyboard.press('Escape'); await p.mouse.click(8, 8); }
  await wait(p, 600);
}
async function scanToResults(p) { await orb(p); await until(p, 'results'); await wait(p, 1500); }
async function runToDone(p) { await orb(p); await until(p, 'done'); await wait(p, 1800); }

(async () => {
  const b = await chromium.launch({ headless: true, executablePath: process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome' });
  const mk = async (vp, extra = {}) => {
    const ctx = await b.newContext(Object.assign({ viewport: vp, deviceScaleFactor: 1.5 }, extra));
    await ctx.route('**/*', r => { const u = r.request().url(); if (u.startsWith(ORIGIN) || u.startsWith('data:') || u.startsWith('blob:')) return r.continue(); external.push(u); return r.abort(); });
    const p = await ctx.newPage();
    p.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') errs.push(`console.${m.type()}: ${m.text()}`); });
    p.on('pageerror', e => errs.push('pageerror: ' + e.message));
    return { ctx, p };
  };
  const VP = { width: 1400, height: 900 };
  const { ctx, p } = await mk(VP);

  // Smart Care
  await open(p, 'smart'); await shot(p, 'smart-landing');
  await orb(p); await wait(p, 1500); await shot(p, 'smart-scanning');
  await until(p, 'results'); await wait(p, 1500); await shot(p, 'smart-results');
  await click(p, '#screen .card[data-key="cleanup"] .card-r'); await wait(p, 900); await shot(p, 'smart-review-cleanup'); await back(p);
  await orb(p); await wait(p, 1400); await shot(p, 'smart-running');
  await until(p, 'done'); await wait(p, 1800); await shot(p, 'smart-done');

  // Cleanup
  await open(p, 'cleanup'); await shot(p, 'cleanup-landing');
  await scanToResults(p); await shot(p, 'cleanup-results');
  await click(p, '#screen .card[data-key="browser"] .card-r'); await wait(p, 900); await shot(p, 'cleanup-review-browsers'); await back(p);
  await orb(p); await wait(p, 1400); await shot(p, 'cleanup-running');
  await until(p, 'done'); await wait(p, 1800); await shot(p, 'cleanup-done');

  // Protection
  await open(p, 'protection'); await shot(p, 'protection-malware-landing');
  await orb(p); await wait(p, 1800); await shot(p, 'protection-malware-scanning');
  await until(p, 'results'); await wait(p, 1500); await shot(p, 'protection-malware-results');
  await runToDone(p); await shot(p, 'protection-malware-done');
  await open(p, 'protection'); await click(p, '#screen .mtool button[data-id="privacy"]'); await wait(p, 900); await shot(p, 'protection-privacy-landing');
  await scanToResults(p); await shot(p, 'protection-privacy-results');
  await click(p, '#screen .card .card-r'); await wait(p, 900); await shot(p, 'protection-privacy-review'); await back(p);

  // Performance
  await open(p, 'performance'); await shot(p, 'performance-landing');
  await scanToResults(p); await shot(p, 'performance-optimization');
  await click(p, '#screen .pf-tab[data-id]:nth-child(2)'); await wait(p, 700); await shot(p, 'performance-maintenance');
  await click(p, '#screen .pf-tab[data-id]:nth-child(3)'); await wait(p, 700); await shot(p, 'performance-presets');
  await click(p, '#screen .pf-tab[data-id]:nth-child(1)'); await wait(p, 400);
  await orb(p); await wait(p, 1400); await shot(p, 'performance-running');
  await until(p, 'done'); await wait(p, 1800); await shot(p, 'performance-done');

  // Applications
  await open(p, 'applications'); await shot(p, 'applications-landing');
  await scanToResults(p); await shot(p, 'applications-results');
  for (const t of ['uninstaller', 'updater', 'builtin', 'install', 'features']) { await click(p, `#screen .mtool button[data-id="${t}"]`); await wait(p, 1000); await shot(p, 'applications-' + t); }

  // My Clutter
  await open(p, 'clutter'); await shot(p, 'clutter-landing');
  await scanToResults(p); await shot(p, 'clutter-results');
  await click(p, '#screen .card[data-key="large"] .card-r'); await wait(p, 1000); await shot(p, 'clutter-large-old');
  for (const t of ['dups', 'photos', 'dl']) { await click(p, `#win .clu-tab[data-id="${t}"]`); await wait(p, 900); await shot(p, 'clutter-' + ({ dups: 'duplicates', photos: 'similar-photos', dl: 'downloads' })[t]); }
  await back(p); await runToDone(p); await shot(p, 'clutter-done');

  // Space Lens (its own sidebar page again, brief 2)
  await open(p, 'lens'); await shot(p, 'lens-landing');
  await orb(p); await until(p, 'results'); await wait(p, 1800); await shot(p, 'lens-map');
  await click(p, '#screen .fl-custom .go'); await wait(p, 1200);
  await click(p, '#screen .fl-custom .go'); await wait(p, 1200);
  const cks = p.locator('#screen .fl-custom .chk').filter({ visible: true });
  await cks.nth(0).click(); await cks.nth(2).click(); await wait(p, 400); await shot(p, 'lens-folder-selected');
  await click(p, '#screen .fl-custom .btn.primary'); await wait(p, 900); await shot(p, 'lens-review');
  await click(p, '#reviewLayer .rv-run'); await until(p, 'done'); await wait(p, 1800); await shot(p, 'lens-done');

  // My Tools: the grid, search, panels (CPU Parker, System Repair live console, an Expert tool with its second
  // confirmation), a third-party tool installing
  const tools = (fn, ...a) => p.evaluate(fn, ...a);
  await open(p, 'tools'); await shot(p, 'tools-grid');
  await p.fill('#screen .gp-search input', 'net'); await wait(p, 400); await shot(p, 'tools-search'); await p.fill('#screen .gp-search input', ''); await wait(p, 300);
  await tools(() => S.screenDef('tools')._open('cpu')); await wait(p, 1500); await shot(p, 'tools-cpu-parker');
  await tools(() => S.screenDef('tools')._open('repair')); await wait(p, 400);
  await tools(() => S.screenDef('tools')._panel().runJob('sfc')); await wait(p, 4200); await shot(p, 'tools-system-repair-running');
  await wait(p, 6500); await shot(p, 'tools-system-repair-done');
  await tools(() => S.screenDef('tools')._open('dns')); await wait(p, 800); await shot(p, 'tools-dns');
  await tools(() => S.screenDef('tools')._open('drive')); await wait(p, 3200); await shot(p, 'tools-drive-analyzed');
  await click(p, '#screen .tp-acts .btn.primary'); await wait(p, 4200); await shot(p, 'tools-drive-optimized');
  await tools(() => S.store.set('prefs', Object.assign({}, S.store.get('prefs', {}), { expert: true })));
  await tools(() => S.screenDef('tools')._open('registry')); await wait(p, 400);
  await click(p, '#screen .tp-body .btn.primary'); await wait(p, 2400); await shot(p, 'tools-registry-expert');
  await click(p, '#screen .tp-body .btn.danger'); await wait(p, 800); await shot(p, 'tools-registry-confirm'); await p.keyboard.press('Escape'); await wait(p, 400);
  await tools(() => S.screenDef('tools')._open('shadow')); await wait(p, 800); await shot(p, 'tools-shadow-copies');
  await tools(() => S.screenDef('tools')._open('cpu')); await wait(p, 800);
  await tools(() => document.querySelector('#screen .tp-body .tp-card:last-child').scrollIntoView()); await wait(p, 300); await shot(p, 'tools-cpu-timer-expert');
  await tools(() => S.store.set('prefs', Object.assign({}, S.store.get('prefs', {}), { expert: false })));
  await click(p, '#screen .tp-back'); await wait(p, 600);
  await click(p, '#screen .gc[data-id="revo"] .gc-btn'); await wait(p, 1400); await shot(p, 'tools-third-party-installing');

  // App Installer: categories, selection, one-by-one install with per-app progress
  await open(p, 'installer'); await shot(p, 'installer-grid');
  await click(p, '#screen .gp-chip[data-id="browsers"]'); await wait(p, 500); await shot(p, 'installer-browsers');
  await click(p, '#screen .gp-chip[data-id="all"]'); await wait(p, 400);
  for (const id of ['c-afterburner', 'c-hwinfo', 'c-gpuz', 'c-discord']) await click(p, `#screen .gc[data-id="${id}"]`);
  await wait(p, 500); await shot(p, 'installer-selected');
  await click(p, '#screen .gp-bar-go'); await wait(p, 2600); await shot(p, 'installer-installing');
  { const t = Date.now(); while (Date.now() - t < 40000 && await p.evaluate(() => !!document.querySelector('#screen .gc.busy'))) await wait(p, 400); }
  await wait(p, 1200); await shot(p, 'installer-done');

  // Tweaks (opened from the Windows settings card in My Tools; "‹ My Tools" goes back)
  await open(p, 'tools'); await click(p, '#screen .gc[data-id="tweaks"] .gc-btn'); await wait(p, 900); await shot(p, 'tweaks-landing');
  await click(p, '#screen .orb'); await wait(p, 1200); await shot(p, 'tweaks-scanning');
  await until(p, 'results'); await wait(p, 1200); await shot(p, 'tweaks-results');
  await click(p, '#screen .tw-all'); await wait(p, 900); await shot(p, 'tweaks-review');
  await click(p, '#reviewLayer .seg button:nth-of-type(2)'); await wait(p, 500); await shot(p, 'tweaks-review-all');
  await p.locator('#reviewLayer .search input').fill('search'); await wait(p, 500); await shot(p, 'tweaks-search');
  await p.locator('#reviewLayer .search input').fill(''); await wait(p, 300);
  await click(p, '#reviewLayer .rv-run'); await until(p, 'done'); await wait(p, 1800); await shot(p, 'tweaks-applied');

  // Shell: settings, recommendations, tray, notification, onboarding
  await open(p, 'smart');
  for (const s of ['general', 'appearance', 'schedule', 'undo', 'ignore', 'about']) { await p.evaluate(s => S.openSettings(s), s); await wait(p, 700); await shot(p, 'settings-' + s); await p.keyboard.press('Escape'); await p.mouse.click(8, 8); await wait(p, 400); }
  await click(p, '#screen .fl-cfg'); await wait(p, 700); await shot(p, 'configure-scan'); await p.keyboard.press('Escape'); await p.mouse.click(8, 8); await wait(p, 400);
  // My Activity: recommendations + history (replaced the Recommendations popover)
  await open(p, 'activity'); await shot(p, 'activity');
  await click(p, '#screen .act-exp'); await wait(p, 400);
  await p.evaluate(() => { const s = document.querySelector('#screen .gp-scroll'); s.scrollTop = s.scrollHeight; }); await wait(p, 400); await shot(p, 'activity-history');
  await open(p, 'smart');
  await click(p, '#holBtn'); await wait(p, 600); await shot(p, 'holiday-switch-menu'); await p.keyboard.press('Escape'); await p.mouse.click(8, 8); await wait(p, 300);
  await click(p, '#trayBtn'); await wait(p, 1500); await shot(p, 'tray-menu'); await p.keyboard.press('Escape'); await p.mouse.click(8, 8); await wait(p, 300);
  await p.evaluate(() => { S.ui.toast('3 history entries cleared.', { kind: 'ok', action: { label: 'Undo', onClick() {} } }); S.ui.toast('Restart to finish 2 changes.', { kind: 'info' }); S.ui.toast('Defender real-time protection is off.', { kind: 'warn' }); });
  await wait(p, 700); await shot(p, 'toasts'); await wait(p, 5200);
  await p.evaluate(() => S.notify({ title: 'Smart Care found 4.2 GB', body: 'The weekly scan found system junk, 3 startup apps and 5 app updates. Nothing has changed yet.', primary: 'Review', module: 'smart' })); await wait(p, 900); await shot(p, 'notification');
  await p.evaluate(() => S.closeDesk && S.closeDesk()); await wait(p, 500);
  await p.evaluate(() => S.showOnboarding(true)); await wait(p, 1300); await shot(p, 'onboarding-welcome');
  await click(p, '#sheetHost .sheet .btn.primary'); await wait(p, 1000); await shot(p, 'onboarding-helper');
  await click(p, '#sheetHost .sheet .btn.primary'); await wait(p, 3500);
  await click(p, '#sheetHost .sheet .btn.primary'); await wait(p, 1000); await shot(p, 'onboarding-make-it-yours');

  // Holiday subset
  await open(p, 'smart', 'holiday=on'); await shot(p, 'holiday-smart-landing', true);
  await scanToResults(p); await shot(p, 'holiday-smart-results', true);
  await orb(p); await until(p, 'done'); await wait(p, 1500); await shot(p, 'holiday-smart-done-confetti');
  await open(p, 'cleanup', 'holiday=on'); await shot(p, 'holiday-cleanup-landing', true);
  await open(p, 'protection', 'holiday=on'); await shot(p, 'holiday-protection-landing', true);
  await open(p, 'performance', 'holiday=on'); await shot(p, 'holiday-performance-landing', true);
  await open(p, 'applications', 'holiday=on'); await shot(p, 'holiday-applications-landing', true);
  await open(p, 'clutter', 'holiday=on'); await shot(p, 'holiday-clutter-landing', true);
  await open(p, 'lens', 'holiday=on'); await shot(p, 'holiday-lens-landing', true);
  await open(p, 'tweaks', 'holiday=on'); await shot(p, 'holiday-tweaks', true);
  await open(p, 'tools', 'holiday=on'); await shot(p, 'holiday-tools', true);
  await open(p, 'installer', 'holiday=on'); await shot(p, 'holiday-installer', true);
  await open(p, 'cleanup', 'holiday=on'); await scanToResults(p); await shot(p, 'holiday-cleanup-results', true);
  await open(p, 'smart', 'holiday=on'); await p.evaluate(() => S.maybeGreet(true)); await wait(p, 1200); await shot(p, 'holiday-greeting');
  await open(p, 'smart', 'holiday=on'); await click(p, '#trayBtn'); await wait(p, 1500); await shot(p, 'holiday-tray-menu');
  await ctx.close();

  // Reduced motion and a smaller window
  { const { ctx, p } = await mk(VP, { reducedMotion: 'reduce' });
    await open(p, 'smart', 'holiday=on&rm=1'); await scanToResults(p); await shot(p, 'reduced-motion-holiday-results'); await ctx.close(); }
  { const { ctx, p } = await mk({ width: 1000, height: 700 });
    await open(p, 'cleanup'); await scanToResults(p); await shot(p, 'window-1000x700-cleanup-results'); await ctx.close(); }
  { const { ctx, p } = await mk({ width: 1000, height: 700 });
    await open(p, 'tools', 'holiday=off&win=960x640'); await shot(p, 'window-960x640-tools');
    await open(p, 'installer', 'holiday=off&win=960x640'); await shot(p, 'window-960x640-installer');
    await open(p, 'tools', 'holiday=off&win=960x640'); await p.evaluate(() => S.screenDef('tools')._open('cpu')); await wait(p, 1200); await shot(p, 'window-960x640-cpu-parker');
    await ctx.close(); }

  await b.close();
  console.log(JSON.stringify({ shots: n, errors: errs, external }, null, 1));
})().catch(e => { console.error('FAILED', e.message.split('\n').slice(0, 6).join('\n'), errs); process.exit(1); });
