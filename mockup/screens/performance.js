/* Spruce prototype v2: Performance module (screens-b lane).
   Landing + scan via S.flow, then a custom results area with three tabs:
   Optimization (startup items, background apps, live heavy consumers), Maintenance (run rows), Presets.
   All data is demo data. Styles are prefixed "pf-". */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

/* ------------------------------------------------------------------ styles */
let styled = false;
function style() {
  if (styled) return; styled = true;
  S.css(`
.flow.pf.custom[data-state=results] .fl-art,.flow.pf.custom[data-state=running] .fl-art{transform:translateY(-20px) scale(.25)}
.flow.pf.custom[data-state=results] .fl-head,.flow.pf.custom[data-state=running] .fl-head{transform:translateY(-218px)}
.flow.pf.custom[data-state=results] .fl-sub,.flow.pf.custom[data-state=running] .fl-sub{font-size:13.5px;margin-top:5px;max-width:780px;white-space:nowrap}
.pf-chgdone{flex:none;display:inline-flex;align-items:center;gap:4px;height:24px;padding:0 10px 0 6px;font-size:11.5px;font-weight:600;color:var(--t3)}
.pf-chgdone svg{width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.flow.pf.custom .fl-custom{top:146px;bottom:150px;left:22px;right:22px}
.flow.pf.custom[data-state=results] .fl-orbwrap,.flow.pf.custom[data-state=running] .fl-orbwrap{transform:translateY(60px) scale(.7)}
.flow.pf.pf-onpre[data-state=results] .fl-custom{bottom:28px}
.flow.pf.custom .fl-custom{transition:bottom .35s var(--out)}
.flow.pf.pf-onpre[data-state=results] .fl-orbwrap{opacity:0;pointer-events:none;transform:translateY(80px) scale(.6)}
.flow.pf.custom[data-state=results] .fl-ticker,.flow.pf.custom[data-state=running] .fl-ticker{opacity:0}

.pf-panel{position:absolute;inset:0;display:flex;flex-direction:column;border-radius:16px;overflow:hidden;
  background:linear-gradient(180deg,rgba(255,255,255,.115),rgba(255,255,255,.05));
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.14),inset 0 1px 0 rgba(255,255,255,.18),0 24px 60px -26px rgba(0,0,0,.65);
  backdrop-filter:blur(28px) saturate(1.3);-webkit-backdrop-filter:blur(28px) saturate(1.3);animation:pfIn .55s var(--spring2) both}
@keyframes pfIn{from{opacity:0;transform:translateY(22px) scale(.985)}to{opacity:1;transform:none}}
.rm .pf-panel{animation:none}
.pf-head{display:flex;align-items:center;gap:12px;height:48px;padding:0 10px 0 10px;flex:none;box-shadow:inset 0 -1px 0 rgba(255,255,255,.08);background:rgba(0,0,0,.08)}
.pf-tabs{display:flex;gap:2px;padding:3px;border-radius:10px;background:rgba(0,0,0,.2);box-shadow:inset 0 0 0 1px rgba(255,255,255,.07)}
.pf-tab{position:relative;display:flex;align-items:center;gap:7px;height:30px;padding:0 13px 0 11px;border-radius:7px;font-size:12.5px;font-weight:500;color:var(--t2);transition:background .2s,color .2s}
.pf-tab svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.pf-tab:hover{color:#fff}
.pf-tab.on{color:#fff;font-weight:600;background:linear-gradient(180deg,rgba(255,255,255,.25),rgba(255,255,255,.15));box-shadow:inset 0 1px 0 rgba(255,255,255,.2),0 2px 6px -2px rgba(0,0,0,.35)}
.pf-tab em{font-style:normal;font-size:11px;font-weight:600;min-width:18px;height:17px;padding:0 5px;border-radius:9px;display:grid;place-items:center;background:rgba(255,255,255,.16);color:#fff;font-variant-numeric:tabular-nums}
.pf-tab.on em{background:#fff;color:var(--ink)}
.pf-hsum{margin-left:auto;display:flex;align-items:center;gap:16px;font-size:12px;color:var(--t2);padding-right:6px}
.pf-hsum b{color:#fff;font-weight:600;font-variant-numeric:tabular-nums}
.pf-hsum i{width:1px;height:16px;background:rgba(255,255,255,.16)}
.pf-body{flex:1;min-height:0;position:relative}
.pf-pane{position:absolute;inset:0;display:none}
.pf-pane.on{display:flex;animation:pfFade .3s var(--out) both}
@keyframes pfFade{from{opacity:0;transform:translateY(6px)}to{opacity:1;transform:none}}
.rm .pf-pane.on{animation:none}
.pf-col{display:flex;flex-direction:column;min-width:0;min-height:0}
.pf-colh{display:flex;align-items:center;gap:10px;height:44px;padding:0 12px 0 14px;flex:none}
.pf-colh .search{width:132px;height:28px;min-width:0}
.pf-colh{overflow:hidden}
.pf-colh .seg button{height:24px;padding:0 11px;font-size:12px;white-space:nowrap}
.pf-colh .seg-thumb{height:24px}
.pf-cnt{font-size:12px;color:var(--t3);white-space:nowrap}
.pf-cnt b{color:var(--t1);font-weight:600}
.pf-sort{display:flex;align-items:center;gap:5px;height:28px;padding:0 9px 0 10px;border-radius:8px;font-size:12px;color:var(--t2);background:rgba(255,255,255,.06);box-shadow:inset 0 0 0 1px rgba(255,255,255,.1);white-space:nowrap}
.pf-sort:hover{color:#fff;background:rgba(255,255,255,.1)}
.pf-sort b{color:#fff;font-weight:600}
.pf-sort svg{width:11px;height:11px;fill:none;stroke:currentColor;stroke-width:1.9;stroke-linecap:round;stroke-linejoin:round}
.pf-list{flex:1;min-height:0;overflow:auto;padding:0 6px 8px 8px}
.pf-list::-webkit-scrollbar{width:10px}
.pf-list::-webkit-scrollbar-thumb{background:rgba(255,255,255,.18);border-radius:10px;border:3px solid transparent;background-clip:content-box}
.pf-row{display:flex;align-items:center;gap:11px;min-height:46px;padding:5px 8px 5px 8px;border-radius:9px;transition:background .12s,opacity .25s}
.pf-row:hover{background:rgba(255,255,255,.06)}
.pf-row + .pf-row{box-shadow:inset 0 1px 0 rgba(255,255,255,.045)}
.pf-row:hover + .pf-row,.pf-row:hover{box-shadow:none}
.pf-ic{width:28px;height:28px;flex:none;display:grid;place-items:center}
.pf-ic svg{width:28px;height:28px}
.pf-nm{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.3}
.pf-nm b{font-size:13px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.pf-nm span{font-size:11.5px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.pf-row.off .pf-nm b{color:var(--t2)}
.pf-row.off .pf-ic{opacity:.55;filter:saturate(.4)}
.pf-chip{display:inline-flex;align-items:center;gap:5px;height:20px;padding:0 8px;border-radius:6px;font-size:11px;font-weight:500;color:var(--t2);white-space:nowrap;flex:none;
  background:rgba(0,0,0,.18);box-shadow:inset 0 0 0 1px rgba(255,255,255,.09)}
.pf-chip svg{width:12px;height:12px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.pf-src{width:112px;display:flex;justify-content:flex-start;flex:none}
.pf-imp{width:76px;display:flex;justify-content:flex-start;flex:none}
.pf-req{font-size:11px;color:var(--t3);width:40px;text-align:center;flex:none}
.pf-mast{display:flex;align-items:center;gap:12px;margin:2px 6px 6px 8px;padding:10px 12px;border-radius:11px;background:rgba(255,255,255,.07);box-shadow:inset 0 0 0 1px rgba(255,255,255,.08)}
.pf-mast .pf-nm b{font-weight:600}
.pf-dis .pf-row{opacity:.42;pointer-events:none}

/* heavy consumers */
.pf-heavy{width:318px;flex:none;box-shadow:inset 1px 0 0 rgba(255,255,255,.08);background:rgba(0,0,0,.09)}
.pf-live{display:inline-flex;align-items:center;gap:6px;font-size:11px;font-weight:600;color:#A8F2C6}
.pf-live i{width:7px;height:7px;border-radius:50%;background:#5BE39A;box-shadow:0 0 0 3px rgba(91,227,154,.18)}
.pf-live i{animation:pfBlink 2s ease-in-out infinite}
@keyframes pfBlink{50%{opacity:.35}}
.rm .pf-live i{animation:none}
.pf-spark{margin:0 12px 6px 14px;padding:9px 11px 8px;border-radius:11px;background:rgba(0,0,0,.16);box-shadow:inset 0 0 0 1px rgba(255,255,255,.07);flex:none}
.pf-spk-t{display:flex;align-items:baseline;gap:6px;font-size:11.5px;color:var(--t3)}
.pf-spk-t b{font-family:var(--font-d);font-size:20px;font-weight:600;color:#fff;letter-spacing:-.01em;font-variant-numeric:tabular-nums}
.pf-spk-t .r{margin-left:auto;text-align:right}
.pf-spark svg{width:100%;height:34px;margin-top:4px;overflow:visible}
.pf-hrow{display:grid;grid-template-columns:24px 1fr 52px;grid-template-rows:auto auto;column-gap:10px;row-gap:3px;align-items:center;padding:7px 10px 7px 12px;border-radius:9px;transition:background .12s,opacity .3s,transform .3s}
.pf-hrow:hover{background:rgba(255,255,255,.06)}
.pf-hrow .pf-ic{grid-row:1 / span 2;width:24px;height:24px}
.pf-hrow .pf-ic svg{width:24px;height:24px}
.pf-hn{display:flex;align-items:baseline;gap:6px;min-width:0;font-size:12.5px;font-weight:500}
.pf-hn b{font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;flex:0 0 auto;max-width:100%}
.pf-hn span{font-size:11px;color:var(--t3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0;flex:0 1 auto}
.pf-hbar{display:flex;align-items:center;gap:8px;font-size:11px;color:var(--t3);font-variant-numeric:tabular-nums}
.pf-hbar .t{flex:1;height:5px;border-radius:3px;background:rgba(255,255,255,.1);overflow:hidden}
.pf-hbar .f{height:100%;border-radius:3px;background:linear-gradient(90deg,rgba(255,255,255,.65),#fff);transform-origin:0 50%;transition:transform .9s var(--ease),background .4s}
.pf-hbar .f.hot{background:linear-gradient(90deg,#FFC07A,#FF7A6B)}
.rm .pf-hbar .f{transition:none}
.pf-hbar .c{width:38px;text-align:right;color:#fff;font-weight:600}
.pf-hbar .m{width:54px;text-align:right}
.pf-hrow .btn{grid-row:1 / span 2;grid-column:3;height:24px;padding:0 10px;font-size:11.5px}
.pf-hrow .pf-sys{grid-row:1 / span 2;grid-column:3;font-size:11px;color:var(--t4);text-align:center;display:flex;flex-direction:column;align-items:center;gap:1px}
.pf-hrow .pf-sys svg{width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.pf-hrow.gone{opacity:0;transform:translateX(24px)}

/* maintenance */
.pf-mt{flex-direction:column}
.pf-mrow{display:flex;align-items:center;gap:12px;min-height:58px;padding:7px 12px 7px 10px;border-radius:10px;position:relative;transition:background .15s}
.pf-mrow:hover{background:rgba(255,255,255,.06)}
.pf-mrow + .pf-mrow{box-shadow:inset 0 1px 0 rgba(255,255,255,.045)}
.pf-mrow:hover,.pf-mrow:hover + .pf-mrow{box-shadow:none}
.pf-mi{width:34px;height:34px;border-radius:10px;flex:none;display:grid;place-items:center;
  background:linear-gradient(160deg,rgba(255,255,255,.34),rgba(255,255,255,.1));box-shadow:inset 0 1px 0 rgba(255,255,255,.32),0 4px 10px -5px rgba(0,0,0,.5)}
.pf-mi svg{width:18px;height:18px;fill:none;stroke:#fff;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
.pf-mn{flex:1;min-width:0;display:flex;flex-direction:column;gap:2px}
.pf-mn .t{display:flex;align-items:center;gap:8px;font-size:13px;font-weight:600}
.pf-mn .d{font-size:11.5px;color:var(--t2);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.pf-cmd{font-family:var(--mono);font-size:10.5px;font-weight:400;color:var(--t3);padding:1px 6px;border-radius:5px;background:rgba(0,0,0,.2);white-space:nowrap}
.pf-mc{width:104px;flex:none;display:flex;flex-direction:column;line-height:1.3;font-size:12px;font-variant-numeric:tabular-nums}
.pf-mc small{font-size:10.5px;color:var(--t3)}
.pf-mc span{color:var(--t1)}
.pf-mc span.old{color:#FFDD8A}
.pf-mst{width:178px;flex:none;display:flex;flex-direction:column;gap:5px;font-size:11.5px;color:var(--t2);font-variant-numeric:tabular-nums}
.pf-mst .bar{height:4px;border-radius:2px;background:rgba(255,255,255,.12);overflow:hidden}
.pf-mst .bar i{display:block;height:100%;background:#fff;transform-origin:0 50%;transform:scaleX(0)}
.pf-mst .lab > span:last-child{overflow:hidden;text-overflow:ellipsis;min-width:0}
.pf-mst .lab{display:flex;align-items:center;gap:6px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.pf-mst .lab svg{width:13px;height:13px;flex:none;fill:none;stroke:#A8F2C6;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.pf-mst .spin{width:12px;height:12px;border-radius:50%;border:2px solid rgba(255,255,255,.25);border-top-color:#fff;animation:spin .8s linear infinite;flex:none}
.pf-mrow.done .pf-mst .lab{color:#fff}
.pf-mrow.wait .pf-mst{color:var(--t3)}
.pf-mrow.active{background:rgba(255,255,255,.09)}
.pf-mfoot{display:flex;align-items:center;gap:12px;height:52px;padding:0 12px 0 18px;flex:none;box-shadow:inset 0 1px 0 rgba(255,255,255,.08);background:rgba(0,0,0,.08)}
.pf-mfoot .sum{flex:1;font-size:12.5px;color:var(--t2)}
.pf-mfoot .sum b{color:#fff;font-weight:600}
.pf-mfoot .note{display:flex;align-items:center;gap:6px;font-size:11.5px;color:var(--t3)}
.pf-mfoot .note svg{width:14px;height:14px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}

/* presets */
.pf-pre{gap:12px;padding:12px}
.pf-card{position:relative;flex:1;min-width:0;display:flex;flex-direction:column;border-radius:14px;padding:14px 14px 12px;
  background:linear-gradient(180deg,rgba(255,255,255,.12),rgba(255,255,255,.04));box-shadow:inset 0 0 0 1px rgba(255,255,255,.12),inset 0 1px 0 rgba(255,255,255,.16);transition:background .2s,box-shadow .2s}
.pf-card:hover{background:linear-gradient(180deg,rgba(255,255,255,.16),rgba(255,255,255,.06))}
.pf-card.pf-rec{box-shadow:inset 0 0 0 1.5px rgba(255,255,255,.5),inset 0 1px 0 rgba(255,255,255,.22),0 14px 30px -18px rgba(0,0,0,.6)}
.pf-ch{display:flex;align-items:center;gap:10px}
.pf-lvl{width:36px;height:36px;border-radius:10px;flex:none;display:flex;align-items:flex-end;justify-content:center;gap:3px;padding-bottom:9px;
  background:linear-gradient(160deg,rgba(255,255,255,.95),rgba(232,236,248,.9));box-shadow:0 4px 10px -4px rgba(0,0,0,.45),inset 0 -2px 0 rgba(0,0,0,.06)}
.pf-lvl i{width:5px;border-radius:2px;background:color-mix(in srgb,var(--ink) 25%,#fff)}
.pf-lvl i.on{background:linear-gradient(180deg,var(--c3),var(--c2))}
.pf-ch h3{font-family:var(--font-d);font-size:17px;font-weight:600;letter-spacing:-.01em}
.pf-ch p{font-size:11.5px;color:var(--t2);margin-top:1px}
.pf-recb{position:absolute;right:12px;top:12px;font-size:10.5px;font-weight:700;color:var(--ink);background:#fff;border-radius:999px;padding:3px 8px}
.pf-meta{display:flex;gap:6px;flex-wrap:wrap;margin:10px 0 8px}
.pf-meta .pf-chip.warn{color:#FFDD8A}
.pf-incl{flex:1;min-height:0;overflow:auto;margin:0 -6px;padding:0 6px 10px;-webkit-mask-image:linear-gradient(#000 80%,transparent);mask-image:linear-gradient(#000 80%,transparent)}
.pf-incl::-webkit-scrollbar{width:8px}
.pf-incl::-webkit-scrollbar-thumb{background:rgba(255,255,255,.16);border-radius:8px;border:2px solid transparent;background-clip:content-box}
.pf-inc{display:flex;align-items:center;gap:8px;padding:4px 0;font-size:12px;color:var(--t1)}
.pf-inc > svg{width:13px;height:13px;flex:none;fill:none;stroke:#A8F2C6;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.pf-inc .n{flex:1;min-width:0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.pf-inc .badge{height:16px;font-size:10px;padding:0 6px}
.pf-inc .badge::before{width:5px;height:5px}
.pf-inc.new .n{font-weight:600}
.pf-card > *{flex:none}
.pf-card > .pf-incl{flex:1 1 0}
.pf-excl{font-size:11px;color:var(--t3);margin-top:8px;line-height:1.4}
.pf-excl b{color:#FFB3AE;font-weight:600}
.pf-cf{display:flex;align-items:center;gap:8px;margin-top:10px}
.pf-cf .btn{flex:1;height:32px}
.pf-cprog{flex:1;display:none;flex-direction:column;gap:5px;font-size:11.5px;color:var(--t2)}
.pf-cprog .bar{height:5px;border-radius:3px;background:rgba(255,255,255,.12);overflow:hidden}
.pf-cprog .bar i{display:block;height:100%;background:#fff;transform-origin:0 50%;transform:scaleX(0)}
.pf-card.applying .pf-cprog{display:flex}
.pf-card.applying .pf-cf .btn{display:none}
.pf-card.applied .pf-cf .btn.primary{display:none}
.pf-done{display:none;align-items:center;gap:6px;flex:1;font-size:12px;font-weight:600;color:#A8F2C6}
.pf-done svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:2.2;stroke-linecap:round;stroke-linejoin:round}
.pf-card.applied .pf-done{display:flex}
.pf-sheet p{font-size:13px;line-height:1.5;color:rgba(255,255,255,.82)}
.pf-sheet ul{list-style:none;margin:12px 0 0;display:grid;gap:7px}
.pf-sheet li{display:flex;gap:9px;font-size:12.5px;color:rgba(255,255,255,.8);line-height:1.4}
.pf-sheet li svg{width:15px;height:15px;flex:none;margin-top:1px;fill:none;stroke:var(--acc);stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
`);
}

