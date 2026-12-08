/* Spruce prototype v2: Space Lens (screens-c lane)
   Landing with a drive picker → scan → interactive sunburst of folders (hover, click to zoom,
   breadcrumb to zoom out) with a side list of the focused folder's children → Review & remove
   (shared review pane) → running → done. All demo data. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

const GB = 1024 ** 3, MB = 1024 ** 2;
const TAU = Math.PI * 2;
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

/* ------------------------------------------------------------ tree DSL
   D(name, children[], opts)  folder with children
   L(name, gb, opts)          folder shown as one block (contents not broken out)
   F(name, gb, opts)          file
   opts.lock = reason the item cannot be removed here */
const D = (name, kids, o) => Object.assign({ name, kids, dir: true }, o || {});
const L = (name, gb, o) => Object.assign({ name, gb, dir: true }, o || {});
const F = (name, gb, o) => Object.assign({ name, gb, dir: false }, o || {});
const SYS = { lock: 'Windows needs this folder' };
const APPS = { lock: 'Uninstall the app in Applications instead' };

const TREE_C = D('C:', [
  D('Users', [
    D('Alex', [
      D('AppData', [
        D('Local', [
          D('Microsoft', [L('Edge', 6.2), L('Windows', 4.1), L('Teams', 3.4), L('Outlook', 2.6), L('OneDrive', 1.7), L('Office', 0.9)]),
          L('Docker', 21.4), L('Packages', 14.2, APPS), L('Temp', 9.8), D('Google', [L('Chrome', 7.4)]), L('NVIDIA', 3.1), L('Spotify', 4.8),
          L('pip', 2.2), L('npm-cache', 3.6), L('Discord', 1.1), L('CrashDumps', 1.4), L('D3DSCache', 0.8)
        ]),
        D('Roaming', [L('Adobe', 6.1), L('.minecraft', 4.6), L('Code', 2.3), L('discord', 1.4), L('Microsoft', 1.2), L('Zoom', 0.8), L('Slack', 0.7)]),
        L('LocalLow', 3.9)
      ]),
      D('Videos', [
        D('OBS', [F('2024-08-02 19-31-10.mkv', 7.2), F('2024-08-09 20-02-55.mkv', 6.4), F('2024-09-21 18-10-07.mkv', 3.3)]),
        F('Wedding - Sam & Jo (final export).mov', 11.6),
        D('Captures', [F('Elden Ring 2025-03-14 21-07-44.mp4', 4.8), F('Forza Horizon 5 2024-11-30 18-44-02.mp4', 2.2), L('Older clips', 2.6)]),
        D('GoPro', [F('GX010482.MP4', 3.9), F('GX010483.MP4', 3.7)]),
        D('Family', [F('Grandma 80th birthday (raw).mts', 2.9), F('family-dinner-2024.mp4', 1.6), L('Holidays 2023', 3.9)]),
        D('Drone', [F('DJI_0214.MP4', 1.7), F('DJI_0215.MP4', 1.5), F('DJI_0221.MP4', 1.2)]),
        L('Teams recordings', 3.1)
      ]),
      D('Documents', [
        D('Hyper-V', [F('Win11 Test.vhdx', 24.6)]),
        D('Backups', [F('Phone backup 2023.bak', 18.4), F('photos-backup-2023.zip', 14.3)]),
        L('Projects', 11.2), D('Outlook Files', [F('Archive 2019-2022.pst', 4.2), F('alex@outlook.com.ost', 2.9)]),
        L('Design', 3.8), L('Old PC', 3.4), L('Minecraft', 1.3), L('Tax', 0.6), L('Thesis', 0.5)
      ]),
      D('Pictures', [L('Camera Roll', 17.8), L('RAW', 12.4), L('2025', 6.2), L('2024', 4.1), L('Screenshots', 1.9)]),
      D('Downloads', [
        F('Win11_24H2_English_x64.iso', 5.8), F('ubuntu-24.04.1-desktop-amd64.iso', 5.9), F('Win10_22H2_EnglishInternational_x64v1.iso', 5.7),
        F('Unreal Engine sample - City.zip', 6.8), F('2024-07-04-raspios-bookworm-arm64.img', 6.1), F('mods-skyrim-SE.7z', 4.6),
        F('takeout-20240611T091522Z-001.zip', 2.0), F('takeout-20240611T091522Z-002.zip', 2.0), L('Setup files', 2.9), L('Other downloads', 3.1)
      ]),
      D('VirtualBox VMs', [D('Ubuntu Dev', [F('Ubuntu Dev.vdi', 38.2)])]),
      D('Desktop', [F('old-laptop-image.wim', 12.4), L('to sort', 4.1), F('screen-recording-standup.mp4', 1.1)]),
      D('Music', [L('Recording sessions', 3.8), L('Library', 7.6)]),
      L('OneDrive', 8.2), L('.gradle', 4.2), L('.nuget', 3.1), L('.cache', 2.4), L('.vscode', 1.2)
    ]),
    L('Public', 1.2), L('Default', 0.4, SYS)
  ]),
  D('Games', [
    D('SteamLibrary', [
      D('steamapps', [
        D('common', [L('Cyberpunk 2077', 71.2), L('Elden Ring', 49.4), L('Counter-Strike 2', 33.8), L('Hades II', 11.6), L('Stardew Valley', 0.6)]),
        L('downloading', 9.3), L('shadercache', 4.2), L('workshop', 3.1)
      ])
    ])
  ]),
  D('Program Files', [
    L('WindowsApps', 18.4, APPS), D('Epic Games', [L('Fortnite', 26.3), L('Launcher', 1.4)], APPS), L('Adobe', 9.8, APPS), L('Microsoft Office', 4.6, APPS),
    L('Docker', 3.1, APPS), L('NVIDIA Corporation', 2.4, APPS), L('Blender Foundation', 1.1, APPS), L('Common Files', 1.6, APPS), L('Other apps', 6.2, APPS)
  ], APPS),
  D('Windows', [
    L('WinSxS', 11.2, SYS), L('System32', 7.4, SYS), D('SoftwareDistribution', [L('Download', 4.8, { lock: 'Clean this with Cleanup, which keeps updates safe' }), L('DataStore', 1.3, SYS)], SYS),
    L('Installer', 5.6, SYS), L('assembly', 2.1, SYS), L('SysWOW64', 1.6, SYS), L('Temp', 1.2, { lock: 'Clean this with Cleanup' }), L('Fonts', 0.9, SYS), L('Logs', 0.8, { lock: 'Clean this with Cleanup' })
  ], SYS),
  D('ProgramData', [L('Microsoft', 6.2, SYS), L('Package Cache', 5.3), L('Docker', 4.4), L('NVIDIA', 1.8), L('Adobe', 1.2), L('chocolatey', 0.9)], SYS),
  D('Program Files (x86)', [L('Steam', 2.2, APPS), L('Microsoft', 3.1, APPS), L('Battle.net', 4.6, APPS), L('Google', 0.6, APPS), L('Other apps', 2.9, APPS)], APPS),
  F('pagefile.sys', 16.0, { lock: 'Windows uses this as extra memory' }),
  F('hiberfil.sys', 12.7, { lock: 'Turn off hibernation in Tweaks to remove it' }),
  D('$Recycle.Bin', [L('S-1-5-21-…-1001', 7.6)], { lock: 'Empty the Recycle Bin in Cleanup' }),
  F('swapfile.sys', 0.25, { lock: 'Windows uses this for Store apps' }),
  L('PerfLogs', 0.02), L('Intel', 0.4)
]);
const TREE_D = D('D:', [
  D('Media', [D('Movies', [L('4K remux', 186), L('1080p', 126)]), D('TV', [L('Series A', 62), L('Series B', 48), L('Documentaries', 80)]), L('Music', 64), L('Audiobooks', 22)]),
  D('Backups', [D('Disk images', [F('C-drive 2025-11-30.mrimg', 94), F('C-drive 2025-10-31.mrimg', 72)]), L('File History', 90), L('Old laptop', 74)]),
  D('Photos', [L('RAW 2023', 66), L('RAW 2024', 82), L('RAW 2025', 61), L('Exports', 24)]),
  D('SteamLibrary', [D('steamapps', [D('common', [L('Microsoft Flight Simulator', 98), L('Red Dead Redemption 2', 121), L('The Witcher 3', 52)]), L('shadercache', 6)])]),
  D('VMs', [F('Windows Server 2022.vhdx', 64), F('Kali.vdi', 38), F('macOS test.vmdk', 22)]),
  D('Projects', [L('Video edits', 42), L('Code', 18), L('Renders', 28)]),
  D('ISOs', [F('Win11_24H2_English_x64.iso', 5.8), F('Win10_22H2_English_x64.iso', 5.7), F('ubuntu-22.04.4-desktop-amd64.iso', 4.9), L('Older', 16)]),
  D('$RECYCLE.BIN', [L('S-1-5-21-…-1001', 3.2)], { lock: 'Empty the Recycle Bin in Cleanup' }),
  L('System Volume Information', 9.6, SYS)
]);
const DRIVES = [
  { id: 'C', label: 'Local Disk (C:)', kind: 'System', media: '1 TB SSD', cap: 931.5 * GB, tree: TREE_C },
  { id: 'D', label: 'Data (D:)', kind: 'Data', media: '2 TB HDD', cap: 1863 * GB, tree: TREE_D }
];
/* One colour family, like CleanMyMac's tonal Space Lens: every segment is a step of the module's own orange (its glow
   colour sets the hue, as in the App's Sunburst.ColorFor). Neighbouring top-level folders alternate light and dark and
   drift a few degrees either side of the base hue; deeper rings get lighter and a little less saturated. */
