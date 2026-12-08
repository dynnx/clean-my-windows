#!/usr/bin/env node
/*
 * Spruce: export the prototype's illustrations (mockup/art.js) as standalone SVG files,
 * plus 512 px PNG previews of the idle pictures for checking.
 *
 *   node tools/export-art.mjs              SVGs into assets/art/, PNGs into assets/art/png/
 *   node tools/export-art.mjs --no-png     SVGs only (no browser needed)
 *
 * art.js is loaded in a Node vm sandbox with a stub window (no DOM, no CSS). Each file is
 * drawn in a fresh sandbox so its gradient/filter ids are the same on every run, and the
 * output is byte-for-byte reproducible. The page-only attributes on the root <svg>
 * (class, data-art, aria-hidden, focusable, style) are dropped; xmlns, viewBox, width and
 * height stay, except that 320-unit pictures get a 32-unit margin on every side
 * (viewBox "-32 -32 384 384", 384 x 384): in the prototype they draw with overflow:visible
 * and the holiday Santa hat reaches above the 320 box, which a standalone renderer would
 * clip. The 320 design box sits centred, so draw a file at 1.2x the prototype's art size
 * (260 px at rest -> 312 px) to match it. The "scanning" state keeps its SMIL motion (it plays in any SVG viewer);
 * the "done" state keeps its one-shot badge pop.
 *
 * Files:
 *   <module>-<state>.svg / <module>-<state>-holiday.svg
 *       module = every id in S.artModules: smart cleanup protection privacy performance
 *                applications clutter lens tweaks (the eight in DESIGN.md are required)
 *       state  = idle scanning done
 *   <named>.svg / <named>-holiday.svg   for every picture in S.artNamed
 *   tray-icon-dark.svg / tray-icon-dark-holiday.svg   (dark mark for light taskbars)
 *
 * PNG previews use headless Chrome through playwright-core (PLAYWRIGHT_CORE, CHROME override the defaults below);
 * never a visible window.
 */
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const SRC = path.join(ROOT, 'mockup', 'art.js');
const OUT = path.join(ROOT, 'assets', 'art');
const PNG = path.join(OUT, 'png');
const PLAYWRIGHT = process.env.PLAYWRIGHT_CORE || 'playwright-core';
const CHROME = process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const noPng = process.argv.includes('--no-png');
const PAD = 32; // margin added around 320-unit art (see header)

const code = fs.readFileSync(SRC, 'utf8');
const script = new vm.Script(code, { filename: 'mockup/art.js' });

function sandbox() {
  const window = {
    S: { state: { holiday: false, reduceMotion: false } },
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
  };
  const ctx = vm.createContext({ window, console, Math, JSON, Object, Array, String, Number });
  script.runInContext(ctx);
  return window.S;
}

const probe = sandbox();
const MODULES = probe.artModules;
const NAMED = probe.artNamed;
const STATES = ['idle', 'scanning', 'done'];
// the eight modules DESIGN.md names must be there; any extra module art.js adds (privacy, ...) is exported too
const REQUIRED = ['smart', 'cleanup', 'protection', 'performance', 'applications', 'clutter', 'lens', 'tweaks'];
if (!Array.isArray(MODULES)) throw new Error('art.js did not expose S.artModules');
const lacking = REQUIRED.filter((id) => !MODULES.includes(id));
if (lacking.length) throw new Error('art.js has no module art for ' + lacking.join(', '));
if (!Array.isArray(NAMED) || !NAMED.length) throw new Error('art.js did not expose S.artNamed');