/* ------------------------------------------------------------------ data */
const DAY = 86400000;
const ago = d => S.now().getTime() - d * DAY;
const RUN = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run';
const RUNLM = 'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run';
const RUN32 = 'HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run';
const SF = '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\';
// name, publisher, impact (H/M/L), source (reg|folder|task), location, enabled, seconds of startup delay, required
const STARTUP = [
  ['Microsoft Teams', 'Microsoft Corporation', 'H', 'reg', RUN + '\\com.squirrel.Teams.Teams', 1, 2.4],
  ['Docker Desktop', 'Docker Inc.', 'H', 'reg', RUN + '\\Docker Desktop', 1, 3.1],
  ['Adobe Creative Cloud', 'Adobe Inc.', 'H', 'reg', RUN32 + '\\AdobeAAMUpdater-1.0', 1, 2.2],
  ['Steam', 'Valve Corporation', 'H', 'reg', RUN + '\\Steam', 1, 1.9],
  ['Razer Synapse 3', 'Razer Inc.', 'H', 'task', 'Task Scheduler\\Razer\\Synapse3 Watchdog', 1, 1.7],
  ['Discord', 'Discord Inc.', 'H', 'reg', RUN + '\\Discord', 1, 1.6],
  ['Spotify', 'Spotify AB', 'H', 'reg', RUN + '\\Spotify', 1, 1.4],
  ['Corsair iCUE 5', 'Corsair Memory, Inc.', 'H', 'task', 'Task Scheduler\\Corsair\\iCUE Startup', 1, 1.8],
  ['Microsoft OneDrive', 'Microsoft Corporation', 'M', 'reg', RUN + '\\OneDrive', 1, 0.9],
  ['Epic Games Launcher', 'Epic Games, Inc.', 'M', 'reg', RUN + '\\EpicGamesLauncher', 1, 1.1],
  ['EA app', 'Electronic Arts', 'M', 'task', 'Task Scheduler\\EA\\EADesktop Auto-Start', 1, 1.0],
  ['Logi Options+', 'Logitech', 'M', 'reg', RUNLM + '\\LogiOptionsPlus', 1, 0.8],
  ['Zoom Workplace', 'Zoom Video Communications, Inc.', 'M', 'reg', RUN + '\\Zoom', 1, 0.9],
  ['Slack', 'Slack Technologies, LLC', 'M', 'reg', RUN + '\\com.squirrel.slack.slack', 0, 0.8],
  ['Dropbox', 'Dropbox, Inc.', 'M', 'reg', RUN32 + '\\Dropbox', 1, 1.0],
  ['PowerToys', 'Microsoft Corporation', 'M', 'task', 'Task Scheduler\\PowerToys\\Autorun for ' + 'Alex', 1, 0.6],
  ['NVIDIA Broadcast', 'NVIDIA Corporation', 'M', 'task', 'Task Scheduler\\NVIDIA\\Broadcast Autostart', 0, 0.9],
  ['Wallpaper Engine', 'Wallpaper Engine Team', 'M', 'task', 'Task Scheduler\\WallpaperEngine', 1, 0.7],
  ['ShareX', 'ShareX Team', 'L', 'folder', SF + 'ShareX.lnk', 1, 0.3],
  ['Bitwarden', 'Bitwarden Inc.', 'L', 'folder', SF + 'Bitwarden.lnk', 1, 0.3],
  ['f.lux', 'f.lux Software LLC', 'L', 'folder', SF + 'f.lux.lnk', 1, 0.2],
  ['hotkeys.ahk', 'AutoHotkey Foundation', 'L', 'folder', SF + 'hotkeys.ahk', 1, 0.1],
  ['Microsoft Edge Update', 'Microsoft Corporation', 'L', 'task', 'Task Scheduler\\MicrosoftEdgeUpdateTaskMachineCore', 1, 0.2],
  ['Google Updater', 'Google LLC', 'L', 'task', 'Task Scheduler\\GoogleSystem\\GoogleUpdater\\GoogleUpdaterTaskSystem', 1, 0.2],
  ['Realtek Audio Console', 'Realtek Semiconductor', 'L', 'reg', RUNLM + '\\RtkAudUService', 1, 0.3],
  ['Windows Security notification icon', 'Microsoft Corporation', 'L', 'reg', RUNLM + '\\SecurityHealth', 1, 0.1, 1]
].map((r, i) => ({ id: 'st' + i, name: r[0], pub: r[1], imp: r[2], src: r[3], loc: r[4], on: !!r[5], orig: !!r[5], sec: r[6], req: !!r[7] }));

