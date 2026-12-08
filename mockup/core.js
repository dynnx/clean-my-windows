/* Spruce prototype v2: core.js (shell lane)
   window.S: router, state, theme, sound, holiday layer, components, review pane, module flow.
   Contract: docs/MOCKUP_API.md. Plain script, no modules, no network. */
(function () {
'use strict';
const S = window.S = window.S || {};
const $ = id => document.getElementById(id);
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const rnd = (a, b) => a + Math.random() * (b - a);
let uid = 0;
const nid = p => (p || 'u') + (++uid);

/* =========================================================== utilities */
S.esc = t => String(t == null ? '' : t).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
S.h = html => { const t = document.createElement('template'); t.innerHTML = String(html).trim(); return t.content.firstElementChild; };
S.css = text => { const st = document.createElement('style'); st.textContent = text; document.head.appendChild(st); return st; };

const ICONS = {
  smart: 'M4 4.5h16A1.5 1.5 0 0 1 21.5 6v9a1.5 1.5 0 0 1-1.5 1.5H4A1.5 1.5 0 0 1 2.5 15V6A1.5 1.5 0 0 1 4 4.5z M8.5 20h7 M12 16.5V20 M8.8 10.6l2.2 2.1 4.2-4.3',
  cleanup: 'M3.5 14a5.5 5.5 0 1 0 11 0a5.5 5.5 0 1 0-11 0 M13.8 7a3.2 3.2 0 1 0 6.4 0a3.2 3.2 0 1 0-6.4 0 M16 17a2.2 2.2 0 1 0 4.4 0a2.2 2.2 0 1 0-4.4 0 M6.4 12.4a3 3 0 0 1 2.2-1.9',
  protection: 'M12 2.8l7.5 3v5.6c0 4.6-3.2 8.4-7.5 9.8-4.3-1.4-7.5-5.2-7.5-9.8V5.8z M8.8 12l2.3 2.3 4.2-4.4',
  performance: 'M3.2 16.5a8.8 8.8 0 1 1 17.6 0 M12 16.5l4.2-5.2 M5.6 11.2l1.4.8 M12 7.4v1.6 M18.4 11.2l-1.4.8 M10.5 16.5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0',
  applications: 'M5 3.5h4A1.5 1.5 0 0 1 10.5 5v4A1.5 1.5 0 0 1 9 10.5H5A1.5 1.5 0 0 1 3.5 9V5A1.5 1.5 0 0 1 5 3.5z M15 3.5h4A1.5 1.5 0 0 1 20.5 5v4a1.5 1.5 0 0 1-1.5 1.5h-4A1.5 1.5 0 0 1 13.5 9V5A1.5 1.5 0 0 1 15 3.5z M5 13.5h4a1.5 1.5 0 0 1 1.5 1.5v4A1.5 1.5 0 0 1 9 20.5H5A1.5 1.5 0 0 1 3.5 19v-4A1.5 1.5 0 0 1 5 13.5z M13.5 17a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0-7 0',
  clutter: 'M3 8V18.5A1.5 1.5 0 0 0 4.5 20h15a1.5 1.5 0 0 0 1.5-1.5V10a1.5 1.5 0 0 0-1.5-1.5h-7.7L9.6 6H4.5A1.5 1.5 0 0 0 3 7.5z M6 3.5h5.5 M3 12h18',
  lens: 'M3.5 10.5a7 7 0 1 0 14 0a7 7 0 1 0-14 0 M15.6 15.6L20.8 20.8 M7 10.5a3.5 3.5 0 0 1 3.5-3.5 M10.5 10.5h0',
  /* tools (a toolbox) and installer (an arrow into a tray, with the tray's notch) are Icons.cs's paths */
  tools: 'M3.5 9h17v10.5a1 1 0 0 1-1 1h-15a1 1 0 0 1-1-1z M8.5 9V6a1.5 1.5 0 0 1 1.5-1.5h4A1.5 1.5 0 0 1 15.5 6v3 M3.5 13.5h7 M13.5 13.5h7 M10.5 12h3v3h-3z',
  installer: 'M12 3.5v10 M8 9.5l4 4 4-4 M3.5 14v4.5a1.5 1.5 0 0 0 1.5 1.5h14a1.5 1.5 0 0 0 1.5-1.5V14 M3.5 14h5l1 2h5l1-2h5',
  activity: 'M4.2 13.2A8 8 0 1 0 6.4 6.3 M3.8 4.6v3.6h3.6 M12 8v4.4l3 1.8',
  tweaks: 'M4 7h9 M17 7h3 M4 17h3 M11 17h9 M13 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M7 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M4 12h5 M13 12h7 M9 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0',
  check: 'M5 12.5l4.5 4.5L19 7.5',
  chevR: 'M9 5l7 7-7 7', chevL: 'M15 5l-7 7 7 7', chevD: 'M5 9l7 7 7-7', chevU: 'M5 15l7-7 7 7',
  x: 'M6 6l12 12 M18 6L6 18',
  plus: 'M12 5v14 M5 12h14',
  bulb: 'M9 18h6 M10 21h4 M12 3a6 6 0 0 0-3.6 10.8c.7.6 1.1 1.3 1.1 2.2h5c0-.9.4-1.6 1.1-2.2A6 6 0 0 0 12 3z',
  speaker: 'M4 9.5h3.5L12 5.5v13L7.5 14.5H4z M15.5 9a4.4 4.4 0 0 1 0 6 M18 6.6a8 8 0 0 1 0 10.8',
  mute: 'M4 9.5h3.5L12 5.5v13L7.5 14.5H4z M16 9.5l5 5 M21 9.5l-5 5',
  snow: 'M12 2.5v19 M3.8 7.25l16.4 9.5 M20.2 7.25L3.8 16.75 M9.5 4l2.5 2.5L14.5 4 M9.5 20l2.5-2.5 2.5 2.5 M4.2 10.6l3.4-.9-.9-3.4 M19.8 13.4l-3.4.9.9 3.4 M17.3 6.3l-.9 3.4 3.4.9 M6.7 17.7l.9-3.4-3.4-.9',
  gear: 'M12 8.6a3.4 3.4 0 1 0 0 6.8a3.4 3.4 0 1 0 0-6.8z M19.4 13.5l1.6 1.2-1.8 3.1-1.9-.7a7.4 7.4 0 0 1-1.9 1.1l-.3 2h-3.6l-.3-2a7.4 7.4 0 0 1-1.9-1.1l-1.9.7-1.8-3.1 1.6-1.2a7.6 7.6 0 0 1 0-3l-1.6-1.2 1.8-3.1 1.9.7a7.4 7.4 0 0 1 1.9-1.1l.3-2h3.6l.3 2a7.4 7.4 0 0 1 1.9 1.1l1.9-.7 1.8 3.1-1.6 1.2a7.6 7.6 0 0 1 0 3z',
  cpu: 'M7 7h10v10H7z M10 10h4v4h-4z M9.5 3.5V7 M14.5 3.5V7 M9.5 17v3.5 M14.5 17v3.5 M3.5 9.5H7 M3.5 14.5H7 M17 9.5h3.5 M17 14.5h3.5',
  memory: 'M3.5 7.5h17v9h-17z M7 10.5v3 M10.5 10.5v3 M14 10.5v3 M17.5 10.5v3 M6 16.5v3 M18 16.5v3',
  disk: 'M4 6.5C4 5 7.6 3.8 12 3.8S20 5 20 6.5v11c0 1.5-3.6 2.7-8 2.7S4 19 4 17.5z M4 6.5c0 1.5 3.6 2.7 8 2.7s8-1.2 8-2.7 M4 12c0 1.5 3.6 2.7 8 2.7s8-1.2 8-2.7',
  net: 'M8 4v15 M4.5 7.5L8 4l3.5 3.5 M16 20V5 M12.5 16.5L16 20l3.5-3.5',
  battery: 'M3 7.5h15v9H3z M21 10.5v3',
  folder: 'M3 7.5V18a1.5 1.5 0 0 0 1.5 1.5h15A1.5 1.5 0 0 0 21 18V9.5A1.5 1.5 0 0 0 19.5 8h-7.7L9.6 5.5H4.5A1.5 1.5 0 0 0 3 7z',
  file: 'M6.5 3h7.5l4.5 4.5V20a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z M14 3v4.5h4.5',
  trash: 'M4.5 6.5h15 M9.5 6.5V4.5h5v2 M6.5 6.5l1 13.5h9l1-13.5 M10 10.5v6 M14 10.5v6',
  shield: 'M12 2.8l7.5 3v5.6c0 4.6-3.2 8.4-7.5 9.8-4.3-1.4-7.5-5.2-7.5-9.8V5.8z',
  clock: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M12 7v5l3.5 2',
  undo: 'M9 14L4 9l5-5 M4 9h10.5a5.5 5.5 0 0 1 0 11H11',
  download: 'M12 3.5v12 M7 11l5 5 5-5 M4.5 20.5h15',
  bell: 'M6.5 16.5V11a5.5 5.5 0 0 1 11 0v5.5l1.5 1.5H5z M10 20.5h4',
  info: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M12 11v5.5 M12 7.6v.4',
  warn: 'M12 3.5l9.5 16.5h-19z M12 10v4.5 M12 17.3v.3',
  lock: 'M6 10.5h12v10H6z M8.5 10.5V7.5a3.5 3.5 0 0 1 7 0v3 M12 14.5v2.5',
  rocket: 'M14.5 4.5c3-1.3 5-1 5-1s.3 2-1 5L13 14l-3-3z M10 11l-4 .5-2 2.5 4 1 M13 14l-.5 4-2.5 2-1-4 M15.5 8.5h0',
  power: 'M12 3v8 M7 5.8a8 8 0 1 0 10 0',
  startup: 'M4 19.5h16 M12 16V4 M7.5 8.5L12 4l4.5 4.5',
  globe: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M3.5 12h17 M12 3.5c2.5 2.6 3.5 5.4 3.5 8.5s-1 5.9-3.5 8.5c-2.5-2.6-3.5-5.4-3.5-8.5s1-5.9 3.5-8.5z',
  photo: 'M4 5h16v14H4z M4 15.5l4.5-4.5 4 4 2.5-2.5L20 17 M14.5 9a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0',
  music: 'M9 18V5.5l11-2V16 M4 18a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0 M15 16a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0',
  video: 'M3.5 6h12v12h-12z M15.5 10l5-3v10l-5-3',
  archive: 'M3.5 4.5h17v4h-17z M5 8.5v11h14v-11 M10 12h4',
  code: 'M8.5 7.5L4 12l4.5 4.5 M15.5 7.5L20 12l-4.5 4.5 M13.5 5l-3 14',
  game: 'M7 8h10a4 4 0 0 1 4 4v1.5a3 3 0 0 1-5.4 1.8L14.5 14h-5l-1.1 1.3A3 3 0 0 1 3 13.5V12a4 4 0 0 1 4-4z M7.5 10.5v3 M6 12h3 M16 11h.01 M17.5 13h.01',
  user: 'M12 3.5a4 4 0 1 0 0 8a4 4 0 1 0 0-8z M4.5 20.5c.8-3.8 3.8-6 7.5-6s6.7 2.2 7.5 6',
  eye: 'M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0',
  refresh: 'M20 5v5h-5 M4 19v-5h5 M5.6 9a7 7 0 0 1 12.6-1.6L20 10 M18.4 15a7 7 0 0 1-12.6 1.6L4 14',
  sliders: 'M4 7h9 M17 7h3 M4 17h3 M11 17h9 M13 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M7 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0',
  calendar: 'M4 6h16v14H4z M4 10h16 M8 3.5V7 M16 3.5V7',
  ban: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M6 6l12 12',
  heart: 'M12 20s-7.5-4.6-7.5-10A4.3 4.3 0 0 1 12 7.6 4.3 4.3 0 0 1 19.5 10c0 5.4-7.5 10-7.5 10z',
  share: 'M12 3.5v11 M7.5 8L12 3.5 16.5 8 M5 12.5V19a1.5 1.5 0 0 0 1.5 1.5h11A1.5 1.5 0 0 0 19 19v-6.5',
  more: 'M5 12h.01 M12 12h.01 M19 12h.01',
  sort: 'M7 4v16 M4 7l3-3 3 3 M17 20V4 M14 17l3 3 3-3',
  gift: 'M4 9.5h16v4H4z M5.5 13.5v7h13v-7 M12 9.5v11 M12 9.5C10 9.5 7.5 8.5 7.5 6.5a2 2 0 0 1 4.5-.5c0 1.5 0 3.5 0 3.5z M12 9.5c2 0 4.5-1 4.5-3a2 2 0 0 0-4.5-.5',
  tree: 'M12 2.5l5 6.5h-2.5l4 5.5h-3l4 5H4.5l4-5h-3l4-5.5H7z M12 20v2'
};
S.icons = ICONS;
S.icon = (nameOrD, cls) => {
  if (nameOrD && String(nameOrD).trim().startsWith('<')) return nameOrD;
  const d = ICONS[nameOrD] || nameOrD || ICONS.file;
  return `<svg viewBox="0 0 24 24" class="${cls || ''}" aria-hidden="true"><path d="${d}"/></svg>`;
};

/* Brief 2's 3D badge: a coloured rounded hexagon (or a shield) with depth (a darker copy 1.6 px below), a lit top,
   a glossy upper half, a pale rim and a white glyph, on a soft drop shadow in its own colour. Used by the hero feature
   rows (30 px), the My Tools / My Activity cards (36 px) and the tool panels. The App's GridPageStyle.Badge draws the
   same. S.badge3d(icon, hue, {size, shape:'hex'|'shield', cls}) → HTML string. */
const hexPath = (() => {
  const cx = 20, cy = 20.4, R = 17.6, r = 4.6, pts = [];
  for (let k = 0; k < 6; k++) { const a = (-90 + 60 * k) * Math.PI / 180; pts.push([cx + R * Math.cos(a), cy + R * Math.sin(a)]); }
  const f = n => n.toFixed(2);
  let d = '';
  pts.forEach((p, k) => {
    const a = pts[(k + 5) % 6], b = pts[(k + 1) % 6];
    const la = Math.hypot(p[0] - a[0], p[1] - a[1]), t = r / la;
    const p1 = [p[0] + (a[0] - p[0]) * t, p[1] + (a[1] - p[1]) * t], p2 = [p[0] + (b[0] - p[0]) * t, p[1] + (b[1] - p[1]) * t];
    d += (k ? 'L' : 'M') + f(p1[0]) + ' ' + f(p1[1]) + 'Q' + f(p[0]) + ' ' + f(p[1]) + ' ' + f(p2[0]) + ' ' + f(p2[1]);
  });
  return d + 'Z';
})();
const SHIELD_PATH = 'M20 2.8C24.4 4.8 28.9 5.8 33.3 6.2C34.1 6.3 34.7 7 34.7 7.8V18.4C34.7 27 28.6 33.4 20.6 36.6C20.2 36.8 19.8 36.8 19.4 36.6C11.4 33.4 5.3 27 5.3 18.4V7.8C5.3 7 5.9 6.3 6.7 6.2C11.1 5.8 15.6 4.8 20 2.8Z';
S.badgeShape = icon => (['shield', 'lock', 'protection'].includes(icon) ? 'shield' : 'hex');
S.badge3d = (icon, hue, o) => {
  o = o || {};
  const id = nid('b3'), size = o.size || 36, shape = o.shape || S.badgeShape(icon);
  const d = shape === 'shield' ? SHIELD_PATH : hexPath;
  const g = shape === 'shield' && icon === 'shield' ? ICONS.check : (ICONS[icon] || icon || ICONS.check);
  const hi = mixHex(hue, '#ffffff', .34), lo = mixHex(hue, '#000000', .3), edge = mixHex(hue, '#000000', .55);
  return `<span class="b3d ${o.cls || ''}" style="width:${size}px;height:${size}px;--b3:${hue}"><svg viewBox="0 0 40 40" aria-hidden="true">
    <defs><linearGradient id="${id}f" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${hi}"/><stop offset=".55" stop-color="${hue}"/><stop offset="1" stop-color="${lo}"/></linearGradient>
    <linearGradient id="${id}r" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".75"/><stop offset=".5" stop-color="#fff" stop-opacity=".16"/><stop offset="1" stop-color="#fff" stop-opacity=".05"/></linearGradient>
    <linearGradient id="${id}g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".55"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient>
    <clipPath id="${id}c"><path d="${d}"/></clipPath></defs>
    <path d="${d}" fill="${edge}" transform="translate(0 1.6)"/>
    <path d="${d}" fill="url(#${id}f)"/>
    <ellipse cx="20" cy="7" rx="17" ry="11" fill="url(#${id}g)" clip-path="url(#${id}c)" opacity=".7"/>
    <path d="${d}" fill="none" stroke="url(#${id}r)" stroke-width="1"/>
    <g transform="translate(9.6 10.2) scale(.866)" fill="none" stroke-linecap="round" stroke-linejoin="round"><path d="${g}" stroke="${edge}" stroke-opacity=".45" stroke-width="2.6" transform="translate(0 .9)"/><path d="${g}" stroke="#fff" stroke-width="2.3"/></g>
  </svg></span>`;
};

/* =========================================================== format */
S.fmt = {
  bytes(n) {
    n = Number(n) || 0;
    const u = ['B', 'KB', 'MB', 'GB', 'TB']; let i = 0;
    while (n >= 1024 && i < u.length - 1) { n /= 1024; i++; }
    let s;
    if (i <= 1) s = Math.round(n).toString();
    else if (i === 2) s = n >= 100 ? Math.round(n).toString() : n.toFixed(1).replace(/\.0$/, '');
    else s = n >= 100 ? n.toFixed(0) : n.toFixed(2);
    return s + ' ' + u[i];
  },
  num(n) { return Math.round(Number(n) || 0).toLocaleString('en-US'); },
  ago(date) {
    const t = date instanceof Date ? date.getTime() : (typeof date === 'number' ? date : Date.parse(date));
    if (!isFinite(t)) return String(date || '');
    const s = Math.max(0, (S.now().getTime() - t) / 1000);
    const f = (v, w) => `${v} ${w}${v === 1 ? '' : 's'} ago`;
    if (s < 60) return 'just now';
    if (s < 3600) return f(Math.floor(s / 60), 'minute');
    if (s < 86400) return f(Math.floor(s / 3600), 'hour');
    const d = Math.floor(s / 86400);
    if (d === 1) return 'yesterday';
    if (d < 14) return f(d, 'day');
    if (d < 60) return f(Math.floor(d / 7), 'week');
    if (d < 365) return f(Math.floor(d / 30), 'month');
    return f(Math.floor(d / 365), 'year');
  },
  mid(str, n) { str = String(str); n = n || 70; if (str.length <= n) return str; const a = Math.ceil((n - 1) * .45), b = n - 1 - a; return str.slice(0, a) + '…' + str.slice(-b); },
  pct(f) { return Math.round((Number(f) || 0) * 100) + '%'; }
};

/* =========================================================== modules */
/* Colour sets in the structure of the CleanMyMac 2024 Smart Care backdrop (sampled from the reference): one continuous
   field behind sidebar and content, bright and saturated at the top centre (top), a slightly bluer base down the left
   (left), a darker top-left corner (corner), falling off fast to a very deep tone at the bottom right (deep).
   glow = the soft light behind the art; btn1/btn2 = the Scan button's rim / centre; tile1/tile2 = feature tiles.
   Smart Care uses the sampled violets; every other module is the same set turned to its own hue.
   2026-12-08 redesign: each module turned to the brief's hue (Smart Care violet, Cleanup emerald, Protection
   magenta-plum, Performance burnt amber, Applications royal indigo, My Clutter teal, My Tools slate-violet, App Installer
   cobalt); Space Lens and Tweaks take their parent's colours. Values copied from the shell lane's palette.json.
   The App reads the same values from Spruce.Presentation ModuleCatalog. Keep the two in step. */
const PAL = {
  smart: { normal: { top: '#612091', left: '#4A1B8A', corner: '#260E58', deep: '#10033D', glow: '#8A3FC0', btn1: '#BE2EDA', btn2: '#5C1886', tile1: '#B98AF4', tile2: '#7440D2' } },
  cleanup: { normal: { top: '#186340', left: '#155E31', corner: '#105624', deep: '#043C0E', glow: '#42BD84', btn1: '#32D6B4', btn2: '#1B8357', tile1: '#8DF1B5', tile2: '#44CE6F' } },
  protection: { normal: { top: '#912062', left: '#8A1B6D', corner: '#580E4C', deep: '#3D0339', glow: '#C03F89', btn1: '#DA2E65', btn2: '#861853', tile1: '#F48AD6', tile2: '#D240B5' } },
  performance: { normal: { top: '#81401D', left: '#7B2C18', corner: '#5C170F', deep: '#400303', glow: '#C37449', btn1: '#DC9D39', btn2: '#8D4719', tile1: '#F6B09B', tile2: '#D55E4B' } },
  applications: { normal: { top: '#202D91', left: '#1B398A', corner: '#0E2958', deep: '#031E3D', glow: '#3F4DC0', btn1: '#472EDA', btn2: '#182086', tile1: '#8AA4F4', tile2: '#4071D2' } },
  clutter: { normal: { top: '#186161', left: '#145C51', corner: '#105645', deep: '#043C28', glow: '#42BCBD', btn1: '#32ABD6', btn2: '#1B7F83', tile1: '#8DF1E4', tile2: '#44CEB0' } },
  lens: { normal: { top: '#186161', left: '#145C51', corner: '#105645', deep: '#043C28', glow: '#42BCBD', btn1: '#32ABD6', btn2: '#1B7F83', tile1: '#8DF1E4', tile2: '#44CEB0' } },
  tweaks: { normal: { top: '#43357C', left: '#333075', corner: '#1C1E4A', deep: '#0E1332', glow: '#6858A7', btn1: '#804FB9', btn2: '#3D2D71', tile1: '#A39EE0', tile2: '#5C5DB6' } },
  tools: { normal: { top: '#43357C', left: '#333075', corner: '#1C1E4A', deep: '#0E1332', glow: '#6858A7', btn1: '#804FB9', btn2: '#3D2D71', tile1: '#A39EE0', tile2: '#5C5DB6' } },
  installer: { normal: { top: '#205591', left: '#1B608A', corner: '#0E4358', deep: '#03323D', glow: '#3F7AC0', btn1: '#2E51DA', btn2: '#184786', tile1: '#8AC9F4', tile2: '#40A4D2' } },
  activity: { normal: { top: '#43357C', left: '#333075', corner: '#1C1E4A', deep: '#0E1332', glow: '#6858A7', btn1: '#804FB9', btn2: '#3D2D71', tile1: '#A39EE0', tile2: '#5C5DB6' } },
};
/* Brief 2 (owner 2026-12-08, "do what I said"): each tab's full-window background, exactly as written. My Activity
   (not in the brief) and Tweaks (opened from My Tools) use the My Tools gradient. glow = the colour the Scan button
   and the hero badges' light take (the gradient's centre stop). */
const BG = {
  smart: ['radial-gradient(circle at 45% 45%, #7B1FA2 0%, #3E126B 55%, #230A42 100%)', '#7B1FA2'],
  cleanup: ['radial-gradient(circle at 45% 45%, #1E7E3E 0%, #0E4D23 55%, #072B13 100%)', '#1E7E3E'],
  protection: ['radial-gradient(circle at 45% 45%, #8E1B5E 0%, #520D36 55%, #2E061E 100%)', '#8E1B5E'],
  performance: ['radial-gradient(circle at 45% 45%, #A6430F 0%, #5E2206 55%, #361202 100%)', '#A6430F'],
  applications: ['radial-gradient(circle at 45% 45%, #243B9E 0%, #13205E 55%, #0A1138 100%)', '#243B9E'],
  clutter: ['radial-gradient(circle at 45% 45%, #117575 0%, #084747 55%, #042929 100%)', '#117575'],
  lens: ['radial-gradient(circle at 45% 45%, #117575 0%, #084747 55%, #042929 100%)', '#117575'],
  tools: ['linear-gradient(180deg, #241B35 0%, #191326 100%)', '#5B4A86'],
  tweaks: ['linear-gradient(180deg, #241B35 0%, #191326 100%)', '#5B4A86'],
  activity: ['linear-gradient(180deg, #241B35 0%, #191326 100%)', '#5B4A86'],
  installer: ['radial-gradient(circle at 50% 20%, #1D357A 0%, #0F172A 100%)', '#2B4FB0']
};
S.bg = BG;
/* one bright hue per module for 3D badges that stand for a module (My Activity, recommendations) */
S.modHue = id => ({ smart: '#A855F7', cleanup: '#22C55E', protection: '#EC4899', performance: '#F97316', applications: '#3B82F6', clutter: '#14B8A6', lens: '#14B8A6', installer: '#3B82F6', tools: '#8B5CF6', tweaks: '#8B5CF6', activity: '#8B5CF6' })[id] || '#8B5CF6';
const P3 = p => [p.deep, p.left, p.top];
S.modules = [
  { id: 'smart', name: 'Smart Care', group: 'main', icon: ICONS.smart },
  { id: 'cleanup', name: 'Cleanup', group: 'main', icon: ICONS.cleanup },
  { id: 'protection', name: 'Protection', group: 'main', icon: ICONS.protection },
  { id: 'performance', name: 'Performance', group: 'main', icon: ICONS.performance },
  { id: 'applications', name: 'Applications', group: 'main', icon: ICONS.applications },
  { id: 'clutter', name: 'My Clutter', group: 'main', icon: ICONS.clutter },
  { id: 'lens', name: 'Space Lens', group: 'main', icon: ICONS.lens },
  { id: 'installer', name: 'App Installer', group: 'main', icon: ICONS.installer },
  /* brief 2: the bottom utilities, under a clear gap */
  { id: 'tools', name: 'My Tools', group: 'util', icon: ICONS.tools },
  { id: 'activity', name: 'My Activity', group: 'util', icon: ICONS.activity },
  /* not in the sidebar: Tweaks opens from a My Tools card. parent = the sidebar row that stays selected while it shows. */
  { id: 'tweaks', name: 'Tweaks', group: 'hidden', parent: 'tools', icon: ICONS.tweaks }
];
/* the ten sidebar rows in order (main, then util); Ctrl+1..9 and Ctrl+0 follow it */
S.sideModules = () => S.modules.filter(m => m.group === 'main').concat(S.modules.filter(m => m.group === 'util'));
S.modules.forEach(m => { m.pal = PAL[m.id]; m.colors = { normal: P3(m.pal.normal), holiday: P3(m.pal.normal) }; });
const modById = id => S.modules.find(m => m.id === id);
S.module = modById;

/* =========================================================== events + state */
const handlers = {};
S.on = (evt, fn) => { (handlers[evt] = handlers[evt] || []).push(fn); return () => { handlers[evt] = (handlers[evt] || []).filter(f => f !== fn); }; };
S.emit = (evt, data) => (handlers[evt] || []).slice().forEach(fn => { try { fn(data); } catch (e) { console.error(e); } });

const LS = 'spruce.v2.';
const store = {
  get(k, d) { try { const v = localStorage.getItem(LS + k); return v == null ? d : JSON.parse(v); } catch (e) { return d; } },
  set(k, v) { try { localStorage.setItem(LS + k, JSON.stringify(v)); } catch (e) { /* storage blocked: keep in memory */ } }
};
S.store = store;

const qs = new URLSearchParams(location.search);
S.query = qs;
const fixedDate = qs.get('date') ? new Date(qs.get('date') + 'T09:41:00') : null;
S.now = () => (fixedDate && isFinite(fixedDate) ? new Date(fixedDate.getTime() + (performance.now() | 0)) : new Date());

const mqRM = window.matchMedia ? matchMedia('(prefers-reduced-motion: reduce)') : null;
S.state = {
  holidayMode: store.get('holidayMode', 'auto'),
  holiday: false,
  snow: store.get('snow', true),
  soundOn: store.get('soundOn', true),
  reduceMotion: false,
  motionFollowsSystem: store.get('motionFollowsSystem', true),
  reduceMotionPref: store.get('reduceMotionPref', false)
};
if (['auto', 'on', 'off'].includes(qs.get('holiday'))) S.state.holidayMode = qs.get('holiday');
if (qs.get('sound') === '0') S.state.soundOn = false;
if (qs.get('snow') === '0') S.state.snow = false;

function holidayActive() {
  const m = S.state.holidayMode;
  if (m === 'on') return true;
  if (m === 'off') return false;
  const d = S.now(); return d.getMonth() === 11 || (d.getMonth() === 0 && d.getDate() <= 6);
}
S.isHolidaySeason = () => { const d = S.now(); return d.getMonth() === 11 || (d.getMonth() === 0 && d.getDate() <= 6); };
function computeRM() {
  if (qs.get('rm') === '1') return true;
  return S.state.motionFollowsSystem ? !!(mqRM && mqRM.matches) : !!S.state.reduceMotionPref;
}
S.state.holiday = holidayActive();
S.state.reduceMotion = computeRM();

const THEME_KEYS = ['holidayMode', 'holiday', 'snow', 'reduceMotion', 'motionFollowsSystem', 'reduceMotionPref'];
S.set = (key, value) => {
  S.state[key] = value;
  if (!['holiday', 'reduceMotion'].includes(key)) store.set(key, value);
  if (key === 'holidayMode') S.state.holiday = holidayActive();
  if (key === 'motionFollowsSystem' || key === 'reduceMotionPref') S.state.reduceMotion = computeRM();
  if (THEME_KEYS.includes(key)) { applyTheme(); S.emit('theme', S.state); }
  S.emit('state', { key, value });
};
if (mqRM && mqRM.addEventListener) mqRM.addEventListener('change', () => { S.state.reduceMotion = computeRM(); applyTheme(); S.emit('theme', S.state); });

/* =========================================================== sound */
S.sfx = (() => {
  let ac = null, out = null, rev = null, noiseBuf = null, unlocked = false, lastTick = 0;
  const N = n => 440 * Math.pow(2, (n - 69) / 12);
  function impulse(sec, decay) {
    const sr = ac.sampleRate, len = Math.floor(sr * sec), pre = Math.floor(sr * .014);
    const b = ac.createBuffer(2, len, sr);
    for (let ch = 0; ch < 2; ch++) {
      const d = b.getChannelData(ch); let y = 0;
      for (let i = 0; i < len; i++) {
        if (i < pre) { d[i] = 0; continue; }
        const k = (i - pre) / (len - pre);
        const x = (Math.random() * 2 - 1) * Math.pow(1 - k, decay);
        const a = .9 - .75 * k; // darker as it decays
        y += a * (x - y); d[i] = y;
      }
    }
    return b;
  }
  function init() {
    ac = new (window.AudioContext || window.webkitAudioContext)();
    const comp = ac.createDynamicsCompressor();
    comp.threshold.value = -24; comp.knee.value = 18; comp.ratio.value = 3.2; comp.attack.value = .003; comp.release.value = .25;
    const master = ac.createGain(); master.gain.value = .5;
    const shelf = ac.createBiquadFilter(); shelf.type = 'highshelf'; shelf.frequency.value = 8500; shelf.gain.value = -4;
    out = ac.createGain();
    out.connect(shelf); shelf.connect(comp); comp.connect(master); master.connect(ac.destination);
    const conv = ac.createConvolver(); conv.buffer = impulse(2.6, 2.8);
    const hp = ac.createBiquadFilter(); hp.type = 'highpass'; hp.frequency.value = 280;
    const wet = ac.createGain(); wet.gain.value = .3;
    rev = ac.createGain();
    rev.connect(hp); hp.connect(conv); conv.connect(wet); wet.connect(comp);
    noiseBuf = ac.createBuffer(1, ac.sampleRate * 2, ac.sampleRate);
    const d = noiseBuf.getChannelData(0); for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
  }
  const ready = () => {
    if (!S.state.soundOn || !unlocked) return false;
    try { if (!ac) init(); if (ac.state === 'suspended') ac.resume(); } catch (e) { return false; }
    return true;
  };
  function bus(pan, send) {
    const g = ac.createGain(); let node = g;
    if (pan && ac.createStereoPanner) { const p = ac.createStereoPanner(); p.pan.value = pan; g.connect(p); node = p; g._pan = p; }
    node.connect(out);
    if (send) { const s = ac.createGain(); s.gain.value = send; node.connect(s); s.connect(rev); }
    return g;
  }
  function env(g, t, a, peak, dec) { g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(peak, t + a); g.gain.exponentialRampToValueAtTime(.0001, t + a + dec); }
  function tone(f, t, dur, peak, o) {
    o = o || {};
    const osc = ac.createOscillator(), g = bus(o.pan || 0, o.send == null ? .22 : o.send);
    osc.type = o.type || 'sine'; osc.frequency.setValueAtTime(f, t);
    if (o.to) osc.frequency.exponentialRampToValueAtTime(o.to, t + (o.glide || dur));
    if (o.detune) osc.detune.value = o.detune;
    let src = osc;
    if (o.lp) { const lp = ac.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.setValueAtTime(o.lp, t); if (o.lpTo) lp.frequency.exponentialRampToValueAtTime(o.lpTo, t + dur); osc.connect(lp); src = lp; }
    env(g, t, o.attack || .004, peak, dur); src.connect(g); osc.start(t); osc.stop(t + (o.attack || .004) + dur + .05);
  }
  function noise(t, dur, peak, f0, f1, o) {
    o = o || {};
    const s = ac.createBufferSource(); s.buffer = noiseBuf; s.loop = true;
    const bf = ac.createBiquadFilter(); bf.type = o.type || 'bandpass'; bf.Q.value = o.q || 1;
    bf.frequency.setValueAtTime(f0, t); bf.frequency.exponentialRampToValueAtTime(f1, t + dur);
    const g = bus(o.pan || 0.0001, o.send == null ? .15 : o.send);
    const af = o.attackFrac == null ? .35 : o.attackFrac;
    env(g, t, dur * af, peak, dur * (1 - af));
    if (o.panTo != null && g._pan) g._pan.pan.linearRampToValueAtTime(o.panTo, t + dur);
    s.connect(bf); bf.connect(g); s.start(t, Math.random()); s.stop(t + dur + .05);
  }
  const bell = (f, t, peak, dur, pan) => [[1, 1, 1], [2.0, .42, .6], [2.76, .3, .45], [5.4, .1, .22], [8.93, .04, .12]].forEach(([m, a, dd]) => tone(f * m, t, dur * dd, peak * a, { pan, send: .35 }));
  const marimba = (f, t, peak, pan) => { tone(f, t, .55, peak, { pan, send: .25 }); tone(f * 4, t, .07, peak * .28, { pan, send: .1 }); tone(f * 10, t, .012, peak * .12, { pan, send: 0 }); };
  const celesta = (f, t, peak, pan) => { tone(f, t, 1.3, peak, { pan, send: .4 }); tone(f * 2, t, .45, peak * .32, { pan, send: .3 }); tone(f * 3.01, t, .2, peak * .12, { pan, send: .2 }); tone(f * 8, t, .015, peak * .1, { type: 'triangle', pan, send: 0 }); };
  const glock = (f, t, peak, pan) => [[1, 1, 1.6], [2.76, .35, .5], [5.4, .14, .22]].forEach(([m, a, d]) => tone(f * m, t, d, peak * a, { pan, send: .45 }));
  const pluck = (f, t, peak, pan) => tone(f, t, .38, peak, { type: 'triangle', lp: 2800, lpTo: 380, pan, send: .2 });
  const thump = (t, peak) => tone(150, t, .26, peak, { to: 46, glide: .2, send: .05 });
  const sleigh = (t, len, peak) => {
    const shakes = Math.max(3, Math.round(len / .07));
    for (let i = 0; i < shakes; i++) {
      const tt = t + (i / shakes) * len + rnd(-.008, .008), acc = (i % 3 === 0 ? 1 : .65) * peak;
      [2870, 4110, 5340, 7620].forEach(f => tone(f * rnd(.97, 1.03), tt, rnd(.06, .13), acc * rnd(.5, 1), { pan: rnd(-.3, .3), send: .3 }));
      noise(tt, .05, acc * .55, 7500, 9500, { type: 'highpass', q: .7, attackFrac: .1, send: .2 });
    }
  };
  const once = fn => (...a) => { if (!ready()) return; try { fn(ac.currentTime + .005, ...a); } catch (e) { /* audio is decorative */ } };
  const hol = () => S.state.holiday;

  const api = {
    N,
    unlock() { unlocked = true; if (S.state.soundOn) ready(); },
    get unlocked() { return unlocked; },
    tock: once(t => { tone(N(88), t, .05, .085, { type: 'sine', send: .12 }); tone(N(76), t, .035, .03, { type: 'triangle', send: 0 }); noise(t, .03, .035, 2600, 1800, { q: 3, attackFrac: .1, send: .05 }); }),
    tick: once((t, mul) => {
      const now = performance.now(); if (now - lastTick < 125) return; lastTick = now;
      tone(2300 * (mul || 1) * rnd(.88, 1.15), t, .022, .02, { pan: rnd(-.35, .35), send: .08 });
    }),
    select: once(t => { tone(900, t, .07, .05, { to: 1400, glide: .04, send: .12 }); tone(N(91), t + .01, .03, .018, { send: .05 }); }),
    toggle: once((t, on) => {
      if (on) { tone(N(81), t, .05, .05, { send: .1 }); tone(N(88), t + .045, .07, .06, { send: .15 }); }
      else { tone(N(86), t, .05, .05, { send: .1 }); tone(N(79), t + .045, .07, .045, { send: .12 }); }
    }),
    open: once(t => { noise(t, .22, .045, 700, 2600, { q: .8, attackFrac: .6, send: .2 }); tone(N(84), t + .06, .5, .028, { send: .5 }); }),
    close: once(t => { noise(t, .18, .035, 2400, 700, { q: .8, attackFrac: .2, send: .15 }); }),
    scan: once(t => {
      noise(t, .62, .15, 400, 3000, { q: .9, attackFrac: .55, send: .3 });
      noise(t + .1, .5, .03, 4000, 9000, { type: 'highpass', q: .5, attackFrac: .6, send: .4 });
      thump(t, .24);
      tone(N(64), t + .02, .5, .025, { send: .5 }); tone(N(71), t + .08, .5, .02, { send: .5 });
      if (hol()) sleigh(t + .06, .42, .045);
    }),
    found: once(t => {
      if (hol()) { glock(N(76), t, .12); celesta(N(76), t, .1); glock(N(83), t + .18, .12); celesta(N(83), t + .18, .11); }
      else { bell(N(76), t, .09, 1.1, -.15); marimba(N(76), t, .1, -.15); bell(N(83), t + .18, .09, 1.3, .15); marimba(N(83), t + .18, .1, .15); }
    }),
    sweep: once(t => {
      noise(t, .5, .12, 900, 5200, { q: .7, pan: -.85, panTo: .85, attackFrac: .4, send: .25 });
      noise(t + .03, .48, .05, 2500, 8000, { type: 'highpass', q: .6, pan: -.7, panTo: .9, attackFrac: .5, send: .25 });
      if (hol()) sleigh(t + .32, .2, .025);
    }),
    done: once(t => {
      if (hol()) {
        // original 4-bar jingle in 3/4 (not a carol): celesta lead, pizzicato bass, sleigh bells
        const b = .27;
        const mel = [[67, 0], [76, 1], [74, 2], [72, 2.5], [69, 3], [77, 4], [76, 5], [74, 5.5], [71, 6], [74, 6.5], [79, 7], [77, 8], [74, 8.5], [76, 9], [79, 9.5], [84, 10]];
        mel.forEach(([n, d], i) => celesta(N(n), t + d * b, i === mel.length - 1 ? .13 : .1, (i % 2 ? .12 : -.12)));
        [[64, 10], [67, 10]].forEach(([n, d]) => celesta(N(n), t + d * b, .05));
        [[48, 0], [55, 1.5], [53, 3], [57, 4.5], [55, 6], [50, 7.5], [48, 9], [43, 10], [36, 10.02]].forEach(([n, d]) => pluck(N(n), t + d * b, .12));
        [0, 1.5, 3, 4.5, 6, 7.5, 9].forEach(d => sleigh(t + d * b, .16, .022));
        sleigh(t + 10 * b, .5, .03);
        noise(t + 10 * b, 1.6, .02, 6000, 9500, { type: 'highpass', q: .5, attackFrac: .2, send: .6 });
      } else {
        [72, 76, 79, 84].forEach((n, i) => bell(N(n), t + i * .11, .085, 1.6, -.3 + i * .2));
        [72, 76, 79, 84].forEach((n, i) => marimba(N(n), t + i * .11, .05, -.3 + i * .2));
        tone(N(60), t + .33, 1.2, .03, { type: 'triangle', attack: .08, send: .5 });
        noise(t + .4, 1.1, .022, 6000, 9500, { type: 'highpass', q: .5, attackFrac: .25, send: .6 });
      }
    }),
    squish: once(t => { tone(560, t, .16, .05, { to: 300, glide: .12, send: .18 }); tone(170, t, .12, .045, { to: 96, glide: .1, send: .04 }); noise(t, .05, .012, 1400, 700, { q: 1.2, attackFrac: .2, send: .05 }); if (hol()) glock(N(91), t + .04, .025); }),
    poof: once(t => { noise(t, .12, .06, 1700, 500, { type: 'lowpass', q: .8, attackFrac: .15, send: .2 }); noise(t, .08, .015, 6000, 8000, { type: 'highpass', attackFrac: .1, send: .1 }); }),
    error: once(t => { tone(N(55), t, .22, .09, { type: 'triangle', lp: 900, send: .2 }); tone(N(50), t + .17, .3, .09, { type: 'triangle', lp: 800, send: .25 }); })
  };
  return api;
})();
['pointerdown', 'keydown'].forEach(ev => addEventListener(ev, () => S.sfx.unlock(), { capture: true, once: true }));
/* focus rings only after keyboard navigation, like Windows (mouse and touch hide them again) */
addEventListener('keydown', e => { if (/^(Tab|Arrow|Home|End|PageUp|PageDown)/.test(e.key)) document.documentElement.classList.add('kbd'); }, true);
addEventListener('pointerdown', () => document.documentElement.classList.remove('kbd'), true);

/* =========================================================== art (art.js supplies the real pictures) */
const artReady = () => typeof S.artRegistry === 'object' && S.artRegistry;
function fallbackArt(id, o) {
  const m = modById(id) || modById('smart'), c = m.colors[S.state.holiday ? 'holiday' : 'normal'], g = nid('fa');
  return `<svg viewBox="0 0 260 260" xmlns="http://www.w3.org/2000/svg"><defs>
  <linearGradient id="${g}a" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#E6E9F2"/></linearGradient>
  <linearGradient id="${g}b" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${c[2]}"/><stop offset="1" stop-color="${c[1]}"/></linearGradient>
  <radialGradient id="${g}s" cx=".5" cy=".5" r=".5"><stop offset="0" stop-color="#000" stop-opacity=".35"/><stop offset="1" stop-color="#000" stop-opacity="0"/></radialGradient></defs>
  <ellipse cx="130" cy="226" rx="78" ry="12" fill="url(#${g}s)"/>
  <rect x="50" y="46" width="160" height="160" rx="44" fill="url(#${g}a)"/>
  <rect x="50" y="46" width="160" height="160" rx="44" fill="none" stroke="#fff" stroke-opacity=".9" stroke-width="2"/>
  <path d="M74 64h112" stroke="#fff" stroke-width="10" stroke-linecap="round" opacity=".9"/>
  <g transform="translate(82 78) scale(4)" fill="none" stroke="url(#${g}b)" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="${m.icon}"/></g></svg>`;
}
if (typeof S.art !== 'function') {
  S.art = (id, opts) => {
    opts = opts || {};
    const reg = artReady(), r = reg && (reg[id] || null);
    if (typeof r === 'function') { try { const s = r(opts, id); if (s) return s; } catch (e) { console.error(e); } }
    if (typeof r === 'string') return r;
    return fallbackArt(id, opts);
  };
}
if (typeof S.artIcon !== 'function') {
  S.artIcon = (name, hue) => {
    const n = String(name || '?'); let h = hue; if (h == null) { h = 0; for (const ch of n) h = (h * 31 + ch.charCodeAt(0)) % 360; }
    const g = nid('ai');
    return `<svg viewBox="0 0 40 40"><defs><linearGradient id="${g}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="hsl(${h} 75% 62%)"/><stop offset="1" stop-color="hsl(${h} 70% 44%)"/></linearGradient></defs><rect x="2" y="2" width="36" height="36" rx="9" fill="url(#${g})"/><rect x="2.5" y="2.5" width="35" height="35" rx="8.5" fill="none" stroke="#fff" stroke-opacity=".3"/><text x="20" y="26.5" text-anchor="middle" font-family="Segoe UI, system-ui, sans-serif" font-weight="700" font-size="17" fill="#fff">${S.esc(n.trim()[0] || '?').toUpperCase()}</text></svg>`;
  };
}
if (typeof S.artPhoto !== 'function') {
  S.artPhoto = (seed, w, h) => {
    w = w || 120; h = h || 90; let s = 0; for (const ch of String(seed)) s = (s * 33 + ch.charCodeAt(0)) % 997;
    const hue = s % 360, g = nid('ph');
    return `<svg viewBox="0 0 ${w} ${h}" width="${w}" height="${h}"><defs><linearGradient id="${g}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="hsl(${hue} 60% 70%)"/><stop offset="1" stop-color="hsl(${(hue + 40) % 360} 50% 88%)"/></linearGradient></defs><rect width="${w}" height="${h}" fill="url(#${g})"/><circle cx="${w * .72}" cy="${h * .3}" r="${h * .12}" fill="#fff" opacity=".85"/><path d="M0 ${h * .72} L${w * .3} ${h * .45} L${w * .55} ${h * .68} L${w * .75} ${h * .52} L${w} ${h * .74} V${h} H0z" fill="hsl(${(hue + 160) % 360} 30% 35%)"/></svg>`;
  };
}

/* the Spruce mark: a small original spruce tree on a rounded tile; Santa hat in holiday */
S.mark = (o) => {
  o = o || {};
  const hat = o.hat == null ? S.state.holiday : o.hat, g = nid('mk');
  return `<svg viewBox="0 0 32 32" aria-hidden="true"><defs>
  <linearGradient id="${g}t" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3ED38D"/><stop offset="1" stop-color="#0B6E47"/></linearGradient>
  <linearGradient id="${g}w" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#DDF3E7"/></linearGradient>
  <linearGradient id="${g}h" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F0475A"/><stop offset="1" stop-color="#A50E22"/></linearGradient></defs>
  <rect x="1" y="1" width="30" height="30" rx="8" fill="url(#${g}t)"/>
  <rect x="1.5" y="1.5" width="29" height="29" rx="7.5" fill="none" stroke="#fff" stroke-opacity=".28"/>
  <path d="M16 5.6l4.4 5.6h-2.1l4.2 5.4h-2.6l4.3 5.6H7.8l4.3-5.6H9.5l4.2-5.4h-2.1z" fill="url(#${g}w)" stroke="url(#${g}w)" stroke-width="1.2" stroke-linejoin="round"/>
  <rect x="14.6" y="22.2" width="2.8" height="4" rx=".8" fill="#fff" opacity=".9"/>
  ${hat ? `<g transform="translate(16.3 6.2) rotate(14)"><path d="M-5.6 0C-4.8-5.2-1.2-8.6 4.2-8.2c2.6.2 4.4 1.6 5.4 4.2-1.8-1.2-3.4-1.4-4.8-.6C3.2-3 3.6-1.2 4.6 0z" fill="url(#${g}h)"/><rect x="-6.4" y="-1.2" width="12" height="3.4" rx="1.7" fill="#fff"/><circle cx="9.8" cy="-3.4" r="2.1" fill="#fff"/></g>` : ''}</svg>`;
};

/* =========================================================== theme + background */
let bgFlip = false, lastBg = '';
function cols(id) { const m = modById(id || S.current) || S.modules[0]; return m.colors[S.state.holiday ? 'holiday' : 'normal']; }
S.colors = cols;
/* CleanMyMac's Christmas edition keeps each module's colours and dresses only the art (owner 2026-12-07), so holiday uses the normal palette. */
function palOf(id) { const m = modById(id || S.current) || S.modules[0]; return m.pal.normal; }
S.pal = palOf;
const hexRgb = h => { h = h.replace('#', ''); return [0, 2, 4].map(i => parseInt(h.slice(i, i + 2), 16)); };
const mixHex = (a, b, t) => { const x = hexRgb(a), y = hexRgb(b); return '#' + x.map((v, i) => Math.round(v + (y[i] - v) * t).toString(16).padStart(2, '0')).join(''); };
const rgba = (h, a) => `rgba(${hexRgb(h).join(',')},${a})`;
S.mixHex = mixHex;
function applyTheme() {
  const win = $('win'); if (!win) return;
  const c = cols(), p = palOf(), root = document.documentElement.style;
  root.setProperty('--c1', c[0]); root.setProperty('--c2', c[1]); root.setProperty('--c3', c[2]); root.setProperty('--ink', mixHex(p.deep, p.left, .35));
  ['top', 'left', 'corner', 'deep', 'glow', 'btn1', 'btn2', 'tile1', 'tile2'].forEach(k => root.setProperty('--p-' + k, p[k]));
  const css = (BG[S.current] || BG.smart)[0];
  root.setProperty('--p-bgc', (BG[S.current] || BG.smart)[1]);
  if (css !== lastBg) {
    lastBg = css; bgFlip = !bgFlip;
    const on = $(bgFlip ? 'bgA' : 'bgB'), off = $(bgFlip ? 'bgB' : 'bgA');
    on.style.background = css; on.style.opacity = 1; off.style.opacity = 0;
  }
  const st = S.state;
  document.body.classList.toggle('clean', qs.get('clean') === '1');
  win.dataset.mod = S.current || '';
  [win, document.body].forEach(el => {
    el.classList.toggle('holiday', st.holiday);
    el.classList.toggle('snowing', st.holiday && st.snow && !st.reduceMotion);
    el.classList.toggle('rm', st.reduceMotion);
  });
  const ti = $('trayIco'); if (ti) ti.innerHTML = S.mark();
  const tk = $('tkSpruceIco'); if (tk) tk.innerHTML = S.mark();
  const mb = $('muteBtn'); if (mb) { mb.innerHTML = S.icon(st.soundOn ? 'speaker' : 'mute'); mb.classList.toggle('off', !st.soundOn); mb.setAttribute('aria-pressed', st.soundOn); mb.title = st.soundOn ? 'Sound on' : 'Sound off'; }
  const hb = $('holBtn'); if (hb) { hb.innerHTML = S.icon('snow'); hb.classList.toggle('off', !st.holiday); hb.hidden = !st.holiday && st.holidayMode !== 'on' && !S.isHolidaySeason(); hb.title = 'Holiday theme: ' + ({ auto: 'Automatic', on: 'Always', off: 'Off' }[st.holidayMode]); }
  if (lights.built !== st.holiday) buildLights();
  snow.sync();
}
S.applyTheme = applyTheme;

/* =========================================================== shell */
let scale = 1;
/* The window is the App's design size, 1100 x 720. On a big page it sits on a little Windows desktop with a taskbar;
   when the page is about the window's size (or ?fill=1) the window fills the page and nothing else shows. */
S.WIN = { w: 1100, h: 720 };
/* ?win=960x640 lays the window out at another size (the App's minimum is 960 x 640), to check nothing overlaps. */
(() => { const m = /^(\d{3,4})x(\d{3,4})$/.exec(qs.get('win') || ''); if (m) { S.WIN.w = Math.max(960, +m[1]); S.WIN.h = Math.max(640, +m[2]); } })();
/* The landing geometry (app.css "landing", the App's FlowLayout.Landing): art box A = min(.52W, .68H) centred at
   (max(.25W, A/2 + 4), .45H), text column from max(.53W, art right edge + 4). The art and glow move there by transform
   from their column places (art: 250 px, top 34, origin top centre; glow: 620 x 520 centred at (W/2, 190)). */
function landingGeo() {
  const W = S.WIN.w - 220, H = S.WIN.h - 48, A = Math.min(.52 * W, .68 * H);
  const cx = Math.max(.25 * W, A / 2 + 4), cy = .45 * H, tx = Math.max(.53 * W, cx + A / 2 + 4);
  const r = document.documentElement.style, px = v => v.toFixed(1) + 'px';
  r.setProperty('--win-w', S.WIN.w + 'px'); r.setProperty('--win-h', S.WIN.h + 'px');
  r.setProperty('--la-tx', px(cx - W / 2)); r.setProperty('--la-ty', px(cy - A / 2 - 34)); r.setProperty('--la-s', (A / 250).toFixed(4));
  r.setProperty('--lg-tx', px(cx - W / 2)); r.setProperty('--lg-ty', px(cy - 10 - 190)); r.setProperty('--lg-s', (1.05 * A / 347).toFixed(4));
  r.setProperty('--lt-x', px(tx));
  document.documentElement.classList.toggle('win-short', H < 640);
}
landingGeo();
function fit() {
  const st = $('stage'); if (!st) return;
  const fill = qs.get('fill') === '1' || (qs.get('fill') !== '0' && (innerWidth < S.WIN.w + 40 || innerHeight < S.WIN.h + 84));
  document.body.classList.toggle('fill', fill);
  if (fill) scale = Math.min(innerWidth / S.WIN.w, innerHeight / S.WIN.h);
  else scale = Math.min(1, (innerWidth - 40) / S.WIN.w, (innerHeight - 48 - 36) / S.WIN.h);
  scale = Math.max(.4, scale);
  st.style.transform = `scale(${scale})`; S._scale = scale;
  snow.resize(); confetti.resize();
}
S.winRect = el => {
  const w = $('win').getBoundingClientRect(), r = el.getBoundingClientRect(), k = scale;
  return { left: (r.left - w.left) / k, top: (r.top - w.top) / k, width: r.width / k, height: r.height / k, right: (r.right - w.left) / k, bottom: (r.bottom - w.top) / k };
};

/* Rendered 3D art from the Blender lane (mockup/art3d). Listed here because a page opened from disk cannot ask
   whether a file exists without logging an error: add a key once its file is in the folder.
   land: <key>.webp and <key>-holiday.webp (landing art); side: sidebar-<key>.webp (96 x 96 sidebar icons). */
S.art3d = S.art3d || { land: ['applications-holiday','applications','cleanup-holiday','cleanup','clutter-holiday','clutter','lens-holiday','lens','performance-holiday','performance','privacy-holiday','privacy','protection-holiday','protection','smart-holiday','smart','tweaks-holiday','tweaks'], side: ['applications','cleanup','clutter','lens','performance','protection','recommendations','settings','smart','tweaks'] };
S.art3dSrc = (key, holiday) => {
  const k = holiday && S.art3d.land.includes(key + '-holiday') ? key + '-holiday' : key;
  return S.art3d.land.includes(k) ? `art3d/${k}.webp` : null;
};
/* Brief 2: every sidebar row has a 3D-rendered icon (the Blender lane's assets/art/sidebar/<key>.png, 96 x 96, the
   same files the App ships). The prototype reads them from the repo (../assets), so serve the repo root, or open
   mockup/index.html from disk. A missing file falls back to the line glyph. */
const sideIcon = key => `<span class="side-ic"><img src="../assets/art/sidebar/${key}.png" alt="" draggable="false" onerror="this.parentNode.classList.add('glyph');this.outerHTML=window.S.icon('${key}')"></span>`;

function buildSide() {
  /* Brief 2: the eight main tabs on top, a clear gap, My Tools and My Activity, and a quiet settings gear pinned to
     the bottom-left corner. */
  const nav = $('sideNav');
  const add = row => {
    row.addEventListener('keydown', e => {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault(); const rows = [...nav.querySelectorAll('.side-row')]; const k = rows.indexOf(row);
        const nx = rows[(k + (e.key === 'ArrowDown' ? 1 : rows.length - 1)) % rows.length]; nx.focus();
      }
    });
    nav.appendChild(row);
  };
  S.sideModules().forEach((m, i) => {
    if (m.group === 'util' && !nav.querySelector('.side-gap')) nav.appendChild(S.h('<div class="side-gap" aria-hidden="true"></div>'));
    const row = S.h(`<button class="side-row" type="button" role="tab" data-id="${m.id}" aria-selected="false" title="${S.esc(m.name)}  (Ctrl+${(i + 1) % 10})">${sideIcon(m.id)}<span class="side-lb">${S.esc(m.name)}</span><span class="meta"></span></button>`);
    row.addEventListener('click', () => { if (S.current !== m.id) S.sfx.tock(); S.go(m.id); });
    row.addEventListener('pointerenter', () => { if (row.classList.contains('on')) caps.puffEl($('sidePill')); });
    add(row);
  });
  $('settingsBtn').innerHTML = S.icon('gear');
  $('settingsBtn').addEventListener('click', () => { S.sfx.open(); if (S.openSettings) S.openSettings(); });
  $('muteBtn').addEventListener('click', () => { const v = !S.state.soundOn; S.set('soundOn', v); applyTheme(); if (v) S.sfx.toggle(true); });
  $('holBtn').addEventListener('click', e => {
    S.ui.menu(e.currentTarget, [
      { header: 'Holiday theme' },
      { label: 'Automatic (Dec 1 to Jan 6)', checked: S.state.holidayMode === 'auto', onClick: () => S.set('holidayMode', 'auto') },
      { label: 'Always', checked: S.state.holidayMode === 'on', onClick: () => S.set('holidayMode', 'on') },
      { label: 'Off', checked: S.state.holidayMode === 'off', onClick: () => S.set('holidayMode', 'off') },
      { sep: true },
      { label: 'Falling snow', checked: S.state.snow, onClick: () => S.set('snow', !S.state.snow) }
    ], { side: 'bottom', align: 'end' });
  });
}
const sideIdOf = id => { const m = modById(id); return m && m.parent ? m.parent : id; };
S.sideIdOf = sideIdOf;
function movePill() {
  const row = document.querySelector(`.side-row[data-id="${sideIdOf(S.current)}"]`), pill = $('sidePill'); if (!row) return;
  pill.style.transform = `translateY(${row.offsetTop}px)`;
  requestAnimationFrame(() => pill.classList.add('ready'));
}
S.setNavMeta = (id, text) => { const r = document.querySelector(`.side-row[data-id="${id}"] .meta`); if (r) r.textContent = text || ''; };

/* one demo PC, read by every screen, the tray and notifications so the numbers agree */
S.data = S.data || {};
const GBc = 1073741824;
S.data.machine = {
  name: 'ALEX-DESKTOP', os: 'Windows 11 Pro', osVer: '24H2', build: '26100.2605', cpu: 'Intel Core i7-12700H', ramGB: 16, memPct: 71,
  drives: [{ id: 'C:', label: 'Local Disk', media: '1 TB SSD', total: 931.5 * GBc, free: 135.2 * GBc }, { id: 'D:', label: 'Data', media: '2 TB HDD', total: 1863 * GBc, free: 712 * GBc }],
  junk: 16.75 * GBc, recycleBin: 3.21 * GBc, downloads: 38.4 * GBc, downloadsOld: 212,
  startup: 24, startupHigh: 8, startupSec: 21, bootSec: 38.4, uptime: '3 d 7 h',
  apps: 51, updates: 18, unused: 17, lastCleanupDays: 9, lastClutter: null
};
S.machine = {
  drive(id) { return S.data.machine.drives.find(d => d.id === (id || 'C:')); },
  freed(bytes, id) { const d = S.machine.drive(id); if (d) d.free = Math.min(d.total, d.free + (Number(bytes) || 0)); return d; },
  freeText(id) { const d = S.machine.drive(id); return S.fmt.bytes(d.free) + ' free of ' + Math.round(d.total / GBc) + ' GB'; },
  pctUsed(id) { const d = S.machine.drive(id); return 1 - d.free / d.total; },
  /* frees space on the drive and returns the before/after pair the done screen draws */
  disk(bytes, id) { const d = S.machine.drive(id), before = d.free; S.machine.freed(bytes, id); return { drive: d.id, before, after: d.free, total: d.total }; },
  lastSmartCare() { const h = S.history ? (S.history() || []).find(x => x && x.module === 'smart') : null; return h && h.when ? S.fmt.ago(h.when) : 'never'; }
};

/* recommendations (fixed rules, demo data) */
S.recommendations = [
  { icon: 'folder', mod: 'clutter', title: 'Downloads is 38.4 GB', sub: '212 files have not been opened in over 6 months.', act: 'Review' },
  { icon: 'startup', mod: 'performance', title: '24 apps start with Windows', sub: '8 of them have high impact. Turning those off saves about 21 s at sign-in.', act: 'Manage' },
  { icon: 'download', mod: 'applications', title: '18 app updates are waiting', sub: 'Including 7-Zip 24.08 and Notepad++ 8.7.4.', act: 'Update' },
  { icon: 'disk', mod: 'lens', title: 'C: is 85% full', sub: '135.2 GB free of 931 GB. See which folders take the space.', act: 'Open' },
  { icon: 'eye', mod: 'protection', sub2: 'privacy', title: 'Advertising ID is on', sub: 'Apps can use it to show you personalised ads. Turning it off can be undone.', act: 'Review' },
  { icon: 'trash', mod: 'cleanup', title: 'No cleanup for 31 days', sub: 'The last Cleanup freed 6.72 GB. Junk builds up again over a month.', act: 'Scan' }
];
/* =========================================================== router */
const registry = {};
let mounted = null, booted = false, routeTimer = 0;
S.current = null;
S.register = (id, def) => {
  registry[id] = def || {};
  if (booted && S.current === id && mounted && mounted.soon) mount(id);
};
function mount(id, sub) {
  const screen = $('screen');
  if (mounted && mounted.def && mounted.def.unmount) { try { mounted.def.unmount(); } catch (e) { console.error(e); } }
  screen.innerHTML = '';
  const root = S.h('<div class="mod-root" style="position:absolute;inset:0"></div>');
  screen.appendChild(root);
  const def = registry[id];
  mounted = { id, def, root, soon: !def };
  if (def && def.mount) {
    try { def.mount(root, sub); } catch (e) { console.error('[Spruce] screen "' + id + '" failed to mount', e); root.innerHTML = ''; renderSoon(root, id); mounted.soon = true; }
  } else renderSoon(root, id);
}
/* landing column copy for each module (two-column landing like the reference): a short sentence and three feature rows.
   A screen can override any of it with S.flow(root, {landing: {title, sub, hsub, feats}}). */
S.landingCopy = {
  smart: { title: 'Smart Care', sub: 'Quick care that covers the essentials of your PC.', hsub: 'Quick care that gets your PC ready for the holidays.', feats: [['clock', 'Quick scan', '#A855F7'], ['gear', 'System tune-up', '#3B82F6'], ['shield', 'Security check', '#22C55E']] },
  cleanup: { title: 'Cleanup', sub: 'Clear out the junk that Windows and your apps leave behind.', feats: [['trash', 'System junk', '#22C55E'], ['globe', 'Browser caches', '#0EA5E9'], ['download', 'Update leftovers', '#F59E0B']] },
  protection: { title: 'Protection', sub: 'Check for malware with Microsoft Defender and tighten privacy settings.', feats: [['shield', 'Malware scan', '#EC4899'], ['eye', 'Privacy settings', '#8B5CF6'], ['lock', 'Defender status', '#22C55E']] },
  privacy: { title: 'Privacy', sub: 'Turn off tracking in Windows and clear browser traces.', feats: [['sliders', 'Telemetry and ads', '#EC4899'], ['clock', 'Activity history', '#8B5CF6'], ['globe', 'Browser traces', '#0EA5E9']] },
  performance: { title: 'Performance', sub: 'Keep your PC quick, from sign-in to shutdown.', feats: [['startup', 'Startup items', '#F97316'], ['gear', 'Maintenance tasks', '#EAB308'], ['rocket', 'Speed presets', '#EF4444']] },
  applications: { title: 'Applications', sub: 'Remove apps completely and keep the rest up to date.', feats: [['trash', 'Uninstaller', '#6366F1'], ['download', 'Updater', '#0EA5E9'], ['applications', 'Built-in apps', '#A855F7']] },
  clutter: { title: 'My Clutter', sub: 'Find large, old and duplicate files you no longer need.', feats: [['file', 'Large and old files', '#14B8A6'], ['archive', 'Duplicates', '#0EA5E9'], ['photo', 'Similar photos', '#F59E0B']] },
  lens: { title: 'Space Lens', sub: 'See what takes up your disk, folder by folder.', feats: [['folder', 'Folder map', '#14B8A6'], ['sort', 'Biggest items', '#0EA5E9'], ['check', 'Safe removal', '#22C55E']] },
  tweaks: { title: 'Tweaks', sub: 'Set up Windows the way you like it. Every change can be undone.', feats: [['sliders', 'Taskbar and Start', '#8B5CF6'], ['folder', 'File Explorer', '#0EA5E9'], ['undo', 'Undo any change', '#14B8A6']] }
};
/* Brief 2's "Configure Scan" pill under the hero's feature rows: a small sheet with one check box per area the scan
   covers. Saved per module (store 'scope.<id>'); a screen reads S.scanScope(id) → {key: on}. At least one stays on. */
S.scanScopes = {
  smart: [['cleanup', 'Cleanup', 'System junk, caches and update leftovers'], ['protection', 'Protection', 'Defender status and privacy settings'], ['performance', 'Performance', 'Startup items and maintenance tasks'], ['applications', 'Applications', 'App updates through winget'], ['clutter', 'My Clutter', 'Large and old files in your folders']],
  cleanup: [['system', 'System junk', 'Temp folders, logs, crash dumps; Prefetch only in Expert mode'], ['browsers', 'Browser caches', 'Edge, Chrome, Firefox and Brave caches'], ['updates', 'Update leftovers', 'Windows Update download cache and old components'], ['bin', 'Recycle Bin', 'Files you already deleted']],
  protection: [['malware', 'Malware scan', 'A Microsoft Defender quick scan'], ['privacy', 'Privacy settings', 'Telemetry, advertising ID and activity history'], ['traces', 'Browser traces', 'History and cookies, if you choose to clear them']],
  performance: [['startup', 'Startup items', 'Run keys, startup folders and scheduled tasks'], ['services', 'Services', 'SysMain, DiagTrack, Fax and Print Spooler'], ['maintenance', 'Maintenance tasks', 'DNS flush, TRIM and the other scripts']],
  applications: [['updates', 'App updates', 'Every app winget can update'], ['leftovers', 'Leftovers', 'Files and registry keys of removed apps'], ['builtin', 'Built-in apps', 'Preinstalled Microsoft Store apps']],
  clutter: [['large', 'Large and old files', 'Files over 100 MB or unopened for a year'], ['dups', 'Duplicates', 'Identical files, checked byte for byte'], ['photos', 'Similar photos', 'Near-identical shots in Pictures'], ['dl', 'Downloads', 'Old installers and archives']]
};
S.scanScope = id => {
  const list = S.scanScopes[id] || [], saved = S.store.get('scope.' + id, null) || {};
  return Object.fromEntries(list.map(([k]) => [k, saved[k] !== false]));
};
S.configureScan = (id, anchor) => {
  const list = S.scanScopes[id]; if (!list) return;
  const cur = S.scanScope(id);
  const body = S.h('<div class="cfg-list"></div>');
  const boxes = list.map(([k, label, sub]) => {
    const row = S.h(`<label class="cfg-row"><span class="cfg-t"><b>${S.esc(label)}</b><span>${S.esc(sub)}</span></span></label>`);
    const c = S.ui.check(cur[k], () => { if (!boxes.some(b => b.get())) c.set(true); }, { label });
    row.prepend(c); row.addEventListener('click', e => { if (e.target === row || !c.contains(e.target)) { e.preventDefault(); c.click(); } });
    body.appendChild(row); return c;
  });
  S.sfx.open();
  S.ui.sheet({ title: 'Configure scan', cls: 'cfg-sheet', width: 420, body, actions: [{ label: 'Cancel', kind: 'secondary' }, { label: 'Save', kind: 'primary', onClick: () => {
    const v = {}; list.forEach(([k], i) => { v[k] = boxes[i].get(); }); S.store.set('scope.' + id, v);
    const n = Object.values(v).filter(Boolean).length;
    S.ui.toast(n === list.length ? 'The scan covers everything again.' : `The scan covers ${n} of ${list.length} areas.`, { kind: 'ok' });
    if (anchor) anchor.classList.toggle('custom', n !== list.length);
  } }] });
};
const SOON = {
  smart: ['One scan checks every module at once, then one button runs the safe fixes.', ['Junk and caches', 'Defender status', 'Startup and background apps', 'App updates', 'Large and old files', 'One-click run']],
  cleanup: ['Clear temp files, caches and update leftovers without touching anything you made.', ['Temp folders', 'Recycle Bin', 'Windows Update leftovers', 'Browser caches', 'Crash dumps and logs', 'Shader caches']],
  protection: ['Microsoft Defender status and scans, plus a privacy cleanup you can undo.', ['Defender quick scan', 'Threat history', 'Telemetry settings', 'Activity history', 'Advertising ID', 'Browser traces']],
  performance: ['Startup items, background apps, services and maintenance tasks.', ['Startup items', 'Background apps', 'Services', 'Power plan', 'Maintenance scripts', 'Speed presets']],
  applications: ['Uninstall apps with their leftovers, update with winget and remove built-in apps.', ['Uninstaller', 'Leftovers', 'Updater', 'Built-in apps', 'Installer catalogue', 'Optional features']],
  clutter: ['Find large, old and duplicate files and similar photos, and decide what stays.', ['Large and old files', 'Duplicates', 'Similar photos', 'Downloads', 'Installers', 'Archives']],
  lens: ['A live map of what fills each drive, folder by folder.', ['Bubble map', 'Folder drill-down', 'Size on disk', 'Quick delete', 'Drive picker', 'Breadcrumbs']],
  tweaks: ['Taskbar, Start, Explorer, right-click menu, theme and Windows Update settings in one place.', ['Taskbar', 'Start menu', 'File Explorer', 'Context menu', 'Notifications', 'Windows Update']]
};
function renderSoon(root, id) {
  const m = modById(id), s = SOON[id] || ['', []];
  root.appendChild(S.h(`<div class="soon"><div class="glow"></div><div class="fl-art enter"><div class="fl-art-in">${S.art(id, { state: 'idle', size: 250 })}</div></div>
    <h1>${S.esc(m.name)}</h1><p>${S.esc(s[0])}</p><span class="soon-chip"><i></i>Coming up in the next prototype drop</span>
    <ul>${s[1].map(x => `<li>${S.esc(x)}</li>`).join('')}</ul></div>`));
}
S.screenDef = id => registry[id];
S.go = (id, sub) => {
  if (!modById(id)) return;
  closeAllTransient();
  const changed = S.current !== id;
  S.current = id;
  const sid = sideIdOf(id);
  document.querySelectorAll('.side-row').forEach(r => { const on = r.dataset.id === sid; r.classList.toggle('on', on); r.setAttribute('aria-selected', on); r.tabIndex = on ? 0 : -1; });
  movePill();
  applyTheme();
  try { history.replaceState(null, '', location.pathname + location.search + '#' + id); } catch (e) { /* file:// in some browsers */ }
  if (!changed && mounted && mounted.id === id && !sub) return;
  const screen = $('screen');
  clearTimeout(routeTimer);
  if (!booted || S.state.reduceMotion) { mount(id, sub); S.emit('route', id); return; }
  screen.classList.add('out');
  routeTimer = setTimeout(() => { mount(id, sub); screen.classList.remove('out'); S.emit('route', id); }, 150);
};

/* =========================================================== escape stack */
const stack = [];
S._stack = stack;
function pushStack(item) { stack.push(item); return () => { const i = stack.indexOf(item); if (i >= 0) stack.splice(i, 1); }; }
S.dismissTop = () => { const top = stack[stack.length - 1]; if (top) { top.close(); return true; } return false; };
function closeAllTransient() { stack.slice().reverse().forEach(it => { if (it.kind !== 'sheet') it.close(true); }); }

/* =========================================================== components */
const ui = S.ui = {};

ui.button = (label, o) => {
  o = o || {};
  const b = S.h(`<button type="button" class="btn ${o.kind || 'secondary'} ${o.size === 's' ? 's' : ''}">${o.icon ? S.icon(o.icon) : ''}<span>${S.esc(label)}</span></button>`);
  if (o.onClick) b.addEventListener('click', e => o.onClick(e));
  return b;
};

ui.check = (checked, onChange, o) => {
  o = o || {};
  const b = S.h(`<button type="button" class="chk" role="checkbox"><svg class="c" viewBox="0 0 24 24"><path d="M5.5 12.5l4.2 4.2L18.5 7.8"/></svg><svg class="m" viewBox="0 0 24 24"><path d="M6.5 12h11"/></svg></button>`);
  let on = !!checked, mixed = !!o.mixed;
  const paint = () => { b.classList.toggle('on', on && !mixed); b.classList.toggle('mixed', mixed); b.setAttribute('aria-checked', mixed ? 'mixed' : String(on)); };
  b.set = (v, mx) => { on = !!v; mixed = !!mx; paint(); };
  b.get = () => on;
  b.addEventListener('click', e => { e.stopPropagation(); on = mixed ? true : !on; mixed = false; paint(); S.sfx.select(); if (onChange) onChange(on); });
  if (o.label) b.setAttribute('aria-label', o.label);
  paint(); return b;
};

ui.toggle = (on, onChange, o) => {
  const b = S.h('<button type="button" class="tgl" role="switch"></button>');
  let v = !!on;
  const paint = () => { b.classList.toggle('on', v); b.setAttribute('aria-checked', String(v)); };
  b.set = x => { v = !!x; paint(); }; b.get = () => v;
  b.addEventListener('click', e => { e.stopPropagation(); v = !v; paint(); S.sfx.toggle(v); if (onChange) onChange(v); });
  if (o && o.label) b.setAttribute('aria-label', o.label);
  paint(); return b;
};

ui.segmented = (options, value, onChange) => {
  const el = S.h('<div class="seg" role="radiogroup"><span class="seg-thumb"></span></div>');
  const thumb = el.firstChild; let cur = value;
  const btns = options.map(op => {
    const b = S.h(`<button type="button" role="radio">${S.esc(op.label)}</button>`);
    b.addEventListener('click', () => { if (cur === op.value) return; cur = op.value; paint(); S.sfx.tock(); if (onChange) onChange(op.value); });
    el.appendChild(b); return [op.value, b];
  });
  const place = () => { const p = btns.find(x => x[0] === cur); if (!p || !p[1].offsetWidth) return; thumb.style.width = p[1].offsetWidth + 'px'; thumb.style.transform = `translateX(${p[1].offsetLeft - 3}px)`; };
  const paint = () => { btns.forEach(([v, b]) => { b.classList.toggle('on', v === cur); b.setAttribute('aria-checked', String(v === cur)); }); place(); };
  el.set = v => { cur = v; paint(); }; el.get = () => cur;
  paint();
  const tryPlace = (n) => { if (el.isConnected && btns[0][1].offsetWidth) { thumb.style.transition = 'none'; place(); thumb.offsetWidth; thumb.style.transition = ''; } else if (n < 60) requestAnimationFrame(() => tryPlace(n + 1)); };
  requestAnimationFrame(() => tryPlace(0));
  return el;
};

ui.search = (placeholder, onInput) => {
  const el = S.h(`<label class="search">${S.icon('M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.3 15.3L20 20')}<input type="text" spellcheck="false" placeholder="${S.esc(placeholder || 'Search')}"><button type="button" class="x" aria-label="Clear">${S.icon('x')}</button></label>`);
  const inp = el.querySelector('input');
  const fire = () => { el.classList.toggle('has', !!inp.value); if (onInput) onInput(inp.value); };
  inp.addEventListener('input', fire);
  inp.addEventListener('keydown', e => { if (e.key === 'Escape' && inp.value) { e.stopPropagation(); inp.value = ''; fire(); } });
  el.querySelector('.x').addEventListener('click', e => { e.preventDefault(); inp.value = ''; fire(); inp.focus(); });
  el.input = inp; return el;
};

ui.badge = (text, kind) => S.h(`<span class="badge ${kind || 'info'}">${S.esc(text)}</span>`);

ui.meter = (fraction, o) => {
  o = o || {};
  const el = S.h(`<div class="meter">${o.label != null ? `<div class="meter-l"><span>${S.esc(o.label)}</span><b></b></div>` : ''}<div class="meter-t"><div class="meter-f"></div></div></div>`);
  const f = el.querySelector('.meter-f'), b = el.querySelector('b');
  el.set = v => { v = clamp(Number(v) || 0, 0, 1); f.style.transform = `scaleX(${v})`; if (b) b.textContent = o.value != null ? o.value : S.fmt.pct(v); };
  f.style.transform = 'scaleX(0)'; requestAnimationFrame(() => requestAnimationFrame(() => el.set(fraction)));
  return el;
};

ui.ring = (fraction, o) => {
  o = o || {};
  const size = o.size || 56, sw = o.stroke || Math.max(3, Math.round(size / 11)), r = (size - sw) / 2, C = 2 * Math.PI * r;
  const el = S.h(`<div class="ring" style="width:${size}px"><svg width="${size}" height="${size}" viewBox="0 0 ${size} ${size}"><circle class="rt" cx="${size / 2}" cy="${size / 2}" r="${r}" stroke-width="${sw}"/><circle class="rf" cx="${size / 2}" cy="${size / 2}" r="${r}" stroke-width="${sw}" stroke-dasharray="${C}" stroke-dashoffset="${C}" transform="rotate(-90 ${size / 2} ${size / 2})"/></svg><span class="rl" style="top:0;height:${size}px;font-size:${Math.round(size * .27)}px"></span>${o.sub ? `<span class="rs">${S.esc(o.sub)}</span>` : ''}</div>`);
  const fc = el.querySelector('.rf'), lab = el.querySelector('.rl');
  el.set = v => { v = clamp(Number(v) || 0, 0, 1); fc.style.strokeDashoffset = C * (1 - v); lab.textContent = o.label != null ? o.label : Math.round(v * 100) + '%'; };
  lab.textContent = o.label != null ? o.label : Math.round(clamp(fraction, 0, 1) * 100) + '%';
  requestAnimationFrame(() => requestAnimationFrame(() => el.set(fraction)));
  return el;
};

/* popover: generic anchored layer inside the window */
let openPop = null;
ui.popover = (anchor, content, o) => {
  o = o || {};
  if (openPop) openPop.close(true);
  const layer = $('popLayer');
  const pop = S.h('<div class="pop" role="dialog"></div>');
  if (o.cls) pop.className += ' ' + o.cls;
  const scrim = o.scrim ? S.h('<div class="pop-scrim"></div>') : null;
  if (scrim) layer.appendChild(scrim);
  pop.appendChild(content); pop.style.visibility = 'hidden'; layer.appendChild(pop);
  const a = S.winRect(anchor), W = S.WIN.w, H = S.WIN.h, pw = pop.offsetWidth, ph = pop.offsetHeight, gap = 6;
  let side = o.side || 'bottom', x, y;
  if (side === 'bottom' && a.bottom + gap + ph > H - 8) side = 'top';
  if (side === 'top' && a.top - gap - ph < 8) side = 'bottom';
  if (side === 'right') {
    x = a.right + gap + 4; y = o.align === 'end' ? a.bottom - ph : a.top;
  } else {
    y = side === 'bottom' ? a.bottom + gap : a.top - gap - ph;
    x = o.align === 'end' ? a.right - pw : o.align === 'center' ? a.left + a.width / 2 - pw / 2 : a.left;
  }
  x = clamp(x, 8, W - pw - 8); y = clamp(y, 8, H - ph - 8);
  pop.style.left = x + 'px'; pop.style.top = y + 'px';
  pop.style.setProperty('--ox', side === 'right' ? '0%' : clamp(((a.left + a.width / 2 - x) / pw) * 100, 0, 100) + '%');
  pop.style.setProperty('--oy', side === 'top' ? '100%' : side === 'right' ? (o.align === 'end' ? '100%' : '0%') : '0%');
  pop.style.visibility = '';
  const prevFocus = document.activeElement;
  let closed = false, unstack;
  const onDown = e => { if (!pop.contains(e.target) && !anchor.contains(e.target)) api.close(); };
  const api = {
    el: pop, kind: 'pop',
    close(silent) {
      if (closed) return; closed = true; unstack(); document.removeEventListener('pointerdown', onDown, true);
      if (openPop === api) openPop = null;
      pop.classList.add('closing'); setTimeout(() => pop.remove(), 130);
      if (scrim) { scrim.classList.add('closing'); setTimeout(() => scrim.remove(), 160); }
      if (!silent && prevFocus && prevFocus.focus && document.activeElement && pop.contains(document.activeElement)) prevFocus.focus();
      if (o.onClose) o.onClose();
    }
  };
  unstack = pushStack(api);
  setTimeout(() => document.addEventListener('pointerdown', onDown, true), 0);
  openPop = api;
  return api;
};

ui.menu = (anchor, items, o) => {
  const box = S.h('<div class="menu" role="menu"></div>');
  items.forEach(it => {
    if (it.sep) { box.appendChild(S.h('<div class="msep"></div>')); return; }
    if (it.header) { box.appendChild(S.h(`<div class="mhead">${S.esc(it.header)}</div>`)); return; }
    const anyCheck = items.some(x => 'checked' in x);
    const b = S.h(`<button type="button" class="mi${it.danger ? ' danger' : ''}" role="${'checked' in it ? 'menuitemcheckbox' : 'menuitem'}">${anyCheck ? `<span class="mk">${it.checked ? S.icon('check') : ''}</span>` : ''}${it.icon ? `<span class="mi-i">${S.icon(it.icon)}</span>` : ''}<span>${S.esc(it.label)}</span>${it.kbd ? `<span class="kbd">${S.esc(it.kbd)}</span>` : ''}</button>`);
    if ('checked' in it) b.setAttribute('aria-checked', String(!!it.checked));
    b.addEventListener('click', () => { p.close(); S.sfx.tock(); if (it.onClick) it.onClick(); });
    box.appendChild(b);
  });
  box.addEventListener('keydown', e => {
    const bs = [...box.querySelectorAll('.mi')], i = bs.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { e.preventDefault(); bs[(i + 1) % bs.length].focus(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); bs[(i - 1 + bs.length) % bs.length].focus(); }
  });
  const p = ui.popover(anchor, box, Object.assign({ align: 'start' }, o || {}));
  const first = box.querySelector('.mi'); if (first && document.activeElement && document.activeElement !== document.body) first.focus({ preventScroll: true });
  return { close: () => p.close(), el: p.el };
};

/* sheet: modal with blurred backdrop, Esc closes, focus trap */
ui.sheet = (o) => {
  o = o || {};
  const host = $('sheetHost');
  const wrap = S.h('<div class="sheet-wrap"><div class="sheet-bd"></div><div class="sheet" role="dialog" aria-modal="true"></div></div>');
  const sh = wrap.querySelector('.sheet');
  if (o.cls) sh.className += ' ' + o.cls;
  if (o.width) sh.style.width = o.width + 'px';
  if (o.title) { sh.setAttribute('aria-label', o.title); sh.appendChild(S.h(`<div class="sheet-h">${S.esc(o.title)}</div>`)); }
  if (o.closeButton !== false && o.dismissable !== false && !o.bare) {
    const x = S.h(`<button type="button" class="sheet-x" aria-label="Close">${S.icon('x')}</button>`); x.addEventListener('click', () => api.close()); sh.appendChild(x);
  }
  if (o.body) { if (o.bare) sh.appendChild(o.body); else { const b = S.h('<div class="sheet-b"></div>'); b.appendChild(o.body); sh.appendChild(b); } }
  if (o.actions && o.actions.length) {
    const f = S.h('<div class="sheet-f"></div>');
    o.actions.forEach(a => {
      const b = ui.button(a.label, { kind: a.kind || 'secondary', onClick: () => { const r = a.onClick ? a.onClick(api) : undefined; if (r !== false && a.close !== false) api.close(); } });
      if (a.kind === 'primary') b.dataset.default = '1';
      f.appendChild(b);
    });
    sh.appendChild(f);
  }
  const prevFocus = document.activeElement;
  let closed = false, unstack;
  const api = {
    el: sh, kind: 'sheet',
    close() {
      if (closed) return; closed = true; unstack(); S.sfx.close();
      wrap.classList.add('closing'); setTimeout(() => wrap.remove(), 200);
      if (prevFocus && prevFocus.focus && prevFocus.isConnected) prevFocus.focus({ preventScroll: true });
      if (o.onClose) o.onClose();
    }
  };
  if (o.dismissable !== false) wrap.querySelector('.sheet-bd').addEventListener('click', () => api.close());
  wrap.addEventListener('keydown', e => {
    if (e.key !== 'Tab') return;
    const f = [...sh.querySelectorAll('button,input,[tabindex]:not([tabindex="-1"])')].filter(x => !x.disabled && x.offsetParent !== null);
    if (!f.length) { e.preventDefault(); return; }
    const i = f.indexOf(document.activeElement);
    if (e.shiftKey && (i <= 0)) { e.preventDefault(); f[f.length - 1].focus(); }
    else if (!e.shiftKey && (i === f.length - 1 || i < 0)) { e.preventDefault(); f[0].focus(); }
  });
  host.appendChild(wrap);
  unstack = pushStack(Object.assign(api, { close: api.close, dismissable: o.dismissable !== false }));
  if (!o.silent) S.sfx.open();
  setTimeout(() => { const d = sh.querySelector('[data-default]') || sh.querySelector('nav button.on') || sh.querySelector('button:not(.sheet-x),input'); if (d) d.focus({ preventScroll: true }); else sh.setAttribute('tabindex', '-1'), sh.focus(); }, 30);
  return api;
};

ui.toast = (text, o) => {
  o = o || {};
  const kind = o.kind || 'ok', ic = { ok: 'check', info: 'M12 11v6 M12 7.4v.4', warn: 'M12 7v6 M12 16.6v.4' }[kind];
  const t = S.h(`<div class="toast ${kind}" role="status"><span class="toast-i">${S.icon(ic)}</span><div class="toast-t">${S.esc(text)}</div></div>`);
  if (o.action) { const a = S.h(`<button type="button" class="toast-a">${S.esc(o.action.label)}</button>`); a.addEventListener('click', () => { close(); o.action.onClick && o.action.onClick(); }); t.appendChild(a); }
  const x = S.h(`<button type="button" class="toast-x" aria-label="Dismiss">${S.icon('x')}</button>`); x.addEventListener('click', () => close()); t.appendChild(x);
  $('toasts').appendChild(t);
  let timer = setTimeout(() => close(), o.ms || 4600);
  t.addEventListener('pointerenter', () => clearTimeout(timer));
  t.addEventListener('pointerleave', () => { timer = setTimeout(() => close(), 2200); });
  function close() { clearTimeout(timer); if (!t.isConnected) return; t.classList.add('out'); setTimeout(() => t.remove(), 260); }
  return { close, el: t };
};

ui.empty = (art, title, sub) => {
  const svg = art && String(art).trim().startsWith('<') ? art : (art ? S.art(art, { state: 'idle', size: 150 }) : '');
  return S.h(`<div class="empty">${svg ? `<div class="empty-art">${svg}</div>` : ''}<h3>${S.esc(title || '')}</h3>${sub ? `<p>${S.esc(sub)}</p>` : ''}</div>`);
};

S.toolbar = (root, items) => {
  const el = S.h('<div class="mtool" role="tablist"></div>');
  const set = id => el.querySelectorAll('button').forEach(b => b.classList.toggle('on', b.dataset.id === id));
  items.forEach((it, i) => {
    const id = it.id || it.value || String(i);
    const b = S.h(`<button type="button" role="tab" data-id="${S.esc(id)}">${it.icon ? S.icon(it.icon) : ''}<span>${S.esc(it.label)}</span></button>`);
    if (it.active) b.classList.add('on');
    b.addEventListener('click', () => { if (!b.classList.contains('on')) S.sfx.tock(); set(id); if (it.onClick) it.onClick(id); });
    el.appendChild(b);
  });
  el.set = set;
  root.appendChild(el); return el;
};

/* =========================================================== review pane */
function itemIcon(ic) {
  if (!ic) return `<span class="ri line">${S.icon('file')}</span>`;
  const s = String(ic).trim();
  if (s.startsWith('<')) return `<span class="ri">${s}</span>`;
  return `<span class="ri line">${S.icon(s)}</span>`;
}
function sizeOf(it) { return typeof it.size === 'number' ? it.size : 0; }
function dateVal(it) { const d = it.date; if (d instanceof Date) return d.getTime(); if (typeof d === 'number') return d; const p = Date.parse(d); return isFinite(p) ? p : 0; }
ui.review = (o) => {
  o = o || {};
  let cats = o.categories || [];
  const columns = o.columns || ['size'];
  const sorts = o.sort || [{ value: 'size', label: 'Size' }, { value: 'name', label: 'Name' }].concat(columns.includes('date') ? [{ value: 'date', label: 'Date' }] : []);
  let sortBy = sorts[0] && sorts[0].value, q = '', active = 0;

  const el = S.h(`<div class="rv" role="region" aria-label="${S.esc(o.title || 'Review details')}">
    <div class="rv-top"><button type="button" class="rv-back">${S.icon('chevL')}<span>Back</span></button><div class="rv-title"></div></div>
    <div class="rv-body"><div class="rv-cats" role="listbox"></div><div class="rv-main">
      <div class="rv-mh"><div class="rv-ht"><b></b><span></span></div><button type="button" class="rv-sort"><span>Sort by</span><b></b>${S.icon('chevD')}</button></div>
      <div class="rv-cols"><div class="sa"></div></div>
      <div class="rv-list"></div></div></div>
    <div class="rv-foot"><div class="rv-sum"><div class="rv-sumt"></div><div class="meter-t"><div class="meter-f" style="transform:scaleX(0)"></div></div></div>
      <button type="button" class="rv-run" data-primary="1"><i>${S.icon('check')}</i><span></span></button></div></div>`);
  el.querySelector('.rv-title').textContent = o.title || 'Review details';
  const catsEl = el.querySelector('.rv-cats'), listEl = el.querySelector('.rv-list'), colsEl = el.querySelector('.rv-cols'), sa = el.querySelector('.sa');
  const search = ui.search('Search', v => { q = v.trim().toLowerCase(); renderList(); });
  el.querySelector('.rv-mh').appendChild(search);
  const sortBtn = el.querySelector('.rv-sort');
  const paintSort = () => { const s = sorts.find(x => x.value === sortBy); sortBtn.querySelector('b').textContent = s ? s.label : ''; sortBtn.style.display = sorts.length ? '' : 'none'; };
  sortBtn.addEventListener('click', () => ui.menu(sortBtn, sorts.map(s => ({ label: s.label, checked: s.value === sortBy, onClick: () => { sortBy = s.value; paintSort(); renderList(); } })), { align: 'end' }));
  const saCheck = ui.check(false, v => { visibleItems().forEach(it => it.selected = v); renderList(); refresh(); }, { label: 'Select all' });
  sa.appendChild(saCheck); sa.appendChild(S.h('<span>Select all</span>'));
  columns.forEach(c => colsEl.appendChild(S.h(`<span class="rcol ${c}">${c === 'size' ? 'Size' : 'Modified'}</span>`)));
  el.querySelector('.rv-run span').textContent = (o.footer && o.footer.label) || 'Clean';

  const catChecks = [];
  function catState(c) { const n = c.items.length, s = c.items.filter(i => i.selected).length; return { n, s, all: n > 0 && s === n, some: s > 0 && s < n, selSize: c.items.reduce((a, i) => a + (i.selected ? sizeOf(i) : 0), 0), size: c.items.reduce((a, i) => a + sizeOf(i), 0) }; }
  function renderCats() {
    catsEl.innerHTML = ''; catChecks.length = 0;
    cats.forEach((c, i) => {
      const st = catState(c);
      const ic = c.icon ? (String(c.icon).trim().startsWith('<') ? `<span class="ci raw">${c.icon}</span>` : `<span class="ci">${S.icon(c.icon)}</span>`) : `<span class="ci">${S.icon('folder')}</span>`;
      const row = S.h(`<div class="rv-cat${i === active ? ' on' : ''}" role="option" tabindex="0" aria-selected="${i === active}">${ic}<span class="cn"><b>${S.esc(c.name)}</b><span>${S.esc(c.note || (st.n + ' item' + (st.n === 1 ? '' : 's')))}</span></span><span class="cs"></span></div>`);
      const ck = ui.check(st.all, v => { c.items.forEach(it => it.selected = v); renderList(); refresh(); }, { mixed: st.some, label: 'Select ' + c.name });
      row.prepend(ck); catChecks.push([c, ck, row]);
      const go = () => { if (active === i) return; active = i; S.sfx.tock(); q = ''; search.input.value = ''; search.classList.remove('has'); renderCats(); renderList(); };
      row.addEventListener('click', go);
      row.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); go(); } if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); const r = catsEl.children[i + (e.key === 'ArrowDown' ? 1 : -1)]; if (r) r.focus(); } });
      catsEl.appendChild(row);
    });
    refresh();
  }
  function visibleItems() {
    const c = cats[active]; if (!c) return [];
    let items = c.items.filter(it => !q || (String(it.name) + ' ' + (it.detail || '')).toLowerCase().includes(q));
    const by = sortBy;
    items = items.slice().sort((a, b) => by === 'size' ? sizeOf(b) - sizeOf(a) : by === 'name' ? String(a.name).localeCompare(String(b.name)) : by === 'date' ? dateVal(b) - dateVal(a) : (b[by] > a[by] ? 1 : b[by] < a[by] ? -1 : 0));
    return items;
  }
  function renderList() {
    const c = cats[active];
    el.querySelector('.rv-ht b').textContent = c ? c.name : '';
    el.querySelector('.rv-ht span').textContent = c ? (c.note || '') : '';
    el.querySelector('.rv-ht span').style.display = c && c.note ? '' : 'none';
    listEl.innerHTML = '';
    const items = visibleItems();
    if (!items.length) { listEl.appendChild(S.h(`<div class="rv-none">${q ? 'Nothing matches “' + S.esc(q) + '”.' : 'Nothing to review here.'}</div>`)); refresh(); return; }
    const frag = document.createDocumentFragment();
    items.forEach(it => {
      const row = S.h(`<div class="rv-row${it.selected ? '' : ' off'}">${itemIcon(it.icon)}</div>`);
      const ck = ui.check(!!it.selected, v => { it.selected = v; row.classList.toggle('off', !v); refresh(); }, { label: 'Select ' + it.name });
      row.prepend(ck);
      if (o.renderItem) { const custom = o.renderItem(it); const wrap = S.h('<div class="rn"></div>'); if (custom) wrap.appendChild(custom); row.appendChild(wrap); }
      else row.appendChild(S.h(`<div class="rn"><b>${S.esc(it.name)}</b>${it.detail ? `<span title="${S.esc(it.detail)}">${S.esc(it.detail)}</span>` : ''}</div>`));
      if (it.badge) { const bd = typeof it.badge === 'string' ? ui.badge(it.badge, 'info') : ui.badge(it.badge.text, it.badge.kind); row.appendChild(bd); }
      columns.forEach(cn => {
        let v = '';
        if (cn === 'size') v = typeof it.size === 'number' ? S.fmt.bytes(it.size) : (it.size || '');
        if (cn === 'date') v = it.date == null ? '' : (it.date instanceof Date || typeof it.date === 'number') ? S.fmt.ago(it.date) : String(it.date);
        row.appendChild(S.h(`<span class="rcol ${cn}">${S.esc(v)}</span>`));
      });
      row.addEventListener('click', e => { if (e.target.closest('button,a,input')) return; ck.click(); });
      frag.appendChild(row);
    });
    listEl.appendChild(frag);
    refresh();
  }
  function refresh() {
    catChecks.forEach(([c, ck, row]) => { const st = catState(c); ck.set(st.all, st.some); row.querySelector('.cs').textContent = st.size ? S.fmt.bytes(st.s ? st.selSize : st.size) : (st.s + '/' + st.n); row.classList.toggle('unsel', !st.s); });
    const vis = visibleItems(), s = vis.filter(i => i.selected).length;
    saCheck.set(vis.length > 0 && s === vis.length, s > 0 && s < vis.length);
    const all = api.getSelected(), tot = cats.reduce((a, c) => a + c.items.reduce((x, i) => x + sizeOf(i), 0), 0), sel = all.reduce((a, i) => a + sizeOf(i), 0);
    const total = cats.reduce((a, c) => a + c.items.length, 0);
    el.querySelector('.rv-sumt').innerHTML = `<b>${S.fmt.num(all.length)}</b> item${all.length === 1 ? '' : 's'}${tot ? `, <b>${S.fmt.bytes(sel)}</b> selected` : ' selected'} <span style="color:var(--t3)">of ${S.fmt.num(total)}</span>`;
    el.querySelector('.rv-sum .meter-f').style.transform = `scaleX(${tot ? sel / tot : (total ? all.length / total : 0)})`;
    el.querySelector('.rv-run').disabled = !all.length;
  }
  const api = {
    el, kind: 'review',
    getSelected() { return cats.reduce((a, c) => a.concat(c.items.filter(i => i.selected)), []); },
    update(next) { cats = next || cats; active = clamp(active, 0, Math.max(0, cats.length - 1)); renderCats(); renderList(); },
    close(silent) { return closeReview(silent); },
    select(catId) { const i = cats.findIndex(c => c.id === catId); if (i >= 0) { active = i; renderCats(); renderList(); } }
  };
  let unstack = null, closed = false;
  function closeReview(silent, then) {
    if (closed) return; closed = true; if (unstack) unstack();
    if (!o.inline) {
      $('main').classList.remove('reviewing');
      el.classList.add('closing'); setTimeout(() => el.remove(), 300);
      if (!silent) S.sfx.close();
    }
    if (then) then(); else if (o.back && !silent) o.back();
  }
  el.querySelector('.rv-back').addEventListener('click', () => closeReview(false));
  el.querySelector('.rv-run').addEventListener('click', () => {
    const sel = api.getSelected(); if (!sel.length) return;
    const go = () => o.footer && o.footer.onRun && o.footer.onRun(sel);
    if (o.inline) go(); else closeReview(true, () => setTimeout(go, 160));
  });
  if (o.initial) { const i = cats.findIndex(c => c.id === o.initial); if (i >= 0) active = i; }
  paintSort(); renderCats(); renderList();
  if (!o.inline) {
    const layer = $('reviewLayer'); layer.innerHTML = '';
    layer.appendChild(el); $('main').classList.add('reviewing'); S.sfx.open();
    unstack = pushStack(api);
    setTimeout(() => { const b = el.querySelector('.rv-back'); b.focus({ preventScroll: true }); }, 60);
  }
  return api;
};

