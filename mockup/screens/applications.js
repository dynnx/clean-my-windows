/* Spruce prototype v2: Applications module (screens-b lane).
   Overview (S.flow scan -> cards) plus a pill toolbar of sub-tools:
   Uninstaller (with leftovers step), Updater (winget), Built-in apps, Install (catalogue + presets), Windows features.
   All data is demo data. Styles are prefixed "ap-". */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* ------------------------------------------------------------------ styles */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.ap-root{position:absolute;inset:0}
.ap-ov{position:absolute;inset:38px 0 0 0;transition:opacity .25s var(--ease)}
.ap-view{position:absolute;inset:0;display:none;flex-direction:column;padding:58px 22px 20px}
.ap-view.on{display:flex;animation:apIn .42s var(--out) both}
@keyframes apIn{from{opacity:0;transform:translateY(10px)}to{opacity:1;transform:none}}
.rm .ap-view.on{animation:none}
.ap-top{display:flex;align-items:center;gap:12px;height:36px;flex:none;margin-bottom:12px;padding:0 4px}
.ap-top > div{display:flex;align-items:baseline;gap:12px;min-width:0}
.ap-top .ap-ti{width:34px;height:34px;flex:none}
.ap-top .ap-ti svg{width:34px;height:34px}
.ap-top h2{font-family:var(--font-d);font-size:21px;font-weight:600;letter-spacing:-.015em;line-height:1.1;white-space:nowrap}
.ap-top p{font-size:12.5px;color:var(--t2);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0}
.ap-panel{position:relative;flex:1;min-height:0;display:flex;flex-direction:column;border-radius:16px;overflow:hidden;
  background:linear-gradient(180deg,rgba(255,255,255,.115),rgba(255,255,255,.05));
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.14),inset 0 1px 0 rgba(255,255,255,.18),0 24px 60px -26px rgba(0,0,0,.65);
  backdrop-filter:blur(28px) saturate(1.3);-webkit-backdrop-filter:blur(28px) saturate(1.3)}