const BG = [
  ['Phone Link', 'Microsoft.YourPhone', 0.1, 'Medium'], ['Microsoft Teams (free)', 'MSTeams', 0.2, 'High'], ['Xbox', 'Microsoft.GamingApp', 1, 'Medium'],
  ['Weather', 'Microsoft.BingWeather', 0.04, 'Low'], ['Microsoft Store', 'Microsoft.WindowsStore', 0.5, 'Low'], ['Outlook (new)', 'Microsoft.OutlookForWindows', 0.02, 'High'],
  ['Photos', 'Microsoft.Windows.Photos', 2, 'Low'], ['Clipchamp', 'Clipchamp.Clipchamp', 41, 'Low'], ['Feedback Hub', 'Microsoft.WindowsFeedbackHub', 63, 'Low'],
  ['WhatsApp', '5319275A.WhatsAppDesktop', 0.01, 'Medium'], ['Microsoft To Do', 'Microsoft.Todos', 6, 'Low'], ['Spotify (Store)', 'SpotifyAB.SpotifyMusic', 0.3, 'Medium'],
  ['Game Bar', 'Microsoft.XboxGamingOverlay', 3, 'Low'], ['Copilot', 'Microsoft.Copilot', 12, 'Medium'], ['Sticky Notes', 'Microsoft.MicrosoftStickyNotes', 9, 'Low'],
  ['Microsoft News', 'Microsoft.BingNews', 28, 'Low'], ['Netflix', '4DF9E0F8.Netflix', 17, 'Low']
].map((r, i) => ({ id: 'bg' + i, name: r[0], pkg: r[1], last: r[2], pow: r[3], on: true }));