/* =========================================================== count animation helpers */
function decimalsOf(v) { const s = String(v); const i = s.indexOf('.'); return i < 0 ? 0 : s.length - i - 1; }
function fmtNum(v, dec) { return dec ? v.toLocaleString('en-US', { minimumFractionDigits: dec, maximumFractionDigits: dec }) : Math.round(v).toLocaleString('en-US'); }
S.countTo = (el, from, to, ms, dec, suffix) => {
  const t0 = performance.now(); dec = dec == null ? Math.max(decimalsOf(from), decimalsOf(to)) : dec; suffix = suffix || '';
  return new Promise(res => {
    const step = now => {
      if (!el.isConnected) return res();
      const k = clamp((now - t0) / ms, 0, 1), e = 1 - Math.pow(1 - k, 3);
      el.textContent = fmtNum(from + (to - from) * e, dec) + suffix;
      if (k < 1) requestAnimationFrame(step); else res();
    };
    if (S.state.reduceMotion || ms <= 0) { el.textContent = fmtNum(to, dec) + suffix; res(); } else requestAnimationFrame(step);
  });
};

/* =========================================================== standard module flow */
S.flow = (root, o) => {
  o = o || {};
  const art = o.art || S.current;
  const el = S.h(`<div class="flow${o.customResults ? ' custom' : ''}" data-state="landing">
    <div class="glow"></div>
    <div class="fl-art enter"><div class="fl-tilt"><div class="fl-art-in"><div class="fl-layers"></div><div class="fl-spec"></div></div></div></div>
    <div class="fl-land"><h1 class="fl-ltitle"></h1><p class="fl-lsub"></p><ul class="fl-feats"></ul><button type="button" class="fl-cfg" hidden>${S.icon('sliders')}<span>Configure Scan</span></button><div class="fl-chips"></div><div class="fl-extra"></div></div>
    <div class="fl-done"><span class="fl-badge"><svg viewBox="0 0 56 56"><circle class="fb-disc" cx="28" cy="28" r="27"/><path class="fb-tick" d="M17.5 29.2l7 7 14-15"/></svg></span></div>
    <div class="fl-head"><h1 class="fl-title"></h1><p class="fl-sub"></p></div>
    <div class="fl-steps"></div>
    <div class="fl-cards"></div>
    <div class="fl-custom"></div>
    <div class="fl-donebody"><div class="fl-stats"></div><div class="fl-dbar"></div><div class="fl-changes"></div><div class="fl-donebar"></div></div>
    <div class="fl-orbwrap"><span class="ring-track"></span><span class="pring"></span><span class="pring-dot"></span><span class="halo"></span><span class="halo h2"></span>
      <button type="button" class="orb" data-primary="1"><span class="orb-l"></span><span class="orb-s"></span></button><span class="orb-cap"></span></div>
    <div class="fl-ticker num"></div>
  </div>`);
  root.appendChild(el);
  const q = s => el.querySelector(s);
  const artBox = q('.fl-art'); artBox.addEventListener('animationend', e => { if (e.target === artBox) artBox.classList.remove('enter'); });
  const artIn = q('.fl-art-in'), title = q('.fl-title'), sub = q('.fl-sub'), orb = q('.orb'), orbL = q('.orb-l'), orbS = q('.orb-s'),
    ring = q('.pring'), dot = q('.pring-dot'), ticker = q('.fl-ticker'), cardsEl = q('.fl-cards'), stepsEl = q('.fl-steps'), statsEl = q('.fl-stats'), donebar = q('.fl-donebar'), custom = q('.fl-custom'),
    chipsEl = q('.fl-chips'), dbar = q('.fl-dbar'), chg = q('.fl-changes');
  let state = 'landing', raf = 0, tickT = 0, results = null, cardEls = [], artState = 'idle', runToken = 0;
  const alive = () => el.isConnected;
  const layersEl = q('.fl-layers'), specEl = q('.fl-spec'), landEl = q('.fl-land');
  q('.fl-cfg').addEventListener('click', e => S.configureScan(art, e.currentTarget));
  /* The art comes as one SVG whose top-level <g class="al-l" data-d=".."> groups are depth layers
     (art.js). Each layer moves to its own stacked <svg> so the pointer parallax only moves
     composited layers and never repaints the filters. Gradient and filter ids stay document-wide. */
  const setArt = st => {
    artState = st;
    const img = S.art3dSrc(art, S.state.holiday);
    artBox.classList.toggle('rendered', !!img);
    if (img) { layersEl.innerHTML = `<img class="fl-img" src="${img}" alt="" draggable="false">`; /* a CSS mask is a CORS fetch, which file:// refuses: no sheen there */ specEl.style.webkitMaskImage = specEl.style.maskImage = location.protocol === 'file:' ? 'none' : `url("${img}")`; return; }
    const str = S.art(art, { state: st, size: 250, badge: false });
    layersEl.innerHTML = str;
    const root0 = layersEl.firstElementChild;
    if (root0 && root0.tagName.toLowerCase() === 'svg') {
      const groups = [...root0.children].filter(g => g.classList && g.classList.contains('al-l'));
      if (groups.length > 1) groups.forEach(g => {
        const sv = root0.cloneNode(false); sv.removeAttribute('data-art'); sv.classList.add('fl-ly');
        sv.style.setProperty('--d', g.getAttribute('data-d') || '0');
        sv.appendChild(g); layersEl.appendChild(sv);
      });
      root0.classList.add('fl-ly0');
    }
    /* the specular sheen is masked by the art's own silhouette */
    if (!S.state.reduceMotion) { const m = 'url("data:image/svg+xml,' + encodeURIComponent(str) + '")'; specEl.style.webkitMaskImage = m; specEl.style.maskImage = m; }
  };
  const LANDING = S.landingCopy || {};
  const paintLanding = () => {
    const L = Object.assign({}, LANDING[art] || {}, o.landing || {});
    const lt = q('.fl-ltitle'); lt.textContent = (L.title || o.title || '');
    const ls = (S.state.holiday && L.hsub) ? L.hsub : (L.sub || landingCopy());
    q('.fl-lsub').innerHTML = String(ls).includes('<b>') ? ls : S.esc(ls);
    const HUES = ['#A855F7', '#3B82F6', '#22C55E'];
    q('.fl-feats').innerHTML = (L.feats || []).map((f, i) => `<li style="--dl:${120 + i * 70}ms">${S.badge3d(f[0], f[2] || HUES[i % 3], { size: 34, cls: 'fl-fi' })}<b>${S.esc(f[1])}</b></li>`).join('');
    q('.fl-feats').hidden = !(L.feats || []).length;
    const cfg = q('.fl-cfg'), sc = o.configure === false ? null : S.scanScopes[art];
    cfg.hidden = !sc;
    if (sc) { const v = S.scanScope(art); cfg.classList.toggle('custom', Object.values(v).some(x => !x)); }
  };
  /* CleanMyMac's landing has no status line under the feature rows, so o.chips is no longer shown. */
  const paintChips = () => { chipsEl.innerHTML = ''; };
  const setText = (t, s, anim) => {
    title.textContent = t || ''; sub.innerHTML = s == null ? '' : (String(s).includes('<b>') ? s : S.esc(s));
    if (anim !== false && !S.state.reduceMotion) { const h = q('.fl-head'); h.firstElementChild.classList.remove('swap-in'); sub.classList.remove('swap-in'); void h.offsetWidth; title.classList.add('swap-in'); sub.classList.add('swap-in'); }
  };
  const setState = st => {
    state = st; el.dataset.state = st;
    orb.toggleAttribute('data-primary', st !== 'done'); if (st !== 'done') orb.dataset.primary = '1';
  };
  const setP = f => { const d = clamp(f, 0, 1) * 360; ring.style.setProperty('--p', d + 'deg'); dot.style.transform = `rotate(${d}deg)`; };
  const press = () => { orb.classList.add('press'); setTimeout(() => orb.classList.remove('press'), 95); };
  const orbText = (l, s) => { orbL.textContent = l || ''; orbS.textContent = s || ''; };
  const landingCopy = () => {
    let s = o.sub || '';
    return s;
  };

  function landing() {
    cancelAnimationFrame(raf); clearInterval(tickT); runToken++;
    setState('landing'); setArt('idle'); setText(o.title, landingCopy(), false);
    orbText(o.scanLabel || 'Scan', ''); setP(0); ticker.textContent = '';
    cardsEl.innerHTML = ''; custom.innerHTML = ''; statsEl.innerHTML = ''; donebar.innerHTML = ''; stepsEl.innerHTML = ''; dbar.innerHTML = ''; chg.innerHTML = '';
    results = null; cardEls = []; paintChips(); paintLanding();
  }
  function scan() {
    if (state !== 'landing') return;
    press(); S.sfx.scan();
    const sc = o.scan || {}, ms = S.state.reduceMotion ? Math.min(sc.ms || 3600, 1600) : (sc.ms || 3600), steps = sc.steps || [];
    setState('scanning'); setArt('scanning'); setText(o.scanningTitle || 'Scanning…', steps[0] ? steps[0] : 'Looking through your PC. This only reads, nothing changes yet.');
    orbText('Stop', '');
    stepsEl.innerHTML = steps.map(s => `<span class="step"><i></i>${S.esc(s)}</span>`).join('');
    const stepEls = [...stepsEl.children];
    const t0 = performance.now(); let lastStep = -1;
    const loop = now => {
      if (!alive() || state !== 'scanning') return;
      const k = clamp((now - t0) / ms, 0, 1), e = k < .5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
      setP(e * .985 + (k >= 1 ? .015 : 0));
      orbS.textContent = Math.round(e * 100) + '%';
      if (stepEls.length) {
        const si = Math.min(stepEls.length - 1, Math.floor(k * stepEls.length));
        if (si !== lastStep) { stepEls.forEach((s, i) => { s.classList.toggle('done', i < si); s.classList.toggle('active', i === si); }); if (lastStep >= 0) S.sfx.tick(1.4); lastStep = si; sub.textContent = steps[si]; }
      }
      if (k < 1) raf = requestAnimationFrame(loop); else { stepEls.forEach(s => { s.classList.remove('active'); s.classList.add('done'); }); setTimeout(() => alive() && state === 'scanning' && showResults(), 260); }
    };
    raf = requestAnimationFrame(loop);
    const tk = () => { if (!alive() || state !== 'scanning') return; const t = sc.ticker ? sc.ticker() : ''; ticker.textContent = S.fmt.mid(t, 92); if (Math.random() < .4) S.sfx.tick(); tickT = setTimeout(tk, 40 + Math.random() * 40); };
    tk();
  }
  function stop() { if (state !== 'scanning') return; press(); S.sfx.close(); landing(); }

  function renderCards(cards) {
    cardsEl.innerHTML = ''; cardEls = [];
    cards.forEach((c, i) => {
      const hasNum = c.value != null && c.text == null;
      const frac = c.bar != null ? c.bar : c.ring;
      const card = S.h(`<div class="card in" style="--dl:${i * 70 + 120}ms" data-key="${S.esc(c.key || i)}">
        <div class="card-k">${c.icon ? S.icon(c.icon) : ''}<span>${S.esc(c.label || '')}</span></div>
        <div class="card-v">${hasNum ? `<span class="cv">${fmtNum(Number(c.value), decimalsOf(c.value))}</span>${c.unit ? `<small>${S.esc(c.unit)}</small>` : ''}` : `<span class="cv">${S.esc(c.text != null ? c.text : '')}</span>`}</div>
        <div class="card-s">${S.esc(c.sub || '')}</div>
        ${frac != null ? `<div class="card-bar"><div class="card-bt"><i class="card-bf" style="transform:scaleX(${clamp(Number(frac) || 0, 0, 1)})"></i></div>${c.detail ? `<div class="card-d">${c.detail}</div>` : ''}</div>` : (c.detail ? `<div class="card-bar"><div class="card-d">${c.detail}</div></div>` : '')}
        <span class="card-ok">${S.icon('check')}</span></div>`);
      if (c.review || o.onReview) {
        const r = S.h(`<button type="button" class="card-r" aria-label="Review details: ${S.esc(c.label || '')}">Review<span class="card-rx"> details</span>${S.icon('chevR')}</button>`);
        r.addEventListener('click', () => { S.sfx.tock(); if (c.review) c.review(); else o.onReview(c.key); });
        card.appendChild(r);
      }
      cardsEl.appendChild(card); cardEls.push([c, card]);
    });
    setTimeout(() => cardEls.forEach(([, card]) => caps.add(card, 'flat')), 700);
  }
  function showResults() {
    cancelAnimationFrame(raf); clearTimeout(tickT);
    results = (o.results ? o.results() : null) || { title: 'Scan complete', sub: '', cards: [] };
    setState('results'); setArt('idle'); setP(0); ticker.textContent = '';
    setText(results.title, results.sub);
    orbText(o.runLabel || 'Run', results.total || '');
    if (o.customResults) { custom.innerHTML = ''; o.customResults(custom, capi); }
    else renderCards(results.cards || []);
    S.sfx.found();
    if (o.onResults) o.onResults(results);
  }
  async function run() {
    if (state !== 'results') return;
    press(); S.sfx.sweep();
    const token = ++runToken;
    setState('running'); setArt('scanning');
    orbText(o.runningLabel || '0%', '');
    const per = (o.run && o.run.perCardMs) || 900;
    const items = cardEls.filter(([c]) => !c.skip);
    setText(o.runningTitle || 'Working on it…', items[0] ? items[0][0].label : 'Applying your selections');
    const n = Math.max(1, items.length), t0 = performance.now(), totalMs = items.length ? n * per : ((o.run && o.run.ms) || 2400);
    const prog = now => { if (!alive() || state !== 'running' || token !== runToken) return; const k = clamp((now - t0) / totalMs, 0, 1); setP(k); orbL.textContent = Math.round(k * 100) + '%'; if (k < 1) raf = requestAnimationFrame(prog); };
    raf = requestAnimationFrame(prog);
    const tk = () => { if (!alive() || state !== 'running' || token !== runToken) return; const t = (o.run && o.run.ticker) ? o.run.ticker() : (o.scan && o.scan.ticker ? o.scan.ticker() : ''); ticker.textContent = S.fmt.mid(t, 92); tickT = setTimeout(tk, 70 + Math.random() * 50); };
    tk();
    if (items.length) {
      for (const [c, card] of items) {
        if (!alive() || token !== runToken) return;
        card.classList.add('active'); sub.textContent = c.label || '';
        const cv = card.querySelector('.cv');
        if (c.value != null && c.text == null) await S.countTo(cv, Number(c.value), 0, per * .85, decimalsOf(c.value));
        else await new Promise(r => setTimeout(r, per * .85));
        if (!alive() || token !== runToken) return;
        if (c.text != null) cv.textContent = c.doneText || 'Done';
        card.classList.remove('active'); card.classList.add('ok'); S.sfx.tick(1.6);
        await new Promise(r => setTimeout(r, per * .15));
      }
    } else await new Promise(r => setTimeout(r, totalMs));
    if (!alive() || token !== runToken) return;
    clearTimeout(tickT); setP(1);
    setTimeout(() => alive() && token === runToken && finish(), 280);
  }
  function finish() {
    cancelAnimationFrame(raf); clearTimeout(tickT);
    const ctx = { cards: results ? results.cards : [], results, holiday: S.state.holiday };
    const d = (o.done ? o.done(ctx) : null) || {};
    setState('done'); ticker.textContent = ''; setArt('done');
    setText(d.title || (S.state.holiday ? 'Merry and clean!' : 'Well done!'), d.sub || '');
    statsEl.innerHTML = '';
    (d.stats || []).forEach(s => {
      const st = S.h(`<div class="stat"><b class="num"></b><span>${S.esc(s.label || '')}</span></div>`);
      statsEl.appendChild(st);
      const m = String(s.value).match(/^([\d,]*\.?\d+)(.*)$/), b = st.querySelector('b');
      if (m) { const num = parseFloat(m[1].replace(/,/g, '')); b.textContent = fmtNum(0, decimalsOf(m[1].replace(/,/g, ''))) + m[2]; setTimeout(() => S.countTo(b, 0, num, 900, decimalsOf(m[1].replace(/,/g, '')), m[2]), 420); }
      else b.textContent = s.value;
    });
    /* before → after bar for the drive (freed space drains out of the used part) */
    dbar.innerHTML = '';
    if (d.disk && d.disk.total) {
      const k = d.disk, used0 = (k.total - k.before) / k.total, used1 = (k.total - k.after) / k.total;
      const lbl = S.esc(k.drive || 'C:');
      dbar.innerHTML = `<div class="db-cap"><span>${lbl}</span><b class="num">${S.fmt.bytes(k.before)}</b>${S.icon('chevR')}<b class="num">${S.fmt.bytes(k.after)}</b><span>free of ${Math.round(k.total / 1073741824)} GB</span></div>
        <div class="db-t"><i class="db-used" style="width:${(used1 * 100).toFixed(2)}%"></i><i class="db-freed" style="left:${(used1 * 100).toFixed(2)}%;width:${Math.max(.6, (used0 - used1) * 100).toFixed(2)}%"></i></div>`;
      setTimeout(() => { const f = dbar.querySelector('.db-freed'); if (f) f.classList.add('go'); }, 650);
    }
    /* what changed: the first few journal lines, each with its own Undo */
    chg.innerHTML = '';
    const rows = (d.changes || []).filter(r => r && r[0]);
    if (rows.length) {
      const icOf = t => /clean|junk|cache|recycle|remov|leftover|bin|moved/i.test(t) ? 'trash' : /privacy|track|telemetry|advert/i.test(t) ? 'eye' : /startup/i.test(t) ? 'startup' : /maint|task|repair|dns|ram/i.test(t) ? 'gear' : /updat|definition/i.test(t) ? 'download' : /duplicate/i.test(t) ? 'file' : /setting|turned|tweak/i.test(t) ? 'sliders' : (modById(S.current) || {}).icon;
      const shown = rows.slice(0, d.disk ? 3 : 4), more = rows.length - shown.length;
      const box = S.h(`<div class="chg"><div class="chg-h"><b>What changed</b><span>Restore point made first${more > 0 ? ` · ${more} more` : ''}</span><button type="button" class="chg-all">${S.icon('undo')}Undo history</button></div></div>`);
      box.querySelector('.chg-all').addEventListener('click', () => { S.sfx.open(); if (S.openSettings) S.openSettings('undo'); });
      shown.forEach((r, i) => {
        const row = S.h(`<div class="chg-r" style="--dl:${640 + i * 60}ms"><span class="chg-i">${S.icon(icOf(r[0] + ' ' + (r[1] || '')))}</span><span class="chg-t"></span><span class="chg-v"></span><button type="button" class="chg-u">Undo</button></div>`);
        row.querySelector('.chg-t').textContent = r[0]; row.querySelector('.chg-v').textContent = r[1] || '';
        row.querySelector('.chg-u').addEventListener('click', e => { const b = e.currentTarget; if (row.classList.contains('undone')) return; row.classList.add('undone'); b.textContent = 'Undone'; S.sfx.toggle(false); S.ui.toast(`Undone: ${r[0]}. It is back the way it was.`, { kind: 'ok' }); });
        box.appendChild(row);
      });
      chg.appendChild(box);
    }
    donebar.innerHTML = '';
    const share = ui.button('Copy summary', { kind: 'ghost', icon: 'share', onClick: () => { S.sfx.tock(); S.ui.toast('Summary copied. Paste it anywhere.', { kind: 'ok' }); } });
    const done = ui.button(d.doneLabel || 'Done', { kind: 'primary', onClick: () => { S.sfx.tock(); landing(); if (o.onDone) o.onDone(); } });
    done.dataset.primary = '1'; done.style.minWidth = '120px';
    donebar.append(share, done);
    S.sfx.done();
    if (S.state.holiday) S.confetti();
    if (S.recordRun && d.record !== false) S.recordRun({ module: S.current, title: d.historyTitle || (modById(S.current) || {}).name, stats: d.stats || [], changes: d.changes });
  }
  orb.addEventListener('click', () => ({ landing: scan, scanning: stop, results: run, running: () => {}, done: () => {} })[state]());
  const capi = {
    flow: el,
    run: () => run(),
    setOrb: (l, s) => orbText(l, s),
    setTitle: t => { title.textContent = t; },
    setSub: s => { sub.textContent = s; },
    reset: () => landing(),
    get results() { return results; }
  };
  const offTheme = S.on('theme', () => { if (!alive()) { offTheme(); return; } setArt(artState); if (state === 'landing') { sub.textContent = landingCopy(); paintLanding(); } if (S.state.reduceMotion) tlReset(); });

  /* ---- the illustration follows the pointer: tilt, sheen and depth parallax on a spring ---- */
  const tiltEl = q('.fl-tilt');
  const tl = { x: 0, y: 0, vx: 0, vy: 0, tx: 0, ty: 0, s: 0, vs: 0, ts: 0, raf: 0, last: 0 };
  const TILT = 12, SHIFT = 9;
  function tlApply() {
    const amp = state === 'landing' ? 1 : .45, x = tl.x * amp, y = tl.y * amp, s = tl.s;
    tiltEl.style.transform = `translate3d(${(x * SHIFT).toFixed(2)}px,${(y * SHIFT * .7).toFixed(2)}px,0) rotateX(${(-y * TILT).toFixed(3)}deg) rotateY(${(x * TILT).toFixed(3)}deg) scale(${(1 + s * .05).toFixed(4)},${(1 - s * .07).toFixed(4)})`;
    artBox.style.setProperty('--px', x.toFixed(4)); artBox.style.setProperty('--py', y.toFixed(4));
    artBox.style.setProperty('--sx', (50 + x * 38).toFixed(1) + '%'); artBox.style.setProperty('--sy', (42 + y * 38).toFixed(1) + '%');
    artBox.style.setProperty('--so', Math.min(1, Math.hypot(x, y) * 1.3).toFixed(3));
  }
  function tlStep(now) {
    tl.raf = 0;
    if (!alive()) return;
    const dt = Math.min(.034, ((now - (tl.last || now)) / 1000) || .016); tl.last = now;
    const k = 90, d = 15, k2 = 520, d2 = 20;
    tl.vx += (k * (tl.tx - tl.x) - d * tl.vx) * dt; tl.x += tl.vx * dt;
    tl.vy += (k * (tl.ty - tl.y) - d * tl.vy) * dt; tl.y += tl.vy * dt;
    tl.vs += (k2 * (tl.ts - tl.s) - d2 * tl.vs) * dt; tl.s += tl.vs * dt;
    tlApply();
    const still = Math.abs(tl.tx - tl.x) < .0008 && Math.abs(tl.ty - tl.y) < .0008 && Math.abs(tl.vx) + Math.abs(tl.vy) < .002 && Math.abs(tl.ts - tl.s) < .001 && Math.abs(tl.vs) < .01;
    if (still) { tl.x = tl.tx; tl.y = tl.ty; tl.s = tl.ts; tlApply(); tl.last = 0; return; }
    tl.raf = requestAnimationFrame(tlStep);
  }
  const tlKick = () => { if (!tl.raf) tl.raf = requestAnimationFrame(tlStep); };
  function tlReset() { cancelAnimationFrame(tl.raf); Object.assign(tl, { x: 0, y: 0, vx: 0, vy: 0, tx: 0, ty: 0, s: 0, vs: 0, ts: 0, raf: 0, last: 0 }); tiltEl.style.transform = ''; ['--px', '--py', '--sx', '--sy', '--so'].forEach(v => artBox.style.removeProperty(v)); }
  el.addEventListener('pointermove', e => {
    if (S.state.reduceMotion || e.pointerType === 'touch') return;
    const r = el.getBoundingClientRect(), a = artBox.getBoundingClientRect();
    if (!r.width || !a.width) return;
    const cx = a.left + a.width / 2, cy = a.top + a.height / 2;
    tl.tx = clamp((e.clientX - cx) / (r.width * .5) * 1.35, -1, 1);
    tl.ty = clamp((e.clientY - cy) / (r.height * .5) * 1.35, -1, 1);
    tlKick();
  });
  el.addEventListener('pointerleave', () => { tl.tx = 0; tl.ty = 0; if (!S.state.reduceMotion) tlKick(); });
  artBox.addEventListener('pointerdown', e => {
    if (e.button !== 0) return;
    S.sfx.squish();
    if (S.state.reduceMotion) return;
    tl.ts = 1; tlKick();
    setTimeout(() => { tl.ts = 0; tlKick(); }, 110);
  });
  landing();
  return {
    el,
    extra: q('.fl-extra'),
    reset: () => landing(),
    scan: () => scan(),
    run: () => run(),
    finish: () => finish(),
    showResults: () => showResults(),
    setOrb: (l, s) => orbText(l, s),
    get state() { return state; }
  };
};

