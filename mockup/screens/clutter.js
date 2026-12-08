/* Spruce prototype v2: My Clutter (screens-c lane)
   Flow: landing → scan → four result cards → Clutter browser (Large & old, Duplicates,
   Similar photos, Downloads) → Move to Recycle Bin → done. All demo data. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

const KB = 1024, MB = KB * 1024, GB = MB * 1024;
const DAY = 86400000;
const now = () => S.now().getTime();
const ago = d => now() - d * DAY;
let seq = 0;
const uid = p => (p || 'c') + (++seq).toString(36);
function rng(seed) { let a = seed >>> 0 || 1; return () => { a = (a + 0x6D2B79F5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
const baseName = p => p.split('\\').pop();
const dirName = p => p.slice(0, p.lastIndexOf('\\'));
const extOf = p => { const m = /\.([a-z0-9]{1,5})$/i.exec(p); return m ? m[1].toUpperCase() : ''; };

/* ------------------------------------------------------------ file-type art (original) */
const KIND = {
  videos: { name: 'Videos', a: '#7C6CFF', b: '#5136E0', icon: 'video' },
  archives: { name: 'Archives', a: '#FFB23E', b: '#E07A12', icon: 'archive' },
  images: { name: 'Disk images', a: '#6FA8C9', b: '#35698F', icon: 'disk' },
  documents: { name: 'Documents', a: '#4DA3FF', b: '#1F6FE0', icon: 'file' },
  other: { name: 'Other', a: '#9AA6B8', b: '#5F6B7E', icon: 'file' },
  installer: { name: 'Installer', a: '#3CCB8E', b: '#14935C', icon: 'download' },
  photo: { name: 'Photo', a: '#FF7FA0', b: '#E0476E', icon: 'photo' }
};
function glyph(kind) {
  switch (kind) {
    case 'videos': return '<circle cx="20" cy="20" r="7.2" fill="url(#G)"/><path d="M18.2 16.6v6.8l5.6-3.4z" fill="#fff"/>';
    case 'archives': return '<rect x="17.6" y="6" width="4.8" height="22" rx="1.2" fill="url(#G)" opacity=".18"/>' + [8, 12, 16, 20].map((y, i) => `<rect x="${i % 2 ? 20 : 17.6}" y="${y}" width="2.4" height="2.4" rx=".5" fill="url(#G)"/>`).join('') + '<rect x="17" y="23.4" width="6" height="5" rx="1.4" fill="url(#G)"/><rect x="18.8" y="25" width="2.4" height="1.6" rx=".4" fill="#fff"/>';
    case 'images': return '<circle cx="20" cy="19" r="8" fill="url(#G)"/><circle cx="20" cy="19" r="5.4" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width=".8"/><circle cx="20" cy="19" r="2" fill="#fff"/><path d="M14.6 14.2a7 7 0 0 1 4-2.4" stroke="#fff" stroke-opacity=".7" stroke-width="1.1" stroke-linecap="round" fill="none"/>';
    case 'documents': return '<rect x="10" y="11" width="15" height="2.2" rx="1.1" fill="url(#G)"/>' + [15, 19, 23].map((y, i) => `<rect x="10" y="${y}" width="${[20, 17, 12][i]}" height="2" rx="1" fill="url(#G)" opacity=".55"/>`).join('');
    case 'installer': return '<path d="M12.4 15l7.6-4 7.6 4v8.4l-7.6 4-7.6-4z" fill="url(#G)"/><path d="M12.4 15l7.6 4 7.6-4M20 19v8.4" fill="none" stroke="#fff" stroke-opacity=".55" stroke-width=".9"/>';
    case 'photo': return '<rect x="10" y="11" width="20" height="16" rx="2.4" fill="url(#G)"/><path d="M10 24l5.4-5 4 3.6 3-2.6 7.6 6" fill="#fff" opacity=".7"/><circle cx="25" cy="15.4" r="1.8" fill="#fff"/>';
    default: return [12, 20, 28].map(x => `<circle cx="${x}" cy="19" r="2.6" fill="url(#G)"/>`).join('');
  }
}
function kindArt(kind, ext, size) {
  const k = KIND[kind] || KIND.other, p = uid('ka');
  const s = size || 40;
  return `<svg viewBox="0 0 40 48" width="${s}" height="${s * 1.2}" aria-hidden="true" class="clu-ka"><defs>
    <linearGradient id="${p}p" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#E7EBF3"/></linearGradient>
    <linearGradient id="${p}G" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${k.a}"/><stop offset="1" stop-color="${k.b}"/></linearGradient>
    <linearGradient id="${p}f" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F7F9FC"/><stop offset="1" stop-color="#C9D1DF"/></linearGradient>
    <radialGradient id="${p}sh" cx=".5" cy=".5" r=".5"><stop offset="0" stop-color="#000" stop-opacity=".35"/><stop offset="1" stop-color="#000" stop-opacity="0"/></radialGradient></defs>
    <ellipse cx="20" cy="46" rx="15" ry="2" fill="url(#${p}sh)"/>
    <path d="M7 1.5h19.5L36.5 11.5V42a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3V4.5a3 3 0 0 1 3-3z" fill="url(#${p}p)"/>
    <path d="M7 1.5h19.5L36.5 11.5V42a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3V4.5a3 3 0 0 1 3-3z" fill="none" stroke="#000" stroke-opacity=".1" stroke-width=".6"/>
    <path d="M26.5 1.5v7a3 3 0 0 0 3 3h7z" fill="url(#${p}f)"/>
    ${glyph(kind).replace(/url\(#G\)/g, `url(#${p}G)`)}
    <rect x="4" y="33" width="32.5" height="12" rx="0" fill="url(#${p}G)"/><path d="M4 42a3 3 0 0 0 3 3h26.5a3 3 0 0 0 3-3v-1H4z" fill="url(#${p}G)"/>
    <rect x="4" y="33" width="32.5" height=".8" fill="#fff" opacity=".35"/>
    <text x="20.2" y="41.6" text-anchor="middle" font-family="Segoe UI Variable Display,Segoe UI,system-ui,sans-serif" font-size="${ext.length > 3 ? 6.4 : 7.4}" font-weight="700" letter-spacing=".3" fill="#fff">${S.esc(ext || '')}</text>
    <path d="M7 1.5h19.5" stroke="#fff" stroke-width="1" opacity=".9"/></svg>`;
}

/* ------------------------------------------------------------ demo data */
const U = 'C:\\Users\\Alex\\';
const LARGE_SRC = [
  // [path, size, lastOpenedDaysAgo, kind]
  ['Videos\\OBS\\2024-08-02 19-31-10.mkv', 7.21 * GB, 488, 'videos'],
  ['Videos\\OBS\\2024-08-09 20-02-55.mkv', 6.43 * GB, 481, 'videos'],
  ['Videos\\Wedding - Sam & Jo (final export).mov', 11.6 * GB, 402, 'videos'],
  ['Videos\\GoPro\\GX010482.MP4', 3.91 * GB, 611, 'videos'],
  ['Videos\\GoPro\\GX010483.MP4', 3.68 * GB, 611, 'videos'],
  ['Videos\\Captures\\Forza Horizon 5 2024-11-30 18-44-02.mp4', 2.24 * GB, 372, 'videos'],
  ['Videos\\Captures\\Elden Ring 2025-03-14 21-07-44.mp4', 4.81 * GB, 268, 'videos'],
  ['Videos\\Teams recordings\\Q3 planning-20250918_140213-Meeting Recording.mp4', 842 * MB, 79, 'videos'],
  ['Desktop\\screen-recording-standup.mp4', 1.12 * GB, 141, 'videos'],
  ['Downloads\\Blender 4.2 tutorial - donut part 3.webm', 612 * MB, 455, 'videos'],
  ['Videos\\Family\\Grandma 80th birthday (raw).mts', 2.86 * GB, 730, 'videos'],
  ['Videos\\Drone\\DJI_0214.MP4', 1.74 * GB, 520, 'videos'],
  ['Downloads\\photos-backup-2023.zip', 14.3 * GB, 692, 'archives'],
  ['Documents\\Projects\\website-old-2022.7z', 1.92 * GB, 1012, 'archives'],
  ['Downloads\\takeout-20240611T091522Z-001.zip', 2.0 * GB, 544, 'archives'],
  ['Downloads\\takeout-20240611T091522Z-002.zip', 2.0 * GB, 544, 'archives'],
  ['Downloads\\Unreal Engine sample - City.zip', 6.82 * GB, 398, 'archives'],
  ['Downloads\\drivers-backup-2024-02.rar', 1.21 * GB, 668, 'archives'],
  ['Documents\\Old PC\\Users_Alex_Desktop_2021.zip', 3.41 * GB, 1190, 'archives'],
  ['Downloads\\node_modules_backup.tar.gz', 740 * MB, 402, 'archives'],
  ['Downloads\\mods-skyrim-SE.7z', 4.62 * GB, 820, 'archives'],
  ['Downloads\\Win11_24H2_English_x64.iso', 5.81 * GB, 412, 'images'],
  ['Downloads\\Win10_22H2_EnglishInternational_x64v1.iso', 5.72 * GB, 902, 'images'],
  ['Downloads\\ubuntu-24.04.1-desktop-amd64.iso', 5.93 * GB, 455, 'images'],
  ['Downloads\\debian-12.7.0-amd64-netinst.iso', 631 * MB, 430, 'images'],
  ['VirtualBox VMs\\Ubuntu Dev\\Ubuntu Dev.vdi', 38.2 * GB, 389, 'images'],
  ['Documents\\Hyper-V\\Win11 Test.vhdx', 24.6 * GB, 301, 'images'],
  ['Downloads\\2024-07-04-raspios-bookworm-arm64.img', 6.12 * GB, 517, 'images'],
  ['Desktop\\old-laptop-image.wim', 12.4 * GB, 840, 'images'],
  ['Documents\\Outlook Files\\Archive 2019-2022.pst', 4.21 * GB, 377, 'documents'],
  ['Documents\\Tax\\2021 scans (all).pdf', 386 * MB, 690, 'documents'],
  ['Documents\\Design\\Brand refresh v3.psd', 1.43 * GB, 410, 'documents'],
  ['Documents\\Presentations\\Quarterly review Q2 2024.pptx', 512 * MB, 501, 'documents'],
  ['Documents\\Thesis\\Thesis_final_FINAL_v7.docx', 148 * MB, 1310, 'documents'],
  ['Documents\\Scans\\House closing documents.pdf', 212 * MB, 960, 'documents'],
  ['Documents\\Projects\\Sales export 2023.xlsx', 236 * MB, 640, 'documents'],
  ['Documents\\Design\\Poster A1 print-ready.pdf', 688 * MB, 455, 'documents'],
  ['Documents\\Books\\Photography handbook (scanned).pdf', 304 * MB, 1101, 'documents'],
  ['Documents\\Design\\Storefront mockups.ai', 922 * MB, 366, 'documents'],
  ['Documents\\Backups\\Phone backup 2023.bak', 18.4 * GB, 710, 'other'],
  ['Music\\Recording sessions\\Session 14 - full take.wav', 2.13 * GB, 590, 'other'],
  ['Music\\Recording sessions\\Session 15 - stems.wav', 1.66 * GB, 583, 'other'],
  ['Documents\\Minecraft\\Survival world backup 2022.mcworld', 1.31 * GB, 1050, 'other'],
  ['Documents\\Projects\\dataset\\train-images.bin', 3.24 * GB, 408, 'other'],
  ['Documents\\Projects\\dataset\\eval-images.bin', 812 * MB, 408, 'other'],
  ['Downloads\\scenery-pack-PNW.bgl', 2.61 * GB, 377, 'other'],
  ['AppData\\Local\\Temp\\DiagOutputDir\\memory-2025-02-11.dmp', 1.02 * GB, 299, 'other']
];
const DUP_SRC = [
  // [file, size, kind, [ [dir, daysAgo] ... ]]
  ['photos-backup-2023.zip', 14.3 * GB, 'archives', [['Downloads', 692], ['Documents\\Backups', 690]]],
  ['Wedding - Sam & Jo (final export).mov', 11.6 * GB, 'videos', [['Videos', 402], ['Desktop\\export', 404]]],
  ['Win11_24H2_English_x64.iso', 5.81 * GB, 'images', [['Downloads', 412], ['D:\\ISOs', 410]]],
  ['family-dinner-2024.mp4', 1.62 * GB, 'videos', [['Videos\\Family', 380], ['Desktop', 381], ['Downloads', 382]]],
  ['Brand refresh v3.psd', 1.43 * GB, 'documents', [['Documents\\Design', 410], ['Documents\\Design\\old', 431]]],
  ['Quarterly review Q2 2024.pptx', 512 * MB, 'documents', [['Documents\\Presentations', 501], ['Downloads', 503]]],
  ['thesis-data.csv', 184 * MB, 'documents', [['Documents\\Thesis', 1310], ['Documents\\Thesis\\backup', 1320]]],
  ['VSCodeUserSetup-x64-1.94.2.exe', 96.2 * MB, 'installer', [['Downloads', 120], ['Downloads\\Setup files', 121], ['Desktop', 122]]],
  ['song-final-mix.wav', 62.4 * MB, 'other', [['Music\\Mixes', 240], ['Music\\Exports', 241], ['Desktop', 239]]],
  ['node-v22.11.0-x64.msi', 29.1 * MB, 'installer', [['Downloads', 60], ['Downloads\\Setup files', 61]]],
  ['DSC_0977.JPG', 9.14 * MB, 'photo', [['Pictures\\2024\\Iceland', 501], ['Pictures\\Imported 2024-07-21', 501]]],
  ['DSC_0412.JPG', 8.42 * MB, 'photo', [['Pictures\\2024\\Iceland', 502], ['Pictures\\Imported 2024-07-21', 502], ['Desktop\\to sort', 470]]],
  ['Passport scan.pdf', 4.22 * MB, 'documents', [['Documents\\ID', 800], ['Downloads', 802], ['Desktop', 799]]],
  ['Lease agreement signed.pdf', 3.1 * MB, 'documents', [['Documents\\Home', 640], ['Downloads', 641]]],
  ['Screenshot 2025-06-02 101455.png', 2.43 * MB, 'photo', [['Pictures\\Screenshots', 188], ['Desktop', 188]]],
  ['SteamSetup.exe', 2.31 * MB, 'installer', [['Downloads', 300], ['Downloads\\Setup files', 301], ['Desktop', 302]]],
  ['Resume_Alex_2025.pdf', 1.21 * MB, 'documents', [['Documents\\Career', 90], ['Downloads', 91], ['Desktop', 92], ['Documents\\Career\\sent', 88]]],
  ['Invoice-2025-0412.pdf', 240 * KB, 'documents', [['Documents\\Invoices', 230], ['Downloads', 231], ['Downloads\\mail', 231]]]
];
const PHOTO_SRC = [
  // [scene seed, count, best index, label, folder, daysAgo]
  ['mountains-3', 6, 2, 'Ridge at sunrise', 'Pictures\\Camera Roll', 148],
  ['lake-2', 4, 1, 'Morning on the lake', 'Pictures\\Camera Roll', 152],
  ['beach-5', 5, 3, 'Golden hour', 'Pictures\\Camera Roll', 211],
  ['snow-2', 5, 0, 'Cabin weekend', 'Pictures\\2025\\Winter', 330],
  ['city-4', 4, 2, 'City at night', 'Pictures\\Camera Roll', 96],
  ['forest-1', 3, 1, 'Trail walk', 'Pictures\\2025\\Hikes', 180],
  ['flowers-6', 4, 0, 'Spring garden', 'Pictures\\2025\\Garden', 240],
  ['desert-1', 3, 2, 'Dunes road trip', 'Pictures\\2024\\Road trip', 412],
  ['mountains-8', 3, 1, 'Valley view', 'Pictures\\2024\\Road trip', 414],
  ['beach-9', 4, 1, 'Pier at dusk', 'Pictures\\Camera Roll', 63]
];
const DL_SRC = {
  installers: [
    ['ChromeSetup.exe', 1.42 * MB, 'Chrome 131.0.6778.140'],
    ['VSCodeUserSetup-x64-1.96.2.exe', 98.4 * MB, 'Visual Studio Code 1.96.2'],
    ['DiscordSetup.exe', 112 * MB, 'Discord 1.0.9175'],
    ['ZoomInstallerFull.exe', 82.6 * MB, 'Zoom Workplace 6.3.0'],
    ['566.36-desktop-win10-win11-64bit-international-dch-whql.exe', 691 * MB, 'Graphics driver 566.36'],
    ['Git-2.47.1-64-bit.exe', 66.1 * MB, 'Git 2.47.1'],
    ['python-3.13.1-amd64.exe', 27.4 * MB, 'Python 3.13.1'],
    ['7z2408-x64.exe', 1.6 * MB, '7-Zip 24.08'],
    ['npp.8.7.4.Installer.x64.exe', 5.02 * MB, 'Notepad++ 8.7.4'],
    ['OBS-Studio-30.2.3-Windows-Installer.exe', 132 * MB, 'OBS Studio 30.2.3'],
    ['SpotifySetup.exe', 1.21 * MB, 'Spotify 1.2.52'],
    ['Docker Desktop Installer.exe', 521 * MB, 'Docker Desktop 4.36.0'],
    ['vlc-3.0.21-win64.exe', 42.3 * MB, 'VLC media player 3.0.21'],
    ['blender-4.2.3-windows-x64.msi', 341 * MB, 'Blender 4.2.3 LTS'],
    ['PowerToysUserSetup-0.86.0-x64.exe', 262 * MB, 'PowerToys 0.86.0'],
    ['EpicInstaller-17.2.0.msi', 192 * MB, 'Epic Games Launcher 17.2.0'],
    ['Firefox Installer.exe', 0.36 * MB, 'Firefox 133.0.3']
  ],
  archives: [
    ['wallpapers-4k-pack.zip', 1.08 * GB, 'Downloads\\wallpapers-4k-pack'],
    ['blender-addons-pack.zip', 221 * MB, 'Downloads\\blender-addons-pack'],
    ['ffmpeg-7.1-essentials_build.zip', 96.4 * MB, 'C:\\Tools\\ffmpeg'],
    ['SysinternalsSuite.zip', 51.2 * MB, 'C:\\Tools\\Sysinternals'],
    ['fonts-inter-4.0.zip', 34.1 * MB, 'Downloads\\fonts-inter-4.0'],
    ['platform-tools-latest-windows.zip', 12.6 * MB, 'C:\\Tools\\platform-tools'],
    ['apache-maven-3.9.9-bin.zip', 9.2 * MB, 'C:\\Tools\\apache-maven-3.9.9']
  ],
  old: [
    ['Boarding pass - SEA to DEN.pdf', 184 * KB, 'documents', 212],
    ['Order confirmation 113-2210.pdf', 96 * KB, 'documents', 160],
    ['Bank statement 2025-04.pdf', 412 * KB, 'documents', 221],
    ['meeting-notes.docx', 38 * KB, 'documents', 140],
    ['Untitled design (3).png', 2.1 * MB, 'photo', 133],
    ['export_2025-05-14.csv', 8.6 * MB, 'documents', 207],
    ['logo-final.svg', 42 * KB, 'photo', 190],
    ['contract-draft-v2.docx', 61 * KB, 'documents', 176],
    ['concert-tickets.pdf', 220 * KB, 'documents', 260],
    ['film-presets.xmp.zip', 3.4 * MB, 'archives', 300],
    ['IMG_0042.jpg', 4.4 * MB, 'photo', 98],
    ['quote-kitchen-remodel.pdf', 1.2 * MB, 'documents', 118]
  ]
};

/* builds a fresh copy of everything (removed items are remembered for the session) */
const removed = new Set();
function build() {
  const large = LARGE_SRC.map(([p, size, d, kind]) => {
    const path = p.includes(':\\') ? p : U + p;
    return { id: 'L:' + path, name: baseName(path), path, size, date: ago(d), days: d, kind, ext: extOf(path), sel: (kind === 'images' && /^(ISO|IMG)$/.test(extOf(path)) && d > 400) || (kind === 'archives' && /takeout|drivers-backup/.test(path)) };
  }).filter(i => !removed.has(i.id));
  const dups = DUP_SRC.map(([file, size, kind, copies], gi) => {
    const items = copies.map(([dir, d], ci) => {
      const full = (dir.includes(':\\') ? dir : U + dir) + '\\' + file;
      return { id: 'D:' + full, name: file, path: full, dir: dir.includes(':\\') ? dir : U + dir, size, date: ago(d), days: d, kind, ext: extOf(file) };
    }).filter(i => !removed.has(i.id));
    return { id: 'g' + gi, name: file, size, kind, ext: extOf(file), items };
  }).filter(g => g.items.length > 1);
  autoKeep(dups, 'newest');
  const R = rng(77);
  const photos = PHOTO_SRC.map(([seed, n, best, label, folder, d], gi) => {
    const stamp = new Date(ago(d)); const base = 1000 + Math.floor(R() * 8000);
    const items = [];
    for (let i = 0; i < n; i++) {
      const name = `IMG_${String(base + i * 2 + Math.floor(R() * 2)).padStart(4, '0')}.JPG`; void stamp;
      const path = U + folder + '\\' + name;
      items.push({ id: 'P:' + path, name, path, seed: seed + String.fromCharCode(97 + i), size: (2.6 + R() * 3.4) * MB, date: ago(d) + i * 4000, kind: 'photo', best: i === best, sel: i !== best });
    }
    return { id: 'p' + gi, label, folder: U + folder, date: ago(d), items: items.filter(i => !removed.has(i.id)) };
  }).filter(g => g.items.length > 1);
  photos.forEach(g => { if (!g.items.some(i => i.best)) { g.items[0].best = true; g.items[0].sel = false; } });
  const R2 = rng(19);
  const dl = [];
  DL_SRC.installers.forEach(([f, size, app]) => dl.push({ id: 'W:' + f, sec: 'installers', name: f, path: U + 'Downloads\\' + f, size, date: ago(30 + Math.floor(R2() * 300)), kind: 'installer', app, sel: true }));
  DL_SRC.archives.forEach(([f, size, to]) => dl.push({ id: 'W:' + f, sec: 'archives', name: f, path: U + 'Downloads\\' + f, size, date: ago(40 + Math.floor(R2() * 400)), kind: 'archives', ext: extOf(f), to: to.includes(':\\') ? to : U + to, sel: true }));
  DL_SRC.old.forEach(([f, size, kind, d]) => dl.push({ id: 'W:' + f, sec: 'old', name: f, path: U + 'Downloads\\' + f, size, date: ago(d), kind, ext: extOf(f), sel: false }));
  return { large, dups, photos, dl: dl.filter(i => !removed.has(i.id)) };
}
function autoKeep(dups, how) {
  dups.forEach(g => {
    let keep;
    if (how === 'none') { g.items.forEach(i => { i.sel = false; i.keep = false; }); return; }
    if (how === 'oldest') keep = g.items.reduce((a, b) => (b.date < a.date ? b : a));
    else if (how === 'pictures') keep = g.items.find(i => /\\(Pictures|Documents|Videos|Music)\\/i.test(i.path) && !/\\Desktop\\|\\Downloads\\/i.test(i.path)) || g.items.reduce((a, b) => (b.date > a.date ? b : a));
    else keep = g.items.reduce((a, b) => (b.date > a.date ? b : a));
    g.items.forEach(i => { i.sel = i !== keep; i.keep = i === keep; });
  });
}

/* ------------------------------------------------------------ styles */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.clu-br{position:absolute;inset:0;display:flex;flex-direction:column;padding:6px 20px 16px;animation:rvIn .5s var(--out) both}
.clu-br.closing{animation:rvOut .3s var(--ease) both}
.clu-top{display:flex;align-items:center;gap:10px;height:48px;flex:none}
.clu-top .rv-title{flex:1;min-width:0;white-space:nowrap}
.clu-tab span{white-space:nowrap}
/* Header collisions (the App's ReviewPane.AvoidTabs): when Back, the title and the four tabs don't fit on one row, the
   tabs take their own row under the title; a narrow pane puts its heading on its own row above the tools. */
.clu-br{container-type:inline-size;container-name:clu}
.clu-pane{container-type:inline-size;container-name:clup}
@container clu (max-width: 780px){
  .clu-top{flex-wrap:wrap;height:auto;row-gap:8px;padding:6px 0 10px}
  .clu-tabs{flex-basis:100%;justify-content:flex-start;width:max-content;max-width:100%}
}
@container clup (max-width: 760px){
  .clu-pane .clu-head{flex-wrap:wrap;row-gap:10px}
  .clu-pane .clu-head .clu-ht{flex:1 0 100%}
  .clu-pane .clu-head .search{flex:1;width:auto;min-width:120px}
}
.clu-tabs{display:flex;gap:2px;padding:3px;border-radius:12px;background:rgba(0,0,0,.2);box-shadow:inset 0 0 0 1px rgba(255,255,255,.09)}
.clu-tab{display:flex;align-items:center;gap:7px;height:30px;padding:0 10px 0 12px;border-radius:9px;font-size:12.5px;font-weight:500;color:var(--t2);transition:background .2s,color .2s}
.clu-tab svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.clu-tab i{font-style:normal;font-size:11px;font-weight:600;min-width:20px;height:18px;padding:0 6px;border-radius:9px;display:grid;place-items:center;background:rgba(255,255,255,.12);color:var(--t2);font-variant-numeric:tabular-nums}
.clu-tab:hover{color:#fff;background:rgba(255,255,255,.07)}
.clu-tab.on{color:#fff;font-weight:600;background:linear-gradient(180deg,rgba(255,255,255,.26),rgba(255,255,255,.16));box-shadow:inset 0 1px 0 rgba(255,255,255,.2),0 2px 8px -3px rgba(0,0,0,.35)}
.clu-tab.on i{background:#fff;color:var(--ink)}
.clu-body{position:relative;flex:1;min-height:0;display:flex;flex-direction:column;border-radius:16px;
  background:linear-gradient(180deg,rgba(255,255,255,.11),rgba(255,255,255,.05));
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.13), inset 0 1px 0 rgba(255,255,255,.16), 0 24px 60px -26px rgba(0,0,0,.6);
  backdrop-filter:blur(28px) saturate(1.3);-webkit-backdrop-filter:blur(28px) saturate(1.3)}
.clu-pane{position:absolute;inset:0;display:flex;flex-direction:column;overflow:hidden;border-radius:16px}
.clu-pane.swap{animation:cluSwap .32s var(--out) both}
@keyframes cluSwap{from{opacity:0;transform:translateY(6px)}to{opacity:1;transform:none}}
.clu-head{display:flex;align-items:center;gap:10px;padding:14px 14px 10px 18px;flex:none}
.clu-ht{flex:1;min-width:0}
.clu-ht b{display:block;font-family:var(--font-d);font-size:17px;font-weight:600;letter-spacing:-.01em}
.clu-ht span{display:block;font-size:12px;color:var(--t2);margin-top:2px;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}
.clu-head .search{width:200px}
.clu-dd{display:flex;align-items:center;gap:6px;height:32px;padding:0 10px 0 12px;border-radius:9px;font-size:12.5px;color:var(--t2);white-space:nowrap;
  background:rgba(255,255,255,.06);box-shadow:inset 0 0 0 1px rgba(255,255,255,.1);transition:background .15s,color .15s}
.clu-dd:hover{color:#fff;background:rgba(255,255,255,.11)}
.clu-dd b{color:#fff;font-weight:600}
.clu-dd svg{width:12px;height:12px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.clu-dd.ico{padding:0 9px}
.clu-dd.ico svg{width:15px;height:15px}
.clu-vt{display:flex;padding:2px;border-radius:9px;background:rgba(0,0,0,.2);box-shadow:inset 0 0 0 1px rgba(255,255,255,.08)}
.clu-vt button{width:32px;height:28px;border-radius:7px;display:grid;place-items:center;color:var(--t2);transition:background .2s,color .2s}
.clu-vt button svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.clu-vt button.on{background:rgba(255,255,255,.22);color:#fff;box-shadow:inset 0 1px 0 rgba(255,255,255,.18)}
.clu-chips{display:flex;gap:6px;padding:0 18px 10px;flex:none;flex-wrap:wrap}
.clu-chip{display:flex;align-items:center;gap:7px;height:28px;padding:0 11px 0 9px;border-radius:999px;font-size:12px;font-weight:500;color:var(--t2);
  background:rgba(255,255,255,.07);box-shadow:inset 0 0 0 1px rgba(255,255,255,.1);transition:background .15s,color .15s,transform .2s var(--spring)}
.clu-chip:hover{color:#fff;background:rgba(255,255,255,.12)}
.clu-chip:active{transform:scale(.96)}
.clu-chip .dot{width:8px;height:8px;border-radius:3px}
.clu-chip em{font-style:normal;color:var(--t3);font-variant-numeric:tabular-nums}
.clu-chip.on{background:#fff;color:var(--ink);font-weight:600;box-shadow:0 3px 10px -4px rgba(0,0,0,.4)}
.clu-chip.on em{color:color-mix(in srgb, var(--ink) 60%, transparent)}
.clu-cols{display:flex;align-items:center;gap:12px;height:30px;padding:0 22px 0 18px;font-size:11.5px;font-weight:600;color:var(--t3);flex:none;box-shadow:inset 0 -1px 0 rgba(255,255,255,.08),inset 0 1px 0 rgba(255,255,255,.06)}
.clu-cols .sa{display:flex;align-items:center;gap:10px;flex:1}
.clu-cols .c-k{width:92px}.clu-cols .c-d{width:110px;text-align:right}.clu-cols .c-s{width:150px;text-align:right}
.clu-scroll{flex:1;min-height:0;overflow:auto;padding:6px 10px 12px}
.clu-scroll::-webkit-scrollbar{width:10px}
.clu-scroll::-webkit-scrollbar-thumb{background:rgba(255,255,255,.18);border-radius:10px;border:3px solid transparent;background-clip:content-box}
.clu-row{display:flex;align-items:center;gap:12px;min-height:48px;padding:5px 12px 5px 10px;border-radius:10px;transition:background .12s}
.clu-row:hover{background:rgba(255,255,255,.06)}
.clu-row.sel{background:rgba(255,255,255,.09)}
.clu-row .ka{width:30px;flex:none;display:grid;place-items:center}
.clu-row .ka svg{width:28px;height:34px;overflow:visible}
.clu-row .ka.app svg{width:30px;height:30px}
.clu-row .rn{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.clu-row .rn b{font-size:13px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.clu-row .rn span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.clu-row .rn span u{text-decoration:none;color:var(--t2)}
.clu-row .k{width:92px;font-size:12px;color:var(--t2)}
.clu-row .d{width:110px;text-align:right;font-size:12.5px;color:var(--t2);font-variant-numeric:tabular-nums;white-space:nowrap}
.clu-row .s{width:150px;display:flex;align-items:center;gap:10px;justify-content:flex-end}
.clu-row .s b{font-size:12.5px;font-weight:600;font-variant-numeric:tabular-nums;width:64px;text-align:right}
.clu-row .s i{width:64px;height:4px;border-radius:4px;background:rgba(255,255,255,.12);overflow:hidden;position:relative}
.clu-row .s i::after{content:"";position:absolute;inset:0;transform-origin:0 50%;transform:scaleX(var(--f));background:linear-gradient(90deg,rgba(255,255,255,.55),#fff);border-radius:4px}
.clu-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(136px,1fr));gap:10px;padding:4px 6px}
.clu-tile{position:relative;height:178px;border-radius:14px;padding:14px 12px 12px;display:flex;flex-direction:column;align-items:center;text-align:center;
  background:linear-gradient(180deg,rgba(255,255,255,.09),rgba(255,255,255,.04));box-shadow:inset 0 0 0 1px rgba(255,255,255,.09);transition:background .18s,box-shadow .18s,transform .3s var(--spring)}
.clu-tile:hover{background:linear-gradient(180deg,rgba(255,255,255,.14),rgba(255,255,255,.06));transform:translateY(-2px)}
.clu-tile.sel{background:linear-gradient(180deg,rgba(255,255,255,.2),rgba(255,255,255,.1));box-shadow:inset 0 0 0 1.5px rgba(255,255,255,.75),0 10px 24px -14px rgba(0,0,0,.6)}
.clu-tile .chk{position:absolute;left:10px;top:10px}
.clu-tile .ka svg{width:52px;height:62px;overflow:visible;filter:drop-shadow(0 6px 10px rgba(0,0,0,.18))}
.clu-tile .tn{margin-top:10px;font-size:12px;font-weight:500;line-height:1.3;max-width:100%;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow-wrap:anywhere;min-height:31px}
.clu-tile .ts{margin-top:auto;font-size:13px;font-weight:600;font-variant-numeric:tabular-nums}
.clu-tile .td{font-size:11px;color:var(--t3);margin-top:1px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:100%}
.clu-group{margin:6px 6px 10px;border-radius:14px;background:rgba(0,0,0,.10);box-shadow:inset 0 0 0 1px rgba(255,255,255,.08);overflow:hidden}
.clu-gh{display:flex;align-items:center;gap:12px;padding:10px 14px 10px 12px;background:linear-gradient(180deg,rgba(255,255,255,.08),rgba(255,255,255,.03));box-shadow:inset 0 -1px 0 rgba(255,255,255,.07)}
.clu-gh .ka svg{width:26px;height:31px;overflow:visible}
.clu-gh .gt{flex:1;min-width:0;line-height:1.3}
.clu-gh .gt b{display:block;font-size:13.5px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.clu-gh .gt span{display:block;font-size:11.5px;color:var(--t3)}
.clu-gh .gw{text-align:right;line-height:1.25}
.clu-gh .gw b{display:block;font-size:13px;font-weight:600;font-variant-numeric:tabular-nums}
.clu-gh .gw span{font-size:11px;color:var(--t3)}
.clu-gh .gl{font-size:12px;font-weight:600;color:rgba(255,255,255,.9);padding:5px 9px;border-radius:7px;white-space:nowrap}
.clu-gh .gl:hover{background:rgba(255,255,255,.1)}
.clu-group .clu-row{border-radius:0;padding-left:16px;min-height:42px}
.clu-group .clu-row + .clu-row{box-shadow:inset 0 1px 0 rgba(255,255,255,.05)}
.clu-keep{font-size:11px;font-weight:600;height:20px;padding:0 8px;border-radius:999px;display:inline-flex;align-items:center;gap:4px;white-space:nowrap;
  background:rgba(255,255,255,.9);color:var(--ink)}
.clu-keep svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:2.4;stroke-linecap:round;stroke-linejoin:round}
.clu-rm{font-size:11px;font-weight:600;color:var(--t3);white-space:nowrap;width:62px;text-align:right}
.clu-row.sel .clu-rm{color:#FFD7A8}
.clu-warn{display:flex;align-items:center;gap:8px;margin:0;padding:8px 14px;font-size:12px;color:#FFD9A0;background:rgba(255,170,40,.12);box-shadow:inset 0 -1px 0 rgba(255,255,255,.05)}
.clu-warn svg{width:14px;height:14px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.clu-photos{display:flex;flex-wrap:wrap;gap:12px 10px;padding:12px 14px 14px}
.clu-ph{position:relative;flex:none;width:128px;border-radius:10px;transition:transform .3s var(--spring)}
.clu-ph .im{position:relative;width:128px;height:94px;border-radius:10px;overflow:hidden;box-shadow:0 0 0 1px rgba(255,255,255,.14),0 8px 18px -10px rgba(0,0,0,.6);transition:box-shadow .18s,filter .2s}
.clu-ph .im svg{width:100%;height:100%}
.clu-ph:hover{transform:translateY(-2px)}
.clu-ph.sel .im{box-shadow:0 0 0 2px #fff,0 10px 20px -10px rgba(0,0,0,.7)}
.clu-ph.sel .im::after{content:"";position:absolute;inset:0;background:rgba(0,0,0,.18)}
.clu-ph .chk{position:absolute;left:8px;top:8px;z-index:2}
.clu-ph .chk:not(.on){background:rgba(0,0,0,.28)}
.clu-ph .best{position:absolute;right:7px;top:7px;z-index:2;display:flex;align-items:center;gap:4px;height:20px;padding:0 8px 0 6px;border-radius:999px;font-size:10.5px;font-weight:700;color:var(--ink);background:#fff;box-shadow:0 4px 10px -4px rgba(0,0,0,.5)}
.clu-ph .best svg{width:11px;height:11px;fill:currentColor;stroke:none}
.clu-ph .pn{font-size:11.5px;margin-top:7px;color:var(--t2);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.clu-ph .ps{font-size:11px;color:var(--t3);font-variant-numeric:tabular-nums}
.clu-ph .sharp{display:flex;gap:2px;margin-top:4px}
.clu-ph .sharp i{width:10px;height:3px;border-radius:2px;background:rgba(255,255,255,.18)}
.clu-ph .sharp i.f{background:rgba(255,255,255,.85)}
.clu-ph.is-best .sharp i{height:3px}
.clu-ph.is-best .sharp i.f{background:#7CF0C0;box-shadow:0 0 0 .5px rgba(255,255,255,.7)}
.clu-sec{display:flex;align-items:center;gap:10px;padding:14px 12px 6px 14px}
.clu-sec b{font-size:12.5px;font-weight:600}
.clu-sec span{font-size:11.5px;color:var(--t3)}
.clu-sec .sp{flex:1}
.clu-sec .chk{margin-right:0}
.clu-tag{display:inline-flex;align-items:center;gap:4px;height:20px;padding:0 8px;border-radius:999px;font-size:10.5px;font-weight:600;white-space:nowrap;
  background:rgba(90,220,150,.18);color:#B5F5D0;box-shadow:inset 0 0 0 1px rgba(120,230,170,.25)}
.clu-tag svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:2.4;stroke-linecap:round;stroke-linejoin:round}
.clu-tag.ex{background:rgba(120,190,255,.16);color:#CFE6FF;box-shadow:inset 0 0 0 1px rgba(140,200,255,.24)}
.clu-tag.old{background:rgba(255,255,255,.1);color:var(--t2);box-shadow:inset 0 0 0 1px rgba(255,255,255,.14)}
.clu-none{padding:60px 20px;text-align:center;color:var(--t3);font-size:13px}
.clu-foot{display:flex;align-items:center;gap:16px;height:68px;flex:none;padding:12px 4px 0 6px}
.clu-sum{flex:1;min-width:0;font-size:13px;color:var(--t2)}
.clu-sum b{color:#fff;font-weight:600;font-variant-numeric:tabular-nums}
.clu-sum .meter-t{margin-top:7px;width:260px;height:4px}
.clu-sum .note{display:flex;align-items:center;gap:6px;margin-top:7px;font-size:11.5px;color:var(--t3)}
.clu-sum .note svg{width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.clu-foot .rv-run svg{width:14px}
`);
}