// name, detail, base cpu %, memory MB, system
const HEAVY = [
  ['Microsoft Edge', '38 processes', 14, 2810], ['Docker Desktop', 'vmmemWSL', 11, 3420], ['Microsoft Teams', '9 processes', 7, 1180],
  ['Antimalware Service Executable', 'MsMpEng.exe', 6, 312, 1], ['Steam Client WebHelper', '7 processes', 4, 640], ['Discord', '6 processes', 3, 512],
  ['Adobe Photoshop 2025', 'Photoshop.exe', 3, 2240], ['Desktop Window Manager', 'dwm.exe', 2.4, 188, 1], ['Spotify', '5 processes', 1.8, 420],
  ['Windows Search Indexer', 'SearchIndexer.exe', 1.2, 96, 1]
].map((r, i) => ({ id: 'hv' + i, name: r[0], det: r[1], base: r[2], cpu: r[2], mem: r[3], sys: !!r[4] }));

// id, name, description, icon, command, last run (days ago, null = never), est label, ms weight, result text, default selected, restart
const MAINT = [
  ['ram', 'Free up RAM', 'Empties the standby list so apps you open next get memory straight away.', 'memory', 'EmptyStandbyList', 0.4, 'About 5 s', 700, 'Freed 2.4 GB of standby memory', 1],
  ['dns', 'Flush DNS cache', 'Clears saved name lookups. Fixes sites that moved or will not load.', 'globe', 'ipconfig /flushdns', 41, 'About 2 s', 450, 'Cleared 1,284 cached entries', 1],
  ['net', 'Reset network', 'Resets Winsock, TCP/IP and the adapter settings to their defaults.', 'net', 'netsh winsock reset', null, 'About 20 s', 900, 'Network reset, restart to finish', 0, 1],
  ['icon', 'Rebuild icon cache', 'Fixes blank or wrong icons in File Explorer and on the desktop.', 'photo', 'iconcache_*.db', 212, 'About 10 s', 750, 'Rebuilt 6 cache files (94 MB)', 1],
  ['exp', 'Restart Explorer', 'Restarts the taskbar, Start and File Explorer without signing out.', 'refresh', 'explorer.exe', 3, 'About 5 s', 600, 'Explorer restarted', 0],
  ['sfc', 'System file check', 'Checks protected Windows files and replaces any that are damaged.', 'shield', 'sfc /scannow', 96, '10 to 15 min', 2100, 'No integrity violations found', 0],
  ['dism', 'Repair Windows image', 'Repairs the component store that the system file check copies from.', 'archive', 'DISM /Online /Cleanup-Image /RestoreHealth', 96, '10 to 20 min', 2100, 'Component store is healthy', 0],
  ['opt', 'Optimise drives', 'Sends TRIM to SSDs and defragments hard drives. Runs in the background.', 'disk', 'defrag C: D: /O', 34, 'About 1 min', 1200, 'C: trimmed (NVMe SSD), D: 0% fragmented', 1],
  ['wu', 'Repair Windows Update', 'Resets the update services and clears the SoftwareDistribution folder.', 'download', 'net stop wuauserv · ren SoftwareDistribution', null, 'About 2 min', 1300, 'Update components reset', 0],
  ['reg', 'Registry backup', 'Saves a copy of the registry hives you can restore from Settings.', 'undo', 'reg export HKLM\\SOFTWARE', 58, 'About 30 s', 800, 'Saved to C:\\ProgramData\\Spruce\\RegBackup\\2026-12-07', 1],
  ['chk', 'Check disk at restart', 'Scans drive C: for file system errors the next time Windows starts.', 'clock', 'chkntfs /C C: · chkdsk C: /scan', 301, 'At next restart', 500, 'Scheduled for the next restart', 0, 1]
].map(r => ({ id: r[0], name: r[1], desc: r[2], icon: r[3], cmd: r[4], last: r[5], est: r[6], w: r[7], res: r[8], sel: !!r[9], restart: !!r[10] }));

/* presets: vukilis fast / mega / ultra with Expert items removed (MIT, © 2023 Vuk Lekić) */
const TW = {
  DblDisableDeliveryOptimization: ['Delivery Optimization off', 'safe'], DblTelemetry: ['Telemetry to minimum', 'safe'], DblAH: ['Activity history off', 'safe'],
  DblExplorerAutoDiscovery: ['Explorer folder type discovery off', 'safe'], DblRecallOff: ['Recall off', 'safe'], DblDeleteTempFiles: ['Delete temporary files', 'safe'],
  DblRecycleBin: ['Empty the Recycle Bin', 'safe'], DblDiskCleanup: ['Windows Update cleanup', 'safe'], DblLocTrack: ['Location tracking off', 'moderate'],
  DblAutoAdjustVolume: ['Automatic volume ducking off', 'safe'], DblWPBT: ['Firmware-installed software off', 'moderate'], DblConsumerFeatures: ['Suggested app installs off', 'safe'],
  DblClassicAltTab: ['Classic Alt+Tab (no Edge tabs)', 'safe'], DblServicesManual: ['Rarely used services to Manual', 'moderate'],
  DblPowershell7: ['PowerShell 7 as the default shell', 'safe'], DblHiber: ['Hibernation file off', 'moderate'], DblPS7Telemetry: ['PowerShell 7 telemetry off', 'safe'],
  DblRightClickMenu: ['Classic right-click menu', 'safe'], DblRemoveHome: ['Remove Home from Explorer', 'safe'], DblRemoveGallery: ['Remove Gallery from Explorer', 'safe'],
  DblOneDrive: ['Remove OneDrive (files kept)', 'moderate'], DblDisplay: ['Visual effects for performance', 'moderate'], DblWindowsSound: ['Windows sounds off', 'safe'],
  DblWarningForUnsignedRdp: ['Unsigned RDP file warning off', 'moderate'], DblStoreSearch: ['Store suggestions in Start off', 'safe'], DblDebloatEdge: ['Edge pop-ups and telemetry off', 'moderate'],
  DblSearchIndexer: ['Search indexer off', 'moderate'], DblDeviceMetadata: ['Device companion app downloads off', 'safe'], DblDisableTeredo: ['Teredo tunnelling off', 'safe'],
  DblUTC: ['Hardware clock in UTC (dual boot)', 'moderate'], DblToggleCopilot: ['Copilot off', 'moderate'], DblDebloatBrave: ['Brave extras off', 'moderate'],
  DblDisableNotifications: ['Notification centre and calendar off', 'moderate'], DblGameBar: ['Game Bar off', 'safe']
};
const FAST = ['DblDisableDeliveryOptimization', 'DblTelemetry', 'DblAH', 'DblExplorerAutoDiscovery', 'DblRecallOff', 'DblDeleteTempFiles', 'DblRecycleBin', 'DblDiskCleanup', 'DblLocTrack', 'DblAutoAdjustVolume', 'DblWPBT', 'DblConsumerFeatures', 'DblClassicAltTab', 'DblServicesManual'];
const MEGA = ['DblDisableDeliveryOptimization', 'DblTelemetry', 'DblAH', 'DblExplorerAutoDiscovery', 'DblPowershell7', 'DblRecallOff', 'DblDeleteTempFiles', 'DblRecycleBin', 'DblDiskCleanup', 'DblLocTrack', 'DblHiber', 'DblAutoAdjustVolume', 'DblWPBT', 'DblPS7Telemetry', 'DblConsumerFeatures', 'DblRightClickMenu', 'DblRemoveHome', 'DblRemoveGallery', 'DblOneDrive', 'DblDisplay', 'DblDisableUAC', 'DblClassicAltTab', 'DblWindowsSound', 'DblModernCursorLight', 'DblServicesManual'];
const ULTRA = ['DblDisableDeliveryOptimization', 'DblTelemetry', 'DblAH', 'DblExplorerAutoDiscovery', 'DblPowershell7', 'DblRecallOff', 'DblWarningForUnsignedRdp', 'DblStoreSearch', 'DblDebloatEdge', 'DblDeleteTempFiles', 'DblRecycleBin', 'DblDiskCleanup', 'DblLocTrack', 'DblHiber', 'DblAutoAdjustVolume', 'DblSearchIndexer', 'DblDeviceMetadata', 'DblWPBT', 'DblPS7Telemetry', 'DblConsumerFeatures', 'DblDisableTeredo', 'DblIPv6', 'DblRightClickMenu', 'DblUTC', 'DblToggleCopilot', 'DblRemoveHome', 'DblRemoveGallery', 'DblDebloatBrave', 'DblOneDrive', 'DblDisplay', 'DblDisableUAC', 'DblDisableNotifications', 'DblClassicAltTab', 'DblGameBar', 'DblWindowsSound', 'DblModernCursorLight', 'DblServicesManual'];
const DROPPED = { DblDisableUAC: 'Turn off UAC (Expert)', DblIPv6: 'Turn off IPv6 (Expert)', DblModernCursorLight: 'Third-party cursor (not included)' };
const RESTARTY = ['DblHiber', 'DblRightClickMenu', 'DblOneDrive', 'DblServicesManual', 'DblSearchIndexer', 'DblDisableTeredo', 'DblUTC', 'DblDisableNotifications', 'DblWPBT', 'DblRemoveHome', 'DblRemoveGallery'];
const PRESETS = [
  { id: 'gentle', name: 'Gentle', lvl: 1, line: 'Privacy basics and a tidy-up. Nothing you will notice changes.', src: FAST, mins: 'About 2 min' },
  { id: 'balanced', name: 'Balanced', lvl: 2, line: 'Adds Explorer and shell tweaks, hibernation and visual effects.', src: MEGA, mins: 'About 4 min', rec: true },
  { id: 'thorough', name: 'Thorough', lvl: 3, line: 'Everything in Balanced plus browser, search and network changes.', src: ULTRA, mins: 'About 6 min' }
].map(p => {
  const items = p.src.filter(id => TW[id]);
  return Object.assign(p, { items, dropped: p.src.filter(id => DROPPED[id]).map(id => DROPPED[id]), restart: items.filter(id => RESTARTY.includes(id)).length });
});