/* =========================================================== holiday: snow */
/* Two canvases: the back one sits under the content (behind cards, blurred by the sidebar acrylic),
   the front one carries only a few larger flakes so headlines and labels stay clear. */
const snow = (() => {
  let cvs = {}, cxs = {}, flakes = [], sprites = [], crystal = null, running = false, raf = 0, last = 0, wind = 6, windT = 6, nextGust = 0, gustEnd = 0, W = S.WIN.w, H = S.WIN.h, dpr = 1;
  const LAYERS = [
    { n: 18, r: [0.5, 1.0], v: [10, 18], a: [.22, .38], blur: 1.6, sway: 6, depth: .5, cv: 'back' },
    { n: 11, r: [0.8, 1.4], v: [16, 26], a: [.35, .5], blur: .6, sway: 10, depth: .8, cv: 'back' },
    { n: 4, r: [1.1, 1.7], v: [22, 32], a: [.45, .62], blur: 0, sway: 14, depth: 1.2, cv: 'front' }
  ];
  function sprite(blur) {
    const s = document.createElement('canvas'); s.width = s.height = 64; const c = s.getContext('2d');
    const g = c.createRadialGradient(32, 32, 0, 32, 32, 32);
    const hard = blur === 0 ? .35 : blur < 1 ? .4 : .15;
    g.addColorStop(0, 'rgba(255,255,255,1)'); g.addColorStop(hard, 'rgba(255,255,255,.92)'); g.addColorStop(Math.min(.95, hard + .3), 'rgba(255,255,255,.3)'); g.addColorStop(1, 'rgba(255,255,255,0)');
    c.fillStyle = g; c.fillRect(0, 0, 64, 64); return s;
  }
  function crystalSprite() {
    const s = document.createElement('canvas'); s.width = s.height = 64; const c = s.getContext('2d');
    c.translate(32, 32); c.strokeStyle = 'rgba(255,255,255,.96)'; c.lineWidth = 3.4; c.lineCap = 'round';
    const R = 27; c.beginPath();
    for (let i = 0; i < 6; i++) { const a = i * Math.PI / 3, ca = Math.cos(a), sa = Math.sin(a); c.moveTo(0, 0); c.lineTo(ca * R, sa * R);
      const bx = ca * R * .55, by = sa * R * .55; c.moveTo(bx, by); c.lineTo(bx + Math.cos(a + .75) * R * .3, by + Math.sin(a + .75) * R * .3); c.moveTo(bx, by); c.lineTo(bx + Math.cos(a - .75) * R * .3, by + Math.sin(a - .75) * R * .3); }
    c.stroke(); c.beginPath(); c.arc(0, 0, 3.2, 0, 6.3); c.fillStyle = '#fff'; c.fill(); return s;
  }
  function seed() { flakes = []; LAYERS.forEach((L, li) => { for (let i = 0; i < L.n; i++) flakes.push(mk(li, true)); }); }
  function mk(li, anyY) { const L = LAYERS[li]; return { li, x: rnd(-40, W + 40), y: anyY ? rnd(-20, H) : rnd(-40, -6), r: rnd(L.r[0], L.r[1]), v: rnd(L.v[0], L.v[1]), a: rnd(L.a[0], L.a[1]), ph: rnd(0, 6.28), sp: rnd(.4, 1.1), cr: L.crystals ? Math.random() < L.crystals : false, rot: rnd(0, 6.28), vr: rnd(-.6, .6) }; }
  function resize() {
    dpr = (window.devicePixelRatio || 1) * (S._scale || 1);
    Object.keys(cvs).forEach(k => { const cv = cvs[k]; cv.width = Math.round(W * dpr); cv.height = Math.round(H * dpr); cxs[k].setTransform(dpr, 0, 0, dpr, 0, 0); });
  }
  function frame(now) {
    if (!running) return;
    const dt = Math.min(.05, (now - (last || now)) / 1000); last = now;
    const t = now / 1000;
    if (t > nextGust) { windT = rnd(35, 75) * (Math.random() < .25 ? -1 : 1); gustEnd = t + rnd(1.5, 3); nextGust = t + rnd(9, 18); }
    if (t > gustEnd) windT = 6;
    wind += (windT - wind) * Math.min(1, dt * (Math.abs(windT) > Math.abs(wind) ? 1.2 : .5));
    Object.keys(cxs).forEach(k => cxs[k].clearRect(0, 0, W, H));
    for (const f of flakes) {
      const L = LAYERS[f.li], cx = cxs[L.cv]; if (!cx) continue;
      f.y += f.v * dt; f.ph += dt * f.sp; f.rot += f.vr * dt;
      f.x += (wind * L.depth + Math.sin(f.ph) * L.sway * .6) * dt;
      if (f.y > H + 8 || f.x < -60 || f.x > W + 60) { Object.assign(f, mk(f.li, false)); if (wind > 20) f.x = rnd(-60, W * .7); else if (wind < -20) f.x = rnd(W * .3, W + 60); }
      cx.globalAlpha = f.a;
      if (f.cr) { const s = f.r * 2.4; cx.save(); cx.translate(f.x, f.y); cx.rotate(f.rot); cx.drawImage(crystal, -s, -s, s * 2, s * 2); cx.restore(); }
      else { const s = f.r * (L.blur > 1 ? 3.2 : L.blur > 0 ? 2.6 : 2.1); cx.drawImage(sprites[f.li], f.x - s, f.y - s, s * 2, s * 2); }
    }
    Object.keys(cxs).forEach(k => { cxs[k].globalAlpha = 1; });
    raf = requestAnimationFrame(frame);
  }
  function sync() {
    if (!cvs.front) {
      const fr = $('snow'), bk = $('snowBack'); if (!fr) return;
      cvs.front = fr; cxs.front = fr.getContext('2d');
      if (bk) { cvs.back = bk; cxs.back = bk.getContext('2d'); } else { LAYERS.forEach(L => { L.cv = 'front'; }); }
      sprites = LAYERS.map(L => sprite(L.blur)); crystal = crystalSprite(); resize(); seed();
    }
    const want = S.state.holiday && S.state.snow && !S.state.reduceMotion;
    if (want && !running) { running = true; last = 0; nextGust = performance.now() / 1000 + rnd(4, 9); raf = requestAnimationFrame(frame); }
    if (!want && running) { running = false; cancelAnimationFrame(raf); Object.keys(cxs).forEach(k => cxs[k].clearRect(0, 0, W, H)); }
  }
  return { sync, resize, gust() { windT = 70; gustEnd = performance.now() / 1000 + 2.5; } };
})();
S.snow = snow;

