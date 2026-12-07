// Renders Spruce.ico (the app mark) and the tray icons from SVG with headless Chrome, then packs .ico files.
// Usage: node make-icons.mjs <outDir-for-pngs>   (then: python3 make-icons.py <outDir-for-pngs>)
// Needs playwright-core (PLAYWRIGHT_CORE) and Chrome (CHROME). Output is checked in; re-run only when the mark changes.
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url);
const pw = require(process.env.PLAYWRIGHT_CORE || '/Users/dynnx/Developer/AEROLOG/aerolog-main/tools/e2e/node_modules/playwright-core');
const chrome = process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const out = process.argv[2]; mkdirSync(out, { recursive: true });
const here = path.dirname(fileURLToPath(import.meta.url));
const art = path.resolve(here, '../../../assets/art');
const mark = (hat) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><defs>
<linearGradient id="t" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3ED38D"/><stop offset="1" stop-color="#0B6E47"/></linearGradient>
<linearGradient id="w" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#DDF3E7"/></linearGradient>
<linearGradient id="h" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F0475A"/><stop offset="1" stop-color="#A50E22"/></linearGradient></defs>
<rect x="1" y="1" width="30" height="30" rx="8" fill="url(#t)"/>
<rect x="1.5" y="1.5" width="29" height="29" rx="7.5" fill="none" stroke="#fff" stroke-opacity=".28"/>
<path d="M16 5.6l4.4 5.6h-2.1l4.2 5.4h-2.6l4.3 5.6H7.8l4.3-5.6H9.5l4.2-5.4h-2.1z" fill="url(#w)" stroke="url(#w)" stroke-width="1.2" stroke-linejoin="round"/>
<rect x="14.6" y="22.2" width="2.8" height="4" rx=".8" fill="#fff" opacity=".9"/>
${hat ? `<g transform="translate(16.3 6.2) rotate(14)"><path d="M-5.6 0C-4.8-5.2-1.2-8.6 4.2-8.2c2.6.2 4.4 1.6 5.4 4.2-1.8-1.2-3.4-1.4-4.8-.6C3.2-3 3.6-1.2 4.6 0z" fill="url(#h)"/><rect x="-6.4" y="-1.2" width="12" height="3.4" rx="1.7" fill="#fff"/><circle cx="9.8" cy="-3.4" r="2.1" fill="#fff"/></g>` : ''}</svg>`;
const jobs = {
  'Spruce': mark(false),
  'Spruce-holiday': mark(true),
  'tray': readFileSync(path.join(art, 'tray-icon.svg'), 'utf8'),
  'tray-holiday': readFileSync(path.join(art, 'tray-icon-holiday.svg'), 'utf8'),
  'tray-dark': readFileSync(path.join(art, 'tray-icon-dark.svg'), 'utf8'),
  'tray-dark-holiday': readFileSync(path.join(art, 'tray-icon-dark-holiday.svg'), 'utf8'),
};
const browser = await pw.chromium.launch({ headless: true, executablePath: chrome });
const page = await browser.newPage({ viewport: { width: 256, height: 256 } });
for (const [name, svg] of Object.entries(jobs)) {
  const body = svg.replace(/^<\?xml[^>]*>/, '').replace('<svg ', '<svg style="width:256px;height:256px;display:block" ');
  await page.setContent(`<html><body style="margin:0;background:transparent">${body}</body></html>`);
  writeFileSync(path.join(out, name + '.png'), await page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: 256, height: 256 } }));
}
await browser.close();