/* ------------------------------------------------------------ small UI helpers */
function dd(label, value, items, o) {
  o = o || {};
  const b = S.h(`<button type="button" class="clu-dd${o.ico ? ' ico' : ''}">${o.ico ? S.icon(o.ico) : `<span>${S.esc(label)}</span><b></b>${S.icon('chevD')}`}</button>`);
  let cur = value;
  const paint = () => { const it = items.find(x => x.value === cur); if (!o.ico) b.querySelector('b').textContent = it ? it.label : ''; };
  b.addEventListener('click', () => S.ui.menu(b, (o.header ? [{ header: o.header }] : []).concat(items.map(it => ({ label: it.label, checked: it.value === cur, onClick: () => { cur = it.value; paint(); if (o.onPick) o.onPick(cur); } }))), { align: 'end' }));
  if (o.title) b.title = o.title;
  b.set = v => { cur = v; paint(); };
  paint(); return b;
}
const STAR = 'M12 3.2l2.6 5.5 6 .7-4.4 4.1 1.2 5.9L12 16.5l-5.4 2.9 1.2-5.9-4.4-4.1 6-.7z';
const sumSize = arr => arr.reduce((a, i) => a + (i.size || 0), 0);

/* ------------------------------------------------------------ the browser (detail view) */
function openBrowser(data, startTab, onClose, onRun) {
  style();
  const tabs = [
    { id: 'large', label: 'Large & old', icon: 'archive', count: () => data.large.length },
    { id: 'dups', label: 'Duplicates', icon: 'M8 7.5h10.5v13H8z M5.5 16.5V4.5H15', count: () => data.dups.length },
    { id: 'photos', label: 'Similar photos', icon: 'photo', count: () => data.photos.length },
    { id: 'dl', label: 'Downloads', icon: 'download', count: () => data.dl.length }
  ];
  let tab = startTab || 'large';
  const view = { large: { mode: 'grid', kind: 'all', min: 100 * MB, age: 0, q: '', sort: 'size' }, dups: { q: '', sort: 'wasted' }, dl: { q: '', sort: 'size' } };

  const el = S.h(`<div class="clu-br" role="region" aria-label="My Clutter">
    <div class="clu-top"><button type="button" class="rv-back">${S.icon('chevL')}<span>Back</span></button><div class="rv-title">My Clutter</div><div class="clu-tabs" role="tablist"></div></div>
    <div class="clu-body"></div>
    <div class="clu-foot"><div class="clu-sum"><div class="t"></div><div class="meter-t"><div class="meter-f" style="transform:scaleX(0)"></div></div></div>
      <button type="button" class="rv-run" data-primary="1"><i>${S.icon('trash')}</i><span>Move to Recycle Bin</span></button></div></div>`);
  const tabsEl = el.querySelector('.clu-tabs'), body = el.querySelector('.clu-body');
  const tabBtns = tabs.map(t => {
    const b = S.h(`<button type="button" class="clu-tab" role="tab" data-id="${t.id}">${S.icon(t.icon)}<span>${S.esc(t.label)}</span><i>${t.count()}</i></button>`);
    b.addEventListener('click', () => { if (tab === t.id) return; S.sfx.tock(); tab = t.id; paintTabs(); render(true); });
    tabsEl.appendChild(b); return [t, b];
  });
  const paintTabs = () => tabBtns.forEach(([t, b]) => { b.classList.toggle('on', t.id === tab); b.setAttribute('aria-selected', t.id === tab); b.querySelector('i').textContent = t.count(); });

  const allItems = () => [].concat(data.large, ...data.dups.map(g => g.items), ...data.photos.map(g => g.items), data.dl);
  function refresh() {
    const all = allItems(), sel = all.filter(i => i.sel), tot = sumSize(all), s = sumSize(sel);
    el.querySelector('.clu-sum .t').innerHTML = `<b>${S.fmt.num(sel.length)}</b> item${sel.length === 1 ? '' : 's'}, <b>${S.fmt.bytes(s)}</b> selected <span style="color:var(--t3)">of ${S.fmt.bytes(tot)} found</span>`;
    el.querySelector('.clu-sum .meter-f').style.transform = `scaleX(${tot ? Math.max(s / tot, s ? .01 : 0) : 0})`;
    el.querySelector('.rv-run').disabled = !sel.length;
    paintTabs();
  }

  /* ---- Large & old */
  function paneLarge(pane) {
    const v = view.large;
    const head = S.h(`<div class="clu-head"><div class="clu-ht"><b>Large and old files</b><span>Over 100 MB, or untouched for a year</span></div></div>`);
    const search = S.ui.search('Search files', q => { v.q = q.trim().toLowerCase(); list(); });
    search.input.value = v.q; if (v.q) search.classList.add('has');
    const size = dd('Size', v.min, [{ value: 0, label: 'Any size' }, { value: 100 * MB, label: 'Over 100 MB' }, { value: 500 * MB, label: 'Over 500 MB' }, { value: GB, label: 'Over 1 GB' }, { value: 5 * GB, label: 'Over 5 GB' }], { onPick: x => { v.min = x; list(); } });
    const age = dd('Opened', v.age, [{ value: 0, label: 'Any time' }, { value: 90, label: 'Over 3 months ago' }, { value: 182, label: 'Over 6 months ago' }, { value: 365, label: 'Over a year ago' }, { value: 730, label: 'Over 2 years ago' }], { onPick: x => { v.age = x; list(); } });
    const sort = dd('Sort', v.sort, [{ value: 'size', label: 'Size' }, { value: 'name', label: 'Name' }, { value: 'date', label: 'Last opened' }], { ico: 'sort', title: 'Sort', header: 'Sort by', onPick: x => { v.sort = x; list(); } });
    const vt = S.h(`<div class="clu-vt" role="radiogroup" aria-label="View"><button type="button" data-m="grid" title="Grid">${S.icon('M4.5 4.5h6v6h-6z M13.5 4.5h6v6h-6z M4.5 13.5h6v6h-6z M13.5 13.5h6v6h-6z')}</button><button type="button" data-m="list" title="List">${S.icon('M4 6.5h16 M4 12h16 M4 17.5h16')}</button></div>`);
    vt.querySelectorAll('button').forEach(b => b.addEventListener('click', () => { if (v.mode === b.dataset.m) return; v.mode = b.dataset.m; S.sfx.tock(); paintVt(); list(true); }));
    const paintVt = () => vt.querySelectorAll('button').forEach(b => { b.classList.toggle('on', b.dataset.m === v.mode); b.setAttribute('aria-checked', b.dataset.m === v.mode); });
    paintVt();
    head.append(search, size, age, sort, vt);
    const chips = S.h('<div class="clu-chips"></div>');
    const cols = S.h(`<div class="clu-cols"><div class="sa"></div><span class="c-k">Kind</span><span class="c-d">Last opened</span><span class="c-s">Size</span></div>`);
    const scroll = S.h('<div class="clu-scroll scroll-fade"></div>');
    const sa = S.ui.check(false, on => { filtered().forEach(i => i.sel = on); list(); }, { label: 'Select all shown' });
    cols.querySelector('.sa').append(sa, S.h('<span>Select all shown</span>'));
    pane.append(head, chips, cols, scroll);
    function filtered(ignoreKind) {
      let items = data.large.filter(i => (ignoreKind || v.kind === 'all' || i.kind === v.kind) && i.size >= v.min && i.days >= v.age && (!v.q || (i.name + ' ' + i.path).toLowerCase().includes(v.q)));
      items.sort((a, b) => v.sort === 'name' ? a.name.localeCompare(b.name) : v.sort === 'date' ? a.date - b.date : b.size - a.size);
      return items;
    }
    function paintChips() {
      chips.innerHTML = '';
      const base = filtered(true);
      [['all', 'All', null]].concat(['videos', 'archives', 'images', 'documents', 'other'].map(k => [k, KIND[k].name, KIND[k]])).forEach(([k, label, K]) => {
        const n = k === 'all' ? base.length : base.filter(i => i.kind === k).length;
        const c = S.h(`<button type="button" class="clu-chip${v.kind === k ? ' on' : ''}">${K ? `<span class="dot" style="background:linear-gradient(135deg,${K.a},${K.b})"></span>` : ''}<span>${S.esc(label)}</span><em>${n}</em></button>`);
        c.addEventListener('click', () => { if (v.kind === k) return; v.kind = k; S.sfx.tock(); list(true); });
        chips.appendChild(c);
      });
    }
    function list(anim) {
      paintChips();
      const items = filtered();
      const s = items.filter(i => i.sel).length;
      sa.set(items.length > 0 && s === items.length, s > 0 && s < items.length);
      cols.style.display = v.mode === 'list' ? '' : 'none';
      scroll.innerHTML = '';
      if (!items.length) { scroll.appendChild(S.h(`<div class="clu-none">${v.q ? 'Nothing matches “' + S.esc(v.q) + '”.' : 'No files match these filters.'}</div>`)); refresh(); return; }
      const max = Math.max(...items.map(i => i.size));
      const wrap = S.h(v.mode === 'grid' ? '<div class="clu-grid"></div>' : '<div></div>');
      items.forEach((it, idx) => {
        const opened = S.fmt.ago(it.date).replace(/^/, '');
        let row;
        if (v.mode === 'grid') {
          row = S.h(`<div class="clu-tile${it.sel ? ' sel' : ''}" title="${S.esc(it.path)}"><span class="ka">${kindArt(it.kind, it.ext, 52)}</span><div class="tn">${S.esc(it.name)}</div><div class="ts">${S.fmt.bytes(it.size)}</div><div class="td">Opened ${S.esc(opened)}</div></div>`);
          if (anim && !S.state.reduceMotion && idx < 24) row.style.animation = `cardIn .5s ${idx * 18}ms var(--spring2) both`;
        } else {
          row = S.h(`<div class="clu-row${it.sel ? ' sel' : ''}"><span class="ka">${kindArt(it.kind, it.ext, 28)}</span><div class="rn"><b>${S.esc(it.name)}</b><span title="${S.esc(it.path)}">${S.esc(dirName(it.path))}</span></div><span class="k">${S.esc(({ videos: 'Video', archives: 'Archive', images: 'Disk image', documents: 'Document', other: 'Other' })[it.kind] || KIND[it.kind].name)} · ${S.esc(it.ext || extOf(it.name))}</span><span class="d">${S.esc(opened)}</span><span class="s"><i style="--f:${(it.size / max).toFixed(3)}"></i><b>${S.fmt.bytes(it.size)}</b></span></div>`);
        }
        const ck = S.ui.check(it.sel, on => { it.sel = on; row.classList.toggle('sel', on); list.sync(); }, { label: 'Select ' + it.name });
        row.prepend(ck);
        row.addEventListener('click', e => { if (e.target.closest('button')) return; ck.click(); });
        wrap.appendChild(row);
      });
      scroll.appendChild(wrap);
      refresh();
    }
    list.sync = () => { const items = filtered(), s = items.filter(i => i.sel).length; sa.set(items.length > 0 && s === items.length, s > 0 && s < items.length); refresh(); };
    list();
  }

  /* ---- Duplicates */
  function paneDups(pane) {
    const v = view.dups;
    const wasted = g => sumSize(g.items) - g.size;
    const head = S.h(`<div class="clu-head"><div class="clu-ht"><b>Duplicates</b><span></span></div></div>`);
    const search = S.ui.search('Search duplicates', q => { v.q = q.trim().toLowerCase(); list(); });
    search.input.value = v.q; if (v.q) search.classList.add('has');
    const auto = S.h(`<button type="button" class="clu-dd"><span>Auto-select</span>${S.icon('chevD')}</button>`);
    auto.addEventListener('click', () => S.ui.menu(auto, [
      { header: 'Keep one copy in each group' },
      { label: 'Keep the newest', icon: 'clock', onClick: () => { autoKeep(data.dups, 'newest'); list(); S.ui.toast('Kept the newest copy in each group.', { kind: 'info', ms: 2400 }); } },
      { label: 'Keep the oldest', icon: 'undo', onClick: () => { autoKeep(data.dups, 'oldest'); list(); } },
      { label: 'Keep the one in Pictures, Documents or Videos', icon: 'folder', onClick: () => { autoKeep(data.dups, 'pictures'); list(); } },
      { sep: true },
      { label: 'Clear selection', icon: 'x', onClick: () => { autoKeep(data.dups, 'none'); list(); } }
    ], { align: 'end' }));
    const sort = dd('Sort', v.sort, [{ value: 'wasted', label: 'Space wasted' }, { value: 'name', label: 'Name' }, { value: 'copies', label: 'Number of copies' }], { ico: 'sort', title: 'Sort', header: 'Sort by', onPick: x => { v.sort = x; list(); } });
    head.append(search, auto, sort);
    const scroll = S.h('<div class="clu-scroll scroll-fade"></div>');
    pane.append(head, scroll);
    const subEl = head.querySelector('.clu-ht span');
    function list() {
      const tw = data.dups.reduce((a, g) => a + wasted(g), 0), copies = data.dups.reduce((a, g) => a + g.items.length, 0);
      subEl.textContent = `${S.fmt.num(copies)} copies in ${data.dups.length} groups take ${S.fmt.bytes(tw)} more than needed. Matched by content.`;
      let groups = data.dups.filter(g => !v.q || g.items.some(i => (i.name + ' ' + i.path).toLowerCase().includes(v.q)));
      groups = groups.slice().sort((a, b) => v.sort === 'name' ? a.name.localeCompare(b.name) : v.sort === 'copies' ? b.items.length - a.items.length : wasted(b) - wasted(a));
      scroll.innerHTML = '';
      if (!groups.length) { scroll.appendChild(S.h(`<div class="clu-none">Nothing matches “${S.esc(v.q)}”.</div>`)); refresh(); return; }
      groups.forEach(g => scroll.appendChild(group(g)));
      refresh();
    }
    function group(g) {
      const box = S.h('<div class="clu-group"></div>');
      const paintHead = () => {
        const n = g.items.filter(i => i.sel).length;
        box.querySelector('.gw b').textContent = S.fmt.bytes(sumSize(g.items.filter(i => i.sel)));
        box.querySelector('.gw span').textContent = n ? `${n} of ${g.items.length} selected` : `${S.fmt.bytes(wasted(g))} wasted`;
        const all = n === g.items.length;
        let w = box.querySelector('.clu-warn');
        if (all && !w) { w = S.h(`<div class="clu-warn">${S.icon('warn')}<span>Every copy is selected. Keep at least one, or this file is gone after you empty the Recycle Bin.</span></div>`); box.querySelector('.clu-gh').after(w); }
        if (!all && w) w.remove();
        rows.forEach(([it, r]) => { r.classList.toggle('sel', !!it.sel); r.querySelector('.clu-rm').innerHTML = it.sel ? 'Remove' : (it.keep ? `<span class="clu-keep">${S.icon('check')}Keep</span>` : 'Keep'); });
      };
      box.appendChild(S.h(`<div class="clu-gh"><span class="ka">${kindArt(g.kind, g.ext, 26)}</span><div class="gt"><b>${S.esc(g.name)}</b><span>${g.items.length} copies · ${S.fmt.bytes(g.size)} each</span></div><button type="button" class="gl">Keep newest</button><div class="gw"><b></b><span></span></div></div>`));
      box.querySelector('.gl').addEventListener('click', () => { S.sfx.select(); const keep = g.items.reduce((a, b) => (b.date > a.date ? b : a)); g.items.forEach(i => { i.sel = i !== keep; i.keep = i === keep; }); g.items.forEach(i => { const r = rows.find(x => x[0] === i); r[2].set(i.sel); }); paintHead(); refresh(); });
      const newest = g.items.reduce((a, b) => (b.date > a.date ? b : a));
      const rows = g.items.slice().sort((a, b) => b.date - a.date).map(it => {
        const r = S.h(`<div class="clu-row"><div class="rn"><b>${S.esc(it.dir)}\\</b><span>${S.esc(it.name)}${it === newest ? ' · <u>newest</u>' : ''}</span></div><span class="d">${S.esc(new Date(it.date).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }))}</span><span class="clu-rm"></span></div>`);
        r.querySelector('.rn span').innerHTML = `${S.esc(it.name)}${it === newest ? ' · <u>newest</u>' : ''}`;
        const ck = S.ui.check(it.sel, on => { it.sel = on; if (on) it.keep = false; paintHead(); refresh(); }, { label: 'Select ' + it.path });
        r.prepend(ck);
        r.addEventListener('click', e => { if (e.target.closest('button')) return; ck.click(); });
        box.appendChild(r);
        return [it, r, ck];
      });
      paintHead();
      return box;
    }
    list();
  }

  /* ---- Similar photos */
  function panePhotos(pane) {
    const head = S.h(`<div class="clu-head"><div class="clu-ht"><b>Similar photos</b><span></span></div></div>`);
    const allBut = S.ui.button('Select all but the best', { kind: 'secondary', size: 's', icon: 'check', onClick: () => { data.photos.forEach(g => g.items.forEach(i => i.sel = !i.best)); list(); } });
    const clear = S.ui.button('Clear', { kind: 'ghost', size: 's', onClick: () => { data.photos.forEach(g => g.items.forEach(i => i.sel = false)); list(); } });
    head.append(allBut, clear);
    const scroll = S.h('<div class="clu-scroll scroll-fade"></div>');
    pane.append(head, scroll);
    function list() {
      const n = data.photos.reduce((a, g) => a + g.items.length, 0);
      head.querySelector('.clu-ht span').textContent = `${n} photos in ${data.photos.length} bursts look nearly the same. The sharpest, best-exposed shot of each is kept.`;
      scroll.innerHTML = '';
      data.photos.forEach((g, gi) => scroll.appendChild(group(g, gi)));
      refresh();
    }
    function group(g, gi) {
      const box = S.h(`<div class="clu-group"><div class="clu-gh"><span class="ka">${kindArt('photo', 'JPG', 26)}</span><div class="gt"><b>${S.esc(g.label)}</b><span>${g.items.length} similar shots · ${S.esc(new Date(g.date).toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' }))} · ${S.esc(g.folder.replace(U, ''))}</span></div><button type="button" class="gl">Select all but best</button><div class="gw"><b></b><span></span></div></div><div class="clu-photos"></div></div>`);
      const strip = box.querySelector('.clu-photos');
      const paint = () => { const sel = g.items.filter(i => i.sel); box.querySelector('.gw b').textContent = S.fmt.bytes(sumSize(sel)); box.querySelector('.gw span').textContent = `${sel.length} of ${g.items.length} selected`; };
      const R = rng(gi * 31 + 7);
      const cks = g.items.map((it, i) => {
        const sharp = it.best ? 5 : 1 + Math.floor(R() * 4);
        const ph = S.h(`<div class="clu-ph${it.sel ? ' sel' : ''}${it.best ? ' is-best' : ''}" title="${S.esc(it.path)}"><div class="im">${S.artPhoto(it.seed, 128, 94, { sharp, best: it.best })}</div>${it.best ? `<span class="best"><svg viewBox="0 0 24 24"><path d="${STAR}"/></svg>Best shot</span>` : ''}<div class="pn">${S.esc(it.name)}</div><div class="ps">${S.fmt.bytes(it.size)} · 4032 × 3024</div><div class="sharp" title="Sharpness">${[0, 1, 2, 3, 4].map(k => `<i class="${k < sharp ? 'f' : ''}"></i>`).join('')}</div></div>`);
        const ck = S.ui.check(it.sel, on => { it.sel = on; ph.classList.toggle('sel', on); paint(); refresh(); }, { label: 'Select ' + it.name });
        ph.prepend(ck);
        ph.querySelector('.im').addEventListener('click', () => ck.click());
        strip.appendChild(ph);
        return [it, ph, ck];
      });
      box.querySelector('.gl').addEventListener('click', () => { S.sfx.select(); cks.forEach(([it, ph, ck]) => { it.sel = !it.best; ck.set(it.sel); ph.classList.toggle('sel', it.sel); }); paint(); refresh(); });
      paint();
      return box;
    }
    list();
  }

  /* ---- Downloads */
  function paneDl(pane) {
    const v = view.dl;
    const head = S.h(`<div class="clu-head"><div class="clu-ht"><b>Downloads</b><span>${S.esc(U)}Downloads</span></div></div>`);
    const search = S.ui.search('Search Downloads', q => { v.q = q.trim().toLowerCase(); list(); });
    search.input.value = v.q; if (v.q) search.classList.add('has');
    const sort = dd('Sort', v.sort, [{ value: 'size', label: 'Size' }, { value: 'name', label: 'Name' }, { value: 'date', label: 'Date downloaded' }], { ico: 'sort', title: 'Sort', header: 'Sort by', onPick: x => { v.sort = x; list(); } });
    head.append(search, sort);
    const scroll = S.h('<div class="clu-scroll scroll-fade"></div>');
    pane.append(head, scroll);
    const SECS = [
      ['installers', 'Installers for apps you already have', 'The app is installed, so the setup file is no longer needed.'],
      ['archives', 'Archives you already extracted', 'The contents sit in a folder next to them or in C:\\Tools.'],
      ['old', 'Older than 90 days', 'Not opened since they were downloaded. Not selected: check before removing.']
    ];
    function list() {
      scroll.innerHTML = '';
      let any = false;
      SECS.forEach(([sec, title, note]) => {
        let items = data.dl.filter(i => i.sec === sec && (!v.q || (i.name + ' ' + (i.app || '')).toLowerCase().includes(v.q)));
        if (!items.length) return; any = true;
        items = items.sort((a, b) => v.sort === 'name' ? a.name.localeCompare(b.name) : v.sort === 'date' ? a.date - b.date : b.size - a.size);
        const s = items.filter(i => i.sel).length;
        const h = S.h(`<div class="clu-sec"><b>${S.esc(title)}</b><span>${items.length} · ${S.fmt.bytes(sumSize(items))} · ${S.esc(note)}</span><span class="sp"></span></div>`);
        const ck = S.ui.check(s === items.length, on => { items.forEach(i => i.sel = on); list(); }, { mixed: s > 0 && s < items.length, label: 'Select all ' + title });
        h.prepend(ck);
        scroll.appendChild(h);
        const box = S.h('<div class="clu-group"></div>');
        items.forEach(it => {
          const art = it.kind === 'installer' ? `<span class="ka app">${S.artIcon(it.app.replace(/^Graphics driver.*/, 'Display driver'), null, 30)}</span>` : `<span class="ka">${kindArt(it.kind, it.ext || extOf(it.name), 28)}</span>`;
          const tag = it.sec === 'installers' ? `<span class="clu-tag">${S.icon('check')}Installed</span>` : it.sec === 'archives' ? '<span class="clu-tag ex">Extracted</span>' : '<span class="clu-tag old">Not opened</span>';
          const sub = it.sec === 'installers' ? `Installed: ${S.esc(it.app)}` : it.sec === 'archives' ? `Extracted to ${S.esc(it.to)}` : `Downloaded ${S.esc(S.fmt.ago(it.date))}`;
          const r = S.h(`<div class="clu-row${it.sel ? ' sel' : ''}">${art}<div class="rn"><b>${S.esc(it.name)}</b><span>${sub}</span></div>${tag}<span class="d">${S.esc(new Date(it.date).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }))}</span><span class="s"><b>${S.fmt.bytes(it.size)}</b></span></div>`);
          const c = S.ui.check(it.sel, on => { it.sel = on; r.classList.toggle('sel', on); const ss = items.filter(i => i.sel).length; ck.set(ss === items.length, ss > 0 && ss < items.length); refresh(); }, { label: 'Select ' + it.name });
          r.prepend(c);
          r.addEventListener('click', e => { if (e.target.closest('button')) return; c.click(); });
          box.appendChild(r);
        });
        scroll.appendChild(box);
      });
      if (!any) scroll.appendChild(S.h(`<div class="clu-none">${v.q ? 'Nothing matches “' + S.esc(v.q) + '”.' : 'Downloads is tidy.'}</div>`));
      refresh();
    }
    list();
  }

  function render(anim) {
    const pane = S.h(`<div class="clu-pane${anim && !S.state.reduceMotion ? ' swap' : ''}"></div>`);
    ({ large: paneLarge, dups: paneDups, photos: panePhotos, dl: paneDl })[tab](pane);
    body.innerHTML = ''; body.appendChild(pane);
  }

  // present over the content column, like the shared review pane
  const layer = document.getElementById('reviewLayer'), main = document.getElementById('main');
  layer.innerHTML = ''; layer.appendChild(el); main.classList.add('reviewing'); S.sfx.open();
  let closed = false;
  const api = {
    kind: 'review', el,
    close(silent, then) {
      if (closed) return; closed = true;
      const i = S._stack.indexOf(api); if (i >= 0) S._stack.splice(i, 1);
      main.classList.remove('reviewing'); el.classList.add('closing'); setTimeout(() => el.remove(), 300);
      if (!silent) S.sfx.close();
      if (onClose) onClose();
      if (then) then();
    }
  };
  S._stack.push(api);
  el.querySelector('.rv-back').addEventListener('click', () => api.close(false));
  el.querySelector('.rv-run').addEventListener('click', () => {
    const sel = allItems().filter(i => i.sel); if (!sel.length) return;
    api.close(true, () => setTimeout(() => onRun(sel), 160));
  });
  paintTabs(); render(false); refresh();
  setTimeout(() => { if (S.state.holiday) S.snowcap(body, 'flat'); el.querySelector('.rv-back').focus({ preventScroll: true }); }, 60);
  return api;
}