const LENS_HUE = 26, LENS_SAT = 62;
const TOP_LIGHT = [66, 50, 73, 57, 45, 62, 54, 69], TOP_HUE = [0, -9, 7, -4, 12, -13, 4, -7];
const tone = i => `hsl(${(LENS_HUE + TOP_HUE[i % TOP_HUE.length] + 360) % 360} ${LENS_SAT}% ${TOP_LIGHT[i % TOP_LIGHT.length]}%)`;
/* Tones are relative to the folder in view (the App recolours from the current folder too): its children take the
   alternating steps, and every ring below keeps its branch's tone, lighter and greyer with depth. */
function retone(f) {
  f.kids.forEach((k, i) => { k.color = tone(i); });
  (function color(node, base, rd) { node.kids.forEach((k, i) => { const b = base || k.color; if (rd >= 1) k.color = shift(toHex(b), ((i % 3) - 1) * 3, rd * 4 + ((i % 2) ? -8 : 0), -rd * 9); color(k, b, rd + 1); }); })(f, null, 0);
}

/* ------------------------------------------------------------ build + partition */
const removed = new Set();
function hexMix(a, b, t) { a = toHex(a); b = toHex(b); const p = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16)); const x = p(a), y = p(b); return '#' + x.map((v, i) => Math.round(v + (y[i] - v) * t).toString(16).padStart(2, '0')).join(''); }
function build(drive) {
  let n = 0;
  const all = [];
  function walk(src, parent, depth, path) {
    const node = { id: path, name: src.name, dir: src.dir, lock: src.lock || (parent && parent.lock && parent.depth > 0 ? parent.lock : null), parent, depth, kids: [], size: 0, n: n++ };
    if (src.kids) src.kids.forEach(k => { const p = (path.endsWith(':') ? path + '\\' : path + '\\') + k.name; if (removed.has(p)) return; node.kids.push(walk(k, node, depth + 1, p)); });
    node.size = src.kids ? node.kids.reduce((a, k) => a + k.size, 0) : Math.round(src.gb * GB);
    node.kids.sort((a, b) => b.size - a.size);
    all.push(node);
    return node;
  }
  const root = walk(drive.tree, null, 0, drive.tree.name);
  root.lock = null;
  retone(root);
  (function part(node, x0) { node.x0 = x0; node.x1 = x0 + (root.size ? node.size / root.size : 0); let x = x0; node.kids.forEach(k => { part(k, x); x = k.x1; }); })(root, 0);
  return { root, all, byId: Object.fromEntries(all.map(a => [a.id, a])) };
}
function shift(hex, dh, dl, ds) {
  let [r, g, b] = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
  const mx = Math.max(r, g, b), mn = Math.min(r, g, b); let h = 0, sat = 0, l = (mx + mn) / 2;
  if (mx !== mn) { const d = mx - mn; sat = l > .5 ? d / (2 - mx - mn) : d / (mx + mn); h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4; h *= 60; }
  h = (h + dh + 360) % 360; l = clamp(l * 100 + dl, 30, 84); sat = clamp(sat * 100 + ds, 20, 95);
  return `hsl(${h.toFixed(0)} ${sat.toFixed(0)}% ${l.toFixed(0)}%)`;
}
function toHex(c) { if (c[0] === '#') return c; const m = /hsl\((\d+) (\d+)% (\d+)%\)/.exec(c); const h = +m[1], s2 = m[2] / 100, l = m[3] / 100; const k = n => (n + h / 30) % 12, a = s2 * Math.min(l, 1 - l); const f = n => l - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1))); return '#' + [f(0), f(8), f(4)].map(v => Math.round(v * 255).toString(16).padStart(2, '0')).join(''); }
const pathOf = node => node.id.replace(/^([A-Z]:)$/, '$1\\');
const countFiles = node => node.kids.length ? node.kids.reduce((a, k) => a + countFiles(k), 0) : (node.dir ? Math.max(3, Math.round(node.size / (38 * MB))) : 1);