.ap-ph{display:flex;align-items:center;gap:10px;height:50px;padding:0 12px 0 14px;flex:none;background:rgba(0,0,0,.08);box-shadow:inset 0 -1px 0 rgba(255,255,255,.08)}
.ap-ph .search{width:200px;height:30px}
.ap-ph .seg button{height:26px;font-size:12px;padding:0 12px;white-space:nowrap}
.ap-ph .seg-thumb{height:26px}
.ap-sum{font-size:12.5px;color:var(--t2);white-space:nowrap}
.ap-sum b{color:#fff;font-weight:600;font-variant-numeric:tabular-nums}
.ap-sp{flex:1}
.ap-cols{display:flex;align-items:center;gap:12px;height:28px;padding:0 22px 0 18px;flex:none;font-size:11px;font-weight:600;color:var(--t3);box-shadow:inset 0 -1px 0 rgba(255,255,255,.07)}
.ap-list{flex:1;min-height:0;overflow:auto;padding:4px 8px 8px;-webkit-mask-image:linear-gradient(180deg,#000 calc(100% - 28px),transparent);mask-image:linear-gradient(180deg,#000 calc(100% - 28px),transparent)}
.mtool.ap-bar{left:50%;right:auto;transform:translateX(-50%);white-space:nowrap}
.mtool.ap-bar button{white-space:nowrap;flex:none}
/* holiday: the string of lights hangs across the top of the content column, so the pill bar and the views sit below it */
.holiday .mtool.ap-bar{top:46px}
.holiday .ap-view{padding-top:90px}
.mtool.ap-bar{transition:top .4s var(--out)}
.ap-view{transition:padding-top .4s var(--out)}
.mtool.ap-bar button svg{flex:none}
.ap-list::-webkit-scrollbar{width:10px}
.ap-list::-webkit-scrollbar-thumb{background:rgba(255,255,255,.18);border-radius:10px;border:3px solid transparent;background-clip:content-box}
.ap-row{display:flex;align-items:center;gap:12px;min-height:48px;padding:5px 10px;border-radius:10px;transition:background .12s,opacity .3s}
.ap-row:hover{background:rgba(255,255,255,.06)}
.ap-row + .ap-row{box-shadow:inset 0 1px 0 rgba(255,255,255,.045)}
.ap-row:hover,.ap-row:hover + .ap-row{box-shadow:none}
.ap-ic{width:32px;height:32px;flex:none}
.ap-ic svg{width:32px;height:32px}
.ap-nm{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.ap-nm b{font-size:13px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;display:flex;align-items:center;gap:7px}
.ap-nm b .badge{height:17px;font-size:10.5px;padding:0 7px}
.ap-nm span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.ap-mono{font-family:var(--mono);font-size:10.5px}
.ap-chip{display:inline-flex;align-items:center;gap:5px;height:20px;padding:0 8px;border-radius:6px;font-size:11px;font-weight:500;color:var(--t2);white-space:nowrap;flex:none;
  background:rgba(0,0,0,.18);box-shadow:inset 0 0 0 1px rgba(255,255,255,.09)}
.ap-chip.ok{color:#A8F2C6}
.ap-chip.warn{color:#FFDD8A}
.ap-chip svg{width:12px;height:12px;fill:none;stroke:currentColor;stroke-width:1.9;stroke-linecap:round;stroke-linejoin:round}
.ap-c{flex:none;font-size:12.5px;color:var(--t2);font-variant-numeric:tabular-nums;white-space:nowrap}
.ap-c.r{text-align:right}
.ap-act{width:118px;flex:none;display:flex;justify-content:flex-end;align-items:center;gap:4px}
.ap-act .btn{height:26px;padding:0 12px;font-size:12px}
.ap-act .more{width:26px;height:26px;border-radius:7px;display:grid;place-items:center;color:var(--t2)}
.ap-act .more:hover{background:rgba(255,255,255,.1);color:#fff}
.ap-act .more svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round}
.ap-prog{width:118px;flex:none;display:flex;flex-direction:column;gap:4px;font-size:11px;white-space:nowrap;color:var(--t2);font-variant-numeric:tabular-nums}
.ap-prog .bar{height:4px;border-radius:2px;background:rgba(255,255,255,.13);overflow:hidden}
.ap-prog .bar i{display:block;height:100%;background:#fff;transform-origin:0 50%;transform:scaleX(0)}
.ap-prog.done{color:#A8F2C6;flex-direction:row;align-items:center;justify-content:flex-end;gap:5px;font-size:12px;font-weight:600}
.ap-prog.done svg{width:14px;height:14px;fill:none;stroke:currentColor;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.ap-ver{width:224px;flex:none;overflow:hidden;display:flex;align-items:center;gap:6px;font-size:12px;font-variant-numeric:tabular-nums;white-space:nowrap}
.ap-ver s{text-decoration:none;color:var(--t3);min-width:0;overflow:hidden;text-overflow:ellipsis}
.ap-ver svg{width:12px;height:12px;fill:none;stroke:var(--t3);stroke-width:2;stroke-linecap:round;stroke-linejoin:round;flex:none}
.ap-ver b{font-weight:600;color:#fff}
.ap-foot{display:flex;align-items:center;gap:12px;height:56px;padding:0 12px 0 16px;flex:none;background:rgba(0,0,0,.08);box-shadow:inset 0 1px 0 rgba(255,255,255,.08)}
.ap-foot .note{display:flex;align-items:center;gap:6px;font-size:11.5px;color:var(--t3)}
.ap-foot .note svg{width:14px;height:14px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.ap-row.gone > :not(.ap-act){opacity:.55}

/* inline review inside the uninstaller */
.ap-rvh{position:relative;flex:1;min-height:0}
.ap-rvh .rv{padding:0;animation:none}
.ap-rvh .rv-top{display:none}
.ap-rvh .rv-body{border-radius:16px}
.ap-rvh .rv-foot{height:60px;padding-top:10px}
.ap-rvh .rv-row .ri{width:32px;height:32px}
.ap-rvh .rv-row .ri svg{width:32px;height:32px}
.ap-rvh .rv-sumt span{display:none}

/* uninstall stages */
.ap-stage{position:absolute;inset:0;display:flex;flex-direction:column}
.ap-banner{display:flex;align-items:center;gap:12px;padding:10px 12px 10px 14px;margin-bottom:10px;border-radius:12px;flex:none;
  background:rgba(255,255,255,.1);box-shadow:inset 0 0 0 1px rgba(255,255,255,.12)}
.ap-banner .i{width:30px;height:30px;border-radius:50%;background:#fff;display:grid;place-items:center;flex:none}
.ap-banner .i svg{width:15px;height:15px;fill:none;stroke:var(--ink);stroke-width:2.4;stroke-linecap:round;stroke-linejoin:round}
.ap-banner .t{flex:1;font-size:13px;line-height:1.35}
.ap-banner .t b{font-weight:600}
.ap-banner .t span{display:block;font-size:11.5px;color:var(--t2)}
.ap-donecard{flex:1;display:flex;flex-direction:column;align-items:center;justify-content:center;text-align:center;gap:6px}
.ap-donecard .ck{width:96px;height:96px;margin-bottom:10px}
.ap-donecard .ck svg{width:100%;height:100%;overflow:visible}
.ap-donecard .ck .d{fill:rgba(255,255,255,.16);stroke:rgba(255,255,255,.4);stroke-width:1.2}
.ap-donecard .ck .t{fill:none;stroke:#fff;stroke-width:7;stroke-linecap:round;stroke-linejoin:round;stroke-dasharray:80;stroke-dashoffset:80;animation:apDraw .5s .15s var(--out) forwards}
@keyframes apDraw{to{stroke-dashoffset:0}}
.rm .ap-donecard .ck .t{animation:none;stroke-dashoffset:0}
.ap-donecard h3{font-family:var(--font-d);font-size:26px;font-weight:600;letter-spacing:-.02em}
.ap-donecard p{font-size:13.5px;color:var(--t2);max-width:460px;line-height:1.45}
.ap-donecard .acts{display:flex;gap:10px;margin-top:18px}

/* install catalogue */
.ap-cat{display:flex;flex:1;min-height:0}
.ap-cats{width:210px;flex:none;overflow:auto;padding:8px;background:rgba(0,0,0,.1);box-shadow:inset -1px 0 0 rgba(255,255,255,.08)}
.ap-catb{display:flex;align-items:center;gap:10px;width:100%;height:38px;padding:0 10px;border-radius:9px;font-size:13px;color:var(--t1);text-align:left;transition:background .15s}
.ap-catb:hover{background:rgba(255,255,255,.06)}
.ap-catb.on{background:rgba(255,255,255,.16);box-shadow:inset 0 1px 0 rgba(255,255,255,.12);font-weight:600}
.ap-catb svg{width:16px;height:16px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round;flex:none;opacity:.85}
.ap-catb span{flex:1}
.ap-catb em{font-style:normal;font-size:11.5px;color:var(--t3);font-variant-numeric:tabular-nums}
.ap-catb.on em{color:var(--t2)}
.ap-cath{font-size:11px;font-weight:600;color:var(--t3);padding:12px 10px 6px}
.ap-pre{display:flex;flex-direction:column;gap:6px;padding:0 2px}
.ap-donelist{display:flex;flex-wrap:wrap;justify-content:center;gap:8px;max-width:620px;margin:4px auto 20px}
.ap-donepill{display:inline-flex;align-items:center;gap:8px;height:34px;padding:0 12px 0 5px;border-radius:999px;background:rgba(255,255,255,.1);box-shadow:inset 0 0 0 1px rgba(255,255,255,.12);font-size:12.5px;animation:apPill .45s var(--spring2) both}
.ap-donepill:nth-child(2){animation-delay:.06s}.ap-donepill:nth-child(3){animation-delay:.12s}.ap-donepill:nth-child(4){animation-delay:.18s}.ap-donepill:nth-child(n+5){animation-delay:.24s}
@keyframes apPill{from{opacity:0;transform:translateY(8px) scale(.96)}to{opacity:1;transform:none}}
.rm .ap-donepill{animation:none}
.ap-donepill i{width:24px;height:24px;display:grid;place-items:center;flex:none}
.ap-donepill i svg{width:24px;height:24px}
.ap-donepill.lo i svg{width:16px;height:16px;fill:none;stroke:#fff;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.ap-donepill b{font-weight:600}
.ap-donepill em{font-style:normal;color:var(--t3);font-variant-numeric:tabular-nums}
.ap-preb{display:flex;align-items:center;gap:10px;padding:8px 10px;border-radius:10px;text-align:left;background:rgba(255,255,255,.06);box-shadow:inset 0 0 0 1px rgba(255,255,255,.08);transition:background .15s,transform .2s var(--spring)}
.ap-preb:hover{background:rgba(255,255,255,.11)}
.ap-preb:active{transform:scale(.97)}
.ap-preb .pi{width:28px;height:28px;border-radius:8px;display:grid;place-items:center;flex:none;background:linear-gradient(160deg,rgba(255,255,255,.34),rgba(255,255,255,.1));box-shadow:inset 0 1px 0 rgba(255,255,255,.3)}
.ap-preb .pi svg{width:15px;height:15px;fill:none;stroke:#fff;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.ap-preb b{display:block;font-size:12.5px;font-weight:600}
.ap-preb span{display:block;font-size:11px;color:var(--t3)}
.ap-catmain{flex:1;min-width:0;display:flex;flex-direction:column}

/* features */
.ap-frow{display:flex;align-items:center;gap:14px;min-height:58px;padding:7px 12px 7px 12px;border-radius:10px;transition:background .15s}
.ap-frow:hover{background:rgba(255,255,255,.06)}
.ap-frow + .ap-frow{box-shadow:inset 0 1px 0 rgba(255,255,255,.045)}
.ap-frow:hover,.ap-frow:hover + .ap-frow{box-shadow:none}
.ap-fi{width:34px;height:34px;border-radius:10px;flex:none;display:grid;place-items:center;background:linear-gradient(160deg,rgba(255,255,255,.34),rgba(255,255,255,.1));box-shadow:inset 0 1px 0 rgba(255,255,255,.32),0 4px 10px -5px rgba(0,0,0,.5)}
.ap-fi svg{width:18px;height:18px;fill:none;stroke:#fff;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.ap-fn{flex:1;min-width:0;display:flex;flex-direction:column;gap:2px}
.ap-fn .t{display:flex;align-items:center;gap:8px;font-size:13px;font-weight:600;white-space:nowrap}
.ap-fn .t .badge{height:18px;font-size:10.5px}
.ap-fn .d{font-size:11.5px;color:var(--t2);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.ap-fn .m{font-size:10.5px;color:var(--t3)}
.ap-fst{width:150px;flex:none;display:flex;justify-content:flex-end}
.ap-frow.pending{background:rgba(255,255,255,.07)}
.ap-pend{display:none;align-items:center;gap:12px;height:56px;padding:0 12px 0 16px;flex:none;background:rgba(255,206,102,.12);box-shadow:inset 0 1px 0 rgba(255,220,140,.25)}
.ap-pend.on{display:flex}
.ap-pend .w{width:28px;height:28px;border-radius:50%;display:grid;place-items:center;background:rgba(255,206,102,.25);flex:none}
.ap-pend .w svg{width:15px;height:15px;fill:none;stroke:#FFDD8A;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}
.ap-pend .tx{flex:1;font-size:12.5px;color:var(--t2)}
.ap-pend .tx b{color:#fff;font-weight:600}
`);
}

/* ------------------------------------------------------------------ data */
const DAY = 86400000, MB = 1048576, GB = 1073741824;
const ago = d => S.now().getTime() - d * DAY;
function hsh(s) { let h = 2166136261 >>> 0; for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619); } return h >>> 0; }

// name, publisher, version, size MB, last used (days, null = never), kind, data folder
const APPS_SRC = [
  ['Google Chrome', 'Google LLC', '131.0.6778.109', 612, 0, 'desktop', 'Google\\Chrome'],
  ['Mozilla Firefox', 'Mozilla', '133.0.3', 248, 21, 'desktop', 'Mozilla\\Firefox'],
  ['Visual Studio Code', 'Microsoft Corporation', '1.96.0', 412, 0, 'desktop', 'Code'],
  ['Visual Studio Community 2022', 'Microsoft Corporation', '17.12.3', 18840, 64, 'desktop', 'Microsoft\\VisualStudio'],
  ['Docker Desktop', 'Docker Inc.', '4.36.0', 3990, 1, 'desktop', 'Docker'],
  ['Steam', 'Valve Corporation', '2.10.91.91', 1230, 2, 'desktop', 'Steam'],
  ['Epic Games Launcher', 'Epic Games, Inc.', '17.2.0', 1610, 140, 'desktop', 'EpicGamesLauncher'],
  ['EA app', 'Electronic Arts', '13.380.0.5875', 1120, 95, 'desktop', 'Electronic Arts\\EA Desktop'],
  ['Ubisoft Connect', 'Ubisoft', '160.0.11180', 820, 230, 'desktop', 'Ubisoft Game Launcher'],
  ['Battle.net', 'Blizzard Entertainment', '2.39.0.15212', 690, 33, 'desktop', 'Battle.net'],
  ['Discord', 'Discord Inc.', '1.0.9173', 418, 0, 'desktop', 'discord'],
  ['Spotify', 'Spotify AB', '1.2.52.442', 362, 0, 'desktop', 'Spotify'],
  ['Zoom Workplace', 'Zoom Video Communications, Inc.', '6.3.0', 286, 12, 'desktop', 'Zoom'],
  ['Slack', 'Slack Technologies, LLC', '4.41.105', 512, 45, 'desktop', 'Slack'],
  ['Adobe Acrobat Reader', 'Adobe Inc.', '24.005.20320', 1130, 8, 'desktop', 'Adobe\\Acrobat'],
  ['Adobe Photoshop 2025', 'Adobe Inc.', '26.2.0', 4870, 3, 'desktop', 'Adobe\\Adobe Photoshop 2025'],
  ['Adobe Creative Cloud', 'Adobe Inc.', '6.4.0.361', 1420, 3, 'desktop', 'Adobe\\CreativeCloud'],
  ['Blender 4.3', 'Blender Foundation', '4.3.1', 1210, 180, 'desktop', 'Blender Foundation\\Blender'],
  ['OBS Studio', 'OBS Project', '30.2.3', 498, 26, 'desktop', 'obs-studio'],
  ['VLC media player', 'VideoLAN', '3.0.21', 164, 9, 'desktop', 'vlc'],
  ['7-Zip 24.08 (x64)', 'Igor Pavlov', '24.08', 6, 4, 'desktop', '7-Zip'],
  ['Notepad++ (64-bit x64)', 'Notepad++ Team', '8.7.4', 15, 1, 'desktop', 'Notepad++'],
  ['GIMP 2.10.38', 'The GIMP Team', '2.10.38', 412, 300, 'desktop', 'GIMP\\2.10'],
  ['Audacity 3.7', 'Muse Group', '3.7.1', 98, 410, 'desktop', 'audacity'],
  ['Logi Options+', 'Logitech', '1.84.641293', 610, 0, 'desktop', 'LogiOptionsPlus'],
  ['Razer Synapse 3', 'Razer Inc.', '3.9.1031.101114', 702, 0, 'desktop', 'Razer\\Synapse3'],
  ['Corsair iCUE 5 Software', 'Corsair Memory, Inc.', '5.21.81', 1940, 0, 'desktop', 'Corsair\\CORSAIR iCUE 5 Software'],
  ['NVIDIA App', 'NVIDIA Corporation', '11.0.1.163', 980, 6, 'desktop', 'NVIDIA Corporation\\NVIDIA App'],
  ['MSI Afterburner 4.6.6', 'MSI Co., LTD', '4.6.6', 92, 120, 'desktop', 'MSI Afterburner'],
  ['HWiNFO64', 'Martin Malik, REALiX', '8.14', 22, 55, 'desktop', 'HWiNFO64'],
  ['CPUID CPU-Z 2.13', 'CPUID, Inc.', '2.13', 8, 380, 'desktop', 'CPUID\\CPU-Z'],
  ['WinRAR 7.01 (64-bit)', 'win.rar GmbH', '7.01.0', 9, 520, 'desktop', 'WinRAR'],
  ['Dropbox', 'Dropbox, Inc.', '213.4.6075', 520, 1, 'desktop', 'Dropbox'],
  ['Bitwarden', 'Bitwarden Inc.', '2024.12.0', 410, 0, 'desktop', 'Bitwarden'],
  ['PowerToys (Preview) x64', 'Microsoft Corporation', '0.87.0', 288, 0, 'desktop', 'Microsoft\\PowerToys'],
  ['Python 3.12.8 (64-bit)', 'Python Software Foundation', '3.12.8150.0', 112, 6, 'desktop', 'Programs\\Python\\Python312'],
  ['Node.js', 'OpenJS Foundation', '22.12.0', 96, 1, 'desktop', 'npm-cache'],
  ['Git', 'The Git Development Community', '2.47.1', 334, 0, 'desktop', 'Git'],
  ['Oracle VirtualBox 7.1.4', 'Oracle and/or its affiliates', '7.1.4', 412, 700, 'desktop', 'VirtualBox'],
  ['Java 8 Update 431 (64-bit)', 'Oracle Corporation', '8.0.4310.11', 220, 900, 'desktop', 'Oracle\\Java'],
  ['Microsoft Office Home 2024', 'Microsoft Corporation', '16.0.18227.20162', 3480, 2, 'desktop', 'Microsoft\\Office'],
  ['Wallpaper Engine', 'Wallpaper Engine Team', '2.5.28', 610, 0, 'desktop', 'Wallpaper Engine'],
  ['McAfee WebAdvisor', 'McAfee, LLC', '4.1.1.865', 68, null, 'desktop', 'McAfee\\WebAdvisor'],
  ['HP Smart', 'HP Inc.', '151.3.1092.0', 214, 600, 'store', 'AD2F1837.HPPrinterControl_v10z8vjag6ke6'],
  ['Candy Crush Saga', 'King', '1.2880.1.0', 322, null, 'store', 'king.com.CandyCrushSaga_kgqvnymyfvs32'],
  ['TikTok', 'TikTok Pte. Ltd.', '1.0.33.0', 184, null, 'store', 'BytedancePte.Ltd.TikTok_6yccndn6064se'],
  ['WhatsApp', 'WhatsApp Inc.', '2.2446.4.0', 412, 0, 'store', '5319275A.WhatsAppDesktop_cv1g1gvanyjgm'],
  ['Netflix', 'Netflix, Inc.', '6.99.840.0', 122, 17, 'store', '4DF9E0F8.Netflix_mcm4njqhnhss8'],
  ['Instagram', 'Instagram', '384.0.0.0', 152, null, 'store', 'Facebook.InstagramBeta_8xx8rvfyw5nnt'],
  ['Microsoft Teams', 'Microsoft Corporation', '24295.605.3225.8804', 560, 0, 'store', 'MSTeams_8wekyb3d8bbwe'],
  ['Disney+', 'Disney', '1.80.0.0', 96, 260, 'store', 'Disney.37853FC22B2CE_6rarf9sa4v8jt']
];

// leftovers from apps removed before Clean My Windows was installed (overview card)
const OLD = [['Avast Free Antivirus', 'AVAST Software', 'AVAST Software\\Avast'], ['CCleaner', 'Piriform Software', 'Piriform\\CCleaner'], ['Skype', 'Skype Technologies', 'Microsoft\\Skype for Desktop'],
  ['iTunes', 'Apple Inc.', 'Apple Computer\\iTunes'], ['uTorrent', 'BitTorrent Inc.', 'uTorrent'], ['Origin', 'Electronic Arts', 'Origin']];

// winget upgrades: name, id, from, to, source, size MB
const UPD_SRC = [
  ['Google Chrome', 'Google.Chrome', '131.0.6778.86', '131.0.6778.109', 'winget', 112],
  ['Mozilla Firefox', 'Mozilla.Firefox', '133.0', '133.0.3', 'winget', 64],
  ['Visual Studio Code', 'Microsoft.VisualStudioCode', '1.95.3', '1.96.0', 'winget', 98],
  ['Docker Desktop', 'Docker.DockerDesktop', '4.35.1', '4.36.0', 'winget', 524],
  ['Discord', 'Discord.Discord', '1.0.9171', '1.0.9173', 'winget', 92],
  ['Zoom Workplace', 'Zoom.Zoom', '6.2.11.52409', '6.3.0.52884', 'winget', 88],
  ['PowerToys', 'Microsoft.PowerToys', '0.86.0', '0.87.0', 'winget', 251],
  ['OBS Studio', 'OBSProject.OBSStudio', '30.2.3', '31.0.0', 'winget', 146],
  ['Git', 'Git.Git', '2.47.0', '2.47.1', 'winget', 66],
  ['Python 3.12', 'Python.Python.3.12', '3.12.7', '3.12.8', 'winget', 27],
  ['Node.js LTS', 'OpenJS.NodeJS.LTS', '22.11.0', '22.12.0', 'winget', 30],
  ['Notepad++', 'Notepad++.Notepad++', '8.7.1', '8.7.4', 'winget', 5],
  ['7-Zip', '7zip.7zip', '24.07', '24.08', 'winget', 1.6],
  ['VLC media player', 'VideoLAN.VLC', '3.0.20', '3.0.21', 'winget', 42],
  ['Bitwarden', 'Bitwarden.Bitwarden', '2024.11.1', '2024.12.0', 'winget', 102],
  ['NVIDIA App', 'Nvidia.App', '11.0.1.163', '11.0.2.312', 'winget', 152],
  ['WhatsApp', '9NKSQGP7F2NH', '2.2446.4.0', '2.2448.2.0', 'msstore', 140],
  ['Microsoft Teams', 'XP8BT8DW290MPQ', '24295.605.3225', '24326.2202.3297', 'msstore', 184]
];

// built-in Store apps (vukilis msAppxDebloat.json, MIT): package, friendly name, size MB, installed, you use it
const BUILTIN_SRC = [
  ['Clipchamp.Clipchamp', 'Clipchamp', 168, 0], ['Microsoft.BingNews', 'Microsoft News', 42, 0], ['Microsoft.BingSearch', 'Bing Search', 12, 1],
  ['Microsoft.BingWeather', 'Weather', 38, 1], ['Microsoft.Copilot', 'Copilot', 76, 1], ['Microsoft.GamingApp', 'Xbox', 182, 1],
  ['Microsoft.GetHelp', 'Get Help', 24, 0], ['Microsoft.MicrosoftOfficeHub', 'Microsoft 365 (Office)', 54, 1], ['Microsoft.MicrosoftSolitaireCollection', 'Solitaire & Casual Games', 128, 1],
  ['Microsoft.MicrosoftStickyNotes', 'Sticky Notes', 46, 1], ['Microsoft.OutlookForWindows', 'Outlook (new)', 210, 1], ['Microsoft.Paint', 'Paint', 38, 1, 1],
  ['Microsoft.PowerAutomateDesktop', 'Power Automate', 64, 1], ['Microsoft.ScreenSketch', 'Snipping Tool', 52, 1, 1], ['Microsoft.Todos', 'Microsoft To Do', 58, 1],
  ['Microsoft.Windows.Photos', 'Photos', 312, 1, 1], ['Microsoft.WindowsAlarms', 'Clock', 22, 1], ['Microsoft.WindowsCalculator', 'Calculator', 18, 1, 1],
  ['Microsoft.WindowsCamera', 'Camera', 30, 1], ['Microsoft.WindowsFeedbackHub', 'Feedback Hub', 66, 1], ['Microsoft.WindowsNotepad', 'Notepad', 14, 1, 1],
  ['Microsoft.WindowsSoundRecorder', 'Sound Recorder', 20, 1], ['Microsoft.WindowsTerminal', 'Terminal', 48, 1, 1], ['Microsoft.Xbox.TCUI', 'Xbox TCUI', 6, 1],
  ['Microsoft.XboxGamingOverlay', 'Game Bar', 94, 1], ['Microsoft.XboxIdentityProvider', 'Xbox Identity Provider', 4, 1], ['Microsoft.XboxSpeechToTextOverlay', 'Xbox Speech to Text Overlay', 3, 1],
  ['Microsoft.YourPhone', 'Phone Link', 140, 1], ['Microsoft.ZuneMusic', 'Media Player', 72, 1, 1], ['MicrosoftCorporationII.QuickAssist', 'Quick Assist', 18, 1],
  ['MicrosoftWindows.Client.WebExperience', 'Widgets', 160, 1], ['MicrosoftWindows.CrossDevice', 'Cross Device Experience Host', 36, 1]
];

// install catalogue: key (vukilis suffix), name, winget id, category, description, size MB, installed
const CAT_SRC = [
  ['Firefox', 'Mozilla Firefox', 'Mozilla.Firefox', 'browsers', 'Fast, private browser from Mozilla', 68, 1],
  ['Chrome', 'Google Chrome', 'Google.Chrome', 'browsers', 'Google’s browser', 118, 1],
  ['Brave', 'Brave', 'Brave.Brave', 'browsers', 'Chromium browser that blocks ads and trackers', 132],
  ['Vivaldi', 'Vivaldi', 'Vivaldi.Vivaldi', 'browsers', 'Highly configurable Chromium browser', 124],
  ['Thorium', 'Thorium', 'Alex313031.Thorium', 'browsers', 'Chromium fork tuned for speed', 140],
  ['Librewolf', 'LibreWolf', 'LibreWolf.LibreWolf', 'browsers', 'Firefox fork with privacy defaults', 82],
  ['Discord', 'Discord', 'Discord.Discord', 'chat', 'Voice, video and text chat', 96, 1],
  ['Slack', 'Slack', 'SlackTechnologies.Slack', 'chat', 'Team messaging', 118, 1],
  ['Teams', 'Microsoft Teams', 'Microsoft.Teams', 'chat', 'Chat and meetings for work and school', 184, 1],
  ['Zoom', 'Zoom Workplace', 'Zoom.Zoom', 'chat', 'Video meetings', 88, 1],
  ['Signal', 'Signal', 'OpenWhisperSystems.Signal', 'chat', 'End-to-end encrypted messenger', 140],
  ['Telegram', 'Telegram Desktop', 'Telegram.TelegramDesktop', 'chat', 'Cloud-based messenger', 48],
  ['Thunderbird', 'Thunderbird', 'Mozilla.Thunderbird', 'chat', 'Email, calendar and contacts', 72],
  ['Git', 'Git', 'Git.Git', 'dev', 'Distributed version control', 66, 1],
  ['Githubdesktop', 'GitHub Desktop', 'GitHub.GitHubDesktop', 'dev', 'Git with a friendly interface', 142],
  ['Code', 'Visual Studio Code', 'Microsoft.VisualStudioCode', 'dev', 'Code editor', 98, 1],
  ['Visualstudio2022', 'Visual Studio 2022 Community', 'Microsoft.VisualStudio.2022.Community', 'dev', 'Full IDE for .NET and C++', 3100, 1],
  ['Nodemanager', 'NVM for Windows', 'CoreyButler.NVMforWindows', 'dev', 'Switch between Node.js versions', 6],
  ['Python3', 'Python 3.13', 'Python.Python.3.13', 'dev', 'Python interpreter and pip', 28],
  ['Postman', 'Postman', 'Postman.Postman', 'dev', 'API client and test runner', 168],
  ['Ruby', 'Ruby 3.3 (RubyInstaller)', 'RubyInstallerTeam.Ruby.3.3', 'dev', 'Ruby language with DevKit', 132],
  ['Powershell', 'PowerShell 7', 'Microsoft.PowerShell', 'dev', 'Cross-platform shell', 104],
  ['Terminal', 'Windows Terminal', 'Microsoft.WindowsTerminal', 'dev', 'Tabs for PowerShell, cmd and WSL', 48, 1],
  ['Ohmyposh', 'Oh My Posh', 'JanDeDobbeleer.OhMyPosh', 'dev', 'Prompt themes for any shell', 22],
  ['Docker', 'Docker Desktop', 'Docker.DockerDesktop', 'dev', 'Containers on Windows with WSL 2', 524, 1],
  ['Drawio', 'draw.io', 'JGraph.Draw', 'dev', 'Diagrams and flowcharts', 112],
  ['OVirtualBox', 'Oracle VirtualBox', 'Oracle.VirtualBox', 'dev', 'Virtual machines', 118, 1],
  ['Java8', 'Eclipse Temurin 8 JRE', 'EclipseAdoptium.Temurin.8.JRE', 'runtime', 'Java 8 runtime', 42],
  ['vc2015_64', 'Visual C++ 2015-2022 (x64)', 'Microsoft.VCRedist.2015+.x64', 'runtime', 'Runtime many games and apps need', 25, 1],
  ['vc2015_32', 'Visual C++ 2015-2022 (x86)', 'Microsoft.VCRedist.2015+.x86', 'runtime', '32-bit runtime for older apps', 14, 1],
  ['Dotnet6', '.NET Desktop Runtime 6', 'Microsoft.DotNet.DesktopRuntime.6', 'runtime', 'Out of support, some apps still need it', 55],
  ['Dotnet7', '.NET Desktop Runtime 7', 'Microsoft.DotNet.DesktopRuntime.7', 'runtime', 'Out of support, some apps still need it', 56],
  ['Dotnet8', '.NET Desktop Runtime 8', 'Microsoft.DotNet.DesktopRuntime.8', 'runtime', 'Long-term support release', 58, 1],
  ['Dotnet9', '.NET Desktop Runtime 9', 'Microsoft.DotNet.DesktopRuntime.9', 'runtime', 'Standard support release', 60],
  ['Dotnet10', '.NET Desktop Runtime 10', 'Microsoft.DotNet.DesktopRuntime.10', 'runtime', 'Long-term support release', 62],
  ['Spotify', 'Spotify', 'Spotify.Spotify', 'media', 'Music and podcasts', 92, 1],
  ['Vlc', 'VLC media player', 'VideoLAN.VLC', 'media', 'Plays almost any video or audio file', 42, 1],
  ['Klite', 'K-Lite Codec Pack Standard', 'CodecGuide.K-LiteCodecPack.Standard', 'media', 'Codecs and Media Player Classic', 58],
  ['Obs', 'OBS Studio', 'OBSProject.OBSStudio', 'media', 'Recording and live streaming', 146, 1],
  ['Imageglass', 'ImageGlass', 'DuongDieuPhap.ImageGlass', 'media', 'Lightweight image viewer', 34],
  ['Greenshot', 'Greenshot', 'Greenshot.Greenshot', 'media', 'Screenshots with quick annotations', 4],
  ['Audacity', 'Audacity', 'Audacity.Audacity', 'media', 'Audio editor and recorder', 38, 1],
  ['Gimp', 'GIMP', 'GIMP.GIMP', 'media', 'Image editor', 312, 1],
  ['Handbrake', 'HandBrake', 'HandBrake.HandBrake', 'media', 'Video converter', 24],
  ['Blender', 'Blender', 'BlenderFoundation.Blender', 'media', '3D modelling and rendering', 340, 1],
  ['Steam', 'Steam', 'Valve.Steam', 'games', 'Valve’s game store and launcher', 4, 1],
  ['Epicgames', 'Epic Games Launcher', 'EpicGames.EpicGamesLauncher', 'games', 'Epic Games Store', 182, 1],
  ['Eaapp', 'EA app', 'ElectronicArts.EADesktop', 'games', 'Electronic Arts launcher', 196, 1],
  ['Ubisoft', 'Ubisoft Connect', 'Ubisoft.Connect', 'games', 'Ubisoft launcher', 138, 1],
  ['Gog', 'GOG GALAXY', 'GOG.Galaxy', 'games', 'Library for every store', 210],
  ['Playnite', 'Playnite', 'Playnite.Playnite', 'games', 'Open-source game library manager', 48],
  ['Msiafterburner', 'MSI Afterburner', 'Guru3D.Afterburner', 'games', 'GPU overclocking and on-screen stats', 52, 1],
  ['7zip', '7-Zip', '7zip.7zip', 'util', 'Archive manager', 2, 1],
  ['Winrar', 'WinRAR', 'RARLab.WinRAR', 'util', 'Archive manager with RAR support', 4, 1],
  ['Notepadplus', 'Notepad++', 'Notepad++.Notepad++', 'util', 'Text and code editor', 5, 1],
  ['Sumatra', 'SumatraPDF', 'SumatraPDF.SumatraPDF', 'util', 'Small, fast PDF reader', 9],
  ['Everything', 'Everything', 'voidtools.Everything', 'util', 'Finds any file by name instantly', 2],
  ['Powertoys', 'PowerToys', 'Microsoft.PowerToys', 'util', 'FancyZones, PowerRename and more', 251, 1],
  ['Sharex', 'ShareX', 'ShareX.ShareX', 'util', 'Screen capture and recording', 18],
  ['Cpuz', 'CPU-Z', 'CPUID.CPU-Z', 'util', 'Processor, memory and board details', 3, 1],
  ['Hwinfo', 'HWiNFO', 'REALiX.HWiNFO', 'util', 'Sensors and hardware report', 12, 1],
  ['ClasicMixer', 'Classic Volume Mixer', 'popeen.ClassicVolumeMixer', 'util', 'The Windows 10 per-app volume mixer', 1],
  ['Jdownloader', 'JDownloader 2', 'AppWork.JDownloader', 'util', 'Download manager', 96],
  ['Qbittorrent', 'qBittorrent', 'qBittorrent.qBittorrent', 'util', 'Open-source BitTorrent client', 36],
  ['Ttaskbar', 'TranslucentTB', 'CharlesMilette.TranslucentTB', 'util', 'Clear or blurred taskbar', 6],
  ['Bitwarden', 'Bitwarden', 'Bitwarden.Bitwarden', 'util', 'Password manager', 102, 1],
  ['Keepassxc', 'KeePassXC', 'KeePassXCTeam.KeePassXC', 'util', 'Offline password manager', 44],
  ['Libreoffice', 'LibreOffice', 'TheDocumentFoundation.LibreOffice', 'util', 'Office suite', 350],
  ['Obsidian', 'Obsidian', 'Obsidian.Obsidian', 'util', 'Notes in plain Markdown files', 118]
];
// vukilis appPreset.json (MIT)
const PRESETS = {
  lite: ['Git', 'Java8', 'Ohmyposh', 'Code', 'Powershell', 'vc2015_64', 'vc2015_32', 'Terminal', 'Thorium', 'Discord', 'Steam', 'Greenshot', 'Imageglass', 'Klite', 'Spotify', 'Vlc', 'Notepadplus', 'Sumatra', '7zip', 'Cpuz', 'ClasicMixer', 'Hwinfo', 'Jdownloader', 'Msiafterburner', 'Qbittorrent', 'Ttaskbar'],
  dev: ['Git', 'Githubdesktop', 'Nodemanager', 'Java8', 'Ohmyposh', 'Python3', 'Postman', 'Ruby', 'Visualstudio2022', 'Code', 'Dotnet6', 'Dotnet7', 'Dotnet8', 'Dotnet9', 'Dotnet10', 'Powershell', 'vc2015_64', 'vc2015_32', 'Terminal', 'Thorium', 'Discord', 'Slack', 'Teams', 'Zoom', 'Steam', 'Greenshot', 'Imageglass', 'Klite', 'Spotify', 'Vlc', 'Notepadplus', '7zip', 'Cpuz', 'ClasicMixer', 'Drawio', 'Hwinfo', 'Jdownloader', 'Msiafterburner', 'OVirtualBox', 'Qbittorrent', 'Ttaskbar', 'Winrar', 'Sumatra'],
  gaming: ['Dotnet6', 'Dotnet7', 'Dotnet8', 'Dotnet9', 'Dotnet10', 'Git', 'vc2015_64', 'vc2015_32', 'Thorium', 'Discord', 'Eaapp', 'Epicgames', 'Steam', 'Ubisoft', 'Greenshot', 'Imageglass', 'Obs', 'Spotify', 'Vlc', 'Notepadplus', 'Sumatra', '7zip', 'Cpuz', 'ClasicMixer', 'Hwinfo', 'Msiafterburner', 'Qbittorrent']
};
const CATS = [['all', 'All apps', 'applications'], ['browsers', 'Browsers', 'globe'], ['chat', 'Communication', 'M4.5 5.5h15v10h-9l-4 3.5v-3.5h-2z'], ['dev', 'Development', 'code'],
  ['runtime', 'Runtimes', 'cpu'], ['media', 'Media', 'video'], ['games', 'Gaming', 'game'], ['util', 'Utilities', 'sliders']];

// Windows optional features (vukilis feature.json + Windows optional features)
const FEAT_SRC = [
  ['wsl', 'Windows Subsystem for Linux', 'Microsoft-Windows-Subsystem-Linux', 'Run Linux tools and distributions such as Ubuntu next to Windows.', 'code', 0, 'About 1 GB with a distribution'],
  ['vmp', 'Virtual Machine Platform', 'VirtualMachinePlatform', 'Needed by WSL 2 and Android apps. Uses hardware virtualization.', 'cpu', 0, '18 MB'],
  ['sandbox', 'Windows Sandbox', 'Containers-DisposableClientVM', 'A throwaway desktop for running untrusted files. Everything is deleted when you close it.', 'shield', 0, '120 MB, Pro or higher'],
  ['hyperv', 'Hyper-V', 'Microsoft-Hyper-V-All', 'Create and run virtual machines with Microsoft’s hypervisor.', 'smart', 0, '410 MB, Pro or higher'],
  ['hvp', 'Windows Hypervisor Platform', 'HypervisorPlatform', 'Lets VirtualBox, VMware and emulators run alongside Hyper-V.', 'sliders', 0, '6 MB'],
  ['net35', '.NET Framework 3.5 (includes 2.0 and 3.0)', 'NetFx3', 'Older apps and games built on .NET 2.0 to 3.5 need this. Downloaded from Windows Update.', 'archive', 0, '230 MB download'],
  ['net48', '.NET Framework 4.8 Advanced Services', 'NetFx4-AdvSrvs', 'Extra .NET 4.8 services such as WCF activation.', 'archive', 1, '12 MB'],
  ['legacy', 'Legacy components (DirectPlay)', 'LegacyComponents, DirectPlay', 'Lets games from the early 2000s start and play online.', 'game', 0, '4 MB'],
  ['wmp', 'Media features (Windows Media Player Legacy)', 'MediaPlayback, WindowsMediaPlayer', 'The classic Windows Media Player and its codecs.', 'music', 1, '64 MB'],
  ['nfs', 'Services for NFS (client)', 'ServicesForNFS-ClientOnly, ClientForNFS-Infrastructure', 'Mount NFS shares from Linux servers and NAS drives.', 'folder', 0, '3 MB'],
  ['telnet', 'Telnet Client', 'TelnetClient', 'Connect to routers and old network gear over Telnet.', 'net', 0, '1 MB'],
  ['pdf', 'Microsoft Print to PDF', 'Printing-PrintToPDFServices-Features', 'Print from any app straight to a PDF file.', 'file', 1, '2 MB'],
  ['containers', 'Containers', 'Containers', 'Windows containers for Docker in Windows mode.', 'archive', 0, '28 MB, Pro or higher'],
  ['ps2', 'Windows PowerShell 2.0', 'MicrosoftWindowsPowerShellV2Root', 'Old engine kept for compatibility. Microsoft is removing it.', 'code', 1, '8 MB', 'moderate', 'Deprecated'],
  ['smb1', 'SMB 1.0/CIFS file sharing', 'SMB1Protocol', 'Only for very old NAS drives. Insecure and exploited by WannaCry.', 'warn', 0, '2 MB', 'expert', 'Expert']
];

/* ------------------------------------------------------------------ helpers */
const el = h => S.h(h);
let timers = [], gen = 0;
const later = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
function animate(ms, onStep, onDone) {
  const t0 = performance.now(), g = gen;
  const step = now => { if (g !== gen) return; const k = Math.min(1, (now - t0) / ms); onStep(k); if (k < 1) requestAnimationFrame(step); else if (onDone) onDone(); };
  requestAnimationFrame(step);
}
const mb = n => S.fmt.bytes(n * MB);
const plural = (n, w, p) => n + ' ' + (n === 1 ? w : (p || w + 's'));

function leftoversFor(a, removedName) {
  const h = hsh(a.name), f = a.folder || a.name, pubKey = String(a.pub || '').split(/[ ,]/)[0];
  const sz = (k, lo, hi) => Math.round((lo + ((h >>> k) % 1000) / 1000 * (hi - lo)) * MB);
  const app = removedName || a.name;
  const store = a.kind === 'store';
  const out = { appdata: [], reg: [], links: [], tasks: [] };
  const mk = (cat, path, size, kind) => out[cat].push({ id: 'lo' + hsh(path + app), name: path, detail: app + ' · ' + kind, size, selected: true, icon: cat === 'reg' ? 'M4.5 6.5h15v11h-15z M4.5 10.5h15 M9 6.5v11' : cat === 'links' ? 'share' : cat === 'tasks' ? 'clock' : 'folder' });
  if (store) {
    mk('appdata', '%LOCALAPPDATA%\\Packages\\' + f + '\\LocalState', sz(1, 20, 260), 'app data');
    mk('appdata', '%LOCALAPPDATA%\\Packages\\' + f + '\\LocalCache', sz(3, 4, 90), 'cache');
    mk('reg', 'HKCU\\Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\AppModel\\Repository\\Packages\\' + f, 6144, 'registry key');
  } else {
    mk('appdata', '%APPDATA%\\' + f, sz(1, 8, 420), 'settings and data');
    mk('appdata', '%LOCALAPPDATA%\\' + f, sz(4, 2, 260), 'cache');
    if (h % 3 === 0) mk('appdata', 'C:\\ProgramData\\' + f, sz(7, 1, 120), 'shared data');
    if (h % 2 === 0) mk('appdata', '%LOCALAPPDATA%\\Temp\\' + f.split('\\').pop() + '-updater', sz(9, 1, 60), 'update files');
    mk('reg', 'HKCU\\Software\\' + (pubKey ? pubKey + '\\' : '') + f.split('\\').pop(), 4096 + (h % 9) * 1024, 'registry key');
    mk('reg', 'HKLM\\SOFTWARE\\WOW6432Node\\' + (pubKey ? pubKey + '\\' : '') + f.split('\\').pop(), 2048 + (h % 5) * 512, 'registry key');
    mk('reg', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\' + f.split('\\').pop(), 1536, 'uninstall entry');
    mk('links', '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\' + app + '.lnk', 2311, 'Start menu shortcut');
    if (h % 2) mk('links', 'C:\\Users\\Public\\Desktop\\' + app + '.lnk', 1984, 'desktop shortcut');
    if (h % 4 === 1) mk('tasks', 'Task Scheduler\\' + app + ' Update Task', 3072, 'scheduled task');
    if (h % 5 === 2) mk('tasks', 'Service: ' + f.split('\\').pop().replace(/\s/g, '') + 'Svc', 0, 'service (stopped)');
  }
  return out;
}
function leftoverCats(list) {
  const all = { appdata: [], reg: [], links: [], tasks: [] };
  list.forEach(a => { const lo = leftoversFor(a, a.lname); Object.keys(all).forEach(k => all[k].push(...lo[k])); });
  return [
    { id: 'appdata', name: 'AppData folders', icon: 'folder', note: 'Settings, caches and update files', items: all.appdata },
    { id: 'reg', name: 'Registry keys', icon: 'M4.5 6.5h15v11h-15z M4.5 10.5h15 M9 6.5v11', note: 'Keys the uninstaller left behind', items: all.reg },
    { id: 'links', name: 'Shortcuts', icon: 'share', note: 'Start menu and desktop shortcuts that point nowhere', items: all.links },
    { id: 'tasks', name: 'Services and tasks', icon: 'clock', note: 'Updaters that would keep trying to run', items: all.tasks }
  ].filter(c => c.items.length);
}
const sumSize = cats => cats.reduce((a, c) => a + c.items.reduce((x, i) => x + (typeof i.size === 'number' ? i.size : 0), 0), 0);
function dedupeReview(rv) {
  const orig = rv.getSelected.bind(rv);
  rv.getSelected = () => { const seen = new Set(); return orig().filter(i => !seen.has(i.id) && seen.add(i.id)); };
  rv.update();
  return rv;
}

/* ------------------------------------------------------------------ screen */
let state = null;

function mount(root) {
  style();
  const st = state = {
    apps: APPS_SRC.map((r, i) => ({ id: 'ap' + i, name: r[0], pub: r[1], ver: r[2], size: r[3] * MB, used: r[4], kind: r[5], folder: r[6] })),
    upd: UPD_SRC.map((r, i) => ({ id: 'up' + i, name: r[0], wid: r[1], from: r[2], to: r[3], src: r[4], size: r[5], st: 'idle' })),
    bi: BUILTIN_SRC.map((r, i) => ({ id: 'bi' + i, pkg: r[0], name: r[1], size: r[2], inst: !!r[3], used: !!r[4], sel: false, busy: false })),
    cat: CAT_SRC.map(r => ({ key: r[0], name: r[1], wid: r[2], cat: r[3], desc: r[4], size: r[5], inst: !!r[6], sel: false, st: 'idle' })),
    feat: FEAT_SRC.map(r => ({ id: r[0], name: r[1], fname: r[2], desc: r[3], icon: r[4], on: !!r[5], cur: !!r[5], size: r[6], risk: r[7], riskLabel: r[8], restart: false })),
    old: OLD.map((r, i) => ({ id: 'old' + i, name: r[0], pub: r[1], folder: r[2], kind: 'desktop', lname: r[0] })),
    oldDone: false,
    views: {}, cur: 'overview'
  };

  const wrap = el('<div class="ap-root"></div>');
  root.appendChild(wrap);
  const ov = el('<div class="ap-ov"></div>');
  wrap.appendChild(ov);

  const TOOLS = [
    { id: 'overview', label: 'Overview', icon: 'applications' },
    { id: 'uninstaller', label: 'Uninstaller', icon: 'trash' },
    { id: 'updater', label: 'Updater', icon: 'download' },
    { id: 'builtin', label: 'Built-in apps', icon: 'M12 3l8 4.5v9L12 21l-8-4.5v-9z M4 7.5l8 4.5 8-4.5 M12 12v9' },
    { id: 'install', label: 'Install', icon: 'plus' },
    { id: 'features', label: 'Features', icon: 'gear' }
  ];
  const bar = S.toolbar(wrap, TOOLS.map(t => Object.assign({}, t, { active: t.id === 'overview', onClick: id => show(id) })));
  if (bar && bar.el) bar.el.classList.add('ap-bar'); else { const mt = wrap.querySelector('.mtool'); if (mt) mt.classList.add('ap-bar'); }

  function show(id) {
    st.cur = id; bar.set(id);
    ov.style.display = id === 'overview' ? '' : 'none';
    Object.keys(st.views).forEach(k => st.views[k].classList.toggle('on', k === id));
    if (id !== 'overview' && !st.views[id]) {
      const v = el('<div class="ap-view on"></div>');
      wrap.insertBefore(v, bar);
      st.views[id] = v;
      ({ uninstaller: buildUninstaller, updater: buildUpdater, builtin: buildBuiltin, install: buildInstall, features: buildFeatures })[id](v);
    } else if (st.views[id] && st.views[id]._refresh) st.views[id]._refresh();
  }
  st.show = show;

  /* ---------- overview flow ---------- */
  const TICK = () => {
    const a = st.apps[(Math.random() * st.apps.length) | 0];
    const r = Math.random();
    if (r < .35) return 'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\' + a.name;
    if (r < .55) return 'C:\\Program Files\\' + a.folder;
    if (r < .7) return '%APPDATA%\\' + a.folder;
    if (r < .85) return 'winget upgrade --source winget  ' + st.upd[(Math.random() * st.upd.length) | 0].wid;
    return 'Get-AppxPackage ' + st.bi[(Math.random() * st.bi.length) | 0].pkg;
  };
  const oldCats = () => leftoverCats(st.old);
  const flow = S.flow(ov, {
    art: 'applications',
    title: 'Applications',
    chips: () => [['applications', `<b>${st.apps.length}</b> apps installed`], ['download', `<b>${st.upd.filter(u => u.st !== 'done').length}</b> updates waiting`], ['clock', `<b>${st.apps.filter(a => a.used == null || a.used >= 90).length}</b> not opened in 3 months`]],
    sub: 'Remove apps completely, keep them up to date, and take out the extras Windows added.',
    scanningTitle: 'Looking at your apps…',
    scan: { ms: 3800, ticker: TICK, steps: ['Installed programs', 'Store apps', 'winget sources', 'Leftover files', 'Shortcuts'] },
    results: () => {
      const pend = st.upd.filter(u => u.st !== 'done');
      const unused = st.apps.filter(a => a.used == null || a.used >= 90);
      const loSize = st.oldDone ? 0 : sumSize(oldCats());
      const biInst = st.bi.filter(b => b.inst), biUnused = biInst.filter(b => !b.used);
      return {
        title: `${pend.length} updates and ${S.fmt.bytes(loSize)} of leftovers`,
        sub: `<b>${st.apps.length}</b> apps installed, <b>${unused.length}</b> not opened in 3 months.`,
        total: pend.length + ' updates',
        cards: [
          { key: 'un', label: 'Uninstaller', icon: 'trash', value: st.apps.length, unit: 'apps', sub: `${unused.length} unused · ${S.fmt.bytes(unused.reduce((x, a) => x + a.size, 0))}`, skip: true, review: () => show('uninstaller') },
          { key: 'up', label: 'Updates', icon: 'download', value: pend.length, unit: 'apps', sub: mb(pend.reduce((x, u) => x + u.size, 0)) + ' to download from winget and the Store', review: () => show('updater') },
          { key: 'lo', label: 'Leftovers', icon: 'folder', value: +(loSize / GB).toFixed(2), unit: 'GB', sub: `From ${plural(st.old.length, 'app')} removed earlier`, review: () => openOld() },
          { key: 'bi', label: 'Built-in apps', icon: 'applications', value: biInst.length, unit: 'installed', sub: `${biUnused.length} you have never opened`, skip: true, review: () => show('builtin') }
        ]
      };
    },
    runLabel: 'Run',
    runningTitle: 'Updating and tidying…',
    run: { perCardMs: 1400, ticker: () => { const u = st.upd[(Math.random() * st.upd.length) | 0]; return Math.random() < .6 ? `winget upgrade --id ${u.wid} --silent  (${u.from} → ${u.to})` : '%APPDATA%\\' + st.old[(Math.random() * st.old.length) | 0].folder; } },
    done: () => {
      const n = st.upd.filter(u => u.st !== 'done').length, lo = st.oldDone ? 0 : sumSize(oldCats());
      st.upd.forEach(u => { u.st = 'done'; }); st.oldDone = true;
      if (st.views.updater && st.views.updater._refresh) st.views.updater._refresh();
      S.setNavMeta('applications', '');
      return {
        title: S.state.holiday ? 'Merry and up to date!' : 'All up to date',
        sub: 'Every app has its latest version and the old leftovers are gone.',
        stats: [{ value: String(n), label: 'Apps updated' }, { value: S.fmt.bytes(lo), label: 'Leftovers removed' }, { value: String(st.apps.length), label: 'Apps checked' }],
        historyTitle: 'Applications',
        changes: st.upd.map(u => ['Updated ' + u.name, u.from + ' → ' + u.to]).concat(st.old.map(o => ['Removed leftovers of ' + o.name, '%APPDATA%\\' + o.folder]))
      };
    },
    onResults: () => S.setNavMeta('applications', st.upd.filter(u => u.st !== 'done').length + ' updates')
  });
  function openOld() {
    S.ui.review({
      title: 'Leftovers from removed apps', back: () => {}, columns: ['size'],
      categories: oldCats(), footer: { label: 'Remove', onRun: () => flow.run() }
    });
  }

  /* ---------- tool view scaffold ---------- */
  function scaffold(v, title, sub, icon) {
    const top = el(`<div class="ap-top"><span class="ap-ti"></span><div><h2></h2><p></p></div></div>`);
    top.querySelector('.ap-ti').innerHTML = `<span style="width:34px;height:34px;border-radius:10px;display:grid;place-items:center;background:linear-gradient(160deg,rgba(255,255,255,.95),rgba(225,236,250,.9));box-shadow:0 4px 12px -4px rgba(0,0,0,.45)">${S.icon(icon).replace('<svg', '<svg style="width:19px;height:19px;fill:none;stroke:var(--ink);stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round"')}</span>`;
    top.querySelector('h2').textContent = title; top.querySelector('p').textContent = sub;
    v.appendChild(top);
    const panel = el('<div class="ap-panel"></div>'); v.appendChild(panel);
    later(() => panel.isConnected && S.snowcap && S.snowcap(panel, 'flat'), 600);
    return { top, panel, setSub: s => { top.querySelector('p').textContent = s; } };
  }

  /* ---------- Uninstaller ---------- */
  function buildUninstaller(v) {
    const sc = scaffold(v, 'Uninstaller', '', 'trash');
    sc.panel.style.background = 'none'; sc.panel.style.boxShadow = 'none'; sc.panel.style.backdropFilter = 'none'; sc.panel.style.webkitBackdropFilter = 'none'; sc.panel.style.overflow = 'visible';
    let rv = null;
    const subText = () => `${st.apps.length} apps · ${S.fmt.bytes(st.apps.reduce((a, x) => a + x.size, 0))} on disk · Leftovers are shown after removal`;
    function items(filter) {
      return st.apps.filter(filter).map(a => {
        a.item = a.item || { id: a.id, name: a.name, size: a.size, icon: S.artIcon(a.name), selected: false, app: a };
        a.item.detail = `${a.ver} · ${a.pub}${a.kind === 'store' ? ' · Microsoft Store' : ''}`;
        a.item.date = a.used == null ? 'Never' : (a.used < 1 ? 'Today' : ago(a.used));
        a.item.badge = a.used == null ? { text: 'Never opened', kind: 'moderate' } : (a.used >= 90 ? { text: 'Unused', kind: 'moderate' } : null);
        if (!a.item.badge) delete a.item.badge;
        return a.item;
      });
    }
    const cats = () => [
      { id: 'all', name: 'All applications', icon: 'applications', items: items(() => true) },
      { id: 'unused', name: 'Unused', icon: 'clock', note: 'Not opened in 3 months', items: items(a => a.used == null || a.used >= 90) },
      { id: 'large', name: 'Large', icon: 'disk', note: 'Over 1 GB on disk', items: items(a => a.size >= GB) },
      { id: 'store', name: 'Store apps', icon: 'download', note: 'Installed from the Microsoft Store', items: items(a => a.kind === 'store') },
      { id: 'desktop', name: 'Desktop apps', icon: 'smart', note: 'Classic Win32 programs', items: items(a => a.kind === 'desktop') }
    ];
    function showList() {
      sc.setSub(subText());
      sc.panel.innerHTML = '';
      const host = el('<div class="ap-rvh"></div>'); sc.panel.appendChild(host);
      rv = S.ui.review({
        inline: true, title: 'Uninstaller', columns: ['size', 'date'],
        sort: [{ value: 'size', label: 'Size' }, { value: 'name', label: 'Name' }, { value: 'date', label: 'Last used' }],
        categories: cats(), footer: { label: 'Uninstall', onRun: sel => confirmUn(sel) }
      });
      host.appendChild(rv.el);
      const dc = rv.el.querySelector('.rv-cols .rcol.date'); if (dc) dc.textContent = 'Last used';
      dedupeReview(rv);
    }
    function confirmUn(sel) {
      const apps = sel.map(i => i.app);
      const body = el(`<div><p style="font-size:13px;line-height:1.5;color:rgba(255,255,255,.82)">Each app's own uninstaller runs first. Clean My Windows then looks for the files, registry keys and shortcuts it leaves behind and shows them to you before anything else is removed.</p>
        <div style="margin-top:12px;display:grid;gap:6px;max-height:190px;overflow:auto"></div></div>`);
      const lst = body.lastElementChild;
      apps.forEach(a => { const r = el(`<div style="display:flex;align-items:center;gap:10px;font-size:12.5px"><span style="width:24px;height:24px">${S.artIcon(a.name, null, 24)}</span><span style="flex:1"></span><span style="color:rgba(255,255,255,.6);font-variant-numeric:tabular-nums">${S.fmt.bytes(a.size)}</span></div>`); r.children[1].textContent = a.name; lst.appendChild(r); });
      S.ui.sheet({ title: `Uninstall ${plural(apps.length, 'app')}?`, body, width: 440, actions: [{ label: 'Cancel' }, { label: 'Uninstall', kind: 'primary', onClick: () => runUn(apps) }] });
    }
    function runUn(apps) {
      S.sfx.sweep();
      sc.panel.innerHTML = '';
      const stage = el(`<div class="ap-stage"><div class="ap-panel" style="flex:1"><div class="ap-ph"><span class="ap-sum"></span><span class="ap-sp"></span><span class="ap-foot" style="background:none;box-shadow:none;height:auto;padding:0"><span class="note">${S.icon('undo')}A restore point was made at ${S.now().toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}</span></span></div><div class="ap-list"></div></div></div>`);
      sc.panel.appendChild(stage);
      const sum = stage.querySelector('.ap-sum'), list = stage.querySelector('.ap-list');
      const rows = apps.map(a => {
        const r = el(`<div class="ap-row"><span class="ap-ic">${S.artIcon(a.name)}</span><div class="ap-nm"><b></b><span></span></div><span class="ap-c r" style="width:80px">${S.fmt.bytes(a.size)}</span><div class="ap-prog" style="width:170px"><span class="l">Waiting</span><span class="bar"><i></i></span></div></div>`);
        r.querySelector('b').textContent = a.name;
        r.querySelector('.ap-nm span').textContent = a.kind === 'store' ? `Remove-AppxPackage ${a.folder}` : `"C:\\Program Files\\${a.folder}\\uninstall.exe" /S`;
        list.appendChild(r); return r;
      });
      let i = 0, done = 0;
      sum.innerHTML = `Uninstalling <b>${plural(apps.length, 'app')}</b>…`;
      const next = () => {
        if (i >= apps.length || !stage.isConnected) return;
        const k = i++, r = rows[k], pr = r.querySelector('.ap-prog'), bar = pr.querySelector('.bar i'), l = pr.querySelector('.l');
        const ms = S.state.reduceMotion ? 300 : 900 + Math.min(1400, apps[k].size / GB * 200);
        animate(ms, p => { bar.style.transform = `scaleX(${p})`; l.textContent = p < .7 ? 'Running uninstaller ' + Math.round(p * 100) + '%' : 'Checking for leftovers'; },
          () => { pr.className = 'ap-prog done'; pr.innerHTML = S.icon('check') + 'Removed'; S.sfx.tick(1.6); done++; sum.innerHTML = `Uninstalled <b>${done}</b> of ${apps.length}`; if (done === apps.length) later(() => leftovers(apps), 500); else next(); });
      };
      next();
    }
    function leftovers(apps) {
      const freed = apps.reduce((a, x) => a + x.size, 0);
      st.apps = st.apps.filter(a => !apps.includes(a));
      const lc = leftoverCats(apps);
      sc.setSub(subText());
      sc.panel.innerHTML = '';
      const stage = el(`<div class="ap-stage"><div class="ap-banner"><span class="i">${S.icon('check')}</span><div class="t"><b>${plural(apps.length, 'app')} uninstalled, ${S.fmt.bytes(freed)} freed.</b><span>Their uninstallers left ${S.fmt.bytes(sumSize(lc))} behind in ${plural(lc.reduce((a, c) => a + c.items.length, 0), 'place')}. Review and remove it below.</span></div></div><div class="ap-rvh"></div></div>`);
      sc.panel.appendChild(stage);
      stage.querySelector('.ap-banner').appendChild(S.ui.button('Keep leftovers', { kind: 'ghost', size: 's', onClick: () => finish(apps, freed, 0) }));
      const lrv = S.ui.review({ inline: true, title: 'Leftovers', columns: ['size'], categories: lc, footer: { label: 'Remove leftovers', onRun: sel => {
        S.sfx.sweep();
        const btn = stage.querySelector('.rv-run'); btn.disabled = true; btn.querySelector('span').textContent = 'Removing…';
        later(() => finish(apps, freed, sel.reduce((a, x) => a + (x.size || 0), 0), sel.length), S.state.reduceMotion ? 200 : 1100);
      } } });
      stage.querySelector('.ap-rvh').appendChild(lrv.el);
      S.sfx.found();
    }
    function finish(apps, freed, lo, nLo) {
      sc.panel.innerHTML = '';
      const d = el(`<div class="ap-stage"><div class="ap-panel" style="flex:1"><div class="ap-donecard"><div class="ck"><svg viewBox="0 0 96 96"><circle class="d" cx="48" cy="48" r="44"/><path class="t" d="M30 49l12 12 25-27"/></svg></div>
        <h3></h3><p></p><div class="ap-donelist"></div><div class="acts"></div></div></div></div>`);
      const dl = d.querySelector('.ap-donelist');
      apps.forEach(a => { const r = el(`<span class="ap-donepill"><i>${S.artIcon(a.name)}</i><b></b><em>${S.fmt.bytes(a.size)}</em></span>`); r.querySelector('b').textContent = a.name; dl.appendChild(r); });
      if (lo) dl.appendChild(el(`<span class="ap-donepill lo"><i>${S.icon('folder')}</i><b>Leftovers</b><em>${S.fmt.bytes(lo)}</em></span>`));
      d.querySelector('h3').textContent = S.state.holiday ? 'Merry and tidy!' : 'Removed completely';
      d.querySelector('p').textContent = `${apps.map(a => a.name).join(', ')}. ${S.fmt.bytes(freed + lo)} freed in total${nLo ? `, including ${plural(nLo, 'leftover')}` : ''}.`;
      d.querySelector('.acts').append(
        S.ui.button('Undo history', { kind: 'ghost', icon: 'undo', onClick: () => S.openSettings && S.openSettings('undo') }),
        S.ui.button('Back to apps', { kind: 'primary', onClick: () => { S.sfx.tock(); showList(); } }));
      sc.panel.appendChild(d);
      S.sfx.done(); if (S.state.holiday) S.confetti();
      if (S.recordRun) S.recordRun({ module: 'applications', title: 'Uninstaller', stats: [{ value: apps.length, label: 'Apps removed' }, { value: S.fmt.bytes(freed + lo), label: 'Freed' }], changes: apps.map(a => ['Uninstalled ' + a.name, a.ver]) });
    }
    showList();
  }

  /* ---------- Updater ---------- */
  function buildUpdater(v) {
    const sc = scaffold(v, 'Updater', '', 'download');
    const ph = el('<div class="ap-ph"></div>'), cols = el(`<div class="ap-cols"><span style="width:32px"></span><span style="flex:1">App</span><span style="width:224px">Version</span><span style="width:76px">Source</span><span style="width:70px;text-align:right">Size</span><span style="width:118px;text-align:right">&nbsp;</span></div>`);
    const list = el('<div class="ap-list"></div>'), foot = el(`<div class="ap-foot"><span class="note">${S.icon('info')}Updates install silently with winget. Apps that are open are closed first and reopened after.</span></div>`);
    sc.panel.append(ph, cols, list, foot);
    let q = '', src = 'all';
    const sum = el('<span class="ap-sum"></span>');
    const seg = S.ui.segmented([{ value: 'all', label: 'All' }, { value: 'winget', label: 'winget' }, { value: 'msstore', label: 'Microsoft Store' }], src, x => { src = x; render(); });
    const search = S.ui.search('Search updates', x => { q = x.trim().toLowerCase(); render(); });
    const all = S.ui.button('Update all', { kind: 'primary', size: 's', icon: 'download', onClick: () => updateMany(st.upd.filter(u => u.st === 'idle')) });
    ph.append(sum, el('<span class="ap-sp"></span>'), seg, search, all);
    const rowEls = new Map();
    function paintSum() {
      const pend = st.upd.filter(u => u.st !== 'done');
      sum.innerHTML = pend.length ? `<b>${pend.length}</b> updates · <b>${mb(pend.reduce((a, u) => a + u.size, 0))}</b>` : '<b>Everything is up to date</b>';
      all.disabled = !st.upd.some(u => u.st === 'idle');
      sc.setSub(`Checked just now · winget 1.9.25200 · ${st.upd.filter(u => u.st === 'done').length} updated today`);
    }
    function render() {
      list.innerHTML = ''; rowEls.clear();
      const rows = st.upd.filter(u => (src === 'all' || u.src === src) && (!q || (u.name + ' ' + u.wid).toLowerCase().includes(q)));
      rows.forEach(u => {
        const r = el(`<div class="ap-row"><span class="ap-ic">${S.artIcon(u.name)}</span><div class="ap-nm"><b></b><span class="ap-mono"></span></div>
          <span class="ap-ver"><s></s>${S.icon('M5 12h13 M13 7l5 5-5 5')}<b></b></span>
          <span style="width:76px;flex:none"><span class="ap-chip">${u.src === 'msstore' ? 'Store' : 'winget'}</span></span>
          <span class="ap-c r" style="width:70px">${mb(u.size)}</span><div class="ap-act"></div></div>`);
        r.querySelector('.ap-nm b').textContent = u.name; r.querySelector('.ap-nm span').textContent = u.wid;
        r.querySelector('.ap-ver s').textContent = u.from; r.querySelector('.ap-ver b').textContent = u.to;
        list.appendChild(r); rowEls.set(u.id, r); paintRow(u);
      });
      if (!rows.length) list.appendChild(el(`<div class="rv-none">${q ? 'Nothing matches “' + S.esc(q) + '”.' : 'No updates from this source.'}</div>`));
      paintSum();
    }
    function paintRow(u) {
      const r = rowEls.get(u.id); if (!r) return;
      let a = r.querySelector('.ap-act, .ap-prog');
      if (u.st === 'idle') {
        const n = el('<div class="ap-act"></div>');
        n.appendChild(S.ui.button('Update', { kind: 'secondary', size: 's', onClick: () => updateMany([u]) }));
        const more = el(`<button type="button" class="more" aria-label="More">${S.icon('more')}</button>`);
        more.addEventListener('click', () => S.ui.menu(more, [{ header: u.name + ' ' + u.to }, { label: 'Skip this version', icon: 'ban', onClick: () => { st.upd = st.upd.filter(x => x !== u); render(); S.ui.toast(`${u.name} ${u.to} skipped. You will see the next version.`, { kind: 'info' }); } }, { label: 'Ignore updates for this app', icon: 'eye', onClick: () => { st.upd = st.upd.filter(x => x !== u); render(); S.ui.toast(`Updates for ${u.name} are ignored. Change this in Settings.`, { kind: 'info' }); } }], { align: 'end' }));
        n.appendChild(more); a.replaceWith(n);
      } else if (u.st === 'done') {
        const n = el(`<div class="ap-prog done">${S.icon('check')}Updated</div>`); a.replaceWith(n);
      } else if (!a.classList.contains('ap-prog') || a.classList.contains('done')) {
        const n = el('<div class="ap-prog"><span class="l">Queued</span><span class="bar"><i></i></span></div>'); a.replaceWith(n);
      }
    }
    let active = 0; const queue = [];
    function updateMany(list) {
      list.forEach(u => { if (u.st === 'idle') { u.st = 'queued'; queue.push(u); paintRow(u); } });
      if (list.length) S.sfx.sweep();
      paintSum(); pump();
    }
    function pump() {
      while (active < 2 && queue.length) {
        const u = queue.shift(); active++; u.st = 'downloading';
        const ms = S.state.reduceMotion ? 500 : 1100 + Math.min(2600, u.size * 6);
        animate(ms, k => {
          const r = rowEls.get(u.id); if (!r) return; const pr = r.querySelector('.ap-prog'); if (!pr) return;
          pr.querySelector('.bar i').style.transform = `scaleX(${k})`;
          pr.querySelector('.l').textContent = k < .65 ? `${(u.size * k / .65).toFixed(u.size < 10 ? 1 : 0)} of ${u.size} MB` : 'Installing…';
        }, () => {
          u.st = 'done'; active--; paintRow(u); S.sfx.tick(1.6); paintSum();
          { const left = st.upd.filter(x => x.st !== 'done').length; if (left) S.setNavMeta('applications', left + (left === 1 ? ' update' : ' updates')); }
          if (!st.upd.some(x => x.st !== 'done')) { S.sfx.done(); S.ui.toast('All apps are up to date.', { kind: 'ok' }); S.setNavMeta('applications', ''); }
          pump();
        });
      }
    }
    v._refresh = render;
    render();
  }

  /* ---------- Built-in apps ---------- */
  function buildBuiltin(v) {
    const sc = scaffold(v, 'Built-in apps', 'The apps Windows installs for you. Remove the ones you never use; each can be reinstalled.', 'applications');
    const ph = el('<div class="ap-ph"></div>'), list = el('<div class="ap-list"></div>');
    const foot = el(`<div class="ap-foot"><span class="ap-sum"></span><span class="ap-sp"></span><span class="note">${S.icon('info')}Microsoft Store and App Installer are never offered for removal</span></div>`);
    sc.panel.append(ph, el(`<div class="ap-cols"><span style="width:20px"></span><span style="width:32px"></span><span style="flex:1">App</span><span style="width:76px;text-align:right">Size</span><span style="width:96px">Status</span><span style="width:118px"></span></div>`), list, foot);
    let q = '', filt = 'all';
    const sa = S.ui.check(false, x => { vis().filter(b => !b.busy).forEach(b => b.sel = x); render(); }, { label: 'Select all' });
    const seg = S.ui.segmented([{ value: 'all', label: 'All 32' }, { value: 'inst', label: 'Installed' }, { value: 'rem', label: 'Removed' }], filt, x => { filt = x; render(); });
    const search = S.ui.search('Search apps', x => { q = x.trim().toLowerCase(); render(); });
    ph.append(sa, el('<span class="ap-sum" style="margin-left:2px">Select all</span>'), el('<span class="ap-sp"></span>'), seg, search);
    const remSel = S.ui.button('Remove selected', { kind: 'primary', size: 's', icon: 'trash', onClick: () => { const s = st.bi.filter(b => b.sel && b.inst); if (s.length) confirmRemove(s); } });
    const reSel = S.ui.button('Reinstall selected', { kind: 'secondary', size: 's', icon: 'refresh', onClick: () => st.bi.filter(b => b.sel && !b.inst).forEach(b => act(b)) });
    foot.append(reSel, remSel);
    const vis = () => st.bi.filter(b => (filt === 'all' || (filt === 'inst' ? b.inst : !b.inst)) && (!q || (b.name + ' ' + b.pkg).toLowerCase().includes(q)));
    function render() {
      list.innerHTML = '';
      const rows = vis();
      rows.forEach(b => {
        const r = el(`<div class="ap-row${b.inst ? '' : ' gone'}"><span class="ap-ic">${S.artIcon(b.name)}</span><div class="ap-nm"><b><span></span></b><span class="ap-mono"></span></div>
          <span class="ap-c r" style="width:76px">${mb(b.size)}</span><span style="width:96px;flex:none"><span class="ap-chip ${b.inst ? 'ok' : ''}">${b.inst ? 'Installed' : 'Removed'}</span></span><div class="ap-act"></div></div>`);
        r.querySelector('.ap-nm b span').textContent = b.name; r.querySelector('.ap-nm > span').textContent = b.pkg;
        if (b.used && b.inst) r.querySelector('.ap-nm b').appendChild(S.ui.badge('You use this', 'moderate'));
        if (b.pkg === 'Microsoft.XboxIdentityProvider' && b.inst) r.querySelector('.ap-nm b').appendChild(S.ui.badge('Some games need it', 'info'));
        const ck = S.ui.check(b.sel, x => { b.sel = x; paint(); }, { label: 'Select ' + b.name });
        r.prepend(ck);
        r.addEventListener('click', e => { if (!e.target.closest('button')) ck.click(); });
        const a = r.querySelector('.ap-act');
        if (b.busy) { a.replaceWith(el(`<div class="ap-prog"><span class="l">${b.inst ? 'Removing…' : 'Reinstalling…'}</span><span class="bar"><i></i></span></div>`)); }
        else a.appendChild(S.ui.button(b.inst ? 'Remove' : 'Reinstall', { kind: b.inst ? 'secondary' : 'ghost', size: 's', icon: b.inst ? null : 'refresh', onClick: () => b.inst ? confirmRemove([b]) : act(b) }));
        b.row = r; list.appendChild(r);
      });
      if (!rows.length) list.appendChild(el(`<div class="rv-none">${q ? 'Nothing matches “' + S.esc(q) + '”.' : 'Nothing here.'}</div>`));
      paint();
    }
    function paint() {
      const r = vis(), s = r.filter(b => b.sel).length;
      sa.set(r.length > 0 && s === r.length, s > 0 && s < r.length);
      const inst = st.bi.filter(b => b.inst);
      const sel = st.bi.filter(b => b.sel);
      foot.querySelector('.ap-sum').innerHTML = sel.length ? `<b>${sel.length}</b> selected · <b>${mb(sel.filter(b => b.inst).reduce((a, b) => a + b.size, 0))}</b>` : `<b>${inst.length}</b> of 32 installed · <b>${mb(inst.reduce((a, b) => a + b.size, 0))}</b>`;
      remSel.disabled = !sel.some(b => b.inst); reSel.disabled = !sel.some(b => !b.inst);
    }
    function confirmRemove(arr) {
      const used = arr.filter(b => b.used);
      if (!used.length) { arr.forEach(b => act(b)); return; }
      const body = el(`<p style="font-size:13px;line-height:1.5;color:rgba(255,255,255,.82)"></p>`);
      body.textContent = `${used.map(b => b.name).join(', ')} ${used.length === 1 ? 'is an app' : 'are apps'} you have opened recently. You can reinstall ${used.length === 1 ? 'it' : 'them'} here or from the Microsoft Store at any time.`;
      S.ui.sheet({ title: `Remove ${plural(arr.length, 'app')}?`, body, width: 420, actions: [{ label: 'Cancel' }, { label: 'Remove', kind: 'primary', onClick: () => arr.forEach(b => act(b)) }] });
    }
    function act(b) {
      if (b.busy) return; b.busy = true; b.sel = false; render(); S.sfx.select();
      const ms = S.state.reduceMotion ? 300 : (b.inst ? 700 : 1500) + Math.random() * 500;
      animate(ms, k => { const pr = b.row && b.row.querySelector('.ap-prog .bar i'); if (pr) pr.style.transform = `scaleX(${k})`; }, () => {
        b.busy = false; b.inst = !b.inst; render(); S.sfx.tick(1.6);
        S.ui.toast(b.inst ? `${b.name} reinstalled from the Microsoft Store.` : `${b.name} removed. ${mb(b.size)} freed.`, { kind: 'ok', ms: 2600 });
      });
    }
    render();
  }

  /* ---------- Install ---------- */
  function buildInstall(v) {
    const sc = scaffold(v, 'Install', 'Pick apps and Clean My Windows installs them with winget, newest versions, no toolbars.', 'plus');
    const body = el('<div class="ap-cat"><div class="ap-cats"></div><div class="ap-catmain"></div></div>');
    sc.panel.appendChild(body);
    const catsEl = body.querySelector('.ap-cats'), main = body.querySelector('.ap-catmain');
    const ph = el('<div class="ap-ph"></div>'), list = el('<div class="ap-list"></div>');
    const foot = el(`<div class="ap-foot"><span class="ap-sum"></span><span class="ap-sp"></span><span class="note">${S.icon('shield')}Packages come from the official winget source</span></div>`);
    main.append(ph, list, foot);
    let cat = 'all', q = '';
    const title = el('<span class="ap-sum"></span>');
    const search = S.ui.search('Search ' + st.cat.length + ' apps', x => { q = x.trim().toLowerCase(); render(); });
    const clear = S.ui.button('Clear', { kind: 'ghost', size: 's', onClick: () => { st.cat.forEach(c => c.sel = false); render(); } });
    ph.append(title, el('<span class="ap-sp"></span>'), clear, search);
    const inst = S.ui.button('Install selected', { kind: 'primary', size: 's', icon: 'download', onClick: () => install() });
    foot.appendChild(inst);
    function renderCats() {
      catsEl.innerHTML = '';
      CATS.forEach(([id, name, icon]) => {
        const n = id === 'all' ? st.cat.length : st.cat.filter(c => c.cat === id).length;
        const b = el(`<button type="button" class="ap-catb${cat === id ? ' on' : ''}">${S.icon(icon)}<span>${name}</span><em>${n}</em></button>`);
        b.addEventListener('click', () => { if (cat === id) return; cat = id; S.sfx.tock(); renderCats(); render(); list.scrollTop = 0; });
        catsEl.appendChild(b);
      });
      catsEl.appendChild(el('<div class="ap-cath">Presets</div>'));
      const pre = el('<div class="ap-pre"></div>'); catsEl.appendChild(pre);
      [['lite', 'Lite', 'basics', 'bulb'], ['dev', 'Developer', 'SDKs, tools', 'code'], ['gaming', 'Gaming', 'launchers', 'game']].forEach(([id, n, s, ic]) => {
        const b = el(`<button type="button" class="ap-preb"><span class="pi">${S.icon(ic)}</span><span><b>${n}</b><span>${PRESETS[id].length} apps · ${s}</span></span></button>`);
        b.addEventListener('click', () => {
          const keys = PRESETS[id], items = st.cat.filter(c => keys.includes(c.key));
          const add = items.filter(c => !c.inst && c.st === 'idle');
          add.forEach(c => c.sel = true); S.sfx.select(); render();
          S.ui.toast(`${n} preset: ${plural(add.length, 'app')} selected, ${items.length - add.length} already installed.`, { kind: 'info', ms: 3200 });
        });
        pre.appendChild(b);
      });
    }
    const vis = () => st.cat.filter(c => (cat === 'all' || c.cat === cat) && (!q || (c.name + ' ' + c.wid + ' ' + c.desc).toLowerCase().includes(q)));
    function render() {
      const name = CATS.find(c => c[0] === cat)[1];
      const rows = vis();
      title.innerHTML = `<b>${S.esc(name)}</b> · ${rows.length} apps`;
      list.innerHTML = '';
      rows.forEach(c => {
        const r = el(`<div class="ap-row"><span class="ap-ic">${S.artIcon(c.name)}</span><div class="ap-nm"><b></b><span></span></div><span class="ap-chip ap-mono" style="max-width:210px;overflow:hidden;text-overflow:ellipsis"></span><span class="ap-c r" style="width:66px">${mb(c.size)}</span><div class="ap-act" style="width:96px"></div></div>`);
        r.querySelector('.ap-nm b').textContent = c.name; r.querySelector('.ap-nm span').textContent = c.desc;
        r.querySelector('.ap-chip').textContent = c.wid; r.querySelector('.ap-chip').title = c.wid;
        const a = r.querySelector('.ap-act');
        if (c.inst || c.st === 'done') { a.appendChild(el(`<span class="ap-chip ok">${S.icon('check')}Installed</span>`)); r.prepend(el('<span style="width:20px;flex:none"></span>')); r.style.opacity = '.78'; }
        else if (c.st !== 'idle') { a.replaceWith(el(`<div class="ap-prog" style="width:96px"><span class="l">${c.st === 'queued' ? 'Queued' : 'Installing…'}</span><span class="bar"><i></i></span></div>`)); r.prepend(el('<span style="width:20px;flex:none"></span>')); }
        else {
          const ck = S.ui.check(c.sel, x => { c.sel = x; paint(); }, { label: 'Select ' + c.name });
          r.prepend(ck); r.addEventListener('click', e => { if (!e.target.closest('button')) ck.click(); });
        }
        c.row = r; list.appendChild(r);
      });
      if (!rows.length) list.appendChild(el(`<div class="rv-none">Nothing matches “${S.esc(q)}”.</div>`));
      paint();
    }
    function paint() {
      const s = st.cat.filter(c => c.sel && c.st === 'idle' && !c.inst);
      const busy = st.cat.filter(c => c.st === 'queued' || c.st === 'installing').length, done = st.cat.filter(c => c.st === 'done').length;
      foot.querySelector('.ap-sum').innerHTML = s.length ? `<b>${s.length}</b> selected · about <b>${mb(s.reduce((a, c) => a + c.size, 0))}</b> to download` : busy ? `Installing · <b>${busy}</b> left, <b>${done}</b> done` : done ? `<b>${done}</b> installed this session` : 'Tick apps or pick a preset';
      inst.disabled = !s.length;
    }
    let active = 0; const queue = [];
    function install() {
      const s = st.cat.filter(c => c.sel && c.st === 'idle' && !c.inst);
      s.forEach(c => { c.sel = false; c.st = 'queued'; queue.push(c); });
      S.sfx.sweep(); render(); pump();
    }
    function pump() {
      while (active < 2 && queue.length) {
        const c = queue.shift(); active++; c.st = 'installing';
        const lab = c.row && c.row.querySelector('.ap-prog .l'); if (lab) lab.textContent = 'Installing…';
        // keep the app being installed in view (scroll only the list, never the window)
        if (c.row && c.row.isConnected) { let sp = c.row.parentElement; while (sp && !(sp.scrollHeight > sp.clientHeight + 4 && /auto|scroll/.test(getComputedStyle(sp).overflowY))) sp = sp.parentElement;
          if (sp) { const r = c.row.getBoundingClientRect(), b = sp.getBoundingClientRect(); if (r.top < b.top || r.bottom > b.bottom) sp.scrollTo({ top: sp.scrollTop + r.top - b.top - b.height / 3, behavior: S.state.reduceMotion ? 'auto' : 'smooth' }); } }
        animate(S.state.reduceMotion ? 400 : 900 + Math.min(2400, c.size * 4), k => {
          const pr = c.row && c.row.querySelector('.ap-prog'); if (!pr) return;
          pr.querySelector('.bar i').style.transform = `scaleX(${k})`; pr.querySelector('.l').textContent = k < .6 ? 'Downloading ' + Math.round(k / .6 * 100) + '%' : 'Installing…';
        }, () => {
          c.st = 'done'; active--; S.sfx.tick(1.6); paint();
          if (c.row && c.row.isConnected) { const pr = c.row.querySelector('.ap-prog'); if (pr) pr.replaceWith(el(`<div class="ap-act" style="width:96px"><span class="ap-chip ok">${S.icon('check')}Installed</span></div>`)); }
          if (!queue.length && !active) { S.sfx.done(); S.ui.toast('Everything you picked is installed.', { kind: 'ok' }); }
          pump();
        });
      }
    }
    renderCats(); render();
  }

  /* ---------- Windows features ---------- */
  function buildFeatures(v) {
    const sc = scaffold(v, 'Windows features', 'Windows 11 Pro 24H2 (build 26100.2605) · Virtualization on in firmware (Intel VT-x)', 'sliders');
    const ph = el(`<div class="ap-ph"><span class="ap-sum"></span><span class="ap-sp"></span></div>`), list = el('<div class="ap-list"></div>');
    const pend = el(`<div class="ap-pend"><span class="w">${S.icon('refresh')}</span><span class="tx"></span></div>`);
    sc.panel.append(ph, list, pend);
    const search = S.ui.search('Search features', x => { q = x.trim().toLowerCase(); render(); });
    ph.appendChild(search);
    let q = '', applying = false;
    const discard = S.ui.button('Discard', { kind: 'ghost', size: 's', onClick: () => { st.feat.forEach(f => f.on = f.cur); render(); } });
    const apply = S.ui.button('Apply changes', { kind: 'primary', size: 's', onClick: () => doApply() });
    pend.append(discard, apply);
    function render() {
      list.innerHTML = '';
      const rows = st.feat.filter(f => !q || (f.name + ' ' + f.fname + ' ' + f.desc).toLowerCase().includes(q));
      rows.forEach(f => {
        const changed = f.on !== f.cur;
        const r = el(`<div class="ap-frow${changed ? ' pending' : ''}"><span class="ap-fi">${S.icon(f.icon)}</span><div class="ap-fn"><div class="t"><span></span></div><div class="d"></div><div class="m ap-mono"></div></div><div class="ap-fst"></div></div>`);
        r.querySelector('.t span').textContent = f.name;
        if (f.risk) r.querySelector('.t').appendChild(S.ui.badge(f.riskLabel, f.risk));
        r.querySelector('.d').textContent = f.desc; r.querySelector('.d').title = f.desc;
        r.querySelector('.m').textContent = f.fname + '  ·  ' + f.size;
        const s = r.querySelector('.ap-fst');
        if (changed) s.appendChild(el(`<span class="ap-chip warn">${S.icon('refresh')}${f.on ? 'Turns on' : 'Turns off'} after restart</span>`));
        else if (f.restart) s.appendChild(el(`<span class="ap-chip warn">${S.icon('refresh')}Restart needed</span>`));
        else if (f.on) s.appendChild(el(`<span class="ap-chip ok">${S.icon('check')}On</span>`));
        const t = S.ui.toggle(f.on, x => {
          if (x && f.risk === 'expert') {
            S.ui.sheet({ title: 'Turn on SMB 1.0?', width: 420, body: el('<p style="font-size:13px;line-height:1.5;color:rgba(255,255,255,.82)">SMB 1.0 has no protection against the attacks used by WannaCry and NotPetya. Turn it on only to reach a very old NAS, and turn it off again afterwards.</p>'),
              actions: [{ label: 'Cancel', onClick: () => { t.set(false); } }, { label: 'Turn on anyway', kind: 'danger', onClick: () => { f.on = true; render(); } }], onClose: () => { if (!f.on) t.set(false); } });
            return;
          }
          f.on = x; render();
        }, { label: f.name });
        if (applying) t.disabled = true;
        r.appendChild(t);
        f.row = r; list.appendChild(r);
      });
      if (!rows.length) list.appendChild(el(`<div class="rv-none">Nothing matches “${S.esc(q)}”.</div>`));
      const ch = st.feat.filter(f => f.on !== f.cur), rs = st.feat.filter(f => f.restart);
      ph.querySelector('.ap-sum').innerHTML = `<b>${st.feat.filter(f => f.cur).length}</b> of ${st.feat.length} features on`;
      pend.classList.toggle('on', !!ch.length || !!rs.length);
      if (ch.length) { pend.querySelector('.tx').innerHTML = `<b>${plural(ch.length, 'change')}</b> waiting · Windows needs a restart to finish`; discard.style.display = ''; apply.querySelector('span').textContent = 'Apply changes'; }
      else if (rs.length) { pend.querySelector('.tx').innerHTML = `<b>${plural(rs.length, 'feature')}</b> changed · restart Windows to finish`; discard.style.display = 'none'; apply.querySelector('span').textContent = 'Restart now'; }
    }
    function doApply() {
      const ch = st.feat.filter(f => f.on !== f.cur);
      if (!ch.length) { S.ui.toast('Restart is simulated in the prototype. Your changes are kept.', { kind: 'info' }); return; }
      applying = true; apply.disabled = true; discard.disabled = true; S.sfx.sweep();
      let i = 0;
      const next = () => {
        if (i >= ch.length) { applying = false; apply.disabled = false; discard.disabled = false; render(); S.sfx.found(); S.ui.toast(`${plural(ch.length, 'feature')} changed. Restart to finish.`, { kind: 'info', action: { label: 'Restart now', onClick: () => S.ui.toast('Restart is simulated in the prototype.', { kind: 'info' }) } });
          if (S.recordRun) S.recordRun({ module: 'applications', title: 'Windows features', stats: [{ value: ch.length, label: 'Features changed' }], changes: ch.map(f => [(f.on ? 'Turned on ' : 'Turned off ') + f.name, f.fname]) }); return; }
        const f = ch[i++];
        const s = f.row && f.row.querySelector('.ap-fst');
        if (s) { s.innerHTML = ''; s.appendChild(el(`<div class="ap-prog" style="width:150px"><span class="l">${f.on ? 'Enabling' : 'Disabling'} 0%</span><span class="bar"><i></i></span></div>`)); }
        animate(S.state.reduceMotion ? 300 : 1300, k => { const pr = f.row && f.row.querySelector('.ap-prog'); if (!pr) return; pr.querySelector('.bar i').style.transform = `scaleX(${k})`; pr.querySelector('.l').textContent = `${f.on ? 'Enabling' : 'Disabling'} ${Math.round(k * 100)}%`; },
          () => { f.cur = f.on; f.restart = true; S.sfx.tick(1.6); next(); });
      };
      next();
    }
    render();
  }
}

function unmount() {
  timers.forEach(clearTimeout); timers = [];
  gen++;
  state = null;
}

S.register('applications', { mount, unmount });
})();
