/* Spruce prototype v2: Cleanup screen (lane screens-a).
   Junk scan across system junk, Recycle Bin, browser caches, app caches and the old Windows install.
   Exposes S.data.cleanup for Smart Care. Demo data only. */
(function () {
'use strict';
const S = window.S;
const KB = 1024, MB = 1048576, GB = 1073741824, DAY = 86400000;
const U = 'C:\\Users\\Alex', LA = U + '\\AppData\\Local', RA = U + '\\AppData\\Roaming';

function rng(seed) { let a = seed >>> 0 || 1; return () => { a = (a + 0x6D2B79F5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
const hexs = (R, n) => { let s = ''; for (let i = 0; i < n; i++) s += '0123456789ABCDEF'[Math.floor(R() * 16)]; return s; };
const guid = R => `{${hexs(R, 8)}-${hexs(R, 4)}-${hexs(R, 4)}-${hexs(R, 4)}-${hexs(R, 12)}}`;
const ago = (d, h) => new Date(S.now().getTime() - d * DAY - (h || 0) * 3600000);

/* ------------------------------------------------------------- data */
let chromeOpen = true;
let uid = 0;
function it(name, detail, size, days, icon, extra) {
  return Object.assign({ id: 'cl' + (++uid), name, path: detail, detail: S.fmt.mid(detail, 62), size: Math.round(size), date: ago(days, (uid * 7) % 23), icon: icon || 'file', selected: true }, extra || {});
}

function build() {
  const R = rng(20261207); uid = 0;
  const pick = a => a[Math.floor(R() * a.length)];
  const cats = [];

  /* Windows temp */
  const wt = [
    it('MpCmdRun.log', 'C:\\Windows\\Temp\\MpCmdRun.log', 7.4 * MB, 0, 'file'),
    it('MpSigStub.log', 'C:\\Windows\\Temp\\MpSigStub.log', 1.2 * MB, 1, 'file'),
    it('dd_vcredist_amd64_20261104112204.log', 'C:\\Windows\\Temp\\dd_vcredist_amd64_20261104112204.log', 412 * KB, 33, 'file'),
    it('dd_vcredist_x86_20261104112209.log', 'C:\\Windows\\Temp\\dd_vcredist_x86_20261104112209.log', 388 * KB, 33, 'file'),
    it('NVIDIA Display Driver 566.36 setup', 'C:\\Windows\\Temp\\NVIDIA Corporation\\Installer2\\Display.Driver.{7F3B1C2E}', 186 * MB, 12, 'folder'),
    it('WinSAT', 'C:\\Windows\\Temp\\WinSAT\\winsat.log', 2.1 * MB, 46, 'folder'),
    it('CbsPersist_20261118.log', 'C:\\Windows\\Temp\\CbsPersist_20261118.log', 22.6 * MB, 19, 'file'),
    it('SDIAG_' + hexs(R, 8).toLowerCase(), 'C:\\Windows\\Temp\\SDIAG_' + hexs(R, 8).toLowerCase() + '\\results.xml', 3.4 * MB, 61, 'folder'),
    it('msedge_installer.log', 'C:\\Windows\\Temp\\msedge_installer.log', 640 * KB, 4, 'file'),
    it('WindowsUpdate.etl', 'C:\\Windows\\Temp\\WindowsUpdate.20261203.0912.etl', 16 * MB, 4, 'file'),
    it('MSIa91c2.LOG', 'C:\\Windows\\Temp\\MSIa91c2.LOG', 4.6 * MB, 27, 'file'),
    it('MSI4f2e0.LOG', 'C:\\Windows\\Temp\\MSI4f2e0.LOG', 2.9 * MB, 52, 'file')
  ];
  for (let i = 0; i < 14; i++) { const g = guid(R); wt.push(it(i % 3 ? 'TMP' + hexs(R, 8) + '.tmp' : g, 'C:\\Windows\\Temp\\' + (i % 3 ? 'TMP' + hexs(R, 8) + '.tmp' : g), (0.2 + R() * 18) * MB, Math.floor(R() * 90), i % 3 ? 'file' : 'folder')); }
  cats.push({ id: 'wintemp', group: 'system', name: 'Windows temp files', icon: 'gear', note: 'C:\\Windows\\Temp, older than 24 hours', items: wt });

  /* user temp */
  const ut = [
    it('VSCodeUserSetup-x64-1.96.2.tmp', LA + '\\Temp\\is-K2T9F.tmp\\VSCodeUserSetup-x64-1.96.2.tmp', 98.4 * MB, 8, 'code'),
    it('WinGet cache', LA + '\\Temp\\WinGet\\cache\\V2_M', 214 * MB, 2, 'folder'),
    it('DiscordSetup.exe extract', LA + '\\Temp\\DiscordSetup\\app-1.0.9177', 141 * MB, 14, 'folder'),
    it('chrome_BITS_12844_1720381946', LA + '\\Temp\\chrome_BITS_12844_1720381946', 92.3 * MB, 9, 'folder'),
    it('Zoom installer', LA + '\\Temp\\Zoom\\ZoomInstallerFull.msi', 86.1 * MB, 31, 'archive'),
    it('NVIDIA app cache', LA + '\\Temp\\NVIDIA Corporation\\NV_Cache', 62 * MB, 6, 'folder'),
    it('OfficeClickToRun logs', LA + '\\Temp\\' + 'DESKTOP-7QK2M4F-20261201-0712.log', 18.2 * MB, 6, 'file'),
    it('Diagnostics', LA + '\\Temp\\Diagnostics\\OUTLOOK', 9.4 * MB, 22, 'folder'),
    it('AdobeARM.log', LA + '\\Temp\\AdobeARM.log', 1.6 * MB, 3, 'file'),
    it('vscode-inno-updater-1733412.log', LA + '\\Temp\\vscode-inno-updater-1733412.log', 220 * KB, 8, 'file'),
    it('Low', LA + '\\Temp\\Low\\Microsoft\\Teams', 14.6 * MB, 40, 'folder'),
    it('npm-12844-b1e2c9d0', LA + '\\Temp\\npm-12844-b1e2c9d0', 31 * MB, 17, 'folder'),
    it('python-3.13.1-amd64.exe log', LA + '\\Temp\\Python 3.13.1 (64-bit)_20261102114512.log', 6.6 * MB, 35, 'file'),
    it('PowerToys update', LA + '\\Temp\\PowerToys\\PowerToysUserSetup-0.86.0-x64.exe', 248 * MB, 21, 'archive')
  ];
  for (let i = 0; i < 18; i++) { const n = pick(['~DF', '7zO', 'tmp', 'msohtmlclip1', 'wct', 'jar_cache']) + hexs(R, i % 2 ? 6 : 10) + (i % 4 ? '.tmp' : ''); ut.push(it(n, LA + '\\Temp\\' + n, (0.05 + R() * R() * 40) * MB, Math.floor(R() * 120), i % 4 ? 'file' : 'folder')); }
  cats.push({ id: 'usertemp', group: 'system', name: 'User temp files', icon: 'user', note: '%LOCALAPPDATA%\\Temp for Alex', items: ut });

  /* Windows Update leftovers */
  const wu = [
    it('Superseded components (component store)', 'DISM /Online /Cleanup-Image /StartComponentCleanup, C:\\Windows\\WinSxS', 824 * MB, 0, 'archive', { badge: { text: 'Uses DISM', kind: 'info' } }),
    it('2026-11 Cumulative Update KB5046617', 'C:\\Windows\\SoftwareDistribution\\Download\\' + hexs(R, 32).toLowerCase(), 412 * MB, 22, 'download'),
    it('2026-11 .NET Framework 3.5 and 4.8.1 KB5046540', 'C:\\Windows\\SoftwareDistribution\\Download\\' + hexs(R, 32).toLowerCase(), 86 * MB, 22, 'download'),
    it('Windows Malicious Software Removal Tool x64 v5.131', 'C:\\Windows\\SoftwareDistribution\\Download\\' + hexs(R, 32).toLowerCase(), 74.6 * MB, 22, 'download'),
    it('Servicing stack update KB5043937', 'C:\\Windows\\SoftwareDistribution\\Download\\' + hexs(R, 32).toLowerCase(), 18.1 * MB, 48, 'download'),
    it('Intel Corporation driver update 31.0.101.5592', 'C:\\Windows\\SoftwareDistribution\\Download\\' + hexs(R, 32).toLowerCase(), 288 * MB, 39, 'download'),
    it('DataStore logs', 'C:\\Windows\\SoftwareDistribution\\DataStore\\Logs\\edb.log', 12 * MB, 2, 'file'),
    it('Update orchestrator logs', 'C:\\ProgramData\\USOShared\\Logs\\System\\MoUsoCoreWorker.' + hexs(R, 6) + '.etl', 4.4 * MB, 1, 'file'),
    it('ReportingEvents.log', 'C:\\Windows\\SoftwareDistribution\\ReportingEvents.log', 2.8 * MB, 0, 'file'),
    it('Windows Update download cache (Delivery)', 'C:\\Windows\\SoftwareDistribution\\Download\\SharedFileCache', 162 * MB, 9, 'folder')
  ];
  cats.push({ id: 'wuleft', group: 'system', name: 'Windows Update leftovers', icon: 'refresh', note: 'Installed updates only. Pending updates are left alone.', items: wu });

  /* Delivery Optimization */
  const DO = 'C:\\Windows\\ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization\\Cache';
  const doi = [];
  for (let i = 0; i < 16; i++) { const h = hexs(R, 40).toLowerCase(); doi.push(it(h.slice(0, 18) + '…', DO + '\\' + h, (8 + R() * 92) * MB, Math.floor(R() * 40), 'archive')); }
  doi.push(it('Logs', DO.replace('\\Cache', '\\Logs') + '\\dosvc.20261206_221144_311.etl', 3.3 * MB, 1, 'file'));
  cats.push({ id: 'delopt', group: 'system', name: 'Delivery Optimization files', icon: 'net', note: 'Update pieces kept to share with other PCs', items: doi });

  /* thumbnails */
  const EX = LA + '\\Microsoft\\Windows\\Explorer\\';
  const th = [['thumbcache_256.db', 96], ['thumbcache_1280.db', 48.2], ['thumbcache_96.db', 22.4], ['thumbcache_2560.db', 18.9], ['thumbcache_idx.db', 1.1], ['thumbcache_32.db', 3.4], ['thumbcache_16.db', 1.2], ['thumbcache_wide.db', 0.3], ['thumbcache_exif.db', 0.4], ['thumbcache_sr.db', 0.1], ['iconcache_256.db', 6.4], ['iconcache_48.db', 3.1], ['iconcache_32.db', 2.2], ['iconcache_16.db', 1.6], ['iconcache_idx.db', 0.4], ['IconCache.db', 4.8]];
  cats.push({ id: 'thumbs', group: 'system', name: 'Thumbnail and icon cache', icon: 'photo', note: 'Rebuilt by File Explorer as you browse', items: th.map(([n, m], i) => it(n, (n === 'IconCache.db' ? LA + '\\' : EX) + n, m * MB, i % 5, 'photo')) });

  /* crash dumps */
  const cd = [
    it('MEMORY.DMP', 'C:\\Windows\\MEMORY.DMP, stop code 0x9F DRIVER_POWER_STATE_FAILURE', 612 * MB, 18, 'file', { badge: { text: 'Kernel dump', kind: 'info' } }),
    it('120426-10234-01.dmp', 'C:\\Windows\\Minidump\\120426-10234-01.dmp', 2.3 * MB, 3, 'file'),
    it('111926-9812-01.dmp', 'C:\\Windows\\Minidump\\111926-9812-01.dmp', 2.1 * MB, 18, 'file'),
    it('102226-11406-01.dmp', 'C:\\Windows\\Minidump\\102226-11406-01.dmp', 1.9 * MB, 46, 'file')
  ];
  [['explorer.exe', 48], ['Discord.exe', 120], ['ms-teams.exe', 212], ['steamwebhelper.exe', 86], ['Spotify.exe', 74], ['msedgewebview2.exe', 61], ['RuntimeBroker.exe', 12], ['OneDrive.exe', 38], ['Code.exe', 142], ['SearchHost.exe', 33]].forEach(([p, m], i) =>
    cd.push(it(`${p}.${1000 + Math.floor(R() * 30000)}.dmp`, LA + '\\CrashDumps\\' + p + '.' + (1000 + i * 977) + '.dmp', m * MB * (0.6 + R() * 0.5), Math.floor(R() * 60), 'file')));
  cats.push({ id: 'dumps', group: 'system', name: 'Crash dumps', icon: 'warn', note: 'Memory dumps from apps and Windows that stopped', items: cd });

  /* WER */
  const WER = 'C:\\ProgramData\\Microsoft\\Windows\\WER\\ReportArchive\\';
  const wer = [];
  ['AppCrash_Discord.exe', 'AppCrash_steamwebhelper', 'AppHang_ms-teams.exe', 'AppCrash_Spotify.exe', 'Kernel_9f_' + hexs(R, 8).toLowerCase(), 'AppCrash_explorer.exe', 'AppHang_OUTLOOK.EXE', 'AppCrash_nvcontainer.exe', 'LiveKernelEvent_141', 'AppCrash_Code.exe', 'AppHang_EXCEL.EXE', 'AppCrash_RazerAppEngine', 'NonPnpDriver_iaStorAC', 'AppCrash_LogiOptionsPlus', 'StorePublish_Microsoft.Wind'].forEach((n, i) => {
    const full = n + '_' + hexs(R, 40).toLowerCase().slice(0, 32) + '_' + hexs(R, 8).toLowerCase() + '_' + hexs(R, 8).toLowerCase();
    wer.push(it(n.replace(/_/g, ' ').replace('AppCrash', 'App crash:').replace('AppHang', 'App hang:'), (i < 11 ? WER : WER.replace('ReportArchive', 'ReportQueue')) + full, (0.08 + R() * (i % 5 ? 3 : 24)) * MB, Math.floor(R() * 100), 'warn'));
  });
  cats.push({ id: 'wer', group: 'system', name: 'Error reports', icon: 'info', note: 'Windows Error Reporting archive and queue', items: wer });

  /* CBS / DISM */
  const cbs = [
    it('CBS.log', 'C:\\Windows\\Logs\\CBS\\CBS.log', 41.2 * MB, 0, 'file', { selected: false, badge: { text: 'In use', kind: 'info' } }),
    it('dism.log', 'C:\\Windows\\Logs\\DISM\\dism.log', 14.6 * MB, 2, 'file')
  ];
  for (let i = 0; i < 10; i++) { const d = new Date(S.now().getTime() - (i * 9 + 4) * DAY); const ds = d.getFullYear() + String(d.getMonth() + 1).padStart(2, '0') + String(d.getDate()).padStart(2, '0'); cbs.push(it('CbsPersist_' + ds + hexs(R, 6).replace(/[A-F]/g, '4') + '.cab', 'C:\\Windows\\Logs\\CBS\\CbsPersist_' + ds + '.cab', (6 + R() * 14) * MB, i * 9 + 4, 'archive')); }
  ['MoSetup\\setup.etl', 'WindowsUpdate\\WindowsUpdate.20261205.etl', 'SIH\\SIH.20261204.log', 'waasmedic\\waasmedic.20261128.etl', 'NetSetup\\service.0.etl', 'DPX\\setupact.log'].forEach((p, i) => cbs.push(it(p.split('\\').pop(), 'C:\\Windows\\Logs\\' + p, (1 + R() * 9) * MB, 2 + i * 5, 'file')));
  cats.push({ id: 'cbs', group: 'system', name: 'CBS and DISM logs', icon: 'file', note: 'Servicing logs from updates and repairs', items: cbs });

  /* shaders */
  const sh = [
    it('D3DSCache', LA + '\\D3DSCache', 212 * MB, 0, 'folder'),
    it('NVIDIA DXCache', LA + '\\NVIDIA\\DXCache', 186 * MB, 1, 'folder'),
    it('NVIDIA GLCache', LA + '\\NVIDIA\\GLCache', 64 * MB, 6, 'folder'),
    it('NVIDIA ComputeCache', RA + '\\NVIDIA\\ComputeCache', 21 * MB, 30, 'folder'),
    it('NVIDIA Per Driver Version cache', 'C:\\ProgramData\\NVIDIA Corporation\\NV_Cache', 48 * MB, 12, 'folder'),
    it('Intel ShaderCache', LA + '\\Intel\\ShaderCache', 12.4 * MB, 40, 'folder'),
    it('Steam shader cache (Counter-Strike 2)', 'C:\\Program Files (x86)\\Steam\\steamapps\\shadercache\\730', 412 * MB, 3, 'game', { selected: false, badge: { text: 'Rebuilds on launch', kind: 'moderate' } }),
    it('Steam shader cache (Baldur\'s Gate 3)', 'C:\\Program Files (x86)\\Steam\\steamapps\\shadercache\\1086940', 288 * MB, 44, 'game', { selected: false, badge: { text: 'Rebuilds on launch', kind: 'moderate' } }),
    it('Edge GPU cache', LA + '\\Microsoft\\Edge\\User Data\\ShaderCache', 18.6 * MB, 1, 'folder'),
    it('Chrome GPU cache', LA + '\\Google\\Chrome\\User Data\\GrShaderCache', 14.2 * MB, 0, 'folder'),
    it('Unity shader cache', RA + '\\..\\LocalLow\\Unity\\Caches\\GiCache', 26 * MB, 70, 'folder')
  ];
  cats.push({ id: 'shaders', group: 'system', name: 'Shader caches', icon: 'cpu', note: 'DirectX and GPU driver caches, rebuilt as needed', items: sh });

  /* Recycle Bin */
  const RB = 'C:\\$Recycle.Bin\\S-1-5-21-3623811015-3361044348-30300820-1013\\';
  const rb = [
    ['Wedding 2024 export (4K).mp4', U + '\\Videos\\Exports', 612 * MB, 'video', 9],
    ['old-laptop-backup.zip', U + '\\Documents', 486 * MB, 'archive', 14],
    ['Cyberpunk 2077 screenshots', U + '\\Pictures\\Screenshots', 212 * MB, 'photo', 3],
    ['Q3 board deck v7 FINAL.pptx', U + '\\OneDrive\\Work', 38.4 * MB, 'file', 2],
    ['node_modules', U + '\\Projects\\portfolio-site', 168 * MB, 'folder', 6],
    ['IMG_4471.HEIC', U + '\\Pictures\\iPhone import', 3.2 * MB, 'photo', 11],
    ['IMG_4472.HEIC', U + '\\Pictures\\iPhone import', 3.4 * MB, 'photo', 11],
    ['IMG_4480.MOV', U + '\\Pictures\\iPhone import', 96 * MB, 'video', 11],
    ['Taxes 2023 draft.xlsx', U + '\\Documents\\Finance', 412 * KB, 'file', 20],
    ['Discord_Setup_1.0.9175.exe', U + '\\Downloads', 98 * MB, 'download', 4],
    ['GoogleChromeStandaloneEnterprise64.msi', U + '\\Downloads', 112 * MB, 'download', 7],
    ['vlc-3.0.20-win64.exe', U + '\\Downloads', 41.6 * MB, 'download', 26],
    ['Untitled-1.psd', U + '\\Desktop', 74 * MB, 'photo', 5],
    ['meeting-notes.txt', U + '\\Desktop', 6 * KB, 'file', 1],
    ['Lo-fi set (stems)', U + '\\Music\\Projects', 186 * MB, 'music', 30],
    ['Screen Recording 2026-11-30 141205.mp4', U + '\\Videos\\Captures', 214 * MB, 'video', 7],
    ['resume_old.docx', U + '\\Documents', 88 * KB, 'file', 44],
    ['New Text Document (3).txt', U + '\\Desktop', 0.4 * KB, 'file', 2],
    ['flight-sim-addons.7z', 'D:\\Games', 214 * MB, 'archive', 15, true],
    ['GH010442.MP4', 'D:\\GoPro\\2026-10 Trip', 318 * MB, 'video', 32, true],
    ['wallpaper-pack.zip', U + '\\Downloads', 52 * MB, 'archive', 18],
    ['Invoice_2026_118.pdf', U + '\\Downloads', 214 * KB, 'file', 3],
    ['build-output.log', U + '\\Projects\\api', 12 * MB, 'code', 9],
    ['.vs', U + '\\Projects\\Spruce\\src', 340 * MB, 'folder', 1]
  ].map(([n, from, s, ic, d, dDrive]) => it(n, (dDrive ? 'D: drive, from ' : 'From ') + from, s, d, ic));
  cats.push({ id: 'recycle', group: 'recycle', name: 'Recycle Bin', icon: 'trash', note: 'Deleted from C: and D:. Emptying cannot be undone.', items: rb });

  /* browsers */
  const prof = (browser, base, profiles, chrome) => {
    const out = [];
    profiles.forEach(([dir, label, scale]) => {
      [['Cache_Data', 'Cache\\Cache_Data', 420, 'cylinder'], ['Code Cache', 'Code Cache\\js', 96, 'code'], ['GPUCache', 'GPUCache', 8, 'chip'], ['Service Worker cache', 'Service Worker\\CacheStorage', 188, 'worker'], ['Shader cache', 'GrShaderCache', 12, 'chip'], ['Media cache', 'Media Cache', 26, 'film']].forEach(([n, sub, m, g]) => {
        out.push(it(`${n}, ${label}`, base + '\\' + dir + '\\' + sub, m * scale * (0.7 + R() * 0.6) * MB, Math.floor(R() * 3), S.artGlyph(g, 28),
          chrome && chromeOpen ? { selected: false, badge: { text: 'Chrome is open', kind: 'moderate' }, chrome: true } : (chrome ? { chrome: true } : {})));
      });
    });
    return out;
  };
  const brIco = n => S.artIcon(n, null, 28);
  cats.push({ id: 'edge', group: 'browser', name: 'Microsoft Edge', icon: brIco('Edge'), note: 'Caches only. History, cookies and passwords stay.', items: prof('Edge', LA + '\\Microsoft\\Edge\\User Data', [['Default', 'Alex (Default)', 1], ['Profile 1', 'Work', 0.55]]) });
  cats.push({ id: 'chrome', group: 'browser', name: 'Google Chrome', icon: brIco('Chrome'), note: chromeOpen ? 'Chrome is open. Quit it to include its cache.' : 'Caches only. History, cookies and passwords stay.', items: prof('Chrome', LA + '\\Google\\Chrome\\User Data', [['Default', 'Alex', 1.1], ['Profile 2', 'Work', 0.7], ['Profile 3', 'School', 0.3]], true) });
  const FF = LA + '\\Mozilla\\Firefox\\Profiles\\x7k2q9fd.default-release';
  cats.push({ id: 'firefox', group: 'browser', name: 'Mozilla Firefox', icon: brIco('Firefox'), note: 'Caches only. History, cookies and passwords stay.', items: [
    it('cache2 entries', FF + '\\cache2\\entries', 312 * MB, 0, S.artGlyph('cylinder', 28)), it('startupCache', FF + '\\startupCache', 14 * MB, 0, S.artGlyph('bolt', 28)), it('thumbnails', FF + '\\thumbnails', 6.2 * MB, 4, S.artGlyph('photo', 28)),
    it('jumpListCache', FF + '\\jumpListCache', 1.1 * MB, 2, S.artGlyph('tile', 28)), it('shader-cache', FF + '\\shader-cache', 9.4 * MB, 1, S.artGlyph('chip', 28)), it('OfflineCache', FF + '\\OfflineCache', 2.8 * MB, 60, S.artGlyph('download', 28)), it('safebrowsing', FF + '\\safebrowsing', 4.6 * MB, 1, S.artGlyph('shield', 28))] });
  cats.push({ id: 'brave', group: 'browser', name: 'Brave', icon: brIco('Brave'), note: 'Caches only. History, cookies and passwords stay.', items: prof('Brave', LA + '\\BraveSoftware\\Brave-Browser\\User Data', [['Default', 'Default', 0.35]]) });

  /* app caches */
  const ac = [
    it('Microsoft Teams (new) cache', LA + '\\Packages\\MSTeams_8wekyb3d8bbwe\\LocalCache\\Microsoft\\MSTeams\\EBWebView\\Default\\Cache', 612 * MB, 0, brIco('Teams')),
    it('Microsoft Teams classic leftovers', RA + '\\Microsoft\\Teams\\Service Worker\\CacheStorage', 286 * MB, 210, brIco('Teams'), { badge: { text: 'App removed', kind: 'info' } }),
    it('Discord cache', RA + '\\discord\\Cache\\Cache_Data', 402 * MB, 0, brIco('Discord')),
    it('Discord code cache', RA + '\\discord\\Code Cache\\js', 88 * MB, 0, brIco('Discord')),
    it('Spotify offline data', LA + '\\Spotify\\Data', 744 * MB, 1, brIco('Spotify'), { badge: { text: 'Streams again', kind: 'info' } }),
    it('Spotify Browser cache', LA + '\\Spotify\\Browser\\Cache', 74 * MB, 1, brIco('Spotify')),
    it('Steam download cache', 'C:\\Program Files (x86)\\Steam\\appcache\\httpcache', 518 * MB, 2, brIco('Steam')),
    it('Steam depot cache', 'C:\\Program Files (x86)\\Steam\\depotcache', 312 * MB, 9, brIco('Steam')),
    it('Steam web browser cache', LA + '\\Steam\\htmlcache\\Cache', 226 * MB, 0, brIco('Steam')),
    it('npm cache', LA + '\\npm-cache\\_cacache', 862 * MB, 3, 'code'),
    it('pip cache', LA + '\\pip\\cache\\http-v2', 412 * MB, 12, 'code'),
    it('NuGet HTTP cache', LA + '\\NuGet\\v3-cache', 268 * MB, 5, 'code'),
    it('Visual Studio Code cached extensions', RA + '\\Code\\CachedExtensionVSIXs', 186 * MB, 14, brIco('Visual Studio Code')),
    it('Visual Studio Code cache', RA + '\\Code\\Cache\\Cache_Data', 92 * MB, 0, brIco('Visual Studio Code')),
    it('Slack cache', RA + '\\Slack\\Cache\\Cache_Data', 148 * MB, 1, brIco('Slack')),
    it('Zoom logs', RA + '\\Zoom\\logs', 38 * MB, 4, brIco('Zoom')),
    it('Adobe Media Cache', RA + '\\Adobe\\Common\\Media Cache Files', 960 * MB, 28, brIco('Adobe Premiere'), { selected: false, badge: { text: 'Re-conforms media', kind: 'moderate' } }),
    it('Epic Games Launcher web cache', LA + '\\EpicGamesLauncher\\Saved\\webcache_4430', 132 * MB, 6, brIco('Epic Games'))
  ];
  cats.push({ id: 'apps', group: 'apps', name: 'App caches', icon: 'applications', note: 'Rebuilt by each app the next time it opens', items: ac });

  /* old Windows */
  const ow = [
    it('Windows.old', 'C:\\Windows.old (Windows 11 24H2, build 26100.2605)', 21.4 * GB, 23, 'folder', { selected: false, badge: { text: 'Moderate', kind: 'moderate' } }),
    it('$WINDOWS.~BT', 'C:\\$WINDOWS.~BT (upgrade staging)', 3.12 * GB, 23, 'folder', { selected: false, badge: { text: 'Moderate', kind: 'moderate' } }),
    it('$Windows.~WS', 'C:\\$Windows.~WS\\Sources', 612 * MB, 23, 'folder', { selected: false, badge: { text: 'Moderate', kind: 'moderate' } }),
    it('Upgrade logs (Panther)', 'C:\\Windows\\Panther\\setupact.log, setuperr.log, UnattendGC', 88 * MB, 23, 'file', { selected: false }),
    it('Windows ESD installation files', 'C:\\ESD\\Windows\\sources\\install.esd', 3.6 * GB, 23, 'archive', { selected: false, badge: { text: 'Moderate', kind: 'moderate' } }),
    it('Setup rollback files', 'C:\\Windows\\Logs\\SetupDiag\\SetupDiagResults.log', 2.4 * MB, 23, 'file', { selected: false })
  ];
  cats.push({ id: 'oldwin', group: 'oldwin', name: 'Old Windows install', icon: 'archive', note: 'After this, you can no longer go back to 24H2', items: ow });
  return cats;
}

const GROUPS = [
  { key: 'system', label: 'System junk', icon: 'gear', sub: 'Temp files, update leftovers, dumps, logs, shader caches' },
  { key: 'recycle', label: 'Recycle Bin', icon: 'trash', sub: '' },
  { key: 'browser', label: 'Browser caches', icon: 'globe', sub: 'Edge, Chrome, Firefox and Brave' },
  { key: 'apps', label: 'App caches', icon: 'applications', sub: 'Teams, Discord, Spotify, Steam, npm and more' },
  { key: 'oldwin', label: 'Old Windows', icon: 'archive', sub: 'Windows.old and upgrade files' }
];

const sum = items => items.reduce((a, i) => a + (i.selected ? i.size : 0), 0);
const total = items => items.reduce((a, i) => a + i.size, 0);
const groupItems = (cats, g) => cats.filter(c => c.group === g).reduce((a, c) => a.concat(c.items), []);
const selBytes = cats => cats.reduce((a, c) => a + sum(c.items), 0);

const TICK = [
  'C:\\Windows\\Temp\\', LA + '\\Temp\\', 'C:\\Windows\\SoftwareDistribution\\Download\\', 'C:\\Windows\\Logs\\CBS\\', LA + '\\D3DSCache\\',
  LA + '\\Microsoft\\Edge\\User Data\\Default\\Cache\\Cache_Data\\', LA + '\\Google\\Chrome\\User Data\\Default\\Code Cache\\js\\',
  RA + '\\discord\\Cache\\Cache_Data\\', LA + '\\Spotify\\Data\\', 'C:\\ProgramData\\Microsoft\\Windows\\WER\\ReportArchive\\',
  LA + '\\Microsoft\\Windows\\Explorer\\', 'C:\\Program Files (x86)\\Steam\\appcache\\httpcache\\', LA + '\\npm-cache\\_cacache\\content-v2\\sha512\\'
];
const TR = rng(7);
function ticker() { return TICK[Math.floor(TR() * TICK.length)] + (TR() < .5 ? 'f_' + hexs(TR, 6).toLowerCase() : hexs(TR, 2).toLowerCase() + '\\' + hexs(TR, 16).toLowerCase()); }

S.data = S.data || {};
S.data.cleanup = {
  build, GROUPS, groupItems, selBytes, ticker,
  get chromeOpen() { return chromeOpen; },
  quitChrome(cats) {
    chromeOpen = false;
    (cats || []).forEach(c => { if (c.id === 'chrome') { c.note = 'Caches only. History, cookies and passwords stay.'; c.items.forEach(i => { if (i.chrome) { i.selected = true; delete i.badge; } }); } });
  },
  /* opens the review with the browser bar (Quit Chrome) wired in */
  review(cats, opts) {
    const rv = S.ui.review(Object.assign({ categories: cats, columns: ['size', 'date'] }, opts));
    const bar = S.h(`<div class="cleanup-rvbar"><span class="cleanup-rvdot"></span><span><b>Browsers must be closed</b> Chrome is running, so its cache is skipped.</span></div>`);
    const q = S.ui.button('Quit Chrome', { kind: 'secondary', size: 's', icon: 'power', onClick: () => { S.data.cleanup.quitChrome(cats); bar.remove(); rv.update(cats); S.sfx.sweep(); if (opts.onQuit) opts.onQuit(); S.ui.toast('Chrome closed. Its cache is now included.', { kind: 'ok' }); } });
    bar.appendChild(q);
    const main = rv.el.querySelector('.rv-main'), head = rv.el.querySelector('.rv-ht b');
    const sync = () => { const on = chromeOpen && /Chrome/.test(head.textContent); if (on && !bar.isConnected) main.insertBefore(bar, rv.el.querySelector('.rv-cols')); if (!on && bar.isConnected) bar.remove(); };
    new MutationObserver(sync).observe(head, { childList: true, characterData: true, subtree: true });
    sync();
    return rv;
  }
};

/* ------------------------------------------------------------- styles */
S.css(`
.cleanup-note{position:absolute;left:50%;top:414px;transform:translateX(-50%);display:flex;align-items:center;gap:12px;height:44px;padding:0 6px 0 14px;border-radius:999px;
  background:linear-gradient(180deg,rgba(0,0,0,.18),rgba(0,0,0,.26));box-shadow:inset 0 0 0 1px rgba(255,255,255,.12),inset 0 1px 0 rgba(255,255,255,.08);
  backdrop-filter:blur(20px);-webkit-backdrop-filter:blur(20px);font-size:12.5px;color:var(--t2);white-space:nowrap;opacity:0;pointer-events:none;transition:opacity .3s}
.flow[data-state=results] .cleanup-note{opacity:1;pointer-events:auto;animation:cleanupUp .55s .55s var(--out) both}
.cleanup-note b{color:#fff;font-weight:600;margin-right:4px}
.cleanup-note .cleanup-ico{width:26px;height:26px;flex:none}
.cleanup-note .cleanup-ico svg{width:26px;height:26px}
.cleanup-note .cleanup-sep{width:1px;height:18px;background:rgba(255,255,255,.16)}
.cleanup-note.gone{opacity:0!important;transform:translateX(-50%) translateY(6px);transition:opacity .3s,transform .3s}
@keyframes cleanupUp{from{opacity:0;transform:translateX(-50%) translateY(10px)}to{opacity:1;transform:translateX(-50%)}}
.cleanup-flow .card.cleanup-off .card-v{color:var(--t2)}
.cleanup-rvbar{display:flex;align-items:center;gap:10px;margin:0 16px 8px 18px;padding:8px 8px 8px 12px;border-radius:10px;font-size:12.5px;color:var(--t2);
  background:rgba(255,196,60,.12);box-shadow:inset 0 0 0 1px rgba(255,210,110,.24)}
.cleanup-rvbar b{color:#FFE2A0;font-weight:600;margin-right:6px}
.cleanup-rvbar > span:nth-child(2){flex:1;min-width:0}
.cleanup-rvdot{width:8px;height:8px;border-radius:50%;background:#FFC75A;flex:none;box-shadow:0 0 0 3px rgba(255,199,90,.18)}
.cleanup-bar{margin-top:auto}
.cleanup-segs{display:flex;gap:2px;height:5px;border-radius:5px;overflow:hidden;background:rgba(255,255,255,.12)}
.cleanup-segs i{display:block;min-width:3px;transform-origin:0 50%;animation:cleanupGrow .9s .5s var(--out) both}
@keyframes cleanupGrow{from{transform:scaleX(0)}to{transform:none}}
.cleanup-top b{color:var(--t2);font-weight:600;font-variant-numeric:tabular-nums}
.cleanup-top{font-size:11px;color:var(--t3);margin-top:5px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.cleanup-flow .card-s{-webkit-line-clamp:1}
.cleanup-flow .card.cleanup-off .cleanup-segs i{opacity:.55}
.rm .cleanup-segs i{animation:none}
.cleanup-total{position:absolute;left:0;right:0;top:206px;text-align:center;font-size:12.5px;color:var(--t3);opacity:0;pointer-events:none}
.flow[data-state=done] .cleanup-total{opacity:1;animation:swapIn .5s .6s var(--out) both}
.rm .cleanup-note,.rm .flow[data-state=results] .cleanup-note{animation:none}
`);

/* ------------------------------------------------------------- screen */
let flow = null, cats = null, cards = null, timers = [];

function chromeBytes() { const c = cats.find(x => x.id === 'chrome'); return c ? c.items.reduce((a, i) => a + i.size, 0) : 0; }
function groupCard(g) {
  const items = groupItems(cats, g.key), sel = sum(items), all = total(items);
  const gb = sel / GB;
  const c = { key: g.key, label: g.label, icon: g.icon, unit: '', review: () => openReview(g.key) };
  if (g.key === 'oldwin' && !sel) { c.text = S.fmt.bytes(all); c.sub = 'Not selected'; c.skip = true; c.doneText = S.fmt.bytes(all); return c; }
  c.skip = false;
  if (gb >= 1) { c.value = +gb.toFixed(2); if (Math.round(c.value * 100) % 10 === 0) c.value = +(c.value + .01).toFixed(2); c.unit = 'GB'; } else { c.value = Math.round(sel / MB); c.unit = 'MB'; }
  const nSel = items.filter(i => i.selected).length;
  c.sub = g.key === 'browser' && chromeOpen ? 'Chrome not included' : g.key === 'recycle' ? `${S.fmt.num(items.length)} items on C: and D:` : `${S.fmt.num(nSel)} of ${S.fmt.num(items.length)} items`;
  return c;
}
/* composition bar: what makes up each card */
const SEG = ['rgba(255,255,255,.95)', 'rgba(255,255,255,.7)', 'rgba(255,255,255,.5)', 'rgba(255,255,255,.34)', 'rgba(255,255,255,.22)'];
function parts(key) {
  const cs = cats.filter(c => c.group === key);
  let p = cs.length > 1 ? cs.map(c => [c.name, sum(c.items) || (key === 'oldwin' ? total(c.items) : 0)]) : cs[0].items.map(i => [i.name, i.selected || key === 'oldwin' ? i.size : 0]);
  p = p.filter(x => x[1] > 0).sort((a, b) => b[1] - a[1]);
  if (p.length > 5) { const rest = p.slice(4).reduce((a, x) => a + x[1], 0); p = p.slice(0, 4).concat([['Other', rest]]); }
  return p;
}
function paintBar(card, key) {
  let bar = card.querySelector('.cleanup-bar');
  if (!bar) { bar = S.h('<div class="cleanup-bar"><div class="cleanup-segs"></div><div class="cleanup-top"></div></div>'); card.insertBefore(bar, card.querySelector('.card-r')); }
  const p = parts(key), tot = p.reduce((a, x) => a + x[1], 0) || 1;
  bar.querySelector('.cleanup-segs').innerHTML = p.map((x, i) => `<i style="flex:${x[1] / tot};background:${SEG[i]}" title="${S.esc(x[0])}: ${S.fmt.bytes(x[1])}"></i>`).join('');
  bar.querySelector('.cleanup-top').innerHTML = p[0] ? `<b>${S.fmt.bytes(p[0][1])}</b> ${S.esc(p[0][0])}` : '';
}
function makeResults() {
  cards = GROUPS.map(groupCard);
  const tot = selBytes(cats);
  return { title: `${S.fmt.bytes(tot)} of junk found`, sub: 'Everything here is safe to remove. Open <b>Review details</b> to see each file.', total: S.fmt.bytes(tot), cards };
}
function refreshCards() {
  if (!flow || !flow.el.isConnected || flow.state !== 'results') return;
  const fresh = GROUPS.map(groupCard);
  fresh.forEach((f, i) => {
    Object.assign(cards[i], f); if (f.text == null) delete cards[i].text;
    const el = flow.el.querySelector(`.card[data-key="${f.key}"]`); if (!el) return;
    el.querySelector('.card-v').innerHTML = f.text != null ? `<span class="cv">${S.esc(f.text)}</span>` : `<span class="cv">${f.unit === 'GB' ? f.value.toFixed(2) : f.value}</span><small>${f.unit}</small>`;
    el.querySelector('.card-s').textContent = f.sub;
    el.classList.toggle('cleanup-off', !!f.skip);
    paintBar(el, f.key);
  });
  const tot = selBytes(cats);
  flow.el.querySelector('.fl-title').textContent = `${S.fmt.bytes(tot)} of junk found`;
  flow.setOrb('Clean', S.fmt.bytes(tot));
  S.setNavMeta('cleanup', S.fmt.bytes(tot));
  const note = flow.el.querySelector('.cleanup-note'); if (note && !chromeOpen) note.classList.add('gone');
}
function openReview(groupKey) {
  const first = cats.find(c => c.group === groupKey);
  S.data.cleanup.review(cats, {
    title: 'Cleanup details', initial: first && first.id,
    back: () => refreshCards(), onQuit: () => {},
    footer: { label: 'Clean', onRun: () => { refreshCards(); setTimeout(() => flow.run(), 60); } }
  });
}
function quitChrome() {
  S.data.cleanup.quitChrome(cats); S.sfx.sweep();
  refreshCards();
  S.ui.toast(`Chrome closed. ${S.fmt.bytes(chromeBytes())} of its cache is now included.`, { kind: 'ok' });
}

S.register('cleanup', {
  mount(root) {
    cats = build();
    flow = S.flow(root, {
      art: 'cleanup',
      title: 'Cleanup',
      chips: () => [['clock', `Last cleanup <b>${S.data.machine.lastCleanupDays ? S.data.machine.lastCleanupDays + ' days ago' : 'today'}</b>`], ['disk', `C: <b>${S.machine.freeText('C:')}</b>`], ['trash', `Recycle Bin <b>${S.fmt.bytes(S.data.machine.recycleBin)}</b>`]],
      sub: 'Clear temp files, caches and update leftovers. Nothing you made is touched.',
      scan: { ms: 4200, ticker, steps: ['System junk', 'Windows Update leftovers', 'Recycle Bin', 'Browser caches', 'App caches', 'Old Windows install'] },
      scanningTitle: 'Looking for junk…',
      results: makeResults,
      runLabel: 'Clean', runningTitle: 'Cleaning…', runningLabel: '0%',
      run: { perCardMs: 820, ticker },
      onResults: () => {
        S.setNavMeta('cleanup', S.fmt.bytes(selBytes(cats)));
        flow.el.querySelectorAll('.card[data-key="oldwin"]').forEach(c => c.classList.add('cleanup-off'));
        GROUPS.forEach(g => { const el = flow.el.querySelector(`.card[data-key="${g.key}"]`); if (el) paintBar(el, g.key); });
        const nt = flow.el.querySelector('.cleanup-note b + span'); if (nt) nt.textContent = `Chrome is open, so ${S.fmt.bytes(chromeBytes())} of its cache is skipped.`;
      },
      done: () => {
        const freed = selBytes(cats), n = cats.reduce((a, c) => a + c.items.filter(i => i.selected).length, 0);
        const gb = freed / GB;
        S.setNavMeta('cleanup', '');
        S.data.machine.lastCleanupDays = 0;
        return {
          sub: `Your PC has ${S.fmt.bytes(freed)} more free space. Caches rebuild on their own as you use your apps.`,
          stats: [{ value: gb >= 1 ? gb.toFixed(2) + ' GB' : Math.round(freed / MB) + ' MB', label: 'Freed' }, { value: S.fmt.num(n), label: 'Items removed' }, { value: S.fmt.bytes(S.machine.drive('C:').free + freed), label: 'Free on C:' }],
          disk: S.machine.disk(freed, 'C:'),
          historyTitle: 'Cleanup', changes: GROUPS.map(g => { const it = groupItems(cats, g.key).filter(i => i.selected); return it.length ? [g.label, `${it.length} items, ${S.fmt.bytes(sum(it))}`] : null; }).filter(Boolean)
        };
      },
      onDone: () => { cats = build(); }
    });
    flow.el.classList.add('cleanup-flow');
    const note = S.h(`<div class="cleanup-note"><span class="cleanup-ico">${S.artIcon('Chrome', null, 26)}</span><span><b>Browsers must be closed</b><span>Chrome is open, so its cache is skipped.</span></span><span class="cleanup-sep"></span></div>`);
    note.appendChild(S.ui.button('Quit Chrome', { kind: 'secondary', size: 's', icon: 'power', onClick: quitChrome }));
    flow.el.appendChild(note);
    if (!chromeOpen) note.classList.add('gone');
  },
  unmount() { timers.forEach(clearTimeout); timers = []; flow = null; }
});
})();