/* =========================================================== holiday: snow caps */
const caps = (() => {
  const list = [];
  const FULL = 60000;
  let capSeed = 11;
  const srng = seed => { let a = seed >>> 0 || 1; return () => { a = (a + 0x6D2B79F5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; };
  /* a ledge of 5–9 rounded drifts, seeded per host so no two caps match */
  function flatPath(w, seed, low) {
    const R = srng(seed), H = low ? 8 : 14, n = Math.max(5, Math.min(9, Math.round(w / 34) + Math.floor(R() * 3) - 1));
    const ws = Array.from({ length: n }, () => .6 + R() * .8), sw = ws.reduce((a, b) => a + b, 0);
    let x = 4, d = `M 1.5 ${H + 3.5} Q 0 ${H + .5} ${x} ${H - 1.5}`;
    ws.forEach((k, i) => {
      const bw = (w - 8) * k / sw, x1 = x + bw, edge = (i === 0 || i === n - 1) ? .55 : 1;
      const h = H * (.5 + R() * .5) * edge, dip = H - (1 + R() * 2.4);
      d += ` C ${(x + bw * .12).toFixed(1)} ${(H - h * 1.18).toFixed(1)} ${(x1 - bw * .12).toFixed(1)} ${(H - h * 1.18).toFixed(1)} ${x1.toFixed(1)} ${(i === n - 1 ? H - 1.5 : dip).toFixed(1)}`;
      x = x1;
    });
    d += ` Q ${w} ${H + .5} ${w - 1.5} ${H + 3.5}`;
    const drips = [w * (.25 + R() * .15), w * (.62 + R() * .2)];
    d += ` L ${(drips[1] + 7).toFixed(1)} ${H + 3} Q ${drips[1].toFixed(1)} ${H + 6.5} ${(drips[1] - 7).toFixed(1)} ${H + 3}`;
    d += ` L ${(drips[0] + 6).toFixed(1)} ${H + 3} Q ${drips[0].toFixed(1)} ${H + 5.5} ${(drips[0] - 6).toFixed(1)} ${H + 3} Z`;
    return { d, H: H + 7, under: `M 3 ${H + 3} H ${w - 3}` };
  }
  /* the Scan button: three soft drifts sitting on the top of the circle, 70% of its width */
  function orbPath(R, w) {
    const H = 13, hw = w / 2, base = x => R - Math.sqrt(Math.max(0, R * R - x * x));
    const N = 36, bump = [[-.62, .62], [-.06, 1], [.52, .72]];
    let top = '', bottom = '';
    for (let i = 0; i <= N; i++) {
      const x = -hw + w * i / N, u = x / hw;
      let th = 0; bump.forEach(([c, a]) => { th = Math.max(th, a * Math.max(0, 1 - Math.pow((u - c) / .42, 2))); });
      th = H * Math.pow(th, .7) * Math.pow(1 - u * u, .35);
      top += `${i ? ' L' : 'M'} ${(x + hw).toFixed(1)} ${(H + base(x) - th).toFixed(1)}`;
    }
    for (let i = N; i >= 0; i--) { const x = -hw + w * i / N; bottom += ` L ${(x + hw).toFixed(1)} ${(H + base(x) + 1).toFixed(1)}`; }
    return { d: top + bottom + ' Z', H: H + base(hw) + 2, base: H };
  }
  function build(host, kind, w) {
    const g = nid('sc');
    const wrap = S.h('<div class="scap"><div class="puffs"></div></div>');
    let p;
    if (kind === 'orb') { p = orbPath(66, w); } else p = flatPath(w, capSeed += 7, kind === 'low');
    const svg = `<svg viewBox="0 0 ${w} ${p.H}" preserveAspectRatio="none" style="height:${p.H}px"><defs><linearGradient id="${g}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset=".6" stop-color="#F4F7FC"/><stop offset="1" stop-color="#D3DEEC"/></linearGradient></defs><path d="${p.d}" fill="url(#${g})"/>${p.under ? `<path d="${p.under}" stroke="#DDE7F2" stroke-width="1" fill="none"/>` : ''}<path d="${p.d}" fill="none" stroke="rgba(110,130,165,.22)" stroke-width=".6"/></svg>`;
    wrap.insertAdjacentHTML('beforeend', svg);
    if (kind === 'orb') { wrap.style.left = ((132 - w) / 2) + 'px'; wrap.style.right = 'auto'; wrap.style.width = w + 'px'; const sv = wrap.querySelector('svg'); sv.style.bottom = (-(p.H - p.base)) + 'px'; sv.style.transformOrigin = `50% ${(p.base / p.H * 100).toFixed(1)}%`; }
    host.appendChild(wrap);
    return wrap;
  }
  function add(host, kind, hoverEl) {
    if (!host || host._cap) return;
    const w = kind === 'orb' ? 92 : Math.max(60, Math.round(host.offsetWidth || 200));
    const cap = { host, el: build(host, kind, w), born: performance.now() - (S._capHead || 0), kind };
    host._cap = cap; list.push(cap);
    (hoverEl || host).addEventListener('pointerenter', () => puff(cap));
    paint(cap);
  }
  function grow(cap) { return clamp(.5 + (performance.now() - cap.born) / FULL * .5, 0, 1); }
  function paint(cap) { cap.el.style.setProperty('--grow', grow(cap).toFixed(3)); }
  function puff(cap) {
    if (!S.state.holiday || cap.puffing || grow(cap) < .3) return;
    cap.puffing = true; cap.el.classList.add('puff'); S.sfx.poof();
    const pf = cap.el.querySelector('.puffs'), w = cap.host.offsetWidth || 100;
    for (let i = 0; i < 9; i++) { const d = S.h(`<i style="left:${rnd(.15, .85) * (cap.kind === 'orb' ? 92 : w)}px;--dx:${rnd(-10, 34)}px;--dy:${rnd(-30, -8)}px;animation-delay:${rnd(0, 80)}ms;width:${rnd(3, 7)}px;height:${rnd(3, 7)}px"></i>`); pf.appendChild(d); }
    setTimeout(() => { pf.innerHTML = ''; cap.el.classList.remove('puff'); cap.born = performance.now() + 2000; cap.el.querySelector('svg').style.transition = 'none'; cap.el.style.setProperty('--grow', '0'); requestAnimationFrame(() => { cap.el.querySelector('svg').style.transition = ''; cap.puffing = false; }); }, 600);
  }
  setInterval(() => { for (let i = list.length - 1; i >= 0; i--) { const c = list[i]; if (!c.host.isConnected) { list.splice(i, 1); continue; } if (!c.puffing) paint(c); } }, 2000);
  return {
    add, puffEl(host) { if (host && host._cap) puff(host._cap); },
    fill() { list.forEach(c => { c.born = performance.now() - FULL; paint(c); }); S._capHead = FULL; }
  };
})();
S.snowcap = (el, kind) => caps.add(el, kind || 'flat');
S.snowcaps = caps;

/* =========================================================== holiday: string of lights */
const lights = { built: null };
function buildLights() {
  const svg = $('lights'); if (!svg) return;
  lights.built = S.state.holiday;
  if (!S.state.holiday) { svg.innerHTML = ''; return; }
  const W = 940, anchors = [], span = 117.5;
  for (let x = -10; x <= W + 20; x += span) anchors.push(x);
  const cols = ['#FFE7A8', '#E8384D', '#2DB86C', '#F5B52E', '#FFE7A8', '#E8384D', '#2DB86C', '#F5B52E', '#7FC1FF'];
  const g = nid('lt');
  let defs = '', wire = '', wire2 = '', bulbs = '';
  const uniq = [...new Set(cols)];
  uniq.forEach((c, i) => { defs += `<radialGradient id="${g}${i}" cx=".38" cy=".3" r=".75"><stop offset="0" stop-color="#fff" stop-opacity=".95"/><stop offset=".28" stop-color="${c}"/><stop offset="1" stop-color="${shade(c, -.38)}"/></radialGradient>`; });
  let k = 0;
  for (let i = 0; i < anchors.length - 1; i++) {
    const x0 = anchors[i], x1 = anchors[i + 1], y0 = 4, sag = 16 + (i % 2) * 3, cx0 = (x0 + x1) / 2, cy0 = y0 + sag * 2;
    wire += `M ${x0} ${y0} Q ${cx0} ${cy0} ${x1} ${y0} `;
    wire2 += `M ${x0} ${y0 + .8} Q ${cx0} ${cy0 + .8} ${x1} ${y0 + .8} `;
    const nb = 4;
    for (let j = 1; j <= nb; j++) {
      const t = j / (nb + 1), x = (1 - t) * (1 - t) * x0 + 2 * (1 - t) * t * cx0 + t * t * x1, y = (1 - t) * (1 - t) * y0 + 2 * (1 - t) * t * cy0 + t * t * y0;
      const slope = 2 * (1 - t) * (cy0 - y0) + 2 * t * (y0 - cy0), dx = 2 * (1 - t) * (cx0 - x0) + 2 * t * (x1 - cx0);
      const ang = Math.atan2(slope, dx) * 180 / Math.PI * .55 + rnd(-8, 8);
      const c = cols[k % cols.length], ci = uniq.indexOf(c); k++;
      bulbs += `<g transform="translate(${x.toFixed(1)} ${y.toFixed(1)}) rotate(${ang.toFixed(1)})">
        <rect x="-2.4" y="-.5" width="4.8" height="5" rx="1" fill="#1E3326"/><rect x="-2.4" y="-.5" width="4.8" height="1.3" rx=".6" fill="#3A5A44"/>
        <g class="bulb" style="--d:${rnd(2, 5).toFixed(2)}s;--dl:${(-rnd(0, 5)).toFixed(2)}s">
          <ellipse cx="0" cy="11" rx="6.2" ry="7.6" fill="${c}" opacity=".16"/>
          <path d="M0 4 C 4.6 4 4.4 10 3.4 14 C 2.6 17 1.2 18.4 0 18.4 C -1.2 18.4 -2.6 17 -3.4 14 C -4.4 10 -4.6 4 0 4 Z" fill="url(#${g}${ci})"/>
          <ellipse cx="-1.4" cy="8.6" rx="1" ry="2.2" fill="#fff" opacity=".75" transform="rotate(12 -1.4 8.6)"/>
        </g></g>`;
    }
  }
  svg.setAttribute('viewBox', `0 0 ${W} 46`);
  svg.innerHTML = `<defs>${defs}</defs><path d="${wire2}" fill="none" stroke="#3B4A3C" stroke-width="1" opacity=".7"/><path d="${wire}" fill="none" stroke="#141A15" stroke-width="1.4"/>${bulbs}`;
}
function shade(hex, f) {
  const n = parseInt(hex.slice(1), 16); let r = n >> 16, g = (n >> 8) & 255, b = n & 255;
  const m = v => clamp(Math.round(f < 0 ? v * (1 + f) : v + (255 - v) * f), 0, 255);
  return '#' + [m(r), m(g), m(b)].map(v => v.toString(16).padStart(2, '0')).join('');
}
S.shade = shade;

/* =========================================================== holiday: confetti */
const confetti = (() => {
  let cv, cx, parts = [], raf = 0, dpr = 1;
  const W = S.WIN.w, H = S.WIN.h;
  function resize() { if (!cv) return; dpr = (window.devicePixelRatio || 1) * (S._scale || 1); cv.width = Math.round(W * dpr); cv.height = Math.round(H * dpr); cx.setTransform(dpr, 0, 0, dpr, 0, 0); }
  function flake(c, s) { c.beginPath(); for (let i = 0; i < 6; i++) { const a = i * Math.PI / 3; c.moveTo(0, 0); c.lineTo(Math.cos(a) * s, Math.sin(a) * s); const bx = Math.cos(a) * s * .55, by = Math.sin(a) * s * .55; c.moveTo(bx, by); c.lineTo(bx + Math.cos(a + .7) * s * .3, by + Math.sin(a + .7) * s * .3); c.moveTo(bx, by); c.lineTo(bx + Math.cos(a - .7) * s * .3, by + Math.sin(a - .7) * s * .3); } c.stroke(); }
  function star(c, s) { c.beginPath(); for (let i = 0; i < 10; i++) { const r = i % 2 ? s * .45 : s, a = -Math.PI / 2 + i * Math.PI / 5; c[i ? 'lineTo' : 'moveTo'](Math.cos(a) * r, Math.sin(a) * r); } c.closePath(); c.fill(); }
  function burst() {
    if (S.state.reduceMotion) return;
    if (!cv) { cv = $('confetti'); cx = cv.getContext('2d'); resize(); }
    const palette = ['#FFFFFF', '#E6F1FF', '#F5C451', '#E8384D', '#35C27E', '#FFFFFF'];
    for (let i = 0; i < 70; i++) {
      const isStar = Math.random() < .45, left = i % 2 === 0;
      /* keep clear of the headline column (content centre 710 ± 260) */
      parts.push({ x: left ? rnd(262, 430) : rnd(990, W - 18), y: rnd(-120, -10), vx: left ? rnd(-36, 12) : rnd(-12, 36), vy: rnd(60, 200), rot: rnd(0, 6), vr: rnd(-3, 3), s: rnd(6, 11), star: isStar, c: isStar ? palette[2 + (i % 3)] : palette[i % 2], sw: rnd(0, 6), life: 0, delay: rnd(0, .9) });
    }
    if (!raf) { let last = performance.now(); const step = now => { const dt = Math.min(.05, (now - last) / 1000); last = now; cx.clearRect(0, 0, W, H);
      parts = parts.filter(p => p.y < H + 30 && p.life < 4);
      parts.forEach(p => { p.life += dt; if (p.life < p.delay) return; p.vy += 120 * dt; p.vy = Math.min(p.vy, 260); p.sw += dt * 3; p.x += (p.vx + Math.sin(p.sw) * 30) * dt; p.y += p.vy * dt; p.rot += p.vr * dt;
        cx.save(); cx.translate(p.x, p.y); cx.rotate(p.rot); cx.globalAlpha = clamp(4 - p.life, 0, 1); cx.strokeStyle = p.c; cx.fillStyle = p.c; cx.lineWidth = 2; cx.lineCap = 'round'; if (p.star) star(cx, p.s); else flake(cx, p.s); cx.restore(); });
      if (parts.length) raf = requestAnimationFrame(step); else { raf = 0; cx.clearRect(0, 0, W, H); } };
      raf = requestAnimationFrame(step); }
  }
  return { burst, resize };
})();
S.confetti = () => confetti.burst();

/* =========================================================== taskbar clock */
function clock() {
  const d = S.now(), el = $('tkClock'); if (!el) return;
  el.innerHTML = `<b>${d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}</b><span>${d.toLocaleDateString('en-US')}</span>`;
}

/* =========================================================== keyboard */
function onKey(e) {
  const tag = (e.target && e.target.tagName) || '';
  if (e.key === 'Escape') {
    const top = stack[stack.length - 1];
    if (top) { if (top.kind === 'sheet' && top.dismissable === false) return; e.preventDefault(); top.close(); return; }
    if (S.closeDesk && S.closeDesk()) e.preventDefault();
    return;
  }
  if ((e.ctrlKey || e.metaKey) && /^[0-9]$/.test(e.key)) {
    e.preventDefault(); const m = S.sideModules()[(+e.key + 9) % 10];
    if (stack.some(s => s.kind === 'sheet')) return;
    if (m && S.current !== m.id) { S.sfx.tock(); S.go(m.id); }
    return;
  }
  if (e.key === 'Enter' && !e.ctrlKey && !e.altKey) {
    if (/INPUT|TEXTAREA|SELECT/.test(tag)) return;
    if (e.target && e.target.closest && e.target.closest('button,[role=option],[role=tab],a')) return;
    if (stack.some(s => s.kind === 'sheet' || s.kind === 'pop')) return;
    const scope = $('main').classList.contains('reviewing') ? $('reviewLayer') : $('screen');
    const p = [...scope.querySelectorAll('[data-primary]')].find(x => x.offsetParent !== null && !x.disabled && getComputedStyle(x.closest('.fl-orbwrap,.fl-donebar,.rv-foot') || x).opacity !== '0');
    if (p) { e.preventDefault(); p.click(); }
  }
}

/* =========================================================== boot */
S.boot = () => {
  if (booted) return;
  buildSide();
  addEventListener('resize', fit); fit();
  applyTheme();
  const start = (location.hash || '').slice(1);
  S.go(modById(start) ? start : 'smart');
  booted = true;
  document.addEventListener('keydown', onKey);
  clock(); setInterval(clock, 10000);
  $('win').querySelectorAll('.caps button').forEach(b => b.addEventListener('click', () => S.ui.toast(b.classList.contains('cap-close') ? 'This is a prototype window, so it stays open.' : 'Window controls are for show in the prototype.', { kind: 'info' })));
  window.addEventListener('hashchange', () => { const id = location.hash.slice(1); if (modById(id) && id !== S.current) S.go(id); });
  if (window.__spruceMissing && window.__spruceMissing.length) console.info('[Spruce] not loaded yet:', window.__spruceMissing.join(', '));
  if (S.extrasBoot) S.extrasBoot();
  S.emit('boot');
};
})();