const IMP = { H: ['High', 'expert'], M: ['Medium', 'moderate'], L: ['Low', 'safe'] };
const SRC = { reg: ['Registry', 'M4.5 6.5h15v11h-15z M4.5 10.5h15 M9 6.5v11'], folder: ['Startup folder', 'folder'], task: ['Task', 'clock'] };
const TICKS = [
  'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', 'HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run',
  '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup', 'C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\StartUp',
  'Task Scheduler\\Microsoft\\Windows\\Defrag\\ScheduledDefrag', 'Task Scheduler\\GoogleSystem\\GoogleUpdater', 'Task Scheduler\\Razer\\Synapse3 Watchdog',
  'HKLM\\SYSTEM\\CurrentControlSet\\Services\\SysMain', 'HKLM\\SYSTEM\\CurrentControlSet\\Services\\DiagTrack', 'HKLM\\SYSTEM\\CurrentControlSet\\Services\\WSearch',
  'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\BackgroundAccessApplications', 'C:\\Windows\\Prefetch\\Layout.ini', 'C:\\Windows\\System32\\config\\SOFTWARE',
  'Get-AppxPackage Microsoft.YourPhone', 'Get-AppxPackage Microsoft.GamingApp', 'powercfg /getactivescheme', 'C:\\Windows\\Logs\\CBS\\CBS.log',
  '%LOCALAPPDATA%\\Microsoft\\Windows\\Explorer\\iconcache_256.db', 'C:\\Windows\\SoftwareDistribution\\DataStore\\DataStore.edb', 'Get-PhysicalDisk | MediaType',
  'Event Log: Microsoft-Windows-Diagnostics-Performance/Operational', 'C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe', 'C:\\Users\\Alex\\AppData\\Local\\Discord\\Update.exe'
];

/* ------------------------------------------------------------------ helpers */
const el = (h) => S.h(h);
const tickRaf = (fn) => (S.state.reduceMotion ? fn() : requestAnimationFrame(fn));
let timers = [];
const later = (fn, ms) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
function lastRunText(d) {
  if (d == null) return 'Never';
  if (d < 1) return 'Today';
  return S.fmt.ago(ago(d));
}

/* ------------------------------------------------------------------ screen */
let flow = null, live = 0, mo = null, root0 = null;