function standalone(svg) {
  svg = svg.trim();
  const m = svg.match(/^<svg\b[^>]*>/);
  if (!m) throw new Error('not an <svg> root: ' + svg.slice(0, 60));
  let root = m[0]
    .replace(/\s(class|data-art|aria-hidden|focusable|style)="[^"]*"/g, '');
  if (/\sviewBox="0 0 320 320"/.test(root)) {
    const S = 320 + 2 * PAD;
    root = root.replace(/\sviewBox="0 0 320 320"/, ` viewBox="${-PAD} ${-PAD} ${S} ${S}"`)
      .replace(/\swidth="[^"]*"/, ` width="${S}"`).replace(/\sheight="[^"]*"/, ` height="${S}"`);
  }
  if (!/\sxmlns="http:\/\/www\.w3\.org\/2000\/svg"/.test(root)) root = root.replace('<svg', '<svg xmlns="http://www.w3.org/2000/svg"');
  const body = svg.slice(m[0].length);
  const out = '<?xml version="1.0" encoding="UTF-8"?>\n' + root + body + '\n';
  // guard: nothing may depend on the page
  if (/var\(--|currentColor|<style|href="(?!#)|url\((?!#)/.test(out)) throw new Error('page dependency left in SVG');
  return out;
}

function draw(id, opts) {
  const S = sandbox();
  S.state.holiday = !!opts.holiday;
  const fn = S.artRegistry[id];
  if (typeof fn !== 'function') throw new Error('no art for ' + id);
  return standalone(fn(opts));
}

fs.mkdirSync(OUT, { recursive: true });
const written = [];
const write = (name, svg) => { fs.writeFileSync(path.join(OUT, name), svg); written.push(name); };

for (const id of MODULES) {
  for (const state of STATES) {
    for (const holiday of [false, true]) {
      write(`${id}-${state}${holiday ? '-holiday' : ''}.svg`, draw(id, { state, holiday, size: 320 }));
    }
  }
}
for (const id of NAMED) {
  const size = id === 'tray-icon' ? 24 : 320;
  for (const holiday of [false, true]) {
    write(`${id}${holiday ? '-holiday' : ''}.svg`, draw(id, { state: 'idle', holiday, size }));
    if (id === 'tray-icon') write(`${id}-dark${holiday ? '-holiday' : ''}.svg`, draw(id, { state: 'idle', holiday, size, tone: 'dark' }));
  }
}

// well-formedness check without a parser dependency: balanced tags, unique ids, refs resolve
let problems = 0;
for (const name of written) {
  const s = fs.readFileSync(path.join(OUT, name), 'utf8');
  const stack = [];
  const re = /<(\/?)([a-zA-Z][\w:-]*)\b[^>]*?(\/?)>/g;
  let m;
  for (const tag of s.replace(/<\?xml[^>]*\?>/, '').matchAll(re)) {
    const [, close, tname, self] = tag;
    if (self) continue;
    if (close) { if (stack.pop() !== tname) { problems++; console.error(`${name}: unbalanced </${tname}>`); break; } }
    else stack.push(tname);
  }
  if (stack.length) { problems++; console.error(`${name}: unclosed <${stack.join('><')}>`); }
  const ids = [...s.matchAll(/\sid="([^"]+)"/g)].map((x) => x[1]);
  const dup = ids.filter((x, i) => ids.indexOf(x) !== i);
  if (dup.length) { problems++; console.error(`${name}: duplicate ids ${[...new Set(dup)].join(', ')}`); }
  const idset = new Set(ids);
  for (m of s.matchAll(/url\(#([^)]+)\)|href="#([^"]+)"/g)) {
    const ref = m[1] || m[2];
    if (!idset.has(ref)) { problems++; console.error(`${name}: missing #${ref}`); }
  }
  if (!s.includes('xmlns="http://www.w3.org/2000/svg"')) { problems++; console.error(`${name}: no xmlns`); }
}
console.log(`wrote ${written.length} SVG files to ${path.relative(ROOT, OUT)}/ (${problems} problems)`);
if (problems) process.exit(1);

if (!noPng) {
  const require = createRequire(import.meta.url);
  let chromium;
  try {
    ({ chromium } = require(PLAYWRIGHT));
  } catch (e) {
    if (e.code !== 'MODULE_NOT_FOUND') throw e;
    throw new Error(`playwright-core not found (${PLAYWRIGHT}). Install it (npm i -D playwright-core), set PLAYWRIGHT_CORE ` +
      'to its folder, or run with --no-png.');
  }
  fs.mkdirSync(PNG, { recursive: true });
  const browser = await chromium.launch({ headless: true, executablePath: CHROME });
  const page = await browser.newPage({ viewport: { width: 512, height: 512 }, deviceScaleFactor: 1 });
  const previews = written.filter((n) => /-idle(-holiday)?\.svg$/.test(n) || (!/-(idle|scanning|done)(-holiday)?\.svg$/.test(n)));
  let n = 0;
  for (const name of previews) {
    const svg = fs.readFileSync(path.join(OUT, name), 'utf8');
    const url = 'data:image/svg+xml;base64,' + Buffer.from(svg).toString('base64');
    // the white tray mark is previewed on a taskbar-dark backdrop so it can be seen; the rest stay transparent
    const onDark = /^tray-icon(-holiday)?\.svg$/.test(name);
    await page.setContent(`<!doctype html><html><body style="margin:0;background:${onDark ? '#202329' : 'transparent'}"><img id="a" src="${url}" width="512" height="512" style="display:block"></body></html>`);
    await page.waitForFunction(() => { const i = document.getElementById('a'); return i.complete && i.naturalWidth > 0; });
    await page.screenshot({ path: path.join(PNG, name.replace(/\.svg$/, '.png')), omitBackground: !onDark, clip: { x: 0, y: 0, width: 512, height: 512 } });
    n++;
  }
  // every visible shape must sit inside the (padded) viewBox, or a standalone renderer clips it
  let over = 0;
  for (const name of written) {
    const svg = fs.readFileSync(path.join(OUT, name), 'utf8').replace(/<\?xml[^>]*\?>/, '');
    await page.setContent('<!doctype html><body>' + svg + '</body>');
    const r = await page.evaluate(() => {
      const sv = document.querySelector('svg'), vb = sv.viewBox.baseVal, inv = sv.getCTM().inverse();
      let x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
      for (const el of sv.querySelectorAll('path,circle,ellipse,rect,polygon,polyline,line,text')) {
        if (el.closest('defs,clipPath,mask,[clip-path]')) continue;
        const bb = el.getBBox(), M = inv.multiply(el.getCTM());
        for (const [x, y] of [[bb.x, bb.y], [bb.x + bb.width, bb.y], [bb.x, bb.y + bb.height], [bb.x + bb.width, bb.y + bb.height]]) {
          const q = new DOMPoint(x, y).matrixTransform(M);
          x0 = Math.min(x0, q.x); y0 = Math.min(y0, q.y); x1 = Math.max(x1, q.x); y1 = Math.max(y1, q.y);
        }
      }
      return { vb: [vb.x, vb.y, vb.x + vb.width, vb.y + vb.height], bb: [x0, y0, x1, y1] };
    });
    const [a, b, c, d] = r.vb, [x0, y0, x1, y1] = r.bb;
    if (x0 < a - 1 || y0 < b - 1 || x1 > c + 1 || y1 > d + 1) { over++; console.warn(`${name}: shapes reach ${r.bb.map(Math.round)} outside viewBox ${r.vb}`); }
  }
  console.log(`viewBox check: ${over} file(s) with shapes outside the viewBox`);
  await browser.close();
  console.log(`wrote ${n} PNG previews (512 px) to ${path.relative(ROOT, PNG)}/`);
}