/* ------------------------------------------------------------ the module */
let flow = null, data = null, browser = null, lastRun = null;
const TICK = [];
function tickerSource() {
  if (TICK.length) return TICK;
  LARGE_SRC.forEach(([p]) => TICK.push(U + p));
  DUP_SRC.forEach(([f, , , c]) => c.forEach(([d]) => TICK.push((d.includes(':\\') ? d : U + d) + '\\' + f)));
  PHOTO_SRC.forEach(([, n, , , folder]) => { for (let i = 0; i < n; i++) TICK.push(U + folder + `\\IMG_2025${String(1000 + i * 37)}_${String(184500 + i * 13)}.jpg`); });
  DL_SRC.installers.forEach(([f]) => TICK.push(U + 'Downloads\\' + f));
  ['Pictures\\Saved Pictures', 'Documents\\Zoom', 'OneDrive\\Documents', 'Music\\iTunes Media', 'Documents\\My Games\\Skyrim Special Edition\\Saves', 'AppData\\Roaming\\Code\\User\\History'].forEach(d => TICK.push(U + d + '\\'));
  return TICK;
}
function cardFor(key) {
  const d = data;
  const sel = key === 'large' ? d.large.filter(i => i.sel) : key === 'dups' ? [].concat(...d.dups.map(g => g.items.filter(i => i.sel))) : key === 'photos' ? [].concat(...d.photos.map(g => g.items.filter(i => i.sel))) : d.dl.filter(i => i.sel);
  const all = key === 'large' ? d.large : key === 'dups' ? [].concat(...d.dups.map(g => g.items)) : key === 'photos' ? [].concat(...d.photos.map(g => g.items)) : d.dl;
  const s = sumSize(sel);
  const gb = s >= GB, value = gb ? Math.round(s / GB * 10) / 10 : Math.round(s / MB);
  const subs = {
    large: `${all.length} files, ${S.fmt.bytes(sumSize(all))} in total`,
    dups: `${d.dups.length} groups, ${S.fmt.bytes(sumSize(all) - d.dups.reduce((a, g) => a + g.size, 0))} wasted`,
    photos: `${d.photos.length} bursts of near-identical shots`,
    dl: `${d.dl.filter(i => i.sec === 'installers').length} installers already used`
  };
  return { value: gb ? value.toFixed(1) : value, unit: gb ? 'GB' : 'MB', sub: sel.length ? `${S.fmt.num(sel.length)} selected · ${subs[key]}` : `Nothing selected · ${subs[key]}`, skip: !sel.length, count: sel.length, bytes: s };
}
function totals() {
  const keys = ['large', 'dups', 'photos', 'dl'];
  return keys.reduce((a, k) => { const c = cardFor(k); a.bytes += c.bytes; a.count += c.count; return a; }, { bytes: 0, count: 0 });
}
function syncCards() {
  if (!flow || flow.state !== 'results') return;
  const res = flow.el && flow._results; if (!res) return;
  res.cards.forEach(c => {
    const f = cardFor(c.key);
    Object.assign(c, { value: f.value, unit: f.unit, sub: f.sub, skip: f.skip });
    const card = flow.el.querySelector(`.card[data-key="${c.key}"]`); if (!card) return;
    const cv = card.querySelector('.cv'), sm = card.querySelector('.card-v small');
    cv.textContent = Number(f.value).toLocaleString('en-US', { minimumFractionDigits: f.unit === 'GB' ? 1 : 0, maximumFractionDigits: f.unit === 'GB' ? 1 : 0 });
    if (sm) sm.textContent = f.unit;
    card.querySelector('.card-s').textContent = f.sub;
  });
  const t = totals();
  flow.setOrb('Remove', t.bytes ? S.fmt.bytes(t.bytes) : '');
  S.setNavMeta('clutter', t.bytes ? S.fmt.bytes(t.bytes) : '');
}
function review(key) {
  if (!data) return;
  browser = openBrowser(data, key, () => { browser = null; syncCards(); }, sel => {
    lastRun = { count: sel.length, bytes: sumSize(sel), groups: data.dups.filter(g => g.items.some(i => i.sel)).length, ids: sel.map(i => i.id) };
    syncCards();
    flow.run();
  });
}