function mount(root) {
  style(); root0 = root;
  // reset per-mount state
  STARTUP.forEach(s => { s.on = s.orig; });
  BG.forEach(b => { b.on = true; });
  HEAVY.forEach(h => { h.cpu = h.base; delete h.quit; });
  let bgMaster = true;
  let tab = 'opt', ui = null;

  const runOpts = { ms: 2400, ticker: () => TICKS[(Math.random() * TICKS.length) | 0] };
  flow = S.flow(root, {
    art: 'performance',
    title: 'Performance',
    chips: () => [['startup', `<b>${S.data.machine.startup}</b> apps start with Windows`], ['memory', `Memory <b>${S.data.machine.memPct}%</b> in use`], ['clock', `Uptime <b>${S.data.machine.uptime}</b>`]],
    sub: 'Startup items, background apps and maintenance tasks that keep your PC quick.',
    scanLabel: 'Scan',
    scanningTitle: 'Checking performance…',
    scan: { ms: 4200, ticker: () => TICKS[(Math.random() * TICKS.length) | 0], steps: ['Startup items', 'Background apps', 'Running processes', 'Maintenance history', 'Boot time'] },
    results: () => {
      const hi = STARTUP.filter(s => s.on && s.imp === 'H').length, en = STARTUP.filter(s => s.on).length;
      return {
        title: 'Your PC can start faster',
        sub: `<b>${en}</b> apps start with Windows, <b>${hi}</b> of them with high impact. <b>${MAINT.filter(m => m.sel).length}</b> maintenance tasks are due.`,
        total: plan().label
      };
    },
    customResults: (box, api) => { ui = buildResults(box, api); },
    runLabel: 'Run',
    runningTitle: 'Speeding things up…',
    run: runOpts,
    done: () => {
      const p = lastPlan || plan();
      const secs = p.offItems.reduce((a, s) => a + s.sec, 0);
      // core gives every "what changed" row an Undo button; a DNS flush or SFC run cannot be undone,
      // so those rows get a plain "Done" mark and a maintenance icon instead (core.js has no option for this)
      later(() => {
        if (!flow || !flow.el) return;
        flow.el.querySelectorAll('.chg-r').forEach(r => {
          const t = (r.querySelector('.chg-t') || {}).textContent || '';
          if (!/^Ran /.test(t)) return;
          const i = r.querySelector('.chg-i'); if (i) i.innerHTML = S.icon('gear');
          const u = r.querySelector('.chg-u'); if (u) u.replaceWith(el(`<span class="pf-chgdone">${S.icon('check')}Done</span>`));
        });
      }, 0);
      return {
        title: S.state.holiday ? 'Merry and quick!' : 'Running smoother',
        sub: p.tasks.some(t => t.restart) ? 'Some changes finish after the next restart.' : 'Your PC should feel quicker from the next start.',
        stats: [
          { value: String(p.tasks.length), label: p.tasks.length === 1 ? 'Task run' : 'Tasks run' },
          p.tasks.some(t => t.id === 'ram') ? { value: '2.4 GB', label: 'Memory freed' } : null,
          (p.offItems.length + p.bgOff) ? { value: String(p.offItems.length + p.bgOff), label: 'Startup and background changes' } : { value: String(STARTUP.length), label: 'Startup items checked' },
          secs > 0 ? { value: secs.toFixed(1) + ' s', label: 'Faster start (estimate)' } : null
        ].filter(Boolean),
        historyTitle: 'Performance',
        changes: p.offItems.map(s => ['Startup item off: ' + s.name, s.loc]).concat(p.tasks.map(t => ['Ran ' + t.name, t.cmd]))
      };
    }
  });
  flow.el.classList.add('pf');

  let lastPlan = null;
  function plan() {
    const tasks = MAINT.filter(m => m.sel);
    const offItems = STARTUP.filter(s => s.orig && !s.on);
    const bgOff = bgMaster ? BG.filter(b => !b.on).length : BG.length;
    const changes = offItems.length + bgOff + STARTUP.filter(s => !s.orig && s.on).length;
    const n = tasks.length + (changes ? 1 : 0);
    return { tasks, offItems, bgOff, changes, n, label: n ? (tasks.length + ' task' + (tasks.length === 1 ? '' : 's') + (changes ? ' · ' + changes + ' change' + (changes === 1 ? '' : 's') : '')) : 'Nothing selected' };
  }
  function refreshPlan() {
    const p = plan();
    runOpts.ms = Math.max(1200, p.tasks.reduce((a, t) => a + t.w, 0) + (p.changes ? 700 : 0));
    if (flow.state === 'results') flow.setOrb('Run', p.label);
    if (ui) ui.onPlan(p);
  }

  // watch the flow's state to drive per-row progress and live data
  mo = new MutationObserver(() => {
    const st = flow.el.dataset.state;
    if (st === 'running' && ui) { lastPlan = plan(); ui.runAll(lastPlan); }
    if (st !== 'results' && st !== 'running') stopLive(); else startLive();
    if (st === 'landing') { ui = null; }
  });
  mo.observe(flow.el, { attributes: true, attributeFilter: ['data-state'] });

  /* ---------- results area ---------- */
  function buildResults(box, api) {
    const panel = el(`<div class="pf-panel"><div class="pf-head"><div class="pf-tabs" role="tablist"></div><div class="pf-hsum"></div></div><div class="pf-body"></div></div>`);
    box.appendChild(panel);
    const tabsEl = panel.querySelector('.pf-tabs'), body = panel.querySelector('.pf-body'), hsum = panel.querySelector('.pf-hsum');
    const M = S.data.machine;
    hsum.innerHTML = `<span>Last boot <b>${M.bootSec} s</b></span><i></i><span>${M.os} <b>${M.osVer}</b></span><i></i><span>Uptime <b>${M.uptime}</b></span>`;
    const TABS = [['opt', 'Optimization', 'startup'], ['mt', 'Maintenance', 'sliders'], ['pre', 'Presets', 'rocket']];
    const panes = {};
    TABS.forEach(([id, label, icon]) => {
      const b = el(`<button type="button" role="tab" class="pf-tab" data-id="${id}">${S.icon(icon)}<span>${label}</span><em></em></button>`);
      b.addEventListener('click', () => { if (tab !== id) { S.sfx.tock(); setTab(id); } });
      tabsEl.appendChild(b);
      panes[id] = el(`<div class="pf-pane pf-${id}"></div>`); body.appendChild(panes[id]);
    });
    const badge = (id, n) => { const e = tabsEl.querySelector(`[data-id="${id}"] em`); e.textContent = n; e.style.display = n ? '' : 'none'; };
    function setTab(id) {
      tab = id;
      tabsEl.querySelectorAll('.pf-tab').forEach(b => { b.classList.toggle('on', b.dataset.id === id); b.setAttribute('aria-selected', String(b.dataset.id === id)); });
      Object.keys(panes).forEach(k => panes[k].classList.toggle('on', k === id));
      flow.el.classList.toggle('pf-onpre', id === 'pre');
    }
    const opt = buildOpt(panes.opt), mt = buildMaint(panes.mt, api), pre = buildPresets(panes.pre);
    setTab(tab);
    const counts = () => { badge('opt', STARTUP.filter(s => s.on && s.imp === 'H').length); badge('mt', MAINT.filter(m => m.sel).length); badge('pre', 0); };
    counts(); refreshPlan();
    return {
      setTab,
      onPlan: () => { counts(); mt.onPlan(); },
      runAll: (p) => { setTab('mt'); mt.runAll(p); }
    };
  }

  /* ---------- optimization ---------- */
  function buildOpt(pane) {
    const left = el(`<div class="pf-col" style="flex:1"><div class="pf-colh"></div><div class="pf-list"></div></div>`);
    const right = el(`<div class="pf-col pf-heavy"><div class="pf-colh"><b style="font-size:13px;font-weight:600">Heavy consumers</b><span class="pf-live" style="margin-left:auto"><i></i>Live</span></div>
      <div class="pf-spark"><div class="pf-spk-t"><span>CPU</span><b class="cpu">0%</b><span class="r">Memory <b class="mem" style="font-size:14px">11.6</b> of 16 GB</span></div><svg viewBox="0 0 280 34" preserveAspectRatio="none"><defs><linearGradient id="pfSpk" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".32"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient></defs><path class="a" fill="url(#pfSpk)"/><path class="l" fill="none" stroke="#fff" stroke-width="1.6" stroke-linejoin="round" stroke-linecap="round"/></svg></div>
      <div class="pf-list hv scroll-fade"></div></div>`);
    pane.append(left, right);
    const head = left.querySelector('.pf-colh'), list = left.querySelector('.pf-list');
    let view = 'startup', q = '', sortBy = 'impact';
    const seg = S.ui.segmented([{ value: 'startup', label: 'Startup items' }, { value: 'bg', label: 'Background apps' }], view, v => { view = v; q = ''; search.input.value = ''; search.classList.remove('has'); render(); });
    const search = S.ui.search('Search', v => { q = v.trim().toLowerCase(); render(); });
    const sortB = el(`<button type="button" class="pf-sort" title="Sort">${S.icon('sort')}<b></b>${S.icon('chevD')}</button>`);
    const SORTS = [['impact', 'Impact'], ['name', 'Name'], ['pub', 'Publisher'], ['src', 'Source']];
    const paintSort = () => { sortB.querySelector('b').textContent = SORTS.find(s => s[0] === sortBy)[1]; sortB.style.display = view === 'startup' ? '' : 'none'; };
    sortB.addEventListener('click', () => S.ui.menu(sortB, SORTS.map(s => ({ label: s[1], checked: s[0] === sortBy, onClick: () => { sortBy = s[0]; paintSort(); render(); } })), { align: 'end' }));
    const cnt = el('<span class="pf-cnt"></span>');
    head.append(seg, cnt, el('<span style="flex:1"></span>'), sortB, search);

    function render() {
      paintSort(); list.innerHTML = ''; list.classList.remove('pf-dis');
      const frag = document.createDocumentFragment();
      if (view === 'startup') {
        const ord = { H: 0, M: 1, L: 2 };
        let rows = STARTUP.filter(s => !q || (s.name + ' ' + s.pub + ' ' + s.loc).toLowerCase().includes(q));
        rows.sort((a, b) => sortBy === 'name' ? a.name.localeCompare(b.name) : sortBy === 'pub' ? a.pub.localeCompare(b.pub) : sortBy === 'src' ? a.src.localeCompare(b.src) || ord[a.imp] - ord[b.imp] : (ord[a.imp] - ord[b.imp]) || (b.sec - a.sec));
        const on = STARTUP.filter(s => s.on).length;
        cnt.innerHTML = `<b>${on}</b> of ${STARTUP.length} on`;
        rows.forEach(s => {
          const r = el(`<div class="pf-row${s.on ? '' : ' off'}"><span class="pf-ic">${S.artIcon(s.name)}</span><div class="pf-nm"><b></b><span></span></div>
            <span class="pf-src"><span class="pf-chip">${S.icon(SRC[s.src][1])}${SRC[s.src][0]}</span></span><span class="pf-imp"></span></div>`);
          r.querySelector('.pf-nm b').textContent = s.name;
          const sp = r.querySelector('.pf-nm span'); sp.textContent = s.pub + ' · ' + s.loc; sp.title = s.loc;
          r.querySelector('.pf-imp').appendChild(S.ui.badge(IMP[s.imp][0], IMP[s.imp][1]));
          if (s.req) { const t = el(`<span class="pf-req" title="Needed by Windows Security">${S.icon('lock')}</span>`); t.firstChild.style.cssText = 'width:14px;height:14px;margin:auto;fill:none;stroke:currentColor;stroke-width:1.8'; r.appendChild(t); }
          else r.appendChild(S.ui.toggle(s.on, v => { s.on = v; r.classList.toggle('off', !v); cnt.innerHTML = `<b>${STARTUP.filter(x => x.on).length}</b> of ${STARTUP.length} on`; refreshPlan(); }, { label: 'Start ' + s.name + ' with Windows' }));
          frag.appendChild(r);
        });
        if (!rows.length) frag.appendChild(el(`<div class="rv-none">Nothing matches “${S.esc(q)}”.</div>`));
        list.appendChild(frag);
      } else {
        const rows = BG.filter(b => !q || (b.name + ' ' + b.pkg).toLowerCase().includes(q));
        cnt.innerHTML = `<b>${bgMaster ? BG.filter(b => b.on).length : 0}</b> of ${BG.length} allowed`;
        const mast = el(`<div class="pf-mast"><span class="pf-ic"><span class="pf-mi" style="width:28px;height:28px;border-radius:8px">${S.icon('power')}</span></span><div class="pf-nm"><b>Let Store apps run in the background</b><span>Off stops every Store app below from running when you are not using it.</span></div></div>`);
        mast.appendChild(S.ui.toggle(bgMaster, v => { bgMaster = v; render(); refreshPlan(); }, { label: 'Let Store apps run in the background' }));
        list.appendChild(mast);
        const wrap = el('<div></div>'); if (!bgMaster) wrap.className = 'pf-dis';
        rows.forEach(b => {
          const r = el(`<div class="pf-row${b.on ? '' : ' off'}"><span class="pf-ic">${S.artIcon(b.name)}</span><div class="pf-nm"><b></b><span></span></div><span class="pf-imp" style="width:120px"><span class="pf-chip">Power use: ${b.pow}</span></span></div>`);
          r.querySelector('.pf-nm b').textContent = b.name;
          r.querySelector('.pf-nm span').textContent = b.pkg + ' · last active ' + (b.last < 0.04 ? 'just now' : S.fmt.ago(ago(b.last)));
          r.appendChild(S.ui.toggle(b.on && bgMaster, v => { b.on = v; r.classList.toggle('off', !v); refreshPlan(); render(); }, { label: 'Allow ' + b.name + ' in the background' }));
          wrap.appendChild(r);
        });
        if (!rows.length) wrap.appendChild(el(`<div class="rv-none">Nothing matches “${S.esc(q)}”.</div>`));
        list.appendChild(wrap);
      }
    }
    render();

    // heavy consumers
    const hl = right.querySelector('.hv'), cpuB = right.querySelector('.cpu'), memB = right.querySelector('.mem');
    const pathA = right.querySelector('path.a'), pathL = right.querySelector('path.l');
    const hist = []; for (let i = 0; i < 40; i++) hist.push(50 + Math.sin(i / 3) * 7 + Math.random() * 8);
    const rows = new Map();
    HEAVY.forEach(h => {
      const r = el(`<div class="pf-hrow"><span class="pf-ic">${S.artIcon(h.name)}</span><div class="pf-hn"><b></b><span></span></div>
        <div class="pf-hbar"><span class="t"><span class="f" style="display:block"></span></span><span class="c"></span><span class="m"></span></div></div>`);
      r.querySelector('.pf-hn b').textContent = h.name; r.querySelector('.pf-hn span').textContent = h.det;
      if (h.sys) r.appendChild(el(`<span class="pf-sys" title="Part of Windows">${S.icon('lock')}<span>Windows</span></span>`));
      else r.appendChild(S.ui.button('Quit', { kind: 'secondary', size: 's', onClick: () => quit(h, r) }));
      hl.appendChild(r); rows.set(h.id, r);
    });
    function quit(h, r) {
      h.quit = true; S.sfx.sweep();
      r.classList.add('gone');
      setTimeout(() => { r.remove(); }, 300);
      S.ui.toast(`${h.name} quit. ${S.fmt.bytes(h.mem * 1048576)} of memory freed.`, { kind: 'ok' });
      paintHeavy();
    }
    function paintHeavy() {
      let tot = 0, mem = 0;
      HEAVY.forEach(h => { if (h.quit) return; tot += h.cpu; mem += h.mem; const r = rows.get(h.id); const f = r.querySelector('.f');
        f.style.transform = `scaleX(${Math.min(1, h.cpu / 25).toFixed(3)})`; f.classList.toggle('hot', h.cpu > 12);
        r.querySelector('.c').textContent = h.cpu.toFixed(1) + '%'; r.querySelector('.m').textContent = h.mem >= 1024 ? (h.mem / 1024).toFixed(1) + ' GB' : h.mem + ' MB'; });
      tot = Math.min(97, tot + 4.2);
      cpuB.textContent = Math.round(tot) + '%';
      memB.textContent = (2.4 + mem / 1024).toFixed(1);
      hist.push(tot); while (hist.length > 40) hist.shift();
      const W = 280, H = 34, pts = hist.map((v, i) => [i / (hist.length - 1) * W, H - 2 - Math.max(0, Math.min(1, (v - 25) / 55)) * (H - 4)]);
      const d = pts.map((p, i) => (i ? 'L' : 'M') + p[0].toFixed(1) + ' ' + p[1].toFixed(1)).join(' ');
      pathL.setAttribute('d', d); pathA.setAttribute('d', d + ` L${W} ${H} L0 ${H} Z`);
    }
    paintHeavy();
    pane._tick = () => {
      HEAVY.forEach(h => { const drift = (Math.random() - .5) * h.base * .55; h.cpu = Math.max(.1, Math.min(h.base * 2.1, h.cpu * .55 + (h.base + drift) * .45 + (Math.random() < .06 ? h.base * 1.2 : 0))); h.mem = Math.max(60, Math.round(h.mem + (Math.random() - .5) * 14)); });
      paintHeavy();
    };
    return {};
  }

  /* ---------- maintenance ---------- */
  function buildMaint(pane, api) {
    pane.classList.add('pf-mt');
    const list = el('<div class="pf-list scroll-fade" style="padding-top:6px"></div>');
    const foot = el(`<div class="pf-mfoot"><span class="sum"></span><span class="note">${S.icon('undo')}A restore point is made first</span></div>`);
    const saAll = S.ui.check(false, v => { MAINT.forEach(m => m.sel = v); paint(); refreshPlan(); }, { label: 'Select all' });
    foot.prepend(saAll);
    /* one primary action on this screen: the orb below runs the plan */
    const runBtn = { disabled: false };
    pane.append(list, foot);
    const rowEls = new Map();
    MAINT.forEach(m => {
      const r = el(`<div class="pf-mrow"><span class="pf-mi">${S.icon(m.icon)}</span>
        <div class="pf-mn"><div class="t"><span></span>${m.restart ? '<span class="badge moderate" style="height:18px;font-size:10.5px">Restart needed</span>' : ''}</div><div class="d"></div></div>
        <div class="pf-mc"><small>Last run</small><span class="${m.last == null || m.last > 60 ? 'old' : ''}">${lastRunText(m.last)}</span></div>
        <div class="pf-mc" style="width:96px"><small>Takes</small><span>${m.est}</span></div>
        <div class="pf-mst"><span class="pf-cmd"></span></div></div>`);
      r.querySelector('.t span').textContent = m.name;
      r.querySelector('.d').textContent = m.desc; r.querySelector('.d').title = m.desc;
      const cmd = r.querySelector('.pf-cmd'); cmd.textContent = S.fmt.mid(m.cmd, 30); cmd.title = m.cmd; cmd.style.alignSelf = 'flex-start';
      const ck = S.ui.check(m.sel, v => { m.sel = v; paint(); refreshPlan(); }, { label: 'Select ' + m.name });
      r.prepend(ck);
      r.addEventListener('click', e => { if (e.target.closest('button') || flow.state !== 'results') return; ck.click(); });
      list.appendChild(r); rowEls.set(m.id, { r, ck });
    });
    function paint() {
      const sel = MAINT.filter(m => m.sel), n = sel.length;
      saAll.set(n === MAINT.length, n > 0 && n < MAINT.length);
      rowEls.forEach(({ ck }, id) => ck.set(MAINT.find(m => m.id === id).sel));
      const p = plan();
      foot.querySelector('.sum').innerHTML = `<b>${n}</b> of ${MAINT.length} tasks selected${p.changes ? `, plus <b>${p.changes}</b> startup change${p.changes === 1 ? '' : 's'}` : ''}`;
      runBtn.disabled = !p.n || flow.state !== 'results';
    }
    paint();
    function runAll(p) {
      runBtn.disabled = true;
      rowEls.forEach(({ r, ck }) => { ck.disabled = true; r.style.pointerEvents = 'none'; });
      const queue = [];
      if (p.changes) {
        // synthetic first row for startup and background changes
        const r = el(`<div class="pf-mrow"><span style="width:20px"></span><span class="pf-mi">${S.icon('startup')}</span><div class="pf-mn"><div class="t">Startup and background changes</div><div class="d"></div></div><div class="pf-mc"></div><div class="pf-mc" style="width:96px"></div><div class="pf-mst"></div></div>`);
        r.querySelector('.d').textContent = p.offItems.map(s => s.name).concat(p.bgOff ? [p.bgOff + ' background app' + (p.bgOff === 1 ? '' : 's')] : []).join(', ') || 'Startup items turned back on';
        list.prepend(r); queue.push({ r, w: 700, res: p.changes + ' change' + (p.changes === 1 ? '' : 's') + ' applied, undo in Settings' });
      }
      p.tasks.forEach(m => queue.push({ r: rowEls.get(m.id).r, w: m.w, res: m.res }));
      const total = queue.reduce((a, x) => a + x.w, 0) || 1, scale = runOpts.ms / total;
      queue.forEach(x => { x.r.classList.add('wait'); const st = x.r.querySelector('.pf-mst'); st.innerHTML = '<span class="lab">Waiting</span><span class="bar"><i></i></span>'; });
      list.scrollTop = 0;
      let i = 0;
      const next = () => {
        if (i >= queue.length || !pane.isConnected) return;
        const x = queue[i++], st = x.r.querySelector('.pf-mst'), lab = st.querySelector('.lab'), bar = st.querySelector('.bar i');
        x.r.classList.remove('wait'); x.r.classList.add('active');
        lab.innerHTML = '<span class="spin"></span><span class="pc">Running 0%</span>';
        const pc = lab.querySelector('.pc');
        const top = x.r.offsetTop - list.clientHeight / 2 + 30; list.scrollTo({ top: Math.max(0, top), behavior: S.state.reduceMotion ? 'auto' : 'smooth' });
        const dur = x.w * scale, t0 = performance.now();
        const step = now => {
          if (!pane.isConnected) return;
          const k = Math.min(1, (now - t0) / dur);
          bar.style.transform = `scaleX(${k})`; pc.textContent = 'Running ' + Math.round(k * 100) + '%';
          if (k < 1) requestAnimationFrame(step);
          else { x.r.classList.remove('active'); x.r.classList.add('done'); lab.innerHTML = S.icon('check') + '<span></span>'; lab.lastChild.textContent = x.res; lab.title = x.res; S.sfx.tick(1.6); next(); }
        };
        requestAnimationFrame(step);
      };
      next();
    }
    return { onPlan: paint, runAll };
  }

  /* ---------- presets ---------- */
  function buildPresets(pane) {
    pane.classList.add('pf-pre');
    PRESETS.forEach((p, pi) => {
      const prev = pi ? PRESETS[pi - 1].items : [];
      const c = el(`<div class="pf-card${p.rec ? ' pf-rec' : ''}">${p.rec ? '<span class="pf-recb">Recommended</span>' : ''}
        <div class="pf-ch"><span class="pf-lvl">${[1, 2, 3].map(n => `<i class="${n <= p.lvl ? 'on' : ''}" style="height:${6 + n * 5}px"></i>`).join('')}</span><div><h3>${p.name}</h3><p>${p.items.length} changes</p></div></div>
        <div class="pf-meta"><span class="pf-chip">${S.icon('clock')}${p.mins}</span><span class="pf-chip${p.restart ? ' warn' : ''}">${S.icon(p.restart ? 'refresh' : 'check')}${p.restart ? 'Restart needed' : 'No restart'}</span></div>
        <div style="font-size:12px;color:var(--t2);line-height:1.4;margin-bottom:8px">${S.esc(p.line)}</div>
        <div class="pf-incl"></div>
        ${p.dropped.length ? `<div class="pf-excl">Left out from the original preset: <b>${p.dropped.map(S.esc).join(', ')}</b></div>` : '<div class="pf-excl">Every item is Safe or Moderate. Each one can be undone.</div>'}
        <div class="pf-cf"><div class="pf-cprog"><span class="pl">Making a restore point…</span><span class="bar"><i></i></span></div><span class="pf-done">${S.icon('check')}Applied</span></div></div>`);
      const incl = c.querySelector('.pf-incl');
      p.items.forEach(id => {
        const row = el(`<div class="pf-inc${pi && !prev.includes(id) ? ' new' : ''}">${S.icon('check')}<span class="n"></span></div>`);
        row.querySelector('.n').textContent = TW[id][0];
        row.appendChild(S.ui.badge(TW[id][1] === 'safe' ? 'Safe' : 'Moderate', TW[id][1]));
        incl.appendChild(row);
      });
      const cf = c.querySelector('.pf-cf');
      const apply = S.ui.button('Apply ' + p.name, { kind: p.rec ? 'primary' : 'secondary', size: 's', onClick: () => confirm(p, c) });
      const undo = S.ui.button('Undo', { kind: 'ghost', size: 's', icon: 'undo', onClick: () => { c.classList.remove('applied'); undo.style.display = 'none'; S.ui.toast(`${p.name} preset undone. ${p.items.length} settings restored.`, { kind: 'info' }); } });
      undo.style.display = 'none'; undo.style.flex = 'none';
      cf.append(apply, undo);
      c._undo = undo;
      pane.appendChild(c);
      later(() => S.snowcap && c.isConnected && S.snowcap(c, 'flat'), 800 + pi * 120);
    });
  }
  function confirm(p, card) {
    const body = el(`<div class="pf-sheet"><p>${p.items.length} settings change. Clean My Windows makes a restore point first and logs each old value, so you can undo the whole preset from Undo history.</p><ul>
      <li>${S.icon('undo')}<span>Restore point “Before ${p.name} preset”</span></li>
      <li>${S.icon('shield')}<span>No Expert items. Security settings are not touched.</span></li>
      <li>${S.icon('refresh')}<span>${p.restart ? `${p.restart} of the changes finish after a restart.` : 'Nothing needs a restart.'}</span></li></ul></div>`);
    S.ui.sheet({ title: `Apply the ${p.name} preset?`, body, width: 440, actions: [{ label: 'Cancel' }, { label: 'Apply', kind: 'primary', onClick: () => applyPreset(p, card) }] });
  }
  function applyPreset(p, card) {
    card.classList.add('applying'); S.sfx.sweep();
    const bar = card.querySelector('.pf-cprog .bar i'), pl = card.querySelector('.pf-cprog .pl');
    const steps = ['Making a restore point…'].concat(p.items.map(id => TW[id][0] + '…'));
    const dur = S.state.reduceMotion ? 900 : 2600, t0 = performance.now();
    const step = now => {
      if (!card.isConnected) return;
      const k = Math.min(1, (now - t0) / dur);
      bar.style.transform = `scaleX(${k})`; pl.textContent = steps[Math.min(steps.length - 1, Math.floor(k * steps.length))];
      if (k < 1) requestAnimationFrame(step);
      else {
        card.classList.remove('applying'); card.classList.add('applied'); card._undo.style.display = '';
        S.sfx.found();
        if (S.recordRun) S.recordRun({ module: 'performance', title: p.name + ' preset', stats: [{ value: p.items.length, label: 'Settings changed' }], changes: p.items.map(id => [TW[id][0], id]) });
        if (p.restart) S.ui.toast(`${p.name} preset applied. Restart to finish ${p.restart} changes.`, { kind: 'info', action: { label: 'Restart now', onClick: () => S.ui.toast('Restart is simulated in the prototype.', { kind: 'info' }) } });
        else S.ui.toast(`${p.name} preset applied.`, { kind: 'ok' });
      }
    };
    requestAnimationFrame(step);
  }

  /* ---------- live ticker for heavy consumers ---------- */
  function startLive() {
    if (live) return;
    live = setInterval(() => {
      const pane = root.querySelector('.pf-opt');
      if (pane && pane._tick) pane._tick();
    }, 1000);
  }
  function stopLive() { clearInterval(live); live = 0; }
}

function unmount() {
  clearInterval(live); live = 0;
  timers.forEach(clearTimeout); timers = [];
  if (mo) { mo.disconnect(); mo = null; }
  flow = null; root0 = null;
}

S.register('performance', { mount, unmount });
})();