/* ------------------------------------------------------------ styles */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.lens-pick{display:flex;flex-direction:column;gap:8px;max-width:400px}
.lens-drv{position:relative;width:100%;display:flex;align-items:center;gap:14px;padding:10px 14px 10px 12px;border-radius:14px;text-align:left;
  background:linear-gradient(180deg,rgba(255,255,255,.12),rgba(255,255,255,.05));box-shadow:inset 0 0 0 1px rgba(255,255,255,.13),inset 0 1px 0 rgba(255,255,255,.14);
  transition:background .2s,box-shadow .2s,transform .35s var(--spring)}
.lens-drv:hover{background:linear-gradient(180deg,rgba(255,255,255,.17),rgba(255,255,255,.08))}
.lens-drv:active{transform:scale(.98)}
.lens-drv.on{background:linear-gradient(180deg,rgba(255,255,255,.26),rgba(255,255,255,.14));box-shadow:inset 0 0 0 1.5px rgba(255,255,255,.75),0 14px 30px -16px rgba(0,0,0,.55)}
.lens-drv .di{width:46px;height:46px;flex:none}
.lens-drv .di svg{width:100%;height:100%;overflow:visible}
.lens-drv .dt{flex:1;min-width:0}
.lens-drv .dt b{display:flex;align-items:center;gap:8px;font-size:14px;font-weight:600}
.lens-drv .dt b em{font-style:normal;font-size:10.5px;font-weight:600;padding:2px 7px;border-radius:999px;background:rgba(0,0,0,.2);color:var(--t2)}
.lens-drv .dt span{display:block;font-size:11.5px;color:var(--t2);margin-top:2px}
.lens-drv .bar{display:flex;height:6px;border-radius:6px;overflow:hidden;background:rgba(0,0,0,.22);margin-top:8px}
.lens-drv .bar i{height:100%}
.lens-drv .dk{position:absolute;right:12px;top:12px;width:18px;height:18px;border-radius:50%;box-shadow:inset 0 0 0 1.5px rgba(255,255,255,.55);display:grid;place-items:center}
.lens-drv.on .dk{background:#fff;box-shadow:none}
.lens-drv .dk svg{width:10px;height:10px;fill:none;stroke:var(--ink);stroke-width:2.6;stroke-linecap:round;stroke-linejoin:round;opacity:0}
.lens-drv.on .dk svg{opacity:1}
.lens-flow[data-state=results] .fl-art,.lens-flow[data-state=results] .fl-head,.lens-flow[data-state=results] .fl-orbwrap,.lens-flow[data-state=results] .fl-ticker,.lens-flow[data-state=results] .glow{opacity:0;pointer-events:none}
.lens-flow[data-state=results] .fl-orbwrap *{pointer-events:none}
.lens-flow.flow.custom[data-state=results] .fl-custom{top:6px;bottom:16px;left:20px;right:20px}
.lens-flow.flow.custom[data-state=running] .fl-custom{opacity:0;pointer-events:none}
.lens-flow.flow.custom[data-state=running] .fl-head{transform:translateY(-40px)}
.lens-flow.flow.custom[data-state=running] .fl-art{transform:translateY(-10px) scale(.7)}
.lens-res{position:absolute;inset:0;display:flex;gap:16px;animation:lensIn .6s var(--out) both}
@keyframes lensIn{from{opacity:0;transform:scale(.97)}to{opacity:1;transform:none}}
.lens-left{flex:1;min-width:0;display:flex;flex-direction:column;position:relative}
.lens-top{display:flex;align-items:center;gap:8px;height:40px;flex:none}
.lens-crumbs{display:flex;align-items:center;gap:2px;flex:1;min-width:0;overflow:hidden}
.lens-crumbs button{height:28px;padding:0 10px;border-radius:8px;font-size:12.5px;font-weight:500;color:var(--t2);white-space:nowrap;max-width:170px;overflow:hidden;text-overflow:ellipsis;transition:background .15s,color .15s}
.lens-crumbs button:hover{background:rgba(255,255,255,.1);color:#fff}
.lens-crumbs button.cur{color:#fff;font-weight:600;background:rgba(255,255,255,.16)}
.lens-crumbs svg{width:12px;height:12px;flex:none;fill:none;stroke:var(--t3);stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.lens-crumbs .drv{display:flex;align-items:center;gap:6px}
.lens-crumbs .drv svg{width:15px;height:15px;stroke:currentColor;stroke-width:1.7}
.lens-stage{position:relative;flex:1;min-height:0;display:grid;place-items:center;container-type:size}
/* The chart fits its stage (a 960 x 640 window has no room for 536 px beside the list, and it ran under the list). */
.lens-sb{width:min(536px,100cqw,100cqh);height:min(536px,100cqw,100cqh);overflow:visible;display:block}
.lens-sb .disc{fill:rgba(24,8,0,.26);stroke:rgba(255,255,255,.08)}
.lens-sb path.arc{stroke:rgba(40,16,4,.55);stroke-width:1;cursor:default;transition:opacity .18s,filter .18s}
.lens-sb path.arc.file{stroke-dasharray:none}
.lens-sb path.arc.locked{}
.lens-sb path.arc.sel{stroke:#fff;stroke-width:2;filter:brightness(1.15)}
.lens-sb.hov path.arc{opacity:.38}
.lens-sb.hov path.arc.hl{opacity:1}
.lens-sb.hov path.arc.hot{filter:brightness(1.12)}
.lens-sb .lab{font-size:11px;font-weight:600;fill:#2A1405;pointer-events:none;letter-spacing:-.005em}
.lens-sb .lab tspan.s{font-weight:500;fill:rgba(42,20,5,.7)}
.lens-sb.anim .lab{opacity:0}
.lens-hub{position:absolute;left:50%;top:50%;--hub:calc(min(536px,100cqw,100cqh) * .2537);width:var(--hub);height:var(--hub);margin:calc(var(--hub) / -2) 0 0 calc(var(--hub) / -2);border-radius:50%;display:flex;flex-direction:column;align-items:center;justify-content:center;text-align:center;padding:0 12px;
  background:radial-gradient(100% 100% at 50% 0%,rgba(255,255,255,.3),rgba(255,255,255,.08) 70%);box-shadow:inset 0 0 0 1px rgba(255,255,255,.3),inset 0 2px 1px rgba(255,255,255,.35),0 12px 30px -12px rgba(0,0,0,.5);
  backdrop-filter:blur(12px);-webkit-backdrop-filter:blur(12px);transition:transform .3s var(--spring),background .2s}
.lens-hub:hover{transform:scale(1.03)}
.lens-hub:active{transform:scale(.97)}
.lens-hub b{font-family:var(--font-d);font-size:clamp(18px,calc(var(--hub) * .18),24px);white-space:nowrap;font-weight:600;letter-spacing:-.02em;font-variant-numeric:tabular-nums;line-height:1.1}
.lens-hub span{font-size:12px;font-weight:600;max-width:calc(var(--hub) - 24px);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;margin-top:2px}
.lens-hub em{white-space:nowrap;font-style:normal;font-size:10.5px;color:var(--t2);margin-top:5px;display:flex;align-items:center;gap:3px}
.lens-hub em svg{width:10px;height:10px;fill:none;stroke:currentColor;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.lens-tip{position:absolute;z-index:5;pointer-events:none;min-width:180px;max-width:280px;padding:9px 12px 10px;border-radius:10px;color:#fff;
  background:var(--dk2);backdrop-filter:blur(30px) saturate(1.5);-webkit-backdrop-filter:blur(30px) saturate(1.5);box-shadow:0 0 0 1px rgba(0,0,0,.35),inset 0 0 0 1px rgba(255,255,255,.1),0 12px 30px -8px rgba(0,0,0,.6);
  opacity:0;transform:translateY(4px);transition:opacity .12s,transform .18s var(--out)}
.lens-tip.on{opacity:1;transform:none}
.lens-tip .tn{display:flex;align-items:center;gap:7px;font-size:13px;font-weight:600}
.lens-tip .tn i{width:9px;height:9px;border-radius:3px;flex:none}
.lens-tip .tp{font-size:11px;color:rgba(255,255,255,.55);margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.lens-tip .tm{display:flex;gap:12px;margin-top:7px;font-size:11.5px;color:rgba(255,255,255,.75);font-variant-numeric:tabular-nums}
.lens-tip .tm b{color:#fff;font-weight:600}
.lens-tip .tl{margin-top:6px;font-size:11px;color:#FFD9A0;display:flex;gap:5px;align-items:center}
.lens-tip .tl svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.lens-legend{display:flex;flex-wrap:wrap;gap:4px 14px;justify-content:center;padding:0 10px 2px;flex:none;font-size:11.5px;color:var(--t2)}
.lens-legend span{display:flex;align-items:center;gap:6px;white-space:nowrap}
.lens-legend i{width:9px;height:9px;border-radius:3px}
.lens-side{width:336px;flex:none;display:flex;flex-direction:column;border-radius:18px;overflow:hidden;
  background:rgba(0,0,0,.26);box-shadow:inset 0 0 0 1px rgba(255,255,255,.14),inset 0 1px 0 rgba(255,255,255,.18),0 24px 60px -26px rgba(0,0,0,.6);
  backdrop-filter:blur(28px) saturate(1.3);-webkit-backdrop-filter:blur(28px) saturate(1.3)}
/* hosted as My Clutter's second tab: leave room for the My Clutter | Space Lens pills above the side panel */
.clu-host .lens-side{margin-top:46px}
.lens-sh{padding:16px 16px 12px;box-shadow:inset 0 -1px 0 rgba(255,255,255,.08)}
.lens-sh .k{font-size:11.5px;font-weight:600;color:var(--t3)}
.lens-sh b{display:block;font-family:var(--font-d);font-size:20px;font-weight:600;letter-spacing:-.015em;margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.lens-sh .p{font-size:11.5px;color:var(--t3);margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.lens-sh .m{display:flex;gap:16px;margin-top:10px;font-size:12px;color:var(--t2);font-variant-numeric:tabular-nums}
.lens-sh .m b{display:inline;font-family:var(--font);font-size:12px;color:#fff;margin:0}
.lens-list{flex:1;min-height:0;overflow:auto;padding:6px;-webkit-mask-image:linear-gradient(180deg,#000 calc(100% - 24px),transparent);mask-image:linear-gradient(180deg,#000 calc(100% - 24px),transparent)}
.lens-side .btn.primary.lens-white{background:#fff;color:var(--ink);box-shadow:0 6px 16px -8px rgba(0,0,0,.5)}
.lens-side .btn.primary.lens-white:hover{background:#F1F2F6}
.lens-list::-webkit-scrollbar{width:10px}
.lens-list::-webkit-scrollbar-thumb{background:rgba(255,255,255,.18);border-radius:10px;border:3px solid transparent;background-clip:content-box}
.lens-it{position:relative;display:flex;align-items:center;gap:10px;min-height:44px;padding:4px 8px 4px 8px;border-radius:10px;transition:background .12s}
.lens-it:hover,.lens-it.hot{background:rgba(255,255,255,.08)}
.lens-it.sel{background:rgba(255,255,255,.12)}
.lens-it .sw{width:4px;align-self:stretch;margin:6px 0;border-radius:3px;flex:none}
.lens-it .ic{width:26px;height:26px;border-radius:7px;flex:none;display:grid;place-items:center;background:rgba(255,255,255,.12)}
.lens-it .ic svg{width:15px;height:15px;fill:none;stroke:#fff;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.lens-it .nm{flex:1;min-width:0;line-height:1.25}
.lens-it .nm b{display:block;font-size:12.5px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.lens-it .nm i{display:block;height:3px;border-radius:3px;margin-top:5px;background:rgba(255,255,255,.12);overflow:hidden;position:relative}
.lens-it .nm i::after{content:"";position:absolute;inset:0;transform-origin:0 50%;transform:scaleX(var(--f));background:var(--c);opacity:.9}
.lens-it .sz{font-size:12px;font-weight:600;font-variant-numeric:tabular-nums;white-space:nowrap;width:62px;text-align:right}
.lens-it .go{width:22px;height:22px;border-radius:6px;display:grid;place-items:center;color:var(--t2);flex:none}
.lens-it .go:hover{background:rgba(255,255,255,.14);color:#fff}
.lens-it .go svg{width:12px;height:12px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.lens-it .lk{width:20px;height:20px;display:grid;place-items:center;flex:none;color:var(--t3)}
.lens-it .lk svg{width:14px;height:14px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.lens-it.locked .nm b{color:var(--t2)}
.lens-sf{padding:12px 14px 14px;box-shadow:inset 0 1px 0 rgba(255,255,255,.08);background:rgba(0,0,0,.08)}
.lens-sf .st{font-size:12.5px;color:var(--t2);margin-bottom:10px}
.lens-sf .st b{color:#fff;font-weight:600;font-variant-numeric:tabular-nums}
.lens-sf .row{display:flex;gap:8px}
.lens-sf .btn.primary{flex:1}
`);
}

/* ------------------------------------------------------------ drive art */
function drvIcon(d) {
  const g = 'ld' + d.id + Math.random().toString(36).slice(2, 6);
  const ssd = d.id === 'C';
  return `<svg viewBox="0 0 48 48"><defs><linearGradient id="${g}a" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#DCE2EC"/></linearGradient>
    <linearGradient id="${g}b" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${ssd ? '#FFC24A' : '#8FB6D9'}"/><stop offset="1" stop-color="${ssd ? '#E07A12' : '#4C7AA6'}"/></linearGradient></defs>
    <ellipse cx="24" cy="42" rx="18" ry="2.6" fill="#000" opacity=".22"/>
    <rect x="5" y="12" width="38" height="26" rx="6" fill="url(#${g}a)"/><rect x="5" y="12" width="38" height="26" rx="6" fill="none" stroke="#000" stroke-opacity=".12" stroke-width=".7"/>
    <rect x="5.5" y="12.5" width="37" height="4" rx="3" fill="#fff" opacity=".9"/>
    <rect x="10" y="29" width="16" height="4" rx="2" fill="url(#${g}b)"/>
    <circle cx="36" cy="31" r="2" fill="${ssd ? '#3BD37F' : '#5AC8FA'}"/>
    ${ssd ? '<rect x="10" y="20" width="28" height="5" rx="1.5" fill="#E9EDF4"/><path d="M13 20v5M17 20v5M21 20v5M25 20v5M29 20v5M33 20v5" stroke="#C9D1DE" stroke-width=".8"/>' : '<circle cx="31" cy="22" r="5.2" fill="#E9EDF4" stroke="#C9D1DE" stroke-width=".8"/><circle cx="31" cy="22" r="1.2" fill="#AEB8C8"/>'}
  </svg>`;
}

/* ------------------------------------------------------------ module */
let st = null;
function mount(root) {
  style();
  const s = st = { drive: S.store.get('lens.drive', 'C'), data: null, focus: null, sel: new Set(), raf: 0, flow: null, offTheme: null };
  const driveOf = () => DRIVES.find(d => d.id === s.drive);
  const used = d => { const t = build(d); return t.root.size; };

  const flow = s.flow = S.flow(root, {
    art: 'lens', title: 'Space Lens',
    sub: 'See what fills your drive, folder by folder. Pick a drive and scan.',
    scanningTitle: 'Measuring folders…',
    scan: { ms: 4600, steps: ['Reading the file table', 'Measuring folders', 'Building the map'], ticker: () => { const a = tickAll(); return a[Math.floor(Math.random() * a.length)]; } },
    results: () => {
      s.data = build(driveOf()); s.focus = s.data.root; s.sel = new Set();
      const d = driveOf();
      return { title: `${d.label}: ${S.fmt.bytes(s.data.root.size)} used`, sub: '', cards: [] };
    },
    customResults: (box) => renderResults(box),
    runLabel: 'Remove',
    runningTitle: 'Moving to the Recycle Bin…',
    run: { ms: 2600, ticker: () => { const a = s.lastRemoved || []; return a.length ? pathOf(a[Math.floor(Math.random() * a.length)]) + '\\' : ''; } },
    done: () => {
      const items = s.lastRemoved || [], bytes = items.reduce((a, n) => a + n.size, 0), d = driveOf();
      items.forEach(n => removed.add(n.id));
      const free = d.cap - (s.data.root.size - bytes);
      return {
        sub: `${S.fmt.bytes(bytes)} from ${d.label} is in the Recycle Bin. ${S.fmt.bytes(free)} is free now.`,
        stats: [{ value: S.fmt.bytes(bytes), label: 'Moved to Recycle Bin' }, { value: S.fmt.num(items.length), label: items.length === 1 ? 'Item' : 'Items' }, { value: S.fmt.bytes(free), label: `Free on ${d.id}:` }],
        historyTitle: 'Space Lens',
        changes: items.map(n => ['Moved to Recycle Bin', `${pathOf(n)} (${S.fmt.bytes(n.size)})`])
      };
    },
    onDone: () => { paintPicker(); }
  });
  flow.el.classList.add('lens-flow');

  /* drive picker on the landing screen */
  const pick = S.h('<div class="lens-pick" role="radiogroup" aria-label="Drive"></div>');
  (flow.extra || flow.el).appendChild(pick);
  function paintPicker() {
    pick.innerHTML = '';
    DRIVES.forEach(d => {
      const u = used(d), f = u / d.cap;
      const t = build(d).root;
      const segs = t.kids.slice(0, 5).map(k => `<i style="width:${(k.size / d.cap * 100).toFixed(2)}%;background:${k.color}"></i>`).join('') + `<i style="width:${(Math.max(0, u - t.kids.slice(0, 5).reduce((a, k) => a + k.size, 0)) / d.cap * 100).toFixed(2)}%;background:rgba(255,255,255,.55)"></i>`;
      const b = S.h(`<button type="button" class="lens-drv${s.drive === d.id ? ' on' : ''}" role="radio" aria-checked="${s.drive === d.id}"><span class="di">${drvIcon(d)}</span><div class="dt"><b>${S.esc(d.label)}<em>${S.esc(d.kind)}</em></b><span>${S.esc(d.media)} · ${S.fmt.bytes(d.cap - u)} free</span><div class="bar" title="${Math.round(f * 100)}% used">${segs}</div></div><span class="dk">${S.icon('check')}</span></button>`);
      b.addEventListener('click', () => { if (s.drive === d.id) return; s.drive = d.id; S.store.set('lens.drive', d.id); S.sfx.select(); paintPicker(); });
      pick.appendChild(b);
    });
  }
  paintPicker();
  let ticks = null, tickDrive = null;
  function tickAll() { if (tickDrive !== s.drive) { tickDrive = s.drive; ticks = build(driveOf()).all.map(n => pathOf(n) + (n.dir ? '\\' : '')); } return ticks; }

  /* ---------------------------------------------------------- results view */
  function renderResults(box) {
    const d = driveOf();
    const res = S.h(`<div class="lens-res">
      <div class="lens-left"><div class="lens-top"><div class="lens-crumbs"></div></div>
        <div class="lens-stage"><svg class="lens-sb" viewBox="0 0 560 560" role="img" aria-label="Folder map"><circle class="disc" cx="280" cy="280" r="270"/><g class="arcs"></g><g class="labs"></g></svg>
          <button type="button" class="lens-hub" aria-label="Go up one folder"><b class="num"></b><span></span><em></em></button><div class="lens-tip"></div></div>
        <div class="lens-legend"></div></div>
      <aside class="lens-side"><div class="lens-sh"></div><div class="lens-list"></div><div class="lens-sf"><div class="st"></div><div class="row"></div></div></aside></div>`);
    box.appendChild(res);
    const svg = res.querySelector('.lens-sb'), arcsG = svg.querySelector('.arcs'), labsG = svg.querySelector('.labs'), hub = res.querySelector('.lens-hub'), tip = res.querySelector('.lens-tip'),
      crumbs = res.querySelector('.lens-crumbs'), stage = res.querySelector('.lens-stage');
    const top = res.querySelector('.lens-top');
    top.appendChild(S.ui.button('Rescan', { kind: 'ghost', size: 's', icon: 'refresh', onClick: () => { flow.reset(); setTimeout(() => flow.scan(), 60); } }));
    top.appendChild(S.ui.button('Other drive', { kind: 'secondary', size: 's', icon: 'disk', onClick: () => { flow.reset(); } }));

    const legend = res.querySelector('.lens-legend');
    /* the legend names the folder in view's children, in the same tones as the chart and the list */
    const paintLegend = f => { legend.innerHTML = ''; f.kids.filter(k => k.size / (f.size || 1) > .004).slice(0, 9).forEach(k => legend.appendChild(S.h(`<span><i style="background:${k.color}"></i>${S.esc(k.name)}</span>`))); };
    paintLegend(s.focus || s.data.root);

    // one path per node, created once
    const R0 = 76, W = 46, RMAX = 76 + 4 * 46;
    const nodes = s.data.all.filter(n => n.depth > 0);
    const els = new Map();
    nodes.forEach(n => {
      const p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
      p.setAttribute('class', 'arc' + (n.dir ? '' : ' file') + (n.lock ? ' locked' : ''));
      p.setAttribute('fill', n.color);
      p.addEventListener('pointerenter', e => hover(n, e));
      p.addEventListener('pointermove', e => moveTip(e));
      p.addEventListener('pointerleave', () => hover(null));
      p.addEventListener('click', () => { if (n.kids.length) zoom(n); else zoom(n.parent); });
      arcsG.appendChild(p); els.set(n, p);
    });
    let win = { x0: 0, x1: 1, d: 0 };
    function arcPath(a0, a1, r0, r1) {
      if (a1 - a0 >= TAU - 1e-6) a1 = a0 + TAU - 1e-4;
      const pad = Math.min(.006, (a1 - a0) * .15);
      a0 += pad / 2; a1 -= pad / 2;
      const s0 = Math.sin(a0), c0 = Math.cos(a0), s1 = Math.sin(a1), c1 = Math.cos(a1), lg = a1 - a0 > Math.PI ? 1 : 0;
      const X = (r, s_) => (280 + r * s_).toFixed(2), Y = (r, c) => (280 - r * c).toFixed(2);
      return `M${X(r1, s0)} ${Y(r1, c0)}A${r1} ${r1} 0 ${lg} 1 ${X(r1, s1)} ${Y(r1, c1)}L${X(r0, s1)} ${Y(r0, c1)}A${r0} ${r0} 0 ${lg} 0 ${X(r0, s0)} ${Y(r0, c0)}Z`;
    }
    function draw() {
      const span = win.x1 - win.x0;
      nodes.forEach(n => {
        const el = els.get(n);
        const a0 = clamp((n.x0 - win.x0) / span, 0, 1) * TAU, a1 = clamp((n.x1 - win.x0) / span, 0, 1) * TAU;
        const dd = n.depth - win.d;
        const r0 = clamp(R0 + (dd - 1) * W, R0, RMAX), r1 = clamp(R0 + dd * W - 1.5, R0, RMAX);
        if (a1 - a0 < .0035 || r1 - r0 < 1.2) { if (el.style.display !== 'none') el.style.display = 'none'; return; }
        el.style.display = '';
        el.setAttribute('d', arcPath(a0, a1, r0, r1));
        el.style.fillOpacity = dd > 4 ? Math.max(0, 1 - (dd - 4) * 1.6) : '';
      });
    }
    function labels() {
      labsG.innerHTML = '';
      const f = s.focus;
      f.kids.forEach(k => {
        const span = (k.x1 - k.x0) / (f.x1 - f.x0) * TAU;
        if (span < .5) return; /* about 29 degrees: room for a short name */
        const am = ((k.x0 - f.x0) / (f.x1 - f.x0)) * TAU + span / 2, r = R0 + W / 2;
        const x = 280 + r * Math.sin(am), y = 280 - r * Math.cos(am);
        /* horizontal text must stay inside its ring: radially it may reach (W/2 - 3) either side, sideways half the chord */
        const sn = Math.abs(Math.sin(am)), cs = Math.abs(Math.cos(am)), chord = 2 * r * Math.sin(Math.min(span, Math.PI) / 2);
        const maxW = Math.min(sn > .02 ? (W - 8) / sn : 999, cs > .02 ? (chord - 8) / cs : 999, 76);
        const max = Math.floor(maxW / 6.4); if (max < 4) return;
        const name = k.name.length > max ? k.name.slice(0, max - 1) + '…' : k.name, sz = S.fmt.bytes(k.size), showSz = sz.length * 6.1 <= maxW;
        const t = document.createElementNS('http://www.w3.org/2000/svg', 'text');
        t.setAttribute('class', 'lab'); t.setAttribute('x', x.toFixed(1)); t.setAttribute('y', (y + (showSz ? -1 : 4)).toFixed(1)); t.setAttribute('text-anchor', 'middle');
        t.innerHTML = `<tspan x="${x.toFixed(1)}" dy="0">${S.esc(name)}</tspan>` + (showSz ? `<tspan class="s" x="${x.toFixed(1)}" dy="12">${S.esc(sz)}</tspan>` : '');
        labsG.appendChild(t);
      });
    }
    function zoom(n, instant) {
      if (!n || n === s.focus && !instant) return;
      s.focus = n; hover(null);
      if (!instant) S.sfx.tock();
      retone(n); els.forEach((p, node) => p.setAttribute('fill', node.color)); paintLegend(n);
      paintSide(); paintCrumbs(); paintHub();
      const from = Object.assign({}, win), to = { x0: n.x0, x1: n.x1, d: n.depth };
      cancelAnimationFrame(s.raf);
      if (instant || S.state.reduceMotion) { win = to; draw(); labels(); return; }
      svg.classList.add('anim');
      const t0 = performance.now(), ms = 620;
      const step = now => {
        const k = clamp((now - t0) / ms, 0, 1), e = k < .5 ? 4 * k * k * k : 1 - Math.pow(-2 * k + 2, 3) / 2;
        win = { x0: from.x0 + (to.x0 - from.x0) * e, x1: from.x1 + (to.x1 - from.x1) * e, d: from.d + (to.d - from.d) * e };
        draw();
        if (k < 1) s.raf = requestAnimationFrame(step); else { svg.classList.remove('anim'); labels(); }
      };
      s.raf = requestAnimationFrame(step);
    }
    function chain(n) { const a = []; for (let x = n; x; x = x.parent) a.unshift(x); return a; }
    function paintCrumbs() {
      crumbs.innerHTML = '';
      chain(s.focus).forEach((n, i, arr) => {
        if (i) crumbs.insertAdjacentHTML('beforeend', S.icon('chevR'));
        const b = S.h(`<button type="button" class="${i === arr.length - 1 ? 'cur' : ''}${i === 0 ? ' drv' : ''}">${i === 0 ? S.icon('disk') + `<span>${S.esc(d.label)}</span>` : S.esc(n.name)}</button>`);
        b.addEventListener('click', () => zoom(n));
        crumbs.appendChild(b);
      });
    }
    function paintHub() {
      const f = s.focus;
      hub.querySelector('b').textContent = S.fmt.bytes(f.size);
      hub.querySelector('span').textContent = f.depth === 0 ? `${d.id}: used` : f.name;
      hub.querySelector('em').innerHTML = f.depth === 0 ? `${Math.round(f.size / d.cap * 100)}% of ${S.fmt.bytes(d.cap)}` : `${S.icon('chevU')}Up one level`;
      hub.style.cursor = f.parent ? '' : 'default';
    }
    hub.addEventListener('click', () => { if (s.focus.parent) zoom(s.focus.parent); });

    let hot = null;
    function hover(n, e) {
      if (hot) { chain(hot).forEach(x => { const el = els.get(x); if (el) el.classList.remove('hl', 'hot'); }); const it = res.querySelector(`.lens-it[data-id="${CSS.escape(hot.id)}"]`); if (it) it.classList.remove('hot'); }
      hot = n;
      svg.classList.toggle('hov', !!n);
      if (!n) { tip.classList.remove('on'); return; }
      chain(n).forEach(x => { const el = els.get(x); if (el) el.classList.add('hl'); });
      (function down(x) { const el = els.get(x); if (el) el.classList.add('hl'); x.kids.forEach(down); })(n);
      const el = els.get(n); if (el) el.classList.add('hot');
      const it = res.querySelector(`.lens-it[data-id="${CSS.escape(n.id)}"]`); if (it) it.classList.add('hot');
      const pct = n.parent ? n.size / n.parent.size : 1;
      tip.innerHTML = `<div class="tn"><i style="background:${n.color}"></i>${S.esc(n.name)}</div><div class="tp">${S.esc(pathOf(n))}</div>
        <div class="tm"><span><b>${S.fmt.bytes(n.size)}</b></span><span><b>${(pct * 100).toFixed(pct < .1 ? 1 : 0)}%</b> of ${S.esc(n.parent ? n.parent.name : d.id)}</span>${n.dir ? `<span><b>${S.fmt.num(countFiles(n))}</b> files</span>` : ''}</div>
        ${n.lock ? `<div class="tl">${S.icon('lock')}${S.esc(n.lock)}</div>` : ''}`;
      tip.classList.add('on');
      if (e) moveTip(e); else tipAtArc(n);
    }
    /* hovering a row in the side list: put the tip just outside that arc's outer edge */
    function tipAtArc(n) {
      const span = win.x1 - win.x0, a0 = clamp((n.x0 - win.x0) / span, 0, 1) * TAU, a1 = clamp((n.x1 - win.x0) / span, 0, 1) * TAU;
      if (a1 - a0 < .002) { tip.classList.remove('on'); return; }
      const am = (a0 + a1) / 2, rr = RMAX + 12;
      const sr = svg.getBoundingClientRect(), r = stage.getBoundingClientRect(), k = S._scale || 1, f = sr.width / 560;
      const px = (sr.left - r.left + (280 + rr * Math.sin(am)) * f) / k, py = (sr.top - r.top + (280 - rr * Math.cos(am)) * f) / k;
      const w = tip.offsetWidth, h = tip.offsetHeight, W2 = r.width / k, H2 = r.height / k;
      let x = Math.sin(am) >= 0 ? px + 6 : px - w - 6, y = Math.cos(am) >= 0 ? py - h - 6 : py + 6;
      x = clamp(x, 4, W2 - w - 4); y = clamp(y, 4, H2 - h - 4);
      tip.style.left = x + 'px'; tip.style.top = y + 'px';
    }
    function moveTip(e) {
      const r = stage.getBoundingClientRect(), k = S._scale || 1;
      let x = (e.clientX - r.left) / k + 16, y = (e.clientY - r.top) / k + 14;
      const w = tip.offsetWidth, h = tip.offsetHeight, W2 = r.width / k, H2 = r.height / k;
      if (x + w > W2 - 4) x = x - w - 30; if (y + h > H2 - 4) y = y - h - 26;
      tip.style.left = x + 'px'; tip.style.top = y + 'px';
    }

    /* side list */
    const sideH = res.querySelector('.lens-sh'), list = res.querySelector('.lens-list'), sf = res.querySelector('.lens-sf');
    const selAnc = n => { for (let x = n.parent; x; x = x.parent) if (s.sel.has(x.id)) return true; return false; };
    const topSel = () => [...s.sel].map(id => s.data.byId[id]).filter(n => n && !selAnc(n));
    function paintSide() {
      const f = s.focus;
      sideH.innerHTML = `<div class="k">${f.depth === 0 ? 'Drive' : f.dir ? 'Folder' : 'File'}</div><b>${S.esc(f.depth === 0 ? d.label : f.name)}</b><div class="p">${S.esc(pathOf(f))}</div>
        <div class="m"><span><b>${S.fmt.bytes(f.size)}</b> used</span><span><b>${f.kids.length}</b> items</span><span><b>${S.fmt.num(countFiles(f))}</b> files</span></div>`;
      list.innerHTML = '';
      const max = f.kids.length ? f.kids[0].size : 1;
      f.kids.forEach((k, i) => {
        const inherited = selAnc(k), on = inherited || s.sel.has(k.id);
        const it = S.h(`<div class="lens-it${on ? ' sel' : ''}${k.lock ? ' locked' : ''}" data-id="${S.esc(k.id)}" style="${!S.state.reduceMotion ? `animation:swapIn .35s ${Math.min(i, 14) * 22}ms var(--out) both` : ''}"><span class="sw" style="background:${k.color}"></span><span class="ic">${S.icon(k.dir ? 'folder' : 'file')}</span><div class="nm"><b title="${S.esc(k.name)}">${S.esc(k.name)}</b><i style="--f:${(k.size / max).toFixed(3)};--c:${k.color}"></i></div><span class="sz">${S.fmt.bytes(k.size)}</span></div>`);
        if (k.lock) { const lk = S.h(`<span class="lk" title="${S.esc(k.lock)}">${S.icon('lock')}</span>`); it.prepend(lk); }
        else {
          const ck = S.ui.check(on, v => { if (v) s.sel.add(k.id); else s.sel.delete(k.id); it.classList.toggle('sel', v); paintSel(); }, { label: 'Select ' + k.name });
          if (inherited) { ck.disabled = true; ck.style.opacity = .55; ck.title = 'Selected with its folder'; }
          it.prepend(ck);
        }
        if (k.kids.length) { const go = S.h(`<button type="button" class="go" title="Open ${S.esc(k.name)}">${S.icon('chevR')}</button>`); go.addEventListener('click', () => zoom(k)); it.appendChild(go); }
        else it.appendChild(S.h('<span style="width:22px;flex:none"></span>'));
        it.addEventListener('pointerenter', () => hover(k));
        it.addEventListener('pointerleave', () => hover(null));
        it.addEventListener('dblclick', () => { if (k.kids.length) zoom(k); });
        list.appendChild(it);
      });
      if (!f.kids.length) list.appendChild(S.ui.empty(null, 'Nothing inside', 'This is a single file.'));
      paintSel();
    }
    const rvBtn = S.ui.button('Review & remove', { kind: 'primary', icon: 'trash', onClick: () => openReview() });
    rvBtn.classList.add('lens-white');
    const clrBtn = S.ui.button('Clear', { kind: 'secondary', onClick: () => { s.sel.clear(); paintSide(); } });
    sf.querySelector('.row').append(clrBtn, rvBtn);
    function paintSel() {
      const t = topSel(), bytes = t.reduce((a, n) => a + n.size, 0);
      sf.querySelector('.st').innerHTML = t.length ? `<b>${t.length}</b> item${t.length === 1 ? '' : 's'} selected, <b>${S.fmt.bytes(bytes)}</b>` : 'Tick folders or files to remove them.';
      rvBtn.disabled = !t.length; clrBtn.disabled = !t.length;
      els.forEach((el, n) => el.classList.toggle('sel', s.sel.has(n.id) || selAnc(n)));
      flow.setOrb('Remove', t.length ? S.fmt.bytes(bytes) : '');
    }

    function openReview() {
      const t = topSel(); if (!t.length) return;
      const groups = new Map();
      t.forEach(n => { let topN = n; while (topN.depth > 1) topN = topN.parent; if (!groups.has(topN)) groups.set(topN, []); groups.get(topN).push(n); });
      const swatch = c => `<svg viewBox="0 0 30 30"><rect x="1" y="1" width="28" height="28" rx="8" fill="${c}"/><rect x="1.5" y="1.5" width="27" height="27" rx="7.5" fill="none" stroke="#fff" stroke-opacity=".5"/><path d="M8 11.5V20a1.5 1.5 0 0 0 1.5 1.5h11A1.5 1.5 0 0 0 22 20v-6.5a1.5 1.5 0 0 0-1.5-1.5h-5l-2-2.5h-4A1.5 1.5 0 0 0 8 11z" fill="#fff" opacity=".85"/></svg>`;
      const cats = [...groups.entries()].map(([g, items]) => ({
        id: g.id, name: g.name, icon: swatch(g.color), note: `${items.length} item${items.length === 1 ? '' : 's'} · ${S.fmt.bytes(items.reduce((a, n) => a + n.size, 0))}`,
        items: items.map(n => {
          /* system and app-data folders stay unticked: removing them breaks Windows or apps */
          const risky = /\\(AppData|ProgramData|Windows|Program Files( \(x86\))?)(\\|$)/i.test(pathOf(n));
          return { id: n.id, name: n.name, detail: pathOf(n), size: n.size, icon: n.dir ? 'folder' : 'file', selected: !risky, badge: risky ? { text: 'Not recommended', kind: 'expert' } : n.size > 10 * GB ? { text: 'Large', kind: 'info' } : null, node: n };
        })
      }));
      S.ui.review({
        title: `Remove from ${d.label}`, categories: cats, columns: ['size'],
        back: () => {},
        footer: { label: 'Move to Recycle Bin', onRun: sel => { s.lastRemoved = sel.map(i => i.node); s.sel = new Set(sel.map(i => i.id)); flow.run(); } }
      });
    }

    paintCrumbs(); paintHub(); paintSide();
    // entrance: grow from the hub
    if (S.state.reduceMotion) { draw(); labels(); }
    else {
      svg.classList.add('anim');
      const t0 = performance.now();
      const grow = now => {
        const k = clamp((now - t0) / 900, 0, 1), e = 1 - Math.pow(1 - k, 3);
        win = { x0: 0, x1: 1 / Math.max(.001, e), d: (1 - e) * 2.2 };
        draw();
        if (k < 1) s.raf = requestAnimationFrame(grow); else { win = { x0: 0, x1: 1, d: 0 }; draw(); svg.classList.remove('anim'); labels(); }
      };
      s.raf = requestAnimationFrame(grow);
    }
    if (S.state.holiday) setTimeout(() => S.snowcap(res.querySelector('.lens-side'), 'flat'), 700);
    s.zoom = zoom;
  }
}

S.register('lens', {
  mount,
  unmount() { if (st) cancelAnimationFrame(st.raf); st = null; },
  _state: () => st
});
})();