/* Space Lens is a tab of My Clutter (owner 2026-12-08): a pill toolbar at the top right switches between the clutter
   scan and the lens screen (screens/lens.js, mounted into its own host). S.go('lens') and #lens open the lens tab. */
let tab = 'clutter', tabHost = null, lensDef = null;
function mountTab() {
  if (lensDef && lensDef.unmount) { try { lensDef.unmount(); } catch (e) { console.error(e); } }
  lensDef = null;
  if (browser) browser.close(true); browser = null; flow = null;
  tabHost.innerHTML = '';
  if (tab === 'lens') {
    lensDef = S.screenDef ? S.screenDef('lens') : null;
    if (lensDef && lensDef.mount) lensDef.mount(tabHost); else tabHost.appendChild(S.ui.empty('lens', 'Space Lens', 'Not loaded.'));
  } else mountClutter(tabHost);
}
S.register('clutter', {
  mount(root, sub) {
    if (sub === 'lens' || sub === 'clutter') tab = sub;
    tabHost = S.h('<div class="clu-host" style="position:absolute;inset:0"></div>');
    root.appendChild(tabHost);
    S.toolbar(root, [{ id: 'clutter', label: 'My Clutter', icon: 'clutter' }, { id: 'lens', label: 'Space Lens', icon: 'lens' }].map(x => Object.assign(x, {
      active: tab === x.id,
      onClick: id => { if (id === tab) return; tab = id; mountTab(); }
    })));
    mountTab();
  },
  unmount() {
    if (lensDef && lensDef.unmount) { try { lensDef.unmount(); } catch (e) { console.error(e); } }
    lensDef = null; if (browser) browser.close(true); browser = null; flow = null; tabHost = null;
  }
});
function mountClutter(root) {
  style();
  data = null; lastRun = null;
  const ticks = tickerSource();
  const cardsDef = [
    ['large', 'Large & old', 'archive'], ['dups', 'Duplicates', 'M8 7.5h10.5v13H8z M5.5 16.5V4.5H15'], ['photos', 'Similar photos', 'photo'], ['dl', 'Downloads', 'download']
  ];
  flow = S.flow(root, {
    art: 'clutter',
    title: 'My Clutter',
    chips: () => [['download', `Downloads <b>${S.fmt.bytes(S.data.machine.downloads)}</b>`], ['disk', `C: <b>${S.machine.freeText('C:')}</b>`], ['clock', `Last scan <b>${S.data.machine.lastClutter ? S.fmt.ago(S.data.machine.lastClutter) : 'never'}</b>`]],
    sub: 'Find large and old files, duplicates, similar photos and forgotten downloads, then decide what stays.',
    scanningTitle: 'Looking through your files…',
    scan: { ms: 5200, steps: ['Large and old files', 'Duplicates', 'Similar photos', 'Downloads'], ticker: () => ticks[Math.floor(Math.random() * ticks.length)] },
    results: () => {
      data = build();
      const cards = cardsDef.map(([key, label, icon]) => {
        const f = cardFor(key);
        return { key, label, icon, value: f.value, unit: f.unit, sub: f.sub, skip: f.skip, review: () => review(key) };
      });
      const all = [].concat(data.large, ...data.dups.map(g => g.items), ...data.photos.map(g => g.items), data.dl);
      const t = totals();
      const res = { title: `${S.fmt.bytes(sumSize(all))} of clutter found`, sub: `<b>${S.fmt.bytes(t.bytes)}</b> is selected to go. Review each list and pick what stays.`, cards, total: S.fmt.bytes(t.bytes) };
      flow._results = res;
      return res;
    },
    onResults: () => { flow.setOrb('Remove', S.fmt.bytes(totals().bytes)); S.setNavMeta('clutter', S.fmt.bytes(totals().bytes)); },
    runLabel: 'Remove',
    runningTitle: 'Moving to the Recycle Bin…',
    run: { perCardMs: 950, ticker: () => { const sel = data ? [].concat(data.large, ...data.dups.map(g => g.items), ...data.photos.map(g => g.items), data.dl).filter(i => i.sel) : []; return sel.length ? sel[Math.floor(Math.random() * sel.length)].path : ''; } },
    done: () => {
      const sel = data ? [].concat(data.large, ...data.dups.map(g => g.items), ...data.photos.map(g => g.items), data.dl).filter(i => i.sel) : [];
      const bytes = sumSize(sel), groups = data ? data.dups.filter(g => g.items.some(i => i.sel)).length : 0;
      sel.forEach(i => removed.add(i.id));
      S.setNavMeta('clutter', '');
      S.data.machine.lastClutter = Date.now();
      return {
        sub: `${S.fmt.bytes(bytes)} is in the Recycle Bin. Restore anything from there, or empty it in Cleanup when you are sure.`,
        stats: [{ value: S.fmt.bytes(bytes), label: 'Moved to Recycle Bin' }, { value: S.fmt.num(sel.length), label: 'Files' }, { value: String(groups), label: 'Duplicate groups resolved' }],
        historyTitle: 'My Clutter',
        changes: [['Moved to Recycle Bin', `${S.fmt.num(sel.length)} files, ${S.fmt.bytes(bytes)}`], ['Duplicate groups', `${groups} resolved, newest copy kept`]]
      };
    }
  });
  flow.el.classList.add('clu-flow');
}
})();
