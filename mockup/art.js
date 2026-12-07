/* Spruce mockup v2 — art.js
 * Every illustration in the prototype, drawn as inline SVG. All art is original.
 * Contract: docs/MOCKUP_API.md. Loads before core.js.
 *   S.artRegistry[id](opts) -> svg string   opts = {state:'idle'|'scanning'|'done', size, holiday}
 *   S.art(id, opts)  (fallback; core may override)
 *   S.artIcon(name, hue?, size?)   S.artPhoto(seed, w, h)
 * Style: soft clay 3D, key light top-left, contact shadow, crisp speculars.
 * Every gradient/filter id is prefixed per call so many SVGs can share a page.
 * Motion is SMIL inside the SVG (local coordinates, no global CSS), only in the
 * 'scanning' state, plus a one-shot pop for the 'done' badge. No motion at all
 * when S.state.reduceMotion or prefers-reduced-motion is set.
 */
window.S = window.S || {};
(function (S) {
  'use strict';

  /* ---------- small helpers ---------- */
  let N = 0;
  const f = (n) => Math.round(n * 10) / 10;
  function hash(s) {
    let h = 2166136261 >>> 0;
    s = String(s);
    for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619); }
    return h >>> 0;
  }
  function rng(seed) {
    let a = (seed >>> 0) || 1;
    return function () {
      a = (a + 0x6D2B79F5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  function hex(h) {
    h = h.replace('#', '');
    if (h.length === 3) h = h.split('').map((x) => x + x).join('');
    return [0, 2, 4].map((i) => parseInt(h.substr(i, 2), 16));
  }
  function mix(a, b, t) {
    const A = hex(a), B = hex(b);
    return '#' + A.map((v, i) => Math.round(v + (B[i] - v) * t).toString(16).padStart(2, '0')).join('');
  }
  const hsl = (h, s, l) => `hsl(${f(((h % 360) + 360) % 360)} ${s}% ${l}%)`;
  const pol = (cx, cy, r, a) => [cx + r * Math.cos(a * Math.PI / 180), cy + r * Math.sin(a * Math.PI / 180)];
  function arcD(cx, cy, r, a0, a1) {
    const p0 = pol(cx, cy, r, a0), p1 = pol(cx, cy, r, a1);
    return `M${f(p0[0])} ${f(p0[1])} A${r} ${r} 0 ${(a1 - a0) > 180 ? 1 : 0} 1 ${f(p1[0])} ${f(p1[1])}`;
  }
  function sector(cx, cy, r0, r1, a0, a1) {
    const a = pol(cx, cy, r1, a0), b = pol(cx, cy, r1, a1), c = pol(cx, cy, r0, a1), d = pol(cx, cy, r0, a0);
    const L = (a1 - a0) > 180 ? 1 : 0;
    return `M${f(a[0])} ${f(a[1])} A${r1} ${r1} 0 ${L} 1 ${f(b[0])} ${f(b[1])} L${f(c[0])} ${f(c[1])} A${r0} ${r0} 0 ${L} 0 ${f(d[0])} ${f(d[1])}Z`;
  }
  function donut(cx, cy, r0, r1) {
    const c = (r) => `M${cx - r} ${cy}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0Z`;
    return c(r1) + c(r0);
  }
  function crSeg(p) {
    let d = '';
    for (let i = 0; i < p.length - 1; i++) {
      const p0 = p[Math.max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.min(p.length - 1, i + 2)];
      d += ` C${f(p1[0] + (p2[0] - p0[0]) / 6)} ${f(p1[1] + (p2[1] - p0[1]) / 6)} ${f(p2[0] - (p3[0] - p1[0]) / 6)} ${f(p2[1] - (p3[1] - p1[1]) / 6)} ${f(p2[0])} ${f(p2[1])}`;
    }
    return d;
  }
  const smooth = (p) => `M${f(p[0][0])} ${f(p[0][1])}` + crSeg(p);
  function cubicPts(a, b, c, d, n) {
    const o = [];
    for (let i = 0; i <= n; i++) {
      const t = i / n, u = 1 - t;
      o.push([u * u * u * a[0] + 3 * u * u * t * b[0] + 3 * u * t * t * c[0] + t * t * t * d[0],
              u * u * u * a[1] + 3 * u * u * t * b[1] + 3 * u * t * t * c[1] + t * t * t * d[1]]);
    }
    return o;
  }
  function linePts(x0, y0, x1, y1, step) {
    const n = Math.max(2, Math.round(Math.hypot(x1 - x0, y1 - y0) / (step || 9)));
    const o = [];
    for (let i = 0; i <= n; i++) o.push([x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n]);
    return o;
  }
  function arcPts(cx, cy, r, a0, a1, step) {
    const n = Math.max(2, Math.round(Math.abs(a1 - a0) * Math.PI / 180 * r / (step || 9)));
    const o = [];
    for (let i = 0; i <= n; i++) o.push(pol(cx, cy, r, a0 + (a1 - a0) * i / n));
    return o;
  }

  function stillMotion() {
    try {
      if (S.state && S.state.reduceMotion) return true;
      return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    } catch (e) { return false; }
  }

  /* ---------- per-call context ---------- */
  function ctx(P, opts) {
    opts = opts || {};
    const p = 'sp' + (++N).toString(36) + '-';
    const c = {
      p, P,
      st: opts.state || 'idle',
      hol: opts.holiday != null ? !!opts.holiday : !!(S.state && S.state.holiday),
      size: opts.size || 260,
      mv: !stillMotion(),
      u: (n) => `url(#${p}${n})`,
      id: (n) => p + n,
    };
    c.scan = c.st === 'scanning';
    c.done = c.st === 'done';
    c.nobadge = opts.badge === false;
    c.anim = c.scan && c.mv;
    return c;
  }

  /* ---------- SMIL motion helpers (only emit when animating) ---------- */
  function timing(n, dur, begin, ease) {
    const kt = Array.from({ length: n }, (_, i) => (i / (n - 1)).toFixed(3)).join(';');
    const ks = Array.from({ length: n - 1 }, () => ease || '.45 0 .55 1').join(';');
    return `dur="${dur}s" begin="${begin ? -Math.abs(begin) : 0}s" repeatCount="indefinite" keyTimes="${kt}" calcMode="spline" keySplines="${ks}"`;
  }
  function A(c) {
    const on = c.anim;
    return {
      rot: (vals, dur, cx, cy, begin, ease) => on ? `<animateTransform attributeName="transform" type="rotate" values="${vals.map((v) => `${v} ${cx || 0} ${cy || 0}`).join(';')}" ${timing(vals.length, dur, begin, ease)}/>` : '',
      spin: (dur, cx, cy, rev) => on ? `<animateTransform attributeName="transform" type="rotate" from="${rev ? 360 : 0} ${cx} ${cy}" to="${rev ? 0 : 360} ${cx} ${cy}" dur="${dur}s" repeatCount="indefinite"/>` : '',
      tr: (vals, dur, begin, ease) => on ? `<animateTransform attributeName="transform" type="translate" values="${vals.map((v) => v.join(' ')).join(';')}" ${timing(vals.length, dur, begin, ease)}/>` : '',
      sc: (vals, dur, begin) => on ? `<animateTransform attributeName="transform" type="scale" values="${vals.join(';')}" ${timing(vals.length, dur, begin)}/>` : '',
      at: (attr, vals, dur, begin, ease) => on ? `<animate attributeName="${attr}" values="${vals.join(';')}" ${timing(vals.length, dur, begin, ease)}/>` : '',
    };
  }

  /* ---------- palettes ---------- */
  const PAL = {
    smart:        { a: '#9A6BFF', b: '#D9418F', light: '#ECE3FF', shade: '#3B1E8F' },
    cleanup:      { a: '#45DB93', b: '#12945E', light: '#D6F7E7', shade: '#0B5E44' },
    protection:   { a: '#FF6E78', b: '#C81E3C', light: '#FFE2E5', shade: '#7A1230' },
    performance:  { a: '#8F7EFF', b: '#3F3BC8', light: '#E4E1FF', shade: '#1A2A8C' },
    applications: { a: '#52C6F4', b: '#1270C8', light: '#DDF2FD', shade: '#0B4F9C' },
    clutter:      { a: '#55E2D1', b: '#129C95', light: '#D6F7F3', shade: '#0E5A6B' },
    lens:         { a: '#FFC24A', b: '#EC6E1A', light: '#FFF0D2', shade: '#8A3B0B' },
    tweaks:       { a: '#86A6FF', b: '#3D63DD', light: '#E6EBF5', shade: '#2B2F3A' },
    neutral:      { a: '#8FB4FF', b: '#4A6FD8', light: '#E8EDF7', shade: '#2A3550' },
    green:        { a: '#4BE08F', b: '#15A35B', light: '#DDF7EA', shade: '#0B5E44' },
    red:          { a: '#FF6B78', b: '#C8102E', light: '#FFE3E6', shade: '#6E0F22' },
    card:         { a: '#F7C98A', b: '#D58F4B', light: '#FBEBD3', shade: '#6B3A14' },
  };

  /* ---------- shared defs ---------- */
  function clayF(id, sh, k, dk, hi, gl) {
    /* gl: glossy specular rim from a soft bump map, key light top-left (0 = matte) */
    const gloss = gl ? `<feGaussianBlur in="SourceAlpha" stdDeviation="${f(5.5 * k)}" result="bm"/>` +
      `<feSpecularLighting in="bm" surfaceScale="${f(3.2 * k)}" specularConstant="${gl}" specularExponent="26" lighting-color="#fff" result="sp"><feDistantLight azimuth="225" elevation="42"/></feSpecularLighting>` +
      `<feComposite in="sp" in2="SourceAlpha" operator="in" result="spIn"/>` : '';
    return `<filter id="${id}" x="-30%" y="-30%" width="160%" height="170%" color-interpolation-filters="sRGB">` + gloss +
      `<feGaussianBlur in="SourceAlpha" stdDeviation="${f(3 * k)}" result="b"/>` +
      `<feOffset in="b" dx="${f(-3 * k)}" dy="${f(-4 * k)}" result="o1"/>` +
      `<feComposite in="SourceAlpha" in2="o1" operator="out" result="s1"/>` +
      `<feFlood flood-color="${sh}" flood-opacity=".34"/><feComposite in2="s1" operator="in" result="inSh"/>` +
      `<feOffset in="b" dx="${f(2 * k)}" dy="${f(2.6 * k)}" result="o2"/>` +
      `<feComposite in="SourceAlpha" in2="o2" operator="out" result="s2"/>` +
      `<feFlood flood-color="#fff" flood-opacity="${hi == null ? .75 : hi}"/><feComposite in2="s2" operator="in" result="inHi"/>` +
      `<feGaussianBlur in="SourceAlpha" stdDeviation="${f(5 * dk)}" result="db"/>` +
      `<feOffset in="db" dx="${f(1.5 * dk)}" dy="${f(7 * dk)}" result="dbo"/>` +
      `<feFlood flood-color="${sh}" flood-opacity=".36"/><feComposite in2="dbo" operator="in" result="drop"/>` +
      `<feMerge><feMergeNode in="drop"/><feMergeNode in="SourceGraphic"/><feMergeNode in="inSh"/><feMergeNode in="inHi"/>${gl ? '<feMergeNode in="spIn"/>' : ''}</feMerge></filter>`;
  }
  function lg(id, stops, x2, y2) {
    return `<linearGradient id="${id}" x1="0" y1="0" x2="${x2 == null ? .85 : x2}" y2="${y2 == null ? 1 : y2}">` +
      stops.map((s) => `<stop offset="${s[0]}" stop-color="${s[1]}"${s[2] != null ? ` stop-opacity="${s[2]}"` : ''}/>`).join('') + '</linearGradient>';
  }
  function rg(id, stops, cx, cy, r) {
    return `<radialGradient id="${id}" cx="${cx == null ? .35 : cx}" cy="${cy == null ? .3 : cy}" r="${r == null ? .75 : r}">` +
      stops.map((s) => `<stop offset="${s[0]}" stop-color="${s[1]}"${s[2] != null ? ` stop-opacity="${s[2]}"` : ''}/>`).join('') + '</radialGradient>';
  }
  function baseDefs(c) {
    const P = c.P, i = c.p;
    const w1 = mix('#ffffff', P.light, .5), w2 = mix(P.light, P.shade, .16);
    return lg(i + 'w', [[0, '#fff'], [.55, w1], [1, w2]]) +
      lg(i + 'wv', [[0, '#fff'], [.6, w1], [1, w2]], 0, 1) +
      lg(i + 'a', [[0, mix(P.a, '#fff', .12)], [1, P.b]]) +
      lg(i + 'ad', [[0, P.b], [1, mix(P.b, P.shade, .45)]]) +
      lg(i + 'gl', [[0, '#fff', .85], [1, '#fff', 0]], 0, 1) +
      lg(i + 'ok', [[0, '#5BE89A'], [1, '#13A15A']]) +
      lg(i + 'metal', [[0, '#FDFEFF'], [.5, '#C9D0DD'], [1, '#EEF1F6']], 1, 1) +
      lg(i + 'snow', [[0, '#fff'], [1, '#D9E6F6']], 0, 1) +
      lg(i + 'red', [[0, '#FF5466'], [1, '#B3122B']]) +
      lg(i + 'holly', [[0, '#5BD089'], [1, '#13703F']]) +
      lg(i + 'wood', [[0, '#F6CE98'], [.5, '#E0A866'], [1, '#B97A42']], 1, 0) +
      lg(i + 'straw', [[0, '#FFE8A6'], [1, '#E7A13C']], .3, 1) +
      rg(i + 'berry', [[0, '#FF8A80'], [.5, '#E2203A'], [1, '#9A0B22']]) +
      rg(i + 'bRed', [[0, '#FF9AA2'], [.45, '#E8283F'], [1, '#8E0A1F']]) +
      rg(i + 'bGold', [[0, '#FFF2B8'], [.45, '#F2B630'], [1, '#A86A0C']]) +
      rg(i + 'bBlue', [[0, '#BFE3FF'], [.45, '#2F86E8'], [1, '#123F8E']]) +
      rg(i + 'bGreen', [[0, '#B9F5CF'], [.45, '#22A35C'], [1, '#0B5A30']]) +
      rg(i + 'bSilver', [[0, '#FFFFFF'], [.5, '#C9D3E2'], [1, '#7B8699']]) +
      clayF(i + 'clay', P.shade, 1.6, 1.5, null, .62) +
      clayF(i + 'clayS', P.shade, .8, .7, null, .5) +
      rg(i + 'ball', [[0, mix(P.a, '#ffffff', .62)], [.42, P.a], [1, mix(P.b, P.shade, .25)]], .34, .28, .78) +
      lg(i + 'tileA', [[0, mix(P.a, '#ffffff', .25)], [1, P.b]], .4, 1) +
      clayF(i + 'clayC', P.shade, .9, .5, .45) +
      clayF(i + 'snowF', '#35558A', .6, .45, .9) +
      `<filter id="${i}inset" x="-5%" y="-5%" width="110%" height="110%"><feGaussianBlur in="SourceAlpha" stdDeviation="3" result="b"/><feOffset in="b" dy="3.5" result="o"/><feComposite in="SourceAlpha" in2="o" operator="out" result="s"/><feFlood flood-color="${P.shade}" flood-opacity=".38"/><feComposite in2="s" operator="in" result="sh"/><feMerge><feMergeNode in="SourceGraphic"/><feMergeNode in="sh"/></feMerge></filter>` +
      `<filter id="${i}blur" x="-60%" y="-200%" width="220%" height="500%"><feGaussianBlur stdDeviation="7"/></filter>` +
      `<filter id="${i}blur2" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="2.2"/></filter>`;
  }

  function svgWrap(c, label, defs, body, vb) {
    const s = c.size;
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${vb || '0 0 320 320'}" width="${s}" height="${s}" class="art art-${c.st}${c.hol ? ' art-holiday' : ''}" data-art="${label}" aria-hidden="true" focusable="false" style="overflow:visible"><defs>${baseDefs(c)}${defs || ''}</defs>${body}</svg>`;
  }

  /* contact shadow under an object */
  function shadow(c, cx, cy, rx, ry, op) {
    return `<ellipse cx="${cx}" cy="${cy}" rx="${rx}" ry="${ry}" fill="${mix(c.P.shade, '#000000', .45)}" opacity="${op == null ? .42 : op}" filter="${c.u('blur')}"/>` +
      `<ellipse cx="${cx}" cy="${cy - 1}" rx="${f(rx * .55)}" ry="${f(ry * .45)}" fill="${mix(c.P.shade, '#000000', .6)}" opacity=".35" filter="${c.u('blur2')}"/>`;
  }

  /* done badge: green clay disc with a self-drawing check */
  function badge(c, x, y, r) {
    if (c.nobadge) return '';
    r = r || 22;
    const pop = c.done && c.mv;
    const L = f(r * 1.25);
    return `<g transform="translate(${x} ${y})"><g>` +
      (pop ? `<animateTransform attributeName="transform" type="scale" values="0.2;1.14;1" keyTimes="0;.6;1" dur=".55s" calcMode="spline" keySplines=".3 0 .5 1;.4 0 .6 1" fill="freeze"/>` : '') +
      `<circle r="${r}" fill="${c.u('ok')}" stroke="#fff" stroke-width="${f(r * .16)}" filter="${c.u('clayS')}"/>` +
      `<ellipse cx="${f(-r * .28)}" cy="${f(-r * .5)}" rx="${f(r * .42)}" ry="${f(r * .17)}" fill="#fff" opacity=".42" transform="rotate(-24 ${f(-r * .28)} ${f(-r * .5)})"/>` +
      `<path d="M${f(-r * .42)} ${f(r * .02)} L${f(-r * .12)} ${f(r * .32)} L${f(r * .45)} ${f(-r * .3)}" fill="none" stroke="#fff" stroke-width="${f(r * .2)}" stroke-linecap="round" stroke-linejoin="round" stroke-dasharray="${L}" stroke-dashoffset="0">` +
      (pop ? `<animate attributeName="stroke-dashoffset" values="${L};${L};0" keyTimes="0;.45;1" dur=".75s" fill="freeze"/>` : '') +
      `</path></g></g>`;
  }

  /* ---------- holiday pieces ---------- */
  function snowCap(c, pts, seed, thick) {
    thick = thick || 9;
    const R = rng(seed || 7);
    const top = [], bot = [], n = pts.length;
    for (let i = 0; i < n; i++) {
      const a = pts[Math.max(0, i - 1)], b = pts[Math.min(n - 1, i + 1)];
      let tx = b[0] - a[0], ty = b[1] - a[1];
      const L = Math.hypot(tx, ty) || 1; tx /= L; ty /= L;
      const nx = ty, ny = -tx;
      const e = (i === 0 || i === n - 1) ? .12 : (i === 1 || i === n - 2) ? .65 : 1;
      const h = thick * (.7 + .5 * R()) * e;
      const d = (i > 1 && i < n - 2 && R() < .32) ? (thick * .4 + thick * .5 * R()) : thick * .14;
      top.push([pts[i][0] + nx * h, pts[i][1] + ny * h]);
      bot.push([pts[i][0] - nx * d * e, pts[i][1] - ny * d * e]);
    }
    const br = bot.slice().reverse();
    const d = smooth(top) + ` L${f(br[0][0])} ${f(br[0][1])}` + crSeg(br) + 'Z';
    const hl = top.slice(1, -1).map((p, i) => [p[0] + (pts[i + 1][0] - p[0]) * .25, p[1] + (pts[i + 1][1] - p[1]) * .25]);
    return `<g filter="${c.u('snowF')}"><path d="${d}" fill="${c.u('snow')}"/></g>` +
      (hl.length > 2 ? `<path d="${smooth(hl)}" fill="none" stroke="#fff" stroke-width="1.4" stroke-linecap="round" opacity=".95"/>` : '');
  }

  function hat(c, x, y, rot, s) {
    const fluff = [[-38, -10, 7], [-26, -13, 7.5], [-13, -14, 7], [0, -14, 7.5], [13, -14, 7], [26, -13, 7.5], [38, -10, 7]];
    return `<g transform="translate(${x} ${y}) rotate(${rot == null ? -14 : rot}) scale(${s || 1})">` +
      `<g filter="${c.u('clay')}"><path d="M-34 -6 C-32 -42 -8 -68 24 -74 C46 -78 63 -66 69 -46 L58 -40 C52 -53 42 -56 34 -49 C25 -39 27 -22 34 -6 Z" fill="${c.u('red')}"/></g>` +
      `<path d="M8 -62 C22 -66 31 -60 34 -49 C25 -39 27 -22 34 -6 L23 -6 C19 -26 21 -48 8 -62Z" fill="#5A0010" opacity=".22"/>` +
      `<path d="M-23 -20 C-19 -42 -4 -60 15 -66" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="3.2" stroke-linecap="round"/>` +
      `<ellipse cx="2" cy="12" rx="60" ry="6" fill="#000" opacity=".14" filter="${c.u('blur2')}"/>` +
      `<g filter="${c.u('clay')}"><rect x="-58" y="-15" width="116" height="23" rx="11.5" fill="${c.u('wv')}"/>${fluff.map((q) => `<circle cx="${f(q[0] * 1.3)}" cy="${q[1] + 10}" r="${q[2]}" fill="#fff"/>`).join('')}</g>` +
      `<path d="M-47 -9 Q0 -14 47 -9" fill="none" stroke="#fff" stroke-width="2.5" stroke-linecap="round" opacity=".9"/>` +
      `<g filter="${c.u('clayS')}"><circle cx="64" cy="-40" r="12" fill="${c.u('wv')}"/><circle cx="56" cy="-44" r="6" fill="#fff"/><circle cx="71" cy="-46" r="6" fill="#fff"/><circle cx="70" cy="-33" r="6" fill="#fff"/><circle cx="58" cy="-33" r="5.5" fill="#fff"/></g>` +
      `<circle cx="60" cy="-45" r="3" fill="#fff"/></g>`;
  }

  const LEAF = 'M0 0 C3 -5 6 -4 8 -9 C10 -5 14 -5 17 -10 C19 -5 23 -5 27 -8 C26 -3 29 0 33 1 C29 3 27 6 27 9 C23 6 19 7 17 11 C14 6 10 7 8 10 C6 5 3 5 0 0Z';
  function holly(c, x, y, s, rot) {
    const leaf = (r) => `<g transform="rotate(${r})"><path d="${LEAF}" fill="${c.u('holly')}"/></g>`;
    const vein = (r) => `<path d="M3 0 Q16 -1 29 1" transform="rotate(${r})" fill="none" stroke="#C8F5D8" stroke-opacity=".6" stroke-width="1.1" stroke-linecap="round"/>`;
    const berry = (bx, by) => `<circle cx="${bx}" cy="${by}" r="5.2" fill="${c.u('berry')}"/><circle cx="${bx - 1.6}" cy="${by - 1.8}" r="1.5" fill="#fff" opacity=".9"/>`;
    return `<g transform="translate(${x} ${y}) rotate(${rot || 0}) scale(${s || 1})">` +
      `<g filter="${c.u('clayS')}">${leaf(-30)}${leaf(205)}${leaf(-100)}</g>${vein(-30)}${vein(205)}${vein(-100)}` +
      `<g filter="${c.u('clayS')}">${berry(-3, -3)}${berry(5, 0)}${berry(-1, 5)}</g></g>`;
  }

  function bauble(c, x, y, r, g) {
    return `<g transform="translate(${x} ${y})">` +
      `<path d="M0 ${f(-r - 12)} V${f(-r - 2)}" stroke="#D9B45A" stroke-width="1.2" fill="none"/>` +
      `<circle cx="0" cy="${f(-r - 12)}" r="2.4" fill="none" stroke="#D9B45A" stroke-width="1.2"/>` +
      `<g filter="${c.u('clayS')}"><circle r="${r}" fill="${c.u(g || 'bRed')}"/><rect x="${f(-r * .38)}" y="${f(-r - 4)}" width="${f(r * .76)}" height="6" rx="1.6" fill="${c.u('bGold')}"/></g>` +
      `<path d="M${f(-r * .95)} ${f(r * .15)} Q0 ${f(r * .45)} ${f(r * .95)} ${f(r * .15)}" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width="${f(r * .16)}"/>` +
      `<ellipse cx="${f(-r * .35)}" cy="${f(-r * .38)}" rx="${f(r * .28)}" ry="${f(r * .17)}" fill="#fff" opacity=".85" transform="rotate(-35 ${f(-r * .35)} ${f(-r * .38)})"/></g>`;
  }

  /* ---------- depth layers ----------
     Module pictures are built from depth layers: far props (behind, softly out of focus), the ground
     shadow, the main body, props in front, and near props. Each is a top-level <g class="al-l" data-d>.
     The flow (core.js) splits them into stacked SVGs and shifts each by its depth as the pointer moves. */
  const DEPTH = { far: -1.15, bk: -.42, mid: 0, fr: .95, nr: 1.75 };
  function layers(L) {
    return ['far', 'bk', 'mid', 'fr', 'nr'].filter((k) => L[k]).map((k) => `<g class="al-l al-${k}" data-d="${DEPTH[k]}">${L[k]}</g>`).join('');
  }

  /* little glossy clay things floating around a picture: [x, y, r, kind, rot, soft] */
  function floaters(c, list) {
    const u = c.u;
    return list.map((q, i) => {
      const [x, y, r, kind, rot, soft] = q;
      let g;
      if (kind === 'ball') {
        g = `<circle r="${r}" fill="${u('ball')}"/><ellipse cx="${f(-r * .32)}" cy="${f(-r * .38)}" rx="${f(r * .3)}" ry="${f(r * .18)}" fill="#fff" opacity=".85" transform="rotate(-30 ${f(-r * .32)} ${f(-r * .38)})"/>`;
      } else if (kind === 'ring') {
        g = `<circle r="${f(r * .72)}" fill="none" stroke="${u('tileA')}" stroke-width="${f(r * .46)}"/><path d="${arcD(0, 0, r * .72, 200, 250)}" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width="${f(r * .12)}" stroke-linecap="round"/>`;
      } else if (kind === 'white') {
        g = `<rect x="${-r}" y="${-r}" width="${2 * r}" height="${2 * r}" rx="${f(r * .55)}" fill="${u('wv')}"/><rect x="${f(-r * .62)}" y="${f(-r * .7)}" width="${f(r * 1.24)}" height="${f(r * .3)}" rx="${f(r * .15)}" fill="#fff" opacity=".9"/>`;
      } else if (kind && kind[0] === '#') {
        const id = c.id('fl' + i);
        g = `<defs>${lg(id, [[0, mix(kind, '#ffffff', .35)], [1, kind]], .4, 1)}</defs><rect x="${-r}" y="${-r}" width="${2 * r}" height="${2 * r}" rx="${f(r * .55)}" fill="url(#${id})"/><rect x="${f(-r * .62)}" y="${f(-r * .7)}" width="${f(r * 1.24)}" height="${f(r * .34)}" rx="${f(r * .17)}" fill="#fff" opacity=".45"/>`;
      } else {
        g = `<rect x="${-r}" y="${-r}" width="${2 * r}" height="${2 * r}" rx="${f(r * .55)}" fill="${u('tileA')}"/><rect x="${f(-r * .62)}" y="${f(-r * .7)}" width="${f(r * 1.24)}" height="${f(r * .34)}" rx="${f(r * .17)}" fill="#fff" opacity=".45"/>`;
      }
      return `<g transform="translate(${x} ${y}) rotate(${rot || 0})"${soft ? ` filter="${u('blur2')}" opacity=".8"` : ''}><g filter="${soft ? '' : u('clayS')}">${g}</g></g>`;
    }).join('');
  }

  /* fairy lights (holiday): a thin wire through pts with glass bulbs every few points; bulbs twinkle in CSS (.al-bulb) */
  const BULBS = ['#FFE7A8', '#FF5466', '#46D98A', '#FFC23D', '#7CC4FF'];
  function fairy(c, pts, every, seed, scale) {
    every = every || 3; scale = scale || 1;
    const R = rng(seed || 3);
    let wire = `<path d="${smooth(pts)}" fill="none" stroke="#1E2B22" stroke-opacity=".85" stroke-width="${f(1.4 * scale)}" stroke-linecap="round"/>` +
      `<path d="${smooth(pts)}" fill="none" stroke="#fff" stroke-opacity=".18" stroke-width=".6" transform="translate(-.4 -.6)"/>`;
    let bulbs = '', k = 0;
    for (let i = 1; i < pts.length - 1; i += every) {
      const a = pts[i - 1], b = pts[i + 1], p = pts[i];
      let ang = Math.atan2(b[1] - a[1], b[0] - a[0]) * 180 / Math.PI + 90 + (R() - .5) * 30;
      const col = BULBS[(k + (seed || 0)) % BULBS.length];
      const delay = (R() * 3).toFixed(2);
      bulbs += `<g transform="translate(${f(p[0])} ${f(p[1])}) rotate(${f(ang)}) scale(${scale})">` +
        `<circle cy="7" r="9" fill="${col}" opacity=".22" filter="${c.u('blur2')}" class="al-bulb" style="animation-delay:-${delay}s"/>` +
        `<rect x="-2.2" y="-.5" width="4.4" height="3.6" rx="1" fill="#2C3A30"/>` +
        `<ellipse cy="7.2" rx="3.4" ry="4.8" fill="${col}" class="al-bulb" style="animation-delay:-${delay}s"/>` +
        `<ellipse cx="-1.1" cy="5.6" rx="1" ry="1.8" fill="#fff" opacity=".85"/></g>`;
      k++;
    }
    return wire + bulbs;
  }

  /* a little potted spruce (our mark, in clay); dressed with lights and a star in the holiday theme */
  function spruce(c, x, y, s) {
    const u = c.u;
    const tiers = [[0, -48, 38], [0, -74, 29], [0, -96, 20]];
    let t = `<g transform="translate(${x} ${y}) scale(${s || 1})">` + shadow(c, 0, 4, 36, 5, .32);
    t += `<path d="M-24 -26 L24 -26 L19 2 Q0 7 -19 2 Z" fill="${u('a')}" filter="${u('clay')}"/>` +
      `<rect x="-27" y="-32" width="54" height="11" rx="5.5" fill="${u('a')}" filter="${u('clayS')}"/><rect x="-21" y="-30" width="30" height="2.6" rx="1.3" fill="#fff" opacity=".55"/>`;
    t += `<rect x="-4" y="-40" width="8" height="12" rx="2" fill="#9A6234"/>`;
    tiers.forEach((q, i) => {
      const [cx, ty, w] = q, h = 42 - i * 4;
      t += `<path d="M${cx} ${ty - h * .55} C${cx + w * .25} ${ty - h * .3} ${cx + w * .7} ${ty + h * .12} ${cx + w} ${ty + h * .34} Q${cx} ${ty + h * .5} ${cx - w} ${ty + h * .34} C${cx - w * .7} ${ty + h * .12} ${cx - w * .25} ${ty - h * .3} ${cx} ${ty - h * .55}Z" fill="${u('holly')}" filter="${u('clay')}"/>` +
        `<path d="M${cx - 3} ${ty - h * .42} C${cx - w * .3} ${ty - h * .1} ${cx - w * .6} ${ty + h * .15} ${cx - w * .78} ${ty + h * .27}" fill="none" stroke="#fff" stroke-opacity=".38" stroke-width="2.4" stroke-linecap="round"/>`;
    });
    if (c.hol) {
      t += fairy(c, cubicPts([-16, -104], [10, -96], [22, -88], [24, -82], 4).concat(cubicPts([24, -82], [0, -76], [-26, -70], [-30, -62], 4).slice(1))
        .concat(cubicPts([-30, -62], [0, -54], [30, -46], [36, -38], 5).slice(1)), 2, 4, .8);
      t += `<g transform="translate(0 -122)" filter="${u('clayS')}"><path d="M0 -10 L3 -3 L10.5 -3 L4.5 1.5 L6.8 9 L0 4.6 L-6.8 9 L-4.5 1.5 L-10.5 -3 L-3 -3Z" fill="${u('bGold')}" stroke="${u('bGold')}" stroke-width="2" stroke-linejoin="round"/></g>`;
    } else {
      t += `<g filter="${u('clayS')}"><circle cx="0" cy="-121" r="4.5" fill="${u('a')}"/></g>`;
    }
    return t + '</g>';
  }

  S.artRegistry = S.artRegistry || {};
  const REG = S.artRegistry;

  /* ================= MODULE ILLUSTRATIONS (viewBox 320) ================= */

  /* Smart Care: a monitor whose desktop gets tidied by a little broom */
  REG.smart = function (opts) {
    const c = ctx(PAL.smart, opts), P = c.P, a = A(c), u = c.u;
    const defs = (c.hol ? lg(c.id('scr'), [[0, '#2E8C66'], [.6, '#1E5B45'], [1, '#143F31']], 1, 1) : lg(c.id('scr'), [[0, mix(P.a, '#ffffff', .18)], [.55, mix(P.a, P.b, .55)], [1, P.b]], 1, 1)) +
      rg(c.id('scrG'), [[0, '#fff', .45], [1, '#fff', 0]], .25, .2, .7) +
      lg(c.id('scrT'), [[0, '#000', .28], [.22, '#000', 0]], 0, 1) +
      lg(c.id('sweep'), [[0, '#fff', 0], [.5, '#fff', .42], [1, '#fff', 0]], 1, 0) +
      `<clipPath id="${c.id('clip')}"><rect x="60" y="72" width="200" height="124" rx="13"/></clipPath>`;
    const tidy = c.done;
    const icons = [
      [78, 88, -14, '#FFD36B', '#F0A21F', 76, 86], [108, 114, 12, '#7CE3B0', '#1FA86A', 76, 108],
      [148, 90, -8, '#FF9BB5', '#E04A78', 76, 130], [86, 148, 18, '#9CC8FF', '#3D74E0', 98, 86],
      [178, 128, -20, '#FFFFFF', '#CFC6F2', 98, 108], [130, 158, 8, '#B49BFF', '#6E4FE8', 98, 130],
    ];
    let desk = '';
    icons.forEach((q, i) => {
      const x = tidy ? q[5] : q[0], y = tidy ? q[6] : q[1], r = tidy ? 0 : q[2];
      desk += `<g transform="translate(${x + 8} ${y + 8}) rotate(${r})"><g>${a.tr([[0, 0], [i % 2 ? 2 : -2, -3], [0, 0]], .5 + i * .07, i * .13)}` +
        `<rect x="-8" y="-6.5" width="16" height="16" rx="4.5" fill="#000" opacity=".18"/><rect x="-8" y="-8" width="16" height="16" rx="4.5" fill="${q[4]}"/><rect x="-8" y="-8" width="16" height="12" rx="4.5" fill="${q[3]}"/>` +
        `<rect x="-6" y="-6.5" width="12" height="5" rx="2.5" fill="#fff" opacity=".45"/>` +
        `<rect x="-6" y="10.5" width="12" height="2.2" rx="1.1" fill="#fff" opacity=".55"/></g></g>`;
    });
    const dust = tidy ? '' : [[200, 104, 3.2], [214, 150, 2.4], [168, 176, 2.6], [120, 136, 1.8], [236, 120, 2], [190, 166, 1.6], [150, 120, 1.5]]
      .map((d, i) => `<circle cx="${d[0]}" cy="${d[1]}" r="${d[2]}" fill="#fff" opacity=".6">${a.at('opacity', ['.6', '.1', '.6'], .9, i * .2)}</circle>`).join('') +
      `<path d="M222 172 l9 -3 l4 6 l-6 6 l-8 -2z" fill="#fff" opacity=".55"/><path d="M196 134 l6 -1 l2 5 l-5 3z" fill="#fff" opacity=".45"/>`;
    const screen = `<g clip-path="url(#${c.id('clip')})">` +
      `<rect x="60" y="72" width="200" height="124" fill="${u('scr')}"/>` +
      `<rect x="60" y="72" width="200" height="124" fill="${u('scrG')}"/>` +
      (c.hol
        ? `<path d="M60 166 C100 150 140 178 192 160 C222 150 246 154 260 158 V196 H60Z" fill="#EAF3FF" opacity=".55"/>` +
          `<path d="M60 182 C112 168 164 194 260 174 V196 H60Z" fill="#fff" opacity=".9"/>` +
          [[84, 168], [214, 164], [238, 170]].map((q) => `<path d="M${q[0]} ${q[1]} l-7 11 h14z M${q[0]} ${q[1] - 6} l-5 8 h10z" fill="#0F3D2E" opacity=".75"/>`).join('') +
          `<path d="M62 80 Q112 98 160 82 T258 82" fill="none" stroke="#0B2A20" stroke-width="1.2" opacity=".8"/>` +
          [[74, 85, '#FFE7A8'], [96, 90, '#E8384D'], [118, 91, '#F5B52E'], [140, 87, '#2DB86C'], [162, 82, '#FFE7A8'], [184, 86, '#E8384D'], [206, 89, '#F5B52E'], [228, 87, '#7FC1FF'], [250, 83, '#FFE7A8']]
            .map((q, i) => `<circle cx="${q[0]}" cy="${q[1] + 3}" r="4.6" fill="${q[2]}" opacity=".22"/><ellipse cx="${q[0]}" cy="${q[1] + 3}" rx="2.2" ry="2.9" fill="${q[2]}">${a.at('opacity', ['1', '.55', '1'], 1.4 + (i % 3) * .5, i * .2)}</ellipse>`).join('') +
          `<circle cx="226" cy="112" r="9" fill="#FFF6DA" opacity=".85"/>`
        : `<path d="M60 160 C100 138 140 178 192 156 C222 144 246 148 260 154 V196 H60Z" fill="#fff" opacity=".13"/>` +
          `<path d="M60 178 C112 164 164 192 260 170 V196 H60Z" fill="#fff" opacity=".12"/>` +
          `<circle cx="226" cy="98" r="14" fill="#fff" opacity=".16"/>`) +
      desk + dust +
      (c.anim ? `<g><rect x="-70" y="60" width="60" height="150" fill="${u('sweep')}" transform="skewX(-16)"/>${a.tr([[0, 0], [380, 0]], 1.6, 0, '.4 0 .6 1')}</g>` : '') +
      (tidy ? `<rect x="60" y="72" width="200" height="124" fill="#fff" opacity=".05"/>` : '') +
      `<path d="M60 72 H170 L112 196 H60Z" fill="#fff" opacity=".09"/>` +
      `<rect x="60" y="72" width="200" height="124" fill="${u('scrT')}"/></g>`;
    const bk = shadow(c, 156, 276, 112, 10) + shadow(c, 214, 270, 34, 6, .35);
    let fr = '';
    const far = floaters(c, [[30, 70, 9, '#FFD36B', -14, 1], [292, 34, 7, '#7CE3B0', 18, 1], [22, 170, 6, 'ball', 0, 1], [300, 168, 8, '#9CC8FF', -10, 1]]);
    const nr = floaters(c, [[300, 262, 10, '#FF9BB5', 16], [-4, 128, 7, 'ball', 0]]);
    let s = `<path d="M138 214 L182 214 L191 256 L129 256 Z" fill="${u('wv')}" filter="${u('clay')}"/>`;
    s += `<path d="M142 218 L152 218 L148 252 L136 252Z" fill="#fff" opacity=".6"/>`;
    s += `<rect x="94" y="248" width="132" height="22" rx="11" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<rect x="110" y="251" width="98" height="3" rx="1.5" fill="#fff" opacity=".95"/>`;
    s += `<rect x="46" y="58" width="228" height="164" rx="26" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="M60 64 H250" stroke="#fff" stroke-width="3" stroke-linecap="round" opacity=".9"/>`;
    s += `<rect x="58" y="70" width="204" height="128" rx="15" fill="${mix(P.shade, '#000', .3)}" opacity=".22"/>`;
    s += screen;
    s += `<rect x="60.5" y="72.5" width="199" height="123" rx="12.5" fill="none" stroke="#fff" stroke-opacity=".28"/>`;
    s += `<circle cx="160" cy="209" r="3.4" fill="${u('a')}"/><circle cx="159" cy="208" r="1.2" fill="#fff"/>`;
    if (c.hol) {
      s += snowCap(c, linePts(128, 58, 246, 58, 8).concat([[256, 59.5], [264, 63], [269, 68]]), 11, 10);
      s += hat(c, 84, 66, -16, 1);
      fr += holly(c, 200, 268, .75, -10);
    }
    fr += spruce(c, 50, 276, .78);
    // broom
    fr += `<g transform="translate(286 70)"><g>${a.rot([-5, 9, -5], 1.05, 0, 0)}<g transform="rotate(21)">` +
      `<rect x="-5.5" y="6" width="11" height="138" rx="5.5" fill="${u('wood')}" filter="${u('clayS')}"/>` +
      `<rect x="-3.5" y="10" width="2.4" height="128" rx="1.2" fill="#fff" opacity=".55"/>` +
      `<circle cy="5" r="8" fill="${u('a')}" filter="${u('clayS')}"/><circle cx="-2.5" cy="2" r="2.4" fill="#fff" opacity=".8"/>` +
      `<path d="M-14 148 L14 148 L33 198 Q0 210 -33 198 Z" fill="${u('straw')}" filter="${u('clay')}"/>` +
      Array.from({ length: 11 }, (_, i) => { const k = i - 5; return `<path d="M${f(k * 2.5)} 152 L${f(k * 6.1)} ${200 + (k % 2 ? 2 : 0)}" stroke="#B9741F" stroke-opacity=".45" stroke-width="1.3" stroke-linecap="round"/>`; }).join('') +
      `<path d="M-10 152 L-22 196" stroke="#fff" stroke-opacity=".55" stroke-width="2" stroke-linecap="round"/>` +
      `<rect x="-14" y="134" width="28" height="18" rx="6" fill="${u('a')}" filter="${u('clayS')}"/>` +
      `<rect x="-10" y="137" width="20" height="3" rx="1.5" fill="#fff" opacity=".55"/>` +
      `<path d="M-19 164 Q0 169 19 164" fill="none" stroke="${P.b}" stroke-width="3.4" stroke-linecap="round"/>` +
      `</g></g></g>`;
    // dust puffs where the broom sweeps
    if (!c.done) {
      [[186, 258, 8], [200, 264, 5.5], [234, 262, 6.5], [176, 266, 4]].forEach((d, i) => {
        fr += `<circle cx="${d[0]}" cy="${d[1]}" r="${d[2]}" fill="#fff" opacity=".5" filter="${u('blur2')}">` +
          (c.anim ? `${a.at('r', [d[2] * .4, d[2] * 1.5, d[2] * .4], .9, i * .25)}${a.at('opacity', ['0', '.7', '0'], .9, i * .25)}` : '') + `</circle>`;
      });
    }
    if (c.done) fr += badge(c, 252, 82);
    return svgWrap(c, 'smart', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Cleanup: soap bubbles rising off a sponge */
  function bubble(c, r, tint) {
    const P = c.P;
    const hl = arcD(0, 0, r * .72, 198, 252), lo = arcD(0, 0, r * .8, 20, 70);
    return `<circle r="${r}" fill="${c.u('bub')}"/>` +
      `<ellipse cy="${f(r * .42)}" rx="${f(r * .62)}" ry="${f(r * .3)}" fill="${tint || P.a}" opacity=".16"/>` +
      `<circle r="${f(r - r * .05)}" fill="none" stroke="${c.u('iri')}" stroke-width="${f(Math.max(1.5, r * .09))}" opacity=".7"/>` +
      `<circle r="${r}" fill="none" stroke="#fff" stroke-opacity=".75" stroke-width="1.3"/>` +
      `<path d="${hl}" fill="none" stroke="#fff" stroke-width="${f(r * .13)}" stroke-linecap="round" opacity=".92"/>` +
      `<circle cx="${f(-r * .12)}" cy="${f(-r * .66)}" r="${f(Math.max(1, r * .06))}" fill="#fff"/>` +
      `<path d="${lo}" fill="none" stroke="#fff" stroke-width="${f(r * .05)}" stroke-linecap="round" opacity=".5"/>`;
  }
  /* a clay spray bottle (Cleanup prop) standing at x,y (bottom centre) */
  function sprayBottle(c, x, y, k) {
    const u = c.u, P = c.P;
    return `<g transform="translate(${x} ${y}) scale(${k || 1})">` +
      `<path d="M-20 -6 Q-22 -60 -14 -74 L14 -74 Q22 -60 20 -6 Q20 2 12 2 L-12 2 Q-20 2 -20 -6Z" fill="${u('a')}" filter="${u('clay')}"/>` +
      `<path d="M-13 -66 Q-17 -40 -14 -10" fill="none" stroke="#fff" stroke-opacity=".55" stroke-width="3" stroke-linecap="round"/>` +
      `<rect x="-14" y="-52" width="28" height="30" rx="7" fill="${u('wv')}" filter="${u('clayS')}"/>` +
      `<path d="M-6 -42 h12 M-8 -35 h16 M-6 -28 h10" stroke="${P.b}" stroke-opacity=".5" stroke-width="2.4" stroke-linecap="round"/>` +
      `<rect x="-11" y="-84" width="22" height="12" rx="4" fill="${u('wv')}" filter="${u('clayS')}"/>` +
      `<path d="M-14 -96 L16 -96 Q24 -96 26 -90 L28 -86 L-10 -86 Q-16 -86 -16 -92Z" fill="${u('wv')}" filter="${u('clayS')}"/>` +
      `<path d="M-4 -86 L-2 -74 Q-10 -70 -12 -78" fill="${u('a')}" filter="${u('clayS')}"/>` +
      `<circle cx="27" cy="-89" r="2.2" fill="${P.b}"/></g>`;
  }
  REG.cleanup = function (opts) {
    const c = ctx(PAL.cleanup, opts), P = c.P, a = A(c), u = c.u;
    const R = rng(42);
    const defs = rg(c.id('bub'), [[0, '#fff', 0], [.68, '#fff', .05], [.9, '#fff', .3], [1, '#fff', .62]], .5, .5, .5) +
      lg(c.id('iri'), [[0, '#8AF5FF'], [.35, '#FFA9E6'], [.7, '#FFE58F'], [1, '#9CFFC6']], 1, 1) +
      lg(c.id('spg'), [[0, mix(P.light, '#fff', .35)], [1, mix(P.a, P.light, .45)]], .3, 1);
    const bk = shadow(c, 160, 270, 108, 10) + shadow(c, 46, 276, 26, 5, .3);
    let s = '', fr = '', far = '', nr = '';
    // sponge body
    let sponge = `<rect x="70" y="212" width="180" height="50" rx="16" fill="${u('spg')}" filter="${u('clay')}"/>`;
    for (let i = 0; i < 22; i++) {
      const x = 82 + R() * 156, y = 226 + R() * 28, rx = 2 + R() * 3.2;
      sponge += `<ellipse cx="${f(x)}" cy="${f(y)}" rx="${f(rx)}" ry="${f(rx * .65)}" fill="${P.b}" opacity=".2"/><ellipse cx="${f(x - .6)}" cy="${f(y - .8)}" rx="${f(rx * .7)}" ry="${f(rx * .35)}" fill="#fff" opacity=".35"/>`;
    }
    sponge += `<rect x="70" y="196" width="180" height="24" rx="12" fill="${u('a')}" filter="${u('clay')}"/>`;
    for (let i = 0; i < 26; i++) sponge += `<circle cx="${f(80 + R() * 160)}" cy="${f(202 + R() * 13)}" r="${f(.9 + R())}" fill="${P.shade}" opacity=".3"/>`;
    sponge += `<rect x="82" y="199" width="120" height="3" rx="1.5" fill="#fff" opacity=".5"/>`;
    s += `<g transform="translate(160 262)"><g>${a.sc(['1 1', '1.025 .93', '1 1'], 1.1)}<g transform="translate(-160 -262)">${sponge}</g></g></g>`;
    // foam
    const foam = [[88, 196, 12], [104, 188, 15], [124, 184, 13], [140, 190, 16], [160, 182, 14], [178, 188, 15], [196, 184, 12], [212, 190, 14], [230, 194, 11], [118, 198, 10], [200, 198, 10]];
    s += `<g filter="${u('clay')}">${foam.map((q) => `<circle cx="${q[0]}" cy="${q[1]}" r="${q[2]}" fill="${u('wv')}"/>`).join('')}</g>`;
    s += foam.slice(0, 9).map((q) => `<circle cx="${q[0] - q[2] * .35}" cy="${q[1] - q[2] * .45}" r="${f(q[2] * .22)}" fill="#fff"/>`).join('');
    // bubbles
    const B = [[160, 112, 56, 0], [238, 84, 28, 1], [90, 96, 21, 2], [110, 156, 11, 3], [214, 150, 13, 4], [264, 140, 8, 5], [66, 144, 7, 6], [196, 46, 9, 7]];
    B.forEach((b) => {
      const [x, y, r, i] = b;
      const dy = c.done ? -4 : 0;
      const into = i === 0 ? 'mid' : (i === 1 || i === 2) ? 'fr' : (i === 6 || i === 7) ? 'nr' : 'far';
      const str = `<g transform="translate(${x} ${y + dy})"><g>${a.tr([[0, 0], [i % 2 ? 3 : -3, -14 - r * .1], [0, 0]], 2.2 + i * .23, i * .4)}${bubble(c, r)}` +
        (c.hol && i === 1 ? `<g transform="translate(0 ${-r})"><rect x="-6" y="-7" width="12" height="8" rx="2" fill="${u('bGold')}" filter="${u('clayS')}"/><circle cy="-10" r="3" fill="none" stroke="#D9B45A" stroke-width="1.5"/></g>` : '') +
        `</g></g>`;
      if (into === 'mid') s += str; else if (into === 'fr') fr += str; else if (into === 'nr') nr += str; else far += str;
    });
    if (c.anim) {
      [[100, 0], [136, .6], [176, 1.2], [214, 1.8], [158, .9], [120, 1.5]].forEach((q, i) => {
        s += `<g transform="translate(${q[0]} 176)" opacity="0"><g>${a.tr([[0, 0], [i % 2 ? 6 : -6, -70], [0, -150]], 2.4, q[1], '.3 0 .7 1')}${bubble(c, 4 + (i % 3) * 2)}</g>${a.at('opacity', ['0', '1', '1', '0'], 2.4, q[1])}</g>`;
      });
    }
    if (c.hol) {
      s += fairy(c, cubicPts([70, 224], [110, 252], [210, 252], [250, 222], 16), 2, 1, .95);
      fr += holly(c, 236, 236, .85, -15);
    }
    fr += sprayBottle(c, 46, 272, .82);
    far += floaters(c, [[40, 70, 8, 'ball', 0, 1], [288, 200, 6, 'ball', 0, 1]]);
    if (c.done) fr += badge(c, 208, 66);
    return svgWrap(c, 'cleanup', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Protection: shield with a padlock */
  const SHIELD = 'M160 46 C190 62 222 70 252 70 Q260 70 260 78 L260 146 C260 210 214 248 160 272 C106 248 60 210 60 146 L60 78 Q60 70 68 70 C98 70 130 62 160 46 Z';
  function shieldBody(c, faceId, inner) {
    const u = c.u;
    return `<path d="${SHIELD}" fill="${u('w')}" filter="${u('clay')}"/>` +
      `<path d="M72 80 C100 80 132 72 160 58" fill="none" stroke="#fff" stroke-width="3.5" stroke-linecap="round"/>` +
      `<g transform="translate(160 160) scale(.8) translate(-160 -160)"><path d="${SHIELD}" fill="${u(faceId)}" filter="${u('inset')}"/>` +
      `<clipPath id="${c.id('half')}"><path d="${SHIELD}"/></clipPath>` +
      `<rect x="160" y="40" width="110" height="240" fill="#000" opacity=".1" clip-path="url(#${c.id('half')})"/>` +
      `<path d="M160 58 V264" stroke="#fff" stroke-opacity=".18" stroke-width="2"/>` +
      `<path d="M74 84 C100 84 132 76 160 62 L160 120 C128 122 96 124 74 140Z" fill="#fff" opacity=".1"/>` +
      (inner || '') + `</g>`;
  }
  function padlock(c, cx, top) {
    const u = c.u, P = c.P;
    const by = top + 40;
    return `<path d="M${cx - 24} ${by + 6} V${top + 24} A24 24 0 0 1 ${cx + 24} ${top + 24} V${by + 6}" fill="none" stroke="${mix(P.shade, '#000', .3)}" stroke-opacity=".25" stroke-width="14" stroke-linecap="round" transform="translate(2 4)"/>` +
      `<path d="M${cx - 24} ${by + 6} V${top + 24} A24 24 0 0 1 ${cx + 24} ${top + 24} V${by + 6}" fill="none" stroke="${u('metal')}" stroke-width="13" stroke-linecap="round"/>` +
      `<path d="M${cx - 27} ${top + 26} A26 26 0 0 1 ${cx - 6} ${top + 1}" fill="none" stroke="#fff" stroke-width="2.5" stroke-linecap="round" opacity=".9"/>` +
      `<rect x="${cx - 38}" y="${by}" width="76" height="64" rx="17" fill="${u('w')}" filter="${u('clay')}"/>` +
      `<rect x="${cx - 28}" y="${by + 5}" width="44" height="3.5" rx="1.75" fill="#fff"/>` +
      `<circle cx="${cx}" cy="${by + 27}" r="8.5" fill="${u('ad')}" filter="${u('inset')}"/>` +
      `<path d="M${cx - 4} ${by + 30} L${cx + 4} ${by + 30} L${cx + 3} ${by + 46} Q${cx} ${by + 49} ${cx - 3} ${by + 46}Z" fill="${u('ad')}"/>` +
      `<circle cx="${cx - 2.5}" cy="${by + 24}" r="2" fill="#fff" opacity=".5"/>`;
  }
  function scarf(c) {
    const u = c.u;
    const band = 'M52 82 Q160 98 268 82 L268 108 Q160 126 52 108 Z';
    const tail1 = 'M60 112 L84 112 L88 194 Q76 198 64 196 Z', tail2 = 'M76 114 L98 118 L110 186 Q98 192 86 190 Z';
    const stripes = (y0) => `<rect x="40" y="${y0}" width="90" height="7" fill="#FFF3E2"/><rect x="40" y="${y0 + 11}" width="90" height="5" fill="#2E9C6A"/>`;
    return `<defs><pattern id="${c.id('knit')}" width="8" height="7" patternUnits="userSpaceOnUse"><path d="M0 0 L4 5 L8 0" fill="none" stroke="#fff" stroke-opacity=".22" stroke-width="1.4"/></pattern>` +
      `<clipPath id="${c.id('t1')}"><path d="${tail1}"/></clipPath><clipPath id="${c.id('t2')}"><path d="${tail2}"/></clipPath></defs>` +
      `<g filter="${u('clay')}"><path d="${tail2}" fill="${u('red')}"/></g><g clip-path="url(#${c.id('t2')})">${stripes(150)}<rect x="40" y="100" width="90" height="100" fill="url(#${c.id('knit')})"/></g>` +
      `<g filter="${u('clay')}"><path d="${tail1}" fill="${u('red')}"/></g><g clip-path="url(#${c.id('t1')})">${stripes(160)}<rect x="40" y="100" width="90" height="100" fill="url(#${c.id('knit')})"/></g>` +
      [64, 70, 76, 82, 88].map((x) => `<path d="M${x} 196 l-1 7" stroke="#C8243A" stroke-width="2.4" stroke-linecap="round"/>`).join('') +
      [88, 94, 100, 106].map((x, i) => `<path d="M${x} ${190 - i * 1.5} l1 7" stroke="#C8243A" stroke-width="2.4" stroke-linecap="round"/>`).join('') +
      `<g filter="${u('clay')}"><path d="${band}" fill="${u('red')}"/></g><path d="${band}" fill="url(#${c.id('knit')})"/>` +
      `<path d="M58 88 Q160 103 262 88" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="2" stroke-linecap="round"/>` +
      `<g filter="${u('clay')}"><ellipse cx="76" cy="110" rx="15" ry="16" fill="${u('red')}"/></g><ellipse cx="76" cy="110" rx="15" ry="16" fill="url(#${c.id('knit')})"/>` +
      `<ellipse cx="71" cy="104" rx="5" ry="3" fill="#fff" opacity=".4"/>`;
  }
  /* a clay key lying in front of the shield */
  function keyProp(c, x, y, rot) {
    const u = c.u, P = c.P;
    return `<g transform="translate(${x} ${y}) rotate(${rot})">` +
      `<path d="M8 -5 H52 V5 H46 V13 H40 V5 H34 V11 H28 V5 H8Z" fill="${u('metal')}" filter="${u('clayS')}"/>` +
      `<path d="M10 -2.5 H50" stroke="#fff" stroke-width="1.6" stroke-linecap="round" opacity=".9"/>` +
      `<path d="${donut(0, 0, 7, 16)}" fill-rule="evenodd" fill="${u('a')}" filter="${u('clayS')}"/>` +
      `<path d="${arcD(0, 0, 12, 200, 260)}" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width="2.4" stroke-linecap="round"/>` +
      `<circle r="7" fill="none" stroke="${mix(P.shade, '#000', .2)}" stroke-opacity=".2"/></g>`;
  }
  REG.protection = function (opts) {
    const c = ctx(PAL.protection, opts), P = c.P, a = A(c), u = c.u;
    const defs = lg(c.id('face'), [[0, mix(P.a, '#fff', .2)], [1, P.b]], .6, 1) +
      lg(c.id('beam'), [[0, '#fff', 0], [.5, '#fff', .55], [1, '#fff', 0]], 0, 1) +
      `<clipPath id="${c.id('sh')}"><path d="${SHIELD}" transform="translate(160 160) scale(.8) translate(-160 -160)"/></clipPath>`;
    const bk = shadow(c, 160, 284, 92, 9) + shadow(c, 252, 284, 30, 5, .3);
    let fr = '';
    const far = floaters(c, [[44, 62, 9, 'tile', -16, 1], [286, 40, 7, 'ball', 0, 1], [32, 196, 6, 'ball', 0, 1]]);
    const nr = floaters(c, [[292, 150, 9, 'white', 14]]);
    let s = shieldBody(c, 'face');
    if (c.anim) {
      s += `<g clip-path="url(#${c.id('sh')})"><g><rect x="60" y="20" width="200" height="34" fill="${u('beam')}"/><rect x="60" y="36" width="200" height="2" fill="#fff" opacity=".8"/>${a.tr([[0, 0], [0, 250]], 1.7, 0, '.4 0 .6 1')}</g></g>`;
      s += `<g opacity="0"><path d="${SHIELD}" fill="none" stroke="#fff" stroke-width="3" transform="translate(160 160) scale(1) translate(-160 -160)"/>${a.at('opacity', ['0', '.6', '0'], 1.7)}</g>`;
    }
    const top = c.hol ? 128 : 122;
    s += padlock(c, 160, top);
    if (c.hol) {
      const pts = cubicPts([70, 70], [98, 70], [130, 62], [160, 46], 9).concat(cubicPts([160, 46], [190, 62], [222, 70], [250, 70], 9).slice(1));
      s += snowCap(c, pts, 5, 9);
      s += fairy(c, cubicPts([78, 196], [120, 236], [200, 236], [242, 196], 16), 2, 2, .95);
      s += scarf(c);
    }
    fr += keyProp(c, 248, 262, -28);
    if (c.done) fr += badge(c, 238, 96);
    return svgWrap(c, 'protection', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Privacy: a window with a blind half drawn and an eye behind the frosted glass.
     Scanning: the eye looks around. Done: the blind is down and the eye is gone. */
  REG.privacy = function (opts) {
    const c = ctx(PAL.protection, opts), P = c.P, a = A(c), u = c.u;
    const down = c.done;
    const defs = lg(c.id('sky'), [[0, mix(P.light, '#ffffff', .3)], [1, mix(P.a, P.light, .55)]], 0, 1) +
      lg(c.id('frost'), [[0, '#fff', .55], [1, '#fff', .22]], 0, 1) +
      lg(c.id('slat'), [[0, '#FFFFFF'], [.5, mix(P.light, '#fff', .4)], [1, mix(P.light, P.shade, .14)]], 0, 1) +
      rg(c.id('iris'), [[0, mix(P.a, '#fff', .3)], [.55, P.b], [1, mix(P.b, P.shade, .5)]], .45, .4, .7) +
      `<clipPath id="${c.id('pane')}"><rect x="84" y="74" width="152" height="164" rx="12"/></clipPath>` +
      `<filter id="${c.id('fz')}" x="-10%" y="-10%" width="120%" height="120%"><feGaussianBlur stdDeviation="2.6"/></filter>`;
    const blindH = down ? 164 : 76;
    const bk = shadow(c, 160, 286, 104, 9);
    let fr = '';
    const far = floaters(c, [[34, 80, 8, 'ball', 0, 1], [290, 58, 9, 'tile', 14, 1], [292, 214, 6, 'ball', 0, 1]]);
    const nr = floaters(c, [[30, 236, 9, 'white', -12]]);
    let s = `<rect x="62" y="52" width="196" height="214" rx="30" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="M82 58 H238" stroke="#fff" stroke-width="3" stroke-linecap="round" opacity=".9"/>`;
    s += `<rect x="82" y="72" width="156" height="168" rx="14" fill="${mix(P.shade, '#000', .25)}" opacity=".16" filter="${u('inset')}"/>`;
    s += `<g clip-path="url(#${c.id('pane')})">`;
    s += `<rect x="84" y="74" width="152" height="164" fill="${u('sky')}"/>`;
    s += `<path d="M84 200 C120 186 150 210 192 194 C212 186 226 190 236 194 V238 H84Z" fill="#fff" opacity=".35"/>`;
    if (!down) {
      s += `<g filter="url(#${c.id('fz')})"><g transform="translate(160 186)"><g>${a.tr([[0, 0], [-16, 0], [0, 0], [14, -2], [0, 0]], 3.2)}` +
        `<path d="M-46 0 C-26 -24 26 -24 46 0 C26 24 -26 24 -46 0Z" fill="#fff"/>` +
        `<circle r="17" fill="${u('iris')}"/><circle r="7.5" fill="${mix(P.shade, '#000', .5)}"/><circle cx="-5" cy="-6" r="3.6" fill="#fff" opacity=".9"/></g></g></g>`;
    }
    s += `<rect x="84" y="74" width="152" height="164" fill="${u('frost')}"/>`;
    s += `<path d="M84 74 L150 74 L96 238 L84 238Z" fill="#fff" opacity=".18"/>`;
    // the blind
    const slats = Math.round(blindH / 11);
    s += `<g>${a.tr([[0, -4], [0, 0], [0, -4]], 2.4)}`;
    for (let i = 0; i < slats; i++) {
      const y = 74 + i * 11;
      s += `<rect x="84" y="${y}" width="152" height="10" fill="${u('slat')}"/><path d="M84 ${y + 10} H236" stroke="${mix(P.shade, '#000', .2)}" stroke-opacity=".16" stroke-width="1.2"/>`;
    }
    s += `<rect x="84" y="${74 + blindH - 6}" width="152" height="8" rx="3" fill="${u('a')}" filter="${u('clayS')}"/></g>`;
    s += `</g>`;
    s += `<path d="M160 70 V74" stroke="#fff"/>`;
    s += `<rect x="72" y="64" width="176" height="14" rx="7" fill="${u('w')}" filter="${u('clayS')}"/>`;
    s += `<rect x="86" y="67" width="120" height="3" rx="1.5" fill="#fff" opacity=".95"/>`;
    // pull cord
    const cy = 74 + blindH + 14;
    s += `<path d="M222 78 V${cy}" stroke="${mix(P.shade, '#000', .1)}" stroke-opacity=".5" stroke-width="1.6"/>`;
    s += `<g transform="translate(222 ${cy + 7})"><ellipse rx="5.5" ry="8" fill="${u('a')}" filter="${u('clayS')}"/><ellipse cx="-1.6" cy="-3" rx="1.6" ry="2.6" fill="#fff" opacity=".7"/></g>`;
    if (c.hol) {
      s += snowCap(c, linePts(80, 52, 240, 52, 8), 17, 9);
      s += fairy(c, cubicPts([66, 62], [110, 96], [210, 96], [254, 62], 16), 2, 3, .95);
      fr += holly(c, 84, 252, .8, 8);
    }
    if (c.done) fr += badge(c, 240, 84);
    return svgWrap(c, 'privacy', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Performance: a speed gauge */
  /* a small clay stopwatch (Performance prop), centred at x,y */
  function stopwatch(c, x, y, k) {
    const u = c.u, P = c.P;
    return `<g transform="translate(${x} ${y}) scale(${k || 1})">` + shadow(c, 0, 30, 26, 4, .3) +
      `<rect x="-6" y="-42" width="12" height="9" rx="3" fill="${u('a')}" filter="${u('clayS')}"/>` +
      `<rect x="-11" y="-48" width="22" height="8" rx="4" fill="${u('wv')}" filter="${u('clayS')}"/>` +
      `<rect x="16" y="-34" width="10" height="7" rx="3" fill="${u('a')}" transform="rotate(40 21 -30)" filter="${u('clayS')}"/>` +
      `<circle r="30" fill="${u('w')}" filter="${u('clay')}"/><circle r="22" fill="#fff" filter="${u('inset')}"/>` +
      `<path d="${sector(0, 0, 0, 20, -90, 40)}" fill="${P.a}" opacity=".35"/>` +
      [0, 90, 180, 270].map((a) => { const p0 = pol(0, 0, 17, a), p1 = pol(0, 0, 20, a); return `<path d="M${f(p0[0])} ${f(p0[1])} L${f(p1[0])} ${f(p1[1])}" stroke="${P.shade}" stroke-opacity=".4" stroke-width="2" stroke-linecap="round"/>`; }).join('') +
      `<path d="M0 0 L11 -10" stroke="${P.b}" stroke-width="3.4" stroke-linecap="round"/><circle r="3.6" fill="${P.b}"/>` +
      `<path d="${arcD(0, 0, 26, 205, 255)}" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round"/></g>`;
  }
  REG.performance = function (opts) {
    const c = ctx(PAL.performance, opts), P = c.P, a = A(c), u = c.u;
    const cx = 160, cy = 164;
    const defs = rg(c.id('face'), [[0, '#fff'], [.7, mix(P.light, '#fff', .3)], [1, mix(P.light, P.shade, .2)]], .38, .3, .8) +
      lg(c.id('arc'), [[0, '#62E6C0'], [.45, P.a], [.8, '#E862B8'], [1, '#FF6A7A']], 1, 0) +
      lg(c.id('ndl'), [[0, '#FF7C6A'], [1, '#D92A4A']], 1, 0) +
      lg(c.id('lcd'), [[0, mix(P.shade, '#000', .2)], [1, mix(P.shade, '#000', .55)]], 0, 1);
    const bk = shadow(c, 160, 288, 92, 9);
    let fr = '';
    const far = floaters(c, [[36, 60, 8, 'ball', 0, 1], [290, 46, 9, 'tile', 18, 1], [24, 200, 7, 'tile', -12, 1]]);
    const nr = floaters(c, [[296, 232, 10, 'ball', 0], [40, 268, 7, 'white', 12]]);
    let s = `<rect x="112" y="262" width="96" height="22" rx="11" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="${donut(cx, cy, 92, 113)}" fill-rule="evenodd" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<circle cx="${cx}" cy="${cy}" r="92" fill="${u('face')}" filter="${u('inset')}"/>`;
    s += `<path d="${arcD(cx, cy, 104, 200, 250)}" fill="none" stroke="#fff" stroke-width="4" stroke-linecap="round" opacity=".95"/>`;
    [225, 315, 45, 135].forEach((ang) => {
      const p = pol(cx, cy, 103, ang);
      s += `<circle cx="${f(p[0])}" cy="${f(p[1])}" r="4.2" fill="${u('metal')}" stroke="${mix(P.shade, '#fff', .55)}" stroke-width=".8"/><path d="M${f(p[0] - 2.4)} ${f(p[1] + 1)} l4.8 -2" stroke="${mix(P.shade, '#fff', .3)}" stroke-width="1"/>`;
    });
    s += `<path d="${arcD(cx, cy, 72, 150, 390)}" fill="none" stroke="${mix(P.light, P.shade, .14)}" stroke-width="15" stroke-linecap="round"/>`;
    s += `<path d="${arcD(cx, cy, 72, 150, 390)}" fill="none" stroke="${u('arc')}" stroke-width="11" stroke-linecap="round"/>`;
    s += `<path d="${arcD(cx, cy, 72, 160, 250)}" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="2.5" stroke-linecap="round" transform="translate(0 -3)"/>`;
    for (let k = 0; k <= 12; k++) {
      const ang = 150 + k * 20, major = k % 3 === 0;
      const p0 = pol(cx, cy, major ? 50 : 54, ang), p1 = pol(cx, cy, 59, ang);
      s += `<path d="M${f(p0[0])} ${f(p0[1])} L${f(p1[0])} ${f(p1[1])}" stroke="${P.shade}" stroke-opacity="${major ? .55 : .3}" stroke-width="${major ? 2.6 : 1.6}" stroke-linecap="round"/>`;
    }
    // readout
    const lit = c.done ? 5 : 3;
    s += `<rect x="130" y="200" width="60" height="26" rx="9" fill="${u('lcd')}" filter="${u('inset')}"/>`;
    for (let i = 0; i < 5; i++) {
      const h = 5 + i * 3.2, x = 139 + i * 9;
      s += `<rect x="${x}" y="${f(220 - h)}" width="5" height="${f(h)}" rx="1.6" fill="${i < lit ? (c.done ? '#5BE89A' : '#8FE9FF') : '#fff'}" opacity="${i < lit ? 1 : .18}">` +
        (c.anim ? `${a.at('height', [h * .3, h, h * .5, h * .3], .7 + i * .08, i * .12)}${a.at('y', [220 - h * .3, 220 - h, 220 - h * .5, 220 - h * .3], .7 + i * .08, i * .12)}` : '') + `</rect>`;
    }
    // needle
    const ang = c.done ? 78 : -52;
    s += `<g transform="translate(${cx} ${cy}) rotate(${ang})"><g>${a.rot([-150, 0, -150], 1.7, 0, 0, 0, '.5 0 .3 1')}` +
      `<path d="M-6 4 L-1.6 -66 Q0 -71 1.6 -66 L6 4 Z" fill="${mix(P.shade, '#000', .3)}" opacity=".25" transform="translate(3 4)"/>` +
      `<path d="M-6 4 L-1.6 -66 Q0 -71 1.6 -66 L6 4 Z" fill="${u('ndl')}"/>` +
      `<path d="M-3.5 0 L-1 -60" stroke="#fff" stroke-opacity=".55" stroke-width="1.4" stroke-linecap="round"/></g></g>`;
    s += `<circle cx="${cx}" cy="${cy}" r="15" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="${cx}" cy="${cy}" r="6" fill="${u('a')}"/><circle cx="${cx - 4}" cy="${cy - 5}" r="2.6" fill="#fff" opacity=".9"/>`;
    s += `<path d="M88 150 C92 106 126 80 170 76 C132 92 108 118 100 158 Z" fill="#fff" opacity=".5"/>`;
    if (c.hol) {
      s += snowCap(c, arcPts(cx, cy, 112, 210, 330, 7), 21, 7);
      s += fairy(c, arcPts(cx, cy, 116, 16, 164, 7), 2, 4, .95);
      fr += holly(c, 76, 238, .85, -24);
    }
    fr += stopwatch(c, 262, 262, .8);
    if (c.done) fr += badge(c, 248, 84);
    return svgWrap(c, 'performance', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* small white glyphs used on app tiles (centered at 0,0, ~size k) */
  function glyph(kind, k, fill) {
    fill = fill || '#fff';
    const g = {
      ring: `<circle r="${f(k * .3)}" fill="none" stroke="${fill}" stroke-width="${f(k * .13)}"/>`,
      play: `<path d="M${f(-k * .2)} ${f(-k * .28)} L${f(k * .3)} 0 L${f(-k * .2)} ${f(k * .28)}Z" fill="${fill}" stroke="${fill}" stroke-width="${f(k * .06)}" stroke-linejoin="round"/>`,
      bars: [-.24, 0, .24].map((x, i) => `<rect x="${f(x * k - k * .07)}" y="${f(k * .3 - k * [.35, .6, .45][i])}" width="${f(k * .14)}" height="${f(k * [.35, .6, .45][i])}" rx="${f(k * .07)}" fill="${fill}"/>`).join(''),
      wave: `<path d="M${f(-k * .34)} ${f(k * .05)} q${f(k * .17)} ${f(-k * .3)} ${f(k * .34)} 0 t${f(k * .34)} 0" fill="none" stroke="${fill}" stroke-width="${f(k * .12)}" stroke-linecap="round"/>`,
      grid: [[-1, -1], [1, -1], [-1, 1], [1, 1]].map((q) => `<rect x="${f(q[0] * k * .13 - k * .1)}" y="${f(q[1] * k * .13 - k * .1)}" width="${f(k * .2)}" height="${f(k * .2)}" rx="${f(k * .05)}" fill="${fill}"/>`).join(''),
      diamond: `<rect x="${f(-k * .18)}" y="${f(-k * .18)}" width="${f(k * .36)}" height="${f(k * .36)}" rx="${f(k * .06)}" fill="${fill}" transform="rotate(45)"/>`,
      chevron: `<path d="M${f(-k * .22)} ${f(-k * .2)} L${f(k * .06)} 0 L${f(-k * .22)} ${f(k * .2)} M${f(k * .02)} ${f(-k * .2)} L${f(k * .3)} 0 L${f(k * .02)} ${f(k * .2)}" fill="none" stroke="${fill}" stroke-width="${f(k * .1)}" stroke-linecap="round" stroke-linejoin="round"/>`,
      plus: `<path d="M0 ${f(-k * .26)} V${f(k * .26)} M${f(-k * .26)} 0 H${f(k * .26)}" stroke="${fill}" stroke-width="${f(k * .13)}" stroke-linecap="round"/>`,
      moon: `<path d="M${f(k * .12)} ${f(-k * .3)} A${f(k * .3)} ${f(k * .3)} 0 1 0 ${f(k * .3)} ${f(k * .12)} A${f(k * .24)} ${f(k * .24)} 0 0 1 ${f(k * .12)} ${f(-k * .3)}Z" fill="${fill}"/>`,
      dot: `<circle r="${f(k * .3)}" fill="none" stroke="${fill}" stroke-width="${f(k * .08)}"/><circle r="${f(k * .12)}" fill="${fill}"/>`,
      tri: `<path d="M0 ${f(-k * .28)} L${f(k * .3)} ${f(k * .22)} L${f(-k * .3)} ${f(k * .22)}Z" fill="none" stroke="${fill}" stroke-width="${f(k * .11)}" stroke-linejoin="round"/>`,
      note: `<path d="M${f(k * .14)} ${f(-k * .3)} V${f(k * .14)}" stroke="${fill}" stroke-width="${f(k * .09)}" stroke-linecap="round"/><path d="M${f(k * .14)} ${f(-k * .3)} L${f(k * .3)} ${f(-k * .2)}" stroke="${fill}" stroke-width="${f(k * .09)}" stroke-linecap="round"/><circle cx="${f(k * .02)}" cy="${f(k * .17)}" r="${f(k * .13)}" fill="${fill}"/>`,
    };
    return g[kind] || g.ring;
  }

  /* Applications: a launcher plate with app tiles, one lifted out */
  REG.applications = function (opts) {
    const c = ctx(PAL.applications, opts), P = c.P, a = A(c), u = c.u;
    const cols = [['#6FD6FF', '#1C8FE0'], ['#83E8B6', '#1FA86A'], ['#FF9C95', '#E0455A'], ['#FFD771', '#F0961F'], ['#BCA6FF', '#6E4FE8'], ['#FFA3D5', '#DA4C97'], ['#79EAE2', '#14A3A6'], ['#A6C6FF', '#3D6FE0'], ['#D2EE77', '#78AF1E']];
    const gl = ['ring', 'bars', 'play', 'wave', 'grid', 'note', 'diamond', 'chevron', 'moon'];
    let defs = '';
    cols.forEach((q, i) => { defs += lg(c.id('t' + i), [[0, q[0]], [1, q[1]]]); });
    const bk = shadow(c, 160, 282, 108, 10);
    let fr = '';
    const far = floaters(c, [[30, 60, 9, '#FFD771', -14, 1], [24, 190, 7, '#83E8B6', 10, 1], [296, 186, 8, '#BCA6FF', -8, 1]]);
    const nr = floaters(c, [[34, 270, 11, '#FF9C95', -12], [298, 270, 8, 'ball', 0]]);
    let s = `<rect x="56" y="64" width="208" height="208" rx="38" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="M78 70 H232" stroke="#fff" stroke-width="3" stroke-linecap="round"/>`;
    s += `<rect x="64" y="72" width="192" height="192" rx="31" fill="${mix(P.light, P.shade, .06)}" opacity=".6" filter="${u('inset')}"/>`;
    const lift = !c.done;
    const tile = (i, x, y, sz, extra) => {
      const k = sz;
      return `<g transform="translate(${x} ${y})"><g>${extra || ''}` +
        `<rect width="${k}" height="${k}" rx="${f(k * .27)}" fill="${u('t' + i)}" filter="${u('clayS')}"/>` +
        `<ellipse cx="${f(k * .42)}" cy="${f(k * .2)}" rx="${f(k * .3)}" ry="${f(k * .1)}" fill="#fff" opacity=".32"/>` +
        `<path d="M${f(k * .2)} ${f(k - 3)} H${f(k * .8)}" stroke="#000" stroke-opacity=".08" stroke-width="2" stroke-linecap="round"/>` +
        `<g transform="translate(${f(k / 2)} ${f(k / 2 + 1)})" opacity=".2">${glyph(gl[i], k, '#000')}</g>` +
        `<g transform="translate(${f(k / 2)} ${f(k / 2)})">${glyph(gl[i], k)}</g></g></g>`;
    };
    for (let r = 0; r < 3; r++) for (let q = 0; q < 3; q++) {
      const i = r * 3 + q, x = 74 + q * 62, y = 82 + r * 62;
      if (i === 2 && lift) {
        s += `<rect x="${x + 2}" y="${y + 2}" width="48" height="48" rx="13" fill="none" stroke="${mix(P.a, P.shade, .2)}" stroke-opacity=".45" stroke-width="2" stroke-dasharray="5 5"/>`;
        continue;
      }
      s += tile(i, x, y, 52, a.tr([[0, 0], [0, -7], [0, 0], [0, 0]], 1.4, ((r + q) % 5) * .22));
      if (c.hol && r === 0) s += snowCap(c, linePts(x + 5, y, x + 47, y, 6), 30 + q, 6);
    }
    if (c.hol) {
      s += snowCap(c, linePts(92, 64, 228, 64, 8), 3, 9);
      s += fairy(c, cubicPts([60, 120], [90, 150], [70, 230], [110, 262], 12).concat(cubicPts([110, 262], [160, 280], [220, 262], [262, 236], 12).slice(1)), 2, 1, .95);
    }
    if (lift) {
      s += shadow(c, 228, 132, 26, 5, .28);
      fr += `<g transform="translate(206 32) rotate(8 30 30)">${tile(2, 0, 0, 60, a.tr([[0, 0], [0, -8], [0, 0]], 1.8))}` +
        (c.hol ? snowCap(c, linePts(6, 0, 54, 0, 6), 9, 6) : '') + `</g>`;
    }
    if (c.hol) fr += holly(c, 70, 262, .85, 10);
    if (c.done) fr += badge(c, 258, 70);
    return svgWrap(c, 'applications', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* My Clutter: folder with fanned papers */
  function paper(c, kind, i) {
    const u = c.u, P = c.P;
    let d = `<rect x="-50" y="-150" width="100" height="136" rx="10" fill="${u('w')}" filter="${u('clayS')}"/>` +
      `<path d="M-40 -146 H34" stroke="#fff" stroke-width="2" stroke-linecap="round"/>`;
    const line = (y, w, o) => `<rect x="-38" y="${y}" width="${w}" height="5" rx="2.5" fill="${P.shade}" opacity="${o || .14}"/>`;
    if (kind === 'photo') {
      d += `<rect x="-38" y="-136" width="76" height="46" rx="6" fill="#8ECDF5"/><path d="M-38 -102 L-16 -122 L2 -106 L14 -116 L38 -96 V-96 Q38 -90 32 -90 H-32 Q-38 -90 -38 -96Z" fill="#3FA06A"/><circle cx="20" cy="-124" r="5" fill="#FFE08A"/>` + line(-80, 56) + line(-70, 40);
    } else if (kind === 'chart') {
      d += line(-136, 44, .22) + [18, 30, 22, 38, 28].map((h, k) => `<rect x="${-34 + k * 14}" y="${-86 - h}" width="9" height="${h}" rx="2.5" fill="${k === 3 ? P.b : P.a}" opacity="${k === 3 ? 1 : .7}"/>`).join('') + line(-78, 60);
    } else if (kind === 'list') {
      d += [-136, -120, -104, -88].map((y, k) => `<rect x="-38" y="${y}" width="9" height="9" rx="2.5" fill="${k < 2 ? P.a : 'none'}" stroke="${P.a}" stroke-width="1.6"/>` + `<rect x="-24" y="${y + 2}" width="${[50, 38, 46, 30][k]}" height="5" rx="2.5" fill="${P.shade}" opacity=".14"/>`).join('');
    } else {
      d += `<rect x="-38" y="-136" width="40" height="8" rx="4" fill="${P.b}" opacity=".75"/>` + line(-120, 72) + line(-110, 64) + line(-100, 70) + line(-90, 50) + line(-80, 66);
    }
    return d;
  }
  /* a stray photo print leaning against the folder (My Clutter prop) */
  function photoCard(c, x, y, rot) {
    const u = c.u;
    return `<g transform="translate(${x} ${y}) rotate(${rot})">` +
      `<rect x="-26" y="-34" width="52" height="60" rx="6" fill="${u('wv')}" filter="${u('clayS')}"/>` +
      `<rect x="-20" y="-28" width="40" height="38" rx="3" fill="#8ECDF5"/>` +
      `<path d="M-20 4 L-8 -10 L2 0 L9 -6 L20 4 V10 H-20Z" fill="#3FA06A"/><circle cx="10" cy="-18" r="4.5" fill="#FFE08A"/>` +
      `<rect x="-16" y="15" width="22" height="3" rx="1.5" fill="#000" opacity=".1"/></g>`;
  }
  REG.clutter = function (opts) {
    const c = ctx(PAL.clutter, opts), P = c.P, a = A(c), u = c.u;
    const defs = lg(c.id('back'), [[0, mix(P.b, P.shade, .15)], [1, mix(P.b, P.shade, .5)]], .4, 1) +
      lg(c.id('front'), [[0, mix(P.a, '#fff', .2)], [1, mix(P.b, P.a, .35)]], .3, 1);
    const bk = shadow(c, 160, 270, 110, 10) + shadow(c, 268, 276, 30, 5, .3);
    let fr = '';
    const far = floaters(c, [[36, 66, 8, 'ball', 0, 1], [292, 70, 9, 'tile', 16, 1], [22, 196, 6, 'ball', 0, 1]]);
    const nr = floaters(c, [[30, 262, 9, 'white', -14]]);
    let s = `<path d="M58 106 Q58 90 74 90 L122 90 Q131 90 136 97 L142 106 L246 106 Q262 106 262 122 L262 244 Q262 258 246 258 L74 258 Q58 258 58 244 Z" fill="${u('back')}" filter="${u('clay')}"/>`;
    const tidy = c.done;
    const P4 = tidy ? [[-3, -6, 0], [-1, -2, 4], [1, 2, -4], [3, 6, 0]] : [[-18, -30, 0], [-6, -10, -6], [6, 10, 0], [18, 30, 6]];
    const kinds = ['doc', 'photo', 'chart', 'list'];
    P4.forEach((q, i) => {
      s += `<g transform="translate(${160 + q[1]} ${244 + q[2]}) rotate(${q[0]})"><g>${a.rot([0, i % 2 ? 4 : -4, 0], .55 + i * .09, 0, 0, i * .15)}${a.tr([[0, 0], [0, -8], [0, 0]], .7 + i * .1, i * .2)}${paper(c, kinds[i], i)}</g></g>`;
    });
    s += `<path d="M52 146 Q52 132 68 132 L252 132 Q268 132 268 146 L262 244 Q261 260 245 260 L75 260 Q59 260 58 244 Z" fill="${u('front')}" filter="${u('clay')}"/>`;
    s += `<path d="M70 137 H250" stroke="#fff" stroke-opacity=".7" stroke-width="3" stroke-linecap="round"/>`;
    s += `<rect x="128" y="176" width="64" height="20" rx="7" fill="#fff" opacity=".85" filter="${u('inset')}"/><rect x="138" y="184" width="44" height="4" rx="2" fill="${P.b}" opacity=".5"/>`;
    s += `<path d="M66 236 Q160 246 254 236" fill="none" stroke="#000" stroke-opacity=".07" stroke-width="3"/>`;
    if (c.hol) {
      s += snowCap(c, linePts(66, 132, 254, 132, 8), 17, 10);
      s += fairy(c, cubicPts([58, 150], [110, 196], [210, 196], [262, 150], 16), 2, 0, .95);
      fr += holly(c, 238, 238, .85, -12);
    }
    fr += photoCard(c, 270, 238, 12);
    if (c.done) fr += badge(c, 250, 100);
    return svgWrap(c, 'clutter', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Space Lens: magnifier over a sunburst of rings */
  function sunburst(c, cx, cy, a, R0) {
    const R = rng(R0 || 9);
    const cols = ['#FFB21F', '#FF8424', '#FF5A3C', '#FF7FA6', '#FFD45A', '#E8482B', '#FFC547', '#FF9B4A'];
    const rings = [[24, 46, 4, 11], [49, 71, 6, 7], [74, 98, 8, 14]];
    let s = '';
    rings.forEach((rr, k) => {
      const s0 = -90 + R() * 30; let ang = s0, segs = '';
      const n = rr[2], parts = Array.from({ length: n }, () => .4 + R());
      const tot = parts.reduce((x, y) => x + y, 0);
      const fill = .88 + R() * .1; // leave a little free space
      parts.forEach((p, j) => {
        const sweep = p / tot * 360 * fill;
        segs += `<path d="${sector(cx, cy, rr[0], rr[1], ang, ang + sweep)}" fill="${cols[(j + k * 3) % cols.length]}" stroke="#fff" stroke-width="2" stroke-linejoin="round"/>`;
        ang += sweep;
      });
      segs += `<path d="${sector(cx, cy, rr[0], rr[1], ang + 1, s0 + 359)}" fill="#fff" opacity=".2"/>`;
      s += `<g>${a.spin(rr[3], cx, cy, k === 1)}${segs}</g>`;
    });
    return s;
  }
  REG.lens = function (opts) {
    const c = ctx(PAL.lens, opts), P = c.P, a = A(c), u = c.u;
    const cx = 128, cy = 138, gx = 186, gy = 182;
    const defs = rg(c.id('rshade'), [[0, '#000', 0], [.75, '#000', 0], [1, P.shade, .18]], .5, .5, .5) +
      lg(c.id('glass'), [[0, '#fff', .42], [.5, '#fff', .04], [1, '#fff', .14]], .8, 1) +
      `<clipPath id="${c.id('gc')}"><circle cx="${gx}" cy="${gy}" r="57"/></clipPath>`;
    const sb = sunburst(c, cx, cy, a, 9);
    const bk = shadow(c, 150, 282, 116, 10);
    let fr = '';
    const far = floaters(c, [[268, 46, 8, 'ball', 0, 1], [24, 236, 7, 'tile', 14, 1], [290, 120, 6, 'ball', 0, 1]]);
    const nr = floaters(c, [[34, 60, 9, 'ball', 0], [290, 272, 8, 'white', 12]]);
    let s = `<g filter="${u('clay')}"><circle cx="${cx}" cy="${cy}" r="101" fill="${u('w')}"/>${sb}</g>`;
    s += `<circle cx="${cx}" cy="${cy}" r="98" fill="${u('rshade')}"/>`;
    s += `<circle cx="${cx}" cy="${cy}" r="20" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="${cx}" cy="${cy}" r="6" fill="${u('a')}"/><circle cx="${cx - 6}" cy="${cy - 7}" r="3" fill="#fff"/>`;
    // magnifier group
    let mg = `<g clip-path="url(#${c.id('gc')})"><circle cx="${gx}" cy="${gy}" r="58" fill="#fff"/>` +
      `<g transform="translate(${gx} ${gy}) scale(1.3) translate(${-gx} ${-gy})">${sb}<circle cx="${cx}" cy="${cy}" r="20" fill="#fff"/></g>` +
      `<circle cx="${gx}" cy="${gy}" r="58" fill="${u('glass')}"/>` +
      `<path d="M${gx - 50} ${gy - 6} A50 50 0 0 1 ${gx - 8} ${gy - 50}" fill="none" stroke="#fff" stroke-width="7" stroke-linecap="round" opacity=".75"/>` +
      `<circle cx="${gx + 30}" cy="${gy + 32}" r="24" fill="#fff" opacity=".06"/></g>`;
    mg += `<g transform="translate(${gx + 50.5} ${gy + 50.5}) rotate(-45)">` +
      `<rect x="-14" y="10" width="28" height="70" rx="14" fill="${u('a')}" filter="${u('clay')}"/>` +
      `<rect x="-9" y="18" width="4" height="54" rx="2" fill="#fff" opacity=".5"/>` +
      [34, 44, 54].map((y) => `<rect x="-12" y="${y}" width="24" height="2.5" rx="1.2" fill="${P.shade}" opacity=".18"/>`).join('') +
      `<rect x="-11" y="-6" width="22" height="20" rx="5" fill="${u('metal')}" filter="${u('clayS')}"/></g>`;
    mg += `<path d="${donut(gx, gy, 57, 72)}" fill-rule="evenodd" fill="${u('w')}" filter="${u('clay')}"/>`;
    mg += `<path d="${arcD(gx, gy, 66, 196, 262)}" fill="none" stroke="#fff" stroke-width="3.5" stroke-linecap="round"/>`;
    if (c.hol) {
      mg += snowCap(c, arcPts(gx, gy, 71, 208, 332, 7), 8, 9);
      mg += holly(c, gx + 50, gy + 52, .7, 30);
    }
    if (c.hol) s += fairy(c, arcPts(cx, cy, 104, 130, 250, 7), 2, 2, .95);
    fr += `<g>${a.tr([[0, 0], [-12, -8], [-4, 10], [8, 2], [0, 0]], 3.2)}${mg}</g>`;
    if (c.done) fr += badge(c, 70, 70);
    return svgWrap(c, 'lens', defs, layers({ far, bk, mid: s, fr, nr }));
  };

  /* Tweaks: control panel with switches, sliders and a dial */
  REG.tweaks = function (opts) {
    const c = ctx(PAL.tweaks, opts), P = c.P, a = A(c), u = c.u;
    const bk = shadow(c, 160, 270, 112, 10);
    let fr = '';
    const far = floaters(c, [[30, 56, 8, 'ball', 0, 1], [294, 210, 8, 'tile', 14, 1]]);
    const nr = floaters(c, [[292, 50, 9, 'white', 12]]);
    let s = `<rect x="48" y="66" width="224" height="192" rx="30" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="M72 72 H246" stroke="#fff" stroke-width="3" stroke-linecap="round"/>`;
    s += `<path d="M64 138 H256" stroke="${P.shade}" stroke-opacity=".1" stroke-width="2"/><path d="M64 140 H256" stroke="#fff" stroke-width="2"/>`;
    [[66, 84], [254, 84], [66, 240], [254, 240]].forEach((q) => {
      s += `<circle cx="${q[0]}" cy="${q[1]}" r="4" fill="${u('metal')}" stroke="${mix(P.shade, '#fff', .6)}" stroke-width=".8"/><path d="M${q[0] - 2.4} ${q[1] + 1.2} l4.8 -2.4" stroke="${mix(P.shade, '#fff', .35)}" stroke-width="1"/>`;
    });
    // switches
    const sw = (x, y, on, k) => {
      const kx = on ? 44 : 16;
      return `<g transform="translate(${x} ${y})"><rect width="60" height="32" rx="16" fill="${mix(P.light, P.shade, .15)}" filter="${u('inset')}"/>` +
        `<rect width="60" height="32" rx="16" fill="${u('a')}" opacity="${on ? 1 : 0}" filter="${u('inset')}">${a.at('opacity', on ? ['1', '1', '0', '0', '1'] : ['0', '0', '1', '1', '0'], 2.4, k)}</rect>` +
        `<g transform="translate(${kx} 16)"><g>${a.tr(on ? [[0, 0], [0, 0], [-28, 0], [-28, 0], [0, 0]] : [[0, 0], [0, 0], [28, 0], [28, 0], [0, 0]], 2.4, k)}<circle r="12.5" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="-3.5" cy="-4.5" r="3.4" fill="#fff"/></g></g></g>`;
    };
    s += sw(72, 92, true, 0) + sw(146, 92, !c.done ? false : true, .6);
    // dial
    const dx = 230, dy = 108;
    for (let k = 0; k < 9; k++) {
      const p0 = pol(dx, dy, 27, 135 + k * 33.75), p1 = pol(dx, dy, 31, 135 + k * 33.75);
      s += `<path d="M${f(p0[0])} ${f(p0[1])} L${f(p1[0])} ${f(p1[1])}" stroke="${P.shade}" stroke-opacity="${k < 6 ? .5 : .2}" stroke-width="2" stroke-linecap="round"/>`;
    }
    s += `<circle cx="${dx}" cy="${dy}" r="21" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="${dx}" cy="${dy}" r="15" fill="none" stroke="${P.shade}" stroke-opacity=".08" stroke-width="2"/>`;
    s += `<g transform="translate(${dx} ${dy}) rotate(${c.done ? 40 : -30})"><g>${a.rot([0, 110, -40, 0], 2.6)}<path d="M0 -6 V-16" stroke="${u('a')}" stroke-width="4" stroke-linecap="round"/><circle cy="-16" r="2.4" fill="${P.b}"/></g></g>`;
    // sliders
    const sl = [[166, 178, [0, -46, 30, 0]], [196, 120, [0, 72, 20, 0]], [226, 214, [0, -80, -20, 0]]];
    sl.forEach((q, i) => {
      const [y, k0, mv] = q, kx = c.done ? [190, 150, 210][i] : k0;
      s += `<rect x="76" y="${y - 4.5}" width="168" height="9" rx="4.5" fill="${mix(P.light, P.shade, .15)}" filter="${u('inset')}"/>`;
      s += `<rect x="76" y="${y - 4.5}" width="${kx - 76}" height="9" rx="4.5" fill="${u('a')}">${a.at('width', mv.map((d) => kx - 76 + d), 2.2 + i * .3, i * .4)}</rect>`;
      s += `<g transform="translate(${kx} ${y})"><g>${a.tr(mv.map((d) => [d, 0]), 2.2 + i * .3, i * .4)}<circle r="12" fill="${u('w')}" filter="${u('clayS')}"/><circle r="4" fill="${u('a')}"/><circle cx="-4" cy="-5" r="2.6" fill="#fff"/></g></g>`;
    });
    if (c.hol) {
      s += snowCap(c, linePts(80, 66, 240, 66, 8).concat([[252, 68], [262, 74]]), 13, 10);
      s += fairy(c, cubicPts([52, 236], [110, 268], [210, 268], [268, 236], 16), 2, 1, .95);
      fr += holly(c, 70, 72, .82, -20);
    }
    if (c.done) fr += badge(c, 256, 72);
    return svgWrap(c, 'tweaks', '', layers({ far, bk, mid: s, fr, nr }));
  };

  /* ================= NAMED PICTURES ================= */

  REG['shield-ok'] = function (opts) {
    const c = ctx(PAL[(opts && opts.palette) || 'protection'], opts), u = c.u;
    const defs = lg(c.id('face'), [[0, '#62E8A0'], [1, '#12955A']], .6, 1);
    let s = shadow(c, 160, 284, 92, 9);
    s += shieldBody(c, 'face');
    s += `<path d="M118 164 L148 194 L206 134" fill="none" stroke="#0B5E3A" stroke-opacity=".3" stroke-width="22" stroke-linecap="round" stroke-linejoin="round" transform="translate(2 5)"/>`;
    s += `<path d="M118 164 L148 194 L206 134" fill="none" stroke="#fff" stroke-width="20" stroke-linecap="round" stroke-linejoin="round"/>`;
    if (c.hol) {
      const pts = cubicPts([70, 70], [98, 70], [130, 62], [160, 46], 9).concat(cubicPts([160, 46], [190, 62], [222, 70], [250, 70], 9).slice(1));
      s += snowCap(c, pts, 5, 9) + holly(c, 236, 84, .7, 15);
    }
    return svgWrap(c, 'shield-ok', defs, s);
  };

  function bin(c, full) {
    const u = c.u, P = c.P, a = A(c);
    let s = shadow(c, 160, 280, 84, 9);
    const body = 'M92 112 L228 112 L214 262 Q212 276 198 276 L122 276 Q108 276 106 262 Z';
    s += `<path d="${body}" fill="${u('w')}" filter="${u('clay')}"/>`;
    [124, 146, 168, 190].forEach((x, i) => {
      const x2 = 160 + (x + 6 - 160) * .86;
      s += `<path d="M${x + 6} 132 L${f(x2)} 252" stroke="${P.shade}" stroke-opacity=".13" stroke-width="9" stroke-linecap="round"/><path d="M${x + 4} 132 L${f(x2 - 2)} 252" stroke="#fff" stroke-opacity=".8" stroke-width="2" stroke-linecap="round"/>`;
    });
    s += `<path d="M102 124 L110 250" stroke="#fff" stroke-width="3" stroke-linecap="round" opacity=".9"/>`;
    if (full) {
      const ball = (x, y, r, rot) => `<g transform="translate(${x} ${y}) rotate(${rot})"><circle r="${r}" fill="${u('wv')}" filter="${u('clayS')}"/><path d="M${-r * .6} ${-r * .2} L${-r * .1} ${r * .1} L${r * .3} ${-r * .4} M${-r * .2} ${r * .5} L${r * .2} ${r * .1} L${r * .6} ${r * .3}" fill="none" stroke="${P.shade}" stroke-opacity=".22" stroke-width="1.6" stroke-linejoin="round"/></g>`;
      s += `<g>${a.tr([[0, 0], [0, -4], [0, 0]], .6)}` +
        `<g transform="rotate(-14 120 90)"><rect x="100" y="54" width="52" height="66" rx="6" fill="${u('w')}" filter="${u('clayS')}"/><rect x="108" y="64" width="30" height="4" rx="2" fill="${P.b}" opacity=".6"/><rect x="108" y="74" width="36" height="3.5" rx="1.75" fill="${P.shade}" opacity=".15"/><rect x="108" y="82" width="28" height="3.5" rx="1.75" fill="${P.shade}" opacity=".15"/></g>` +
        `<g transform="rotate(16 200 90)"><rect x="176" y="58" width="48" height="62" rx="6" fill="${u('w')}" filter="${u('clayS')}"/><rect x="184" y="68" width="32" height="20" rx="3" fill="${P.a}" opacity=".6"/></g>` +
        ball(146, 104, 18, 10) + ball(184, 100, 15, 60) + ball(118, 110, 12, -30) + ball(208, 110, 11, 120) + `</g>`;
    }
    s += `<rect x="82" y="100" width="156" height="22" rx="11" fill="${u('a')}" filter="${u('clay')}"/>`;
    s += `<rect x="92" y="103" width="110" height="3.5" rx="1.75" fill="#fff" opacity=".55"/>`;
    if (!full) {
      s += `<rect x="136" y="84" width="48" height="20" rx="10" fill="none" stroke="${u('a')}" stroke-width="8" filter="${u('clayS')}"/>`;
      s += `<rect x="78" y="92" width="164" height="16" rx="8" fill="${u('a')}" filter="${u('clay')}"/><rect x="90" y="95" width="120" height="3" rx="1.5" fill="#fff" opacity=".55"/>`;
    }
    if (c.hol) s += snowCap(c, linePts(88, full ? 100 : 92, 232, full ? 100 : 92, 8), 4, 9) + holly(c, 112, 248, .8, -10);
    return s;
  }
  REG['trash-full'] = function (opts) { const c = ctx(PAL.cleanup, opts); return svgWrap(c, 'trash-full', '', bin(c, true)); };
  REG['trash-empty'] = function (opts) {
    const c = ctx(PAL.cleanup, opts);
    return svgWrap(c, 'trash-empty', '', bin(c, false) + (c.done ? badge(c, 236, 92) : ''));
  };

  function crate(c, x, y, w, h, d, k) {
    const u = c.u;
    const fx = x, fy = y + d * .55, rx = x + w, top = `M${fx} ${fy} L${fx + d} ${y} L${rx + d} ${y} L${rx} ${fy}Z`;
    const side = `M${rx} ${fy} L${rx + d} ${y} L${rx + d} ${y + h} L${rx} ${fy + h}Z`;
    return `<g filter="${u('clay')}"><path d="${top}" fill="${u('cTop')}"/><path d="${side}" fill="${u('cSide')}"/><rect x="${fx}" y="${fy}" width="${w}" height="${h}" rx="4" fill="${u('cFront')}"/></g>` +
      `<path d="M${fx + w / 2 - 9} ${fy} L${fx + w / 2 - 9 + d} ${y} L${fx + w / 2 + 9 + d} ${y} L${fx + w / 2 + 9} ${fy}Z" fill="#F8E3BE"/>` +
      `<rect x="${fx + w / 2 - 9}" y="${fy}" width="18" height="${f(h * .42)}" fill="#F8E3BE"/>` +
      `<path d="M${fx + 4} ${fy + 2} H${rx - 4}" stroke="#fff" stroke-opacity=".55" stroke-width="2" stroke-linecap="round"/>` +
      (k ? `<rect x="${fx + 12}" y="${fy + h * .56}" width="${f(w * .36)}" height="${f(h * .3)}" rx="3" fill="#fff" opacity=".92"/><rect x="${fx + 17}" y="${fy + h * .56 + 6}" width="${f(w * .2)}" height="3" rx="1.5" fill="#8A5A2B" opacity=".4"/><rect x="${fx + 17}" y="${fy + h * .56 + 12}" width="${f(w * .25)}" height="3" rx="1.5" fill="#8A5A2B" opacity=".3"/>` +
        `<path d="M${rx - 30} ${fy + h - 16} v-14 m-5 5 l5 -5 l5 5 M${rx - 16} ${fy + h - 16} v-14 m-5 5 l5 -5 l5 5" fill="none" stroke="#8A5A2B" stroke-opacity=".45" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>` : '');
  }
  REG.box = function (opts) {
    const c = ctx(PAL.card, opts), a = A(c);
    const defs = lg(c.id('cTop'), [[0, '#FBD9A6'], [1, '#F0BE7C']]) + lg(c.id('cFront'), [[0, '#F0B873'], [1, '#D7934C']], .3, 1) + lg(c.id('cSide'), [[0, '#C9853F'], [1, '#A86A2C']], 1, 0);
    let s = shadow(c, 166, 278, 112, 10);
    s += crate(c, 58, 150, 140, 112, 52, true);
    s += `<g transform="rotate(-6 150 120)"><g>${a.tr([[0, 0], [0, -6], [0, 0]], .8)}${crate(c, 94, 82, 90, 66, 34, false)}</g></g>`;
    if (c.hol) s += snowCap(c, linePts(60, 178.6, 196, 178.6, 8), 6, 8) + holly(c, 80, 250, .8, -14);
    if (c.done) s += badge(c, 250, 120);
    return svgWrap(c, 'box', defs, s);
  };

  REG['helper-lock'] = function (opts) {
    const c = ctx(PAL.neutral, opts), u = c.u, P = c.P, a = A(c);
    let s = shadow(c, 160, 280, 96, 9);
    s += `<g transform="translate(140 150) scale(1.55) translate(-160 -168)">${padlock(c, 160, 122)}</g>`;
    // key in the keyhole, pointing right with a tag
    s += `<g transform="translate(140 183)"><g>${a.rot([0, -18, 0], 1.2, 0, 0)}` +
      `<rect x="-2" y="-5" width="70" height="10" rx="5" fill="${u('metal')}" filter="${u('clayS')}"/>` +
      `<path d="M40 5 v8 h6 v-4 h5 v6 h6 v-10" fill="${u('metal')}" stroke="${mix(P.shade, '#fff', .5)}" stroke-width=".8"/>` +
      `<path d="${donut(86, 0, 8, 20)}" fill-rule="evenodd" fill="${u('a')}" filter="${u('clay')}"/>` +
      `<path d="${arcD(86, 0, 15, 200, 280)}" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round" opacity=".7"/>` +
      `<path d="M98 14 Q106 30 104 44" fill="none" stroke="${mix(P.shade, '#fff', .4)}" stroke-width="1.5"/>` +
      `<g transform="translate(104 44) rotate(12)"><path d="M-12 0 H12 V30 Q12 36 6 36 H-6 Q-12 36 -12 30Z" fill="${u('w')}" filter="${u('clayS')}"/><circle cy="6" r="3" fill="${u('a')}"/><rect x="-7" y="16" width="14" height="3" rx="1.5" fill="${P.shade}" opacity=".2"/><rect x="-7" y="23" width="10" height="3" rx="1.5" fill="${P.shade}" opacity=".2"/></g>` +
      `</g></g>`;
    if (c.hol) s += snowCap(c, linePts(92, 141, 188, 141, 8), 12, 9) + holly(c, 100, 222, .7, -10);
    if (c.done) s += badge(c, 232, 92);
    return svgWrap(c, 'helper-lock', '', s);
  };

  REG.gift = function (opts) {
    const c = ctx(PAL.red, opts), u = c.u, a = A(c);
    const defs = lg(c.id('box'), [[0, '#FF6B78'], [1, '#B8122C']], .4, 1) + lg(c.id('lid'), [[0, '#FF8590'], [1, '#D11F3A']], .4, 1) + lg(c.id('rib'), [[0, '#FFE9A6'], [.5, '#F5C24A'], [1, '#C98B16']], 1, 0);
    let s = shadow(c, 160, 280, 100, 10);
    s += `<rect x="78" y="150" width="164" height="122" rx="14" fill="${u('box')}" filter="${u('clay')}"/>`;
    s += `<rect x="146" y="150" width="28" height="122" fill="${u('rib')}"/>`;
    s += `<rect x="66" y="122" width="188" height="40" rx="14" fill="${u('lid')}" filter="${u('clay')}"/>`;
    s += `<rect x="146" y="122" width="28" height="40" fill="${u('rib')}"/>`;
    s += `<path d="M78 128 H140" stroke="#fff" stroke-opacity=".5" stroke-width="3" stroke-linecap="round"/>`;
    s += `<rect x="78" y="162" width="164" height="6" fill="#000" opacity=".12"/>`;
    s += `<g>${a.sc(['1 1', '1.05 .95', '1 1'], .9)}`;
    s += `<g filter="${u('clay')}"><path d="M160 120 C132 70 92 82 102 106 C110 124 140 122 160 120Z" fill="${u('rib')}"/><path d="M160 120 C188 70 228 82 218 106 C210 124 180 122 160 120Z" fill="${u('rib')}"/></g>`;
    s += `<path d="M150 116 C134 96 116 94 112 102" fill="none" stroke="#B37810" stroke-opacity=".35" stroke-width="3" stroke-linecap="round"/><path d="M170 116 C186 96 204 94 208 102" fill="none" stroke="#B37810" stroke-opacity=".35" stroke-width="3" stroke-linecap="round"/>`;
    s += `<path d="M150 124 Q140 140 132 150 L142 152 Q150 138 156 128Z M170 124 Q180 140 190 150 L180 152 Q170 138 164 128Z" fill="${u('rib')}"/>`;
    s += `<rect x="148" y="108" width="24" height="22" rx="9" fill="${u('rib')}" filter="${u('clayS')}"/><ellipse cx="156" cy="113" rx="5" ry="2.6" fill="#fff" opacity=".7"/></g>`;
    s += `<g transform="translate(218 196) rotate(14)"><path d="M0 -10 L28 -10 L36 0 L28 10 L0 10Z" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="28" cy="0" r="2.6" fill="#C98B16"/><rect x="5" y="-3" width="15" height="2.5" rx="1.2" fill="#B3122B" opacity=".45"/><rect x="5" y="2" width="10" height="2.5" rx="1.2" fill="#B3122B" opacity=".3"/></g>`;
    if (c.hol) s += snowCap(c, linePts(78, 122, 142, 122, 7), 2, 7) + snowCap(c, linePts(178, 122, 244, 122, 7), 3, 7);
    return svgWrap(c, 'gift', defs, s);
  };

  REG.tree = function (opts) {
    const c = ctx(PAL.green, opts), u = c.u;
    const tw = c.mv && c.st !== 'idle-static';
    const defs = lg(c.id('tg'), [[0, '#46C277'], [.6, '#1E8A4E'], [1, '#0E5A33']], .6, 1) +
      lg(c.id('trunk'), [[0, '#B77A45'], [1, '#6E4220']], 1, 0) +
      lg(c.id('star'), [[0, '#FFF1A6'], [.5, '#FFC93C'], [1, '#E28E0B']]) +
      lg(c.id('g1'), [[0, '#6AA8FF'], [1, '#2A5CC8']]) + lg(c.id('g2'), [[0, '#FF7180'], [1, '#C0142F']]) + lg(c.id('rib'), [[0, '#FFF1B8'], [1, '#E8B030']]);
    const tiers = [[160, 166, 232, 212], [160, 112, 178, 160], [160, 60, 126, 112]];
    let s = shadow(c, 160, 282, 118, 10);
    s += `<rect x="146" y="226" width="28" height="44" rx="6" fill="${u('trunk')}" filter="${u('clayS')}"/>`;
    const tierPath = (cx, top, bottom, w) => {
      const half = w / 2, n = 5, seg = w / n;
      let d = `M${cx} ${top} C${cx + 8} ${top + 8} ${cx + half * .55} ${bottom - (bottom - top) * .45} ${cx + half} ${bottom - 6}`;
      for (let i = 0; i < n; i++) {
        const x0 = cx + half - i * seg, x1 = x0 - seg;
        d += ` Q${f((x0 + x1) / 2)} ${bottom + 12} ${f(x1)} ${i === n - 1 ? bottom - 6 : bottom}`;
      }
      d += ` C${cx - half * .55} ${bottom - (bottom - top) * .45} ${cx - 8} ${top + 8} ${cx} ${top}Z`;
      return d;
    };
    const lights = ['#FFF3C4', '#FF5A6A', '#5BE08F', '#FFC93C', '#8FD0FF'];
    tiers.forEach((t, ti) => {
      const [cx, top, bottom, w] = t;
      s += `<path d="${tierPath(cx, top, bottom, w)}" fill="${u('tg')}" filter="${u('clay')}"/>`;
      s += `<path d="M${cx - 6} ${top + 14} C${cx - w * .18} ${top + (bottom - top) * .4} ${cx - w * .3} ${bottom - 20} ${cx - w * .4} ${bottom - 10}" fill="none" stroke="#9CF0BE" stroke-opacity=".55" stroke-width="3" stroke-linecap="round"/>`;
      // snow on the bough tips
      const pts = [];
      for (let i = 0; i <= 10; i++) { const x = cx - w / 2 + 6 + (w - 12) * i / 10; pts.push([x, bottom - 2 + Math.sin(i / 10 * Math.PI) * 4]); }
      s += snowCap(c, pts, 40 + ti, 7);
      // garland of lights
      const y0 = top + (bottom - top) * .55, half = w * .34;
      const g = cubicPts([cx - half, y0 - 8], [cx - half * .3, y0 + 14], [cx + half * .3, y0 + 18], [cx + half, y0 + 2], 7);
      s += `<path d="${smooth(g)}" fill="none" stroke="#1A3A28" stroke-opacity=".6" stroke-width="1.3"/>`;
      g.forEach((p, i) => {
        const col = lights[(i + ti * 2) % lights.length];
        s += `<rect x="${f(p[0] - 1.6)}" y="${f(p[1] - 1)}" width="3.2" height="3" rx=".8" fill="#2B3A33"/>` +
          `<ellipse cx="${f(p[0])}" cy="${f(p[1] + 5)}" rx="3.4" ry="4.6" fill="${col}">` +
          (tw ? `<animate attributeName="opacity" values="1;.55;1" dur="${(2 + ((i * 7 + ti * 3) % 9) * .33).toFixed(2)}s" begin="-${(i * .37).toFixed(2)}s" repeatCount="indefinite"/>` : '') +
          `</ellipse><circle cx="${f(p[0] - 1.1)}" cy="${f(p[1] + 3.4)}" r="1.1" fill="#fff" opacity=".85"/>`;
      });
    });
    // ornaments
    s += bauble(c, 112, 210, 9, 'bRed') + bauble(c, 196, 204, 8.5, 'bGold') + bauble(c, 138, 154, 7.5, 'bBlue') + bauble(c, 186, 146, 7, 'bRed') + bauble(c, 162, 100, 6.5, 'bGold') + bauble(c, 226, 224, 7, 'bSilver') + bauble(c, 92, 232, 6.5, 'bBlue');
    // star
    const star = Array.from({ length: 10 }, (_, i) => pol(160, 50, i % 2 ? 9 : 21, -90 + i * 36)).map((p) => `${f(p[0])} ${f(p[1])}`).join(' L');
    s += `<path d="M${star}Z" fill="${u('star')}" stroke="#FFC93C" stroke-width="4" stroke-linejoin="round" filter="${u('clayS')}"/>`;
    s += `<path d="M153 42 L160 31" stroke="#fff" stroke-width="2.4" stroke-linecap="round" opacity=".85"/>`;
    // presents
    const pres = (x, y, w, h, g, ry) => `<g filter="${u('clayS')}"><rect x="${x}" y="${y}" width="${w}" height="${h}" rx="5" fill="${u(g)}"/><rect x="${x - 3}" y="${y - 2}" width="${w + 6}" height="11" rx="4" fill="${u(g)}"/></g>` +
      `<rect x="${x + w / 2 - 4}" y="${y - 2}" width="8" height="${h + 2}" fill="${u('rib')}"/><path d="M${x + w / 2} ${y - 2} q-12 -14 -14 -3 q4 6 14 3 q12 -14 14 -3 q-4 6 -14 3" fill="${u('rib')}" stroke="#C98B16" stroke-width=".8"/>` +
      `<path d="M${x + 2} ${y + 1} H${x + w / 2 - 6}" stroke="#fff" stroke-opacity=".5" stroke-width="2" stroke-linecap="round"/>`;
    s += pres(84, 236, 50, 40, 'g2') + pres(194, 244, 44, 32, 'g1');
    return svgWrap(c, 'tree', defs, s);
  };

  REG['empty-search'] = function (opts) {
    const c = ctx(PAL.neutral, opts), u = c.u, P = c.P, a = A(c);
    let s = shadow(c, 160, 276, 100, 9);
    s += `<rect x="62" y="90" width="176" height="168" rx="22" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<rect x="80" y="108" width="140" height="132" rx="14" fill="none" stroke="${P.shade}" stroke-opacity=".2" stroke-width="2.5" stroke-dasharray="7 7"/>`;
    s += `<path d="M78 96 H206" stroke="#fff" stroke-width="3" stroke-linecap="round"/>`;
    s += `<g>${a.tr([[0, 0], [-16, -10], [0, 0]], 2.2)}<g transform="translate(184 150)">` +
      `<circle r="40" fill="${mix(P.light, '#fff', .4)}" opacity=".7"/>` +
      `<g transform="rotate(-45)"><rect x="-12" y="48" width="24" height="56" rx="12" fill="${u('a')}" filter="${u('clay')}"/><rect x="-9" y="36" width="18" height="16" rx="4" fill="${u('metal')}"/></g>` +
      `<path d="${donut(0, 0, 40, 52)}" fill-rule="evenodd" fill="${u('w')}" filter="${u('clay')}"/>` +
      `<path d="M-30 -8 A32 32 0 0 1 -6 -31" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round" opacity=".85"/>` +
      [-12, 0, 12].map((x) => `<circle cx="${x}" cy="4" r="3" fill="${P.shade}" opacity=".25"/>`).join('') +
      (c.hol ? snowCap(c, arcPts(0, 0, 51, 210, 330, 7), 3, 8) : '') + `</g></g>`;
    return svgWrap(c, 'empty-search', '', s);
  };

  REG.drive = function (opts) {
    const c = ctx(PAL.neutral, opts), u = c.u, P = c.P, a = A(c);
    const px = 148, py = 162;
    const defs = rg(c.id('plat'), [[0, '#FFFFFF'], [.35, '#DDE3EE'], [.7, '#AEB8CA'], [1, '#E9EDF4']], .4, .35, .8) +
      lg(c.id('sheen'), [[0, '#fff', 0], [.5, '#fff', .75], [1, '#fff', 0]], 1, 0) +
      lg(c.id('arm'), [[0, '#F7F9FC'], [1, '#9EA8BB']], 1, 1);
    let s = shadow(c, 160, 270, 116, 10);
    s += `<rect x="48" y="66" width="224" height="192" rx="24" fill="${u('w')}" filter="${u('clay')}"/>`;
    s += `<path d="M70 72 H250" stroke="#fff" stroke-width="3" stroke-linecap="round"/>`;
    [[66, 84], [254, 84], [66, 240], [254, 240]].forEach((q) => { s += `<circle cx="${q[0]}" cy="${q[1]}" r="4" fill="${u('metal')}" stroke="${mix(P.shade, '#fff', .6)}" stroke-width=".8"/><path d="M${q[0] - 2.5} ${q[1]} h5" stroke="${mix(P.shade, '#fff', .35)}" stroke-width="1"/>`; });
    s += `<circle cx="${px}" cy="${py}" r="80" fill="${mix(P.light, P.shade, .1)}" filter="${u('inset')}"/>`;
    s += `<circle cx="${px}" cy="${py}" r="74" fill="${u('plat')}"/>`;
    for (let r = 30; r < 74; r += 5) s += `<circle cx="${px}" cy="${py}" r="${r}" fill="none" stroke="#fff" stroke-opacity="${(r % 10 ? .25 : .45)}" stroke-width=".8"/>`;
    s += `<g>${a.spin(1.2, px, py)}<path d="${sector(px, py, 22, 74, 200, 236)}" fill="${u('sheen')}" opacity=".9"/><path d="${sector(px, py, 22, 74, 20, 50)}" fill="#fff" opacity=".35"/></g>`;
    s += `<circle cx="${px}" cy="${py}" r="22" fill="${u('w')}" filter="${u('clayS')}"/><circle cx="${px}" cy="${py}" r="7" fill="${u('a')}"/>`;
    [0, 60, 120, 180, 240, 300].forEach((g) => { const p = pol(px, py, 15, g); s += `<circle cx="${f(p[0])}" cy="${f(p[1])}" r="2" fill="${P.shade}" opacity=".25"/>`; });
    s += `<g transform="translate(236 96)"><g>${a.rot([0, 16, -6, 0], 1.3)}<g transform="rotate(${c.done ? 8 : 0})">` +
      `<path d="M-6 0 L-82 52 Q-88 58 -82 62 L-78 64 L4 10Z" fill="${u('arm')}" filter="${u('clayS')}"/>` +
      `<rect x="-90" y="56" width="14" height="10" rx="3" fill="${u('a')}" transform="rotate(-34 -83 61)"/></g></g>` +
      `<circle r="16" fill="${u('w')}" filter="${u('clayS')}"/><circle r="6" fill="${u('metal')}"/></g>`;
    s += `<rect x="216" y="226" width="34" height="12" rx="4" fill="${mix(P.shade, '#000', .2)}" opacity=".85"/>`;
    s += `<circle cx="226" cy="232" r="3" fill="#5BE89A">${a.at('opacity', ['1', '.2', '1', '.4', '1'], .5)}</circle><circle cx="238" cy="232" r="3" fill="#8FD0FF" opacity=".7"/>`;
    if (c.hol) s += snowCap(c, linePts(74, 66, 246, 66, 8), 14, 9) + holly(c, 70, 240, .75, 10);
    if (c.done) s += badge(c, 252, 76);
    return svgWrap(c, 'drive', defs, s);
  };

  REG['photo-stack'] = function (opts) {
    const c = ctx(PAL.clutter, opts), u = c.u, a = A(c);
    let defs = '';
    const shots = [['mountains-3a', -14, -30, 8], ['beach-2a', 9, 26, 0], ['lake-1a', -2, 0, -4]];
    let s = shadow(c, 160, 272, 110, 10);
    shots.forEach((q, i) => {
      const ph = photoInner(q[0], c.id('ph' + i));
      defs += `<clipPath id="${c.id('pc' + i)}"><rect width="400" height="300" rx="10"/></clipPath>`;
      s += `<g transform="translate(${160 + q[2]} ${170 + q[3]}) rotate(${q[1]})"><g>${a.rot([0, i === 2 ? 3 : -3, 0], .9 + i * .2, 0, 0, i * .2)}` +
        `<rect x="-86" y="-70" width="172" height="140" rx="12" fill="${u('w')}" filter="${u('clay')}"/>` +
        `<g transform="translate(-76 -60) scale(.38)"><defs>${ph.defs}</defs><g clip-path="url(#${c.id('pc' + i)})">${ph.body}</g></g>` +
        `<rect x="-76" y="-60" width="152" height="114" rx="4" fill="none" stroke="#000" stroke-opacity=".08"/>` +
        `<path d="M-76 -56 L-10 -60 L-76 10Z" fill="#fff" opacity=".1"/></g></g>`;
    });
    if (c.hol) s += holly(c, 236, 236, .8, -12);
    if (c.done) s += badge(c, 248, 92);
    return svgWrap(c, 'photo-stack', defs, s);
  };

  /* tray-icon: tiny mark, 24 viewBox (16 or 24 px). opts.tone 'light' (white mark) | 'dark' */
  REG['tray-icon'] = function (opts) {
    opts = opts || {};
    const size = opts.size || 24, col = opts.tone === 'dark' ? '#1E2430' : '#FFFFFF';
    const hol = opts.holiday != null ? !!opts.holiday : !!(S.state && S.state.holiday);
    const p = 'sp' + (++N).toString(36) + '-';
    const tree = 'M12 2.2 L16.6 8 H14.3 L18.4 13.2 H15.6 L20 18.6 H4 L8.4 13.2 H5.6 L9.7 8 H7.4 Z';
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" width="${size}" height="${size}" class="art art-tray" aria-hidden="true">` +
      `<path d="${tree}" fill="${col}" stroke="${col}" stroke-width="1.1" stroke-linejoin="round"/>` +
      `<rect x="10.6" y="18.4" width="2.8" height="3.4" rx=".8" fill="${col}"/>` +
      (hol ? `<defs><linearGradient id="${p}h" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FF5466"/><stop offset="1" stop-color="#C8102E"/></linearGradient></defs>` +
        `<path d="M8.9 6.4 C9.6 3.4 11.6 1.4 14.4 1.4 C16 1.4 17.2 2.4 17.6 3.8 L16.4 4.2 C15.9 3.4 15 3.2 14.4 3.6 C13.8 4.2 14 5.4 14.6 6.4Z" fill="url(#${p}h)"/>` +
        `<rect x="8.4" y="5.8" width="7" height="2" rx="1" fill="#fff"/><circle cx="17.4" cy="4.6" r="1.3" fill="#fff"/>` : '') +
      `</svg>`;
  };

  /* ================= PROCEDURAL PHOTOS (400x300 canvas) ================= */
  const SCENES = ['mountains', 'lake', 'beach', 'forest', 'city', 'snow', 'desert', 'flowers'];
  const ALIAS = { mountain: 'mountains', sunset: 'beach', sea: 'beach', night: 'city', field: 'flowers', meadow: 'flowers', winter: 'snow', dune: 'desert', dunes: 'desert', woods: 'forest', trees: 'forest', pond: 'lake' };

  function ridge(R, base, amp, x0, x1) {
    const pts = [];
    let x = x0, up = R() < .5;
    while (x <= x1 + 30) {
      pts.push([x, up ? base - amp * (.55 + .45 * R()) : base - amp * (.08 + .35 * R())]);
      x += 16 + R() * 32; up = !up;
    }
    return pts;
  }
  const polyD = (pts, bottom) => `M${pts[0][0]} ${bottom} ` + pts.map((p) => `L${f(p[0])} ${f(p[1])}`).join(' ') + ` L${f(pts[pts.length - 1][0])} ${bottom}Z`;
  function pine(x, y, h, col) {
    const w = h * .42;
    return `<path d="M${f(x)} ${f(y - h)} L${f(x + w * .5)} ${f(y - h * .55)} L${f(x + w * .28)} ${f(y - h * .55)} L${f(x + w * .62)} ${f(y - h * .18)} L${f(x + w * .3)} ${f(y - h * .18)} L${f(x + w * .7)} ${f(y)} L${f(x - w * .7)} ${f(y)} L${f(x - w * .3)} ${f(y - h * .18)} L${f(x - w * .62)} ${f(y - h * .18)} L${f(x - w * .28)} ${f(y - h * .55)} L${f(x - w * .5)} ${f(y - h * .55)}Z" fill="${col}"/>`;
  }

  const SCENE = {
    mountains(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#3E6FC4', '#6A5BC2', t)], [.65, mix('#9CB8E8', '#E9B7B0', t)], [1, mix('#F6D2A8', '#FBE6C8', R())]], 0, 1) +
        rg(id('sun'), [[0, '#FFF8E6'], [.25, '#FFE9B8', .9], [1, '#FFE9B8', 0]], .5, .5, .5) +
        lg(id('haze'), [[0, '#fff', 0], [.6, '#fff', .3], [1, '#fff', 0]], 0, 1) +
        lg(id('mead'), [[0, mix('#7FAF58', '#9DB35A', t)], [1, '#2D5A2C']], 0, 1);
      const sx = 60 + R() * 280, sy = 60 + R() * 40;
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/><circle cx="${f(sx)}" cy="${f(sy)}" r="70" fill="url(#${id('sun')})"/><circle cx="${f(sx)}" cy="${f(sy)}" r="13" fill="#FFF9EA"/>`;
      const cols = [['#A9B9DC', '#C5D0EA'], ['#7F93C2', '#9AA9D2'], ['#4E6E8E', '#607F99'], ['#2F4D45', '#3B5C4F']];
      [0, 1, 2, 3].forEach((L) => {
        const base = 150 + L * 30, amp = [82, 62, 44, 26][L];
        const pts = ridge(R, base, amp, -30, 430), dd = polyD(pts, 310);
        const top = Math.min(...pts.map((p) => p[1]));
        b += `<path d="${dd}" fill="${mix(cols[L][0], cols[L][1], t)}"/>`;
        // lit left faces
        b += pts.slice(0, -1).map((p, i) => (p[1] < pts[i + 1][1] ? '' : `<path d="M${f(p[0])} ${f(p[1])} L${f(pts[i + 1][0])} ${f(pts[i + 1][1])} L${f(pts[i + 1][0])} ${base + 10}Z" fill="#fff" opacity="${.08 - L * .015}"/>`)).join('');
        if (L < 2) b += `<clipPath id="${id('sn' + L)}"><path d="${dd}"/></clipPath><rect y="0" width="400" height="${f(top + amp * .28)}" fill="#fff" opacity=".9" clip-path="url(#${id('sn' + L)})"/>`;
        b += `<rect y="${base - 24}" width="400" height="44" fill="url(#${id('haze')})"/>`;
      });
      b += `<path d="M-20 262 C80 236 220 254 420 240 V320 H-20Z" fill="url(#${id('mead')})"/>`;
      for (let i = 0; i < 9; i++) b += pine(R() * 400, 262 + R() * 30, 22 + R() * 26, '#1F3B26');
      return { d, b };
    },
    lake(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#5A8FD6', '#4A6FB8', t)], [1, '#DCEBF6']], 0, 1) + lg(id('water'), [[0, '#6E9CC9'], [1, '#1F4466']], 0, 1) + `<filter id="${id('bl')}"><feGaussianBlur stdDeviation="1.6"/></filter>`;
      let mtn = '';
      [[0, 150, 70, '#8EA4C8'], [1, 170, 48, '#5C7699']].forEach((q) => { mtn += `<path d="${polyD(ridge(R, q[1], q[2], -30, 430), 180)}" fill="${q[3]}"/>`; });
      let trees = '';
      for (let i = 0; i < 26; i++) trees += pine(R() * 420 - 10, 182, 14 + R() * 22, i % 3 ? '#21402F' : '#2B5038');
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/>`;
      for (let i = 0; i < 4; i++) b += `<ellipse cx="${f(R() * 400)}" cy="${f(30 + R() * 60)}" rx="${f(40 + R() * 50)}" ry="${f(8 + R() * 8)}" fill="#fff" opacity=".6"/>`;
      b += mtn + trees + `<rect y="180" width="400" height="120" fill="url(#${id('water')})"/>`;
      b += `<g transform="translate(0 362) scale(1 -1)" opacity=".42" filter="url(#${id('bl')})">${mtn}${trees}</g>`;
      for (let i = 0; i < 22; i++) b += `<rect x="${f(R() * 380)}" y="${f(186 + R() * 110)}" width="${f(10 + R() * 40)}" height="1.3" fill="#fff" opacity="${f(.15 + R() * .3)}"/>`;
      b += `<path d="M-10 300 L-10 262 C40 254 80 272 130 300Z" fill="#2B3B2E"/>`;
      return { d, b };
    },
    beach(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#2B2D6E', '#3A2A6A', t)], [.45, '#C9507A'], [.8, '#FF9A6B'], [1, '#FFD39A']], 0, 1) +
        lg(id('sea'), [[0, '#E3807F'], [.4, '#6A4C86'], [1, '#2E2D62']], 0, 1) + lg(id('sand'), [[0, '#E9B98A'], [1, '#B9784E']], 0, 1) +
        rg(id('glow'), [[0, '#FFE6B0', .9], [1, '#FFB07A', 0]], .5, .5, .5);
      const sx = 120 + R() * 160, hz = 168;
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/><circle cx="${f(sx)}" cy="${hz}" r="90" fill="url(#${id('glow')})"/>`;
      for (let i = 0; i < 5; i++) b += `<rect x="${f(R() * 360 - 20)}" y="${f(60 + R() * 70)}" width="${f(60 + R() * 90)}" height="${f(3 + R() * 4)}" rx="3" fill="#FFB4A0" opacity="${f(.35 + R() * .3)}"/>`;
      b += `<circle cx="${f(sx)}" cy="${hz}" r="26" fill="#FFE7A8"/><rect y="${hz}" width="400" height="80" fill="url(#${id('sea')})"/>`;
      for (let i = 0; i < 16; i++) { const y = hz + 4 + i * 4.4, w = 50 - i * 2.4 + R() * 10; b += `<rect x="${f(sx - w / 2 + (R() - .5) * 8)}" y="${f(y)}" width="${f(w)}" height="1.8" rx=".9" fill="#FFE2A0" opacity="${f(.8 - i * .04)}"/>`; }
      b += `<path d="M-10 236 C80 226 200 240 410 228 V250 H-10Z" fill="#fff" opacity=".35"/>`;
      b += `<path d="M-10 240 C90 232 220 246 410 234 V310 H-10Z" fill="url(#${id('sand')})"/><path d="M-10 240 C90 232 220 246 410 234 V244 C220 254 90 240 -10 250Z" fill="#8A5A44" opacity=".3"/>`;
      const px = R() < .5 ? 52 + R() * 30 : 330 + R() * 30, dir = px < 200 ? 1 : -1;
      b += `<path d="M${f(px)} 300 C${f(px + 6 * dir)} 240 ${f(px + 20 * dir)} 170 ${f(px + 40 * dir)} 120" fill="none" stroke="#1E1A3A" stroke-width="7" stroke-linecap="round"/>`;
      const tx = px + 40 * dir;
      [[-60, 30], [-20, 40], [20, 36], [60, 26], [100, 20], [150, 30]].forEach((q) => {
        const a1 = q[0] * Math.PI / 180, ex = tx + Math.cos(a1 - Math.PI / 2) * q[1] * 1.4, ey = 120 + Math.sin(a1 - Math.PI / 2) * q[1] * .7 + 30;
        b += `<path d="M${f(tx)} 120 Q${f((tx + ex) / 2)} ${f(Math.min(120, ey) - 22)} ${f(ex)} ${f(ey)}" fill="none" stroke="#1E1A3A" stroke-width="6" stroke-linecap="round"/>`;
      });
      return { d, b };
    },
    forest(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#DDEFE5', '#E8F0D8', t)], [1, '#8DB8A0']], 0, 1) + lg(id('ray'), [[0, '#FFF8DC', .5], [1, '#FFF8DC', 0]], 0, 1);
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/>`;
      const sx = 80 + R() * 240;
      for (let i = 0; i < 4; i++) { const a0 = -30 + i * 18 + R() * 8; b += `<path d="M${f(sx)} -10 L${f(sx + Math.tan(a0 * Math.PI / 180) * 320 - 14)} 310 L${f(sx + Math.tan(a0 * Math.PI / 180) * 320 + 14)} 310Z" fill="url(#${id('ray')})" opacity=".6"/>`; }
      [['#9BBFA8', 150, 50, 22], ['#6E9C80', 190, 70, 18], ['#3F6E54', 240, 100, 14], ['#1F4231', 300, 150, 9]].forEach((L) => {
        for (let i = 0; i < L[3]; i++) b += pine(-20 + i * (440 / L[3]) + R() * 20, L[1] + R() * 10, L[2] * (.7 + R() * .5), L[0]);
        b += `<rect y="${L[1] - 20}" width="400" height="40" fill="#E6F2EA" opacity=".18"/>`;
      });
      return { d, b };
    },
    city(R, id) {
      const d = lg(id('sky'), [[0, '#0A0F2E'], [.6, '#272463'], [1, '#6A3F7A']], 0, 1) + lg(id('wat'), [[0, '#2A2252'], [1, '#090C22']], 0, 1) + `<filter id="${id('bl')}"><feGaussianBlur stdDeviation="2"/></filter>`;
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/>`;
      for (let i = 0; i < 40; i++) b += `<circle cx="${f(R() * 400)}" cy="${f(R() * 120)}" r="${f(.5 + R() * .9)}" fill="#fff" opacity="${f(.3 + R() * .6)}"/>`;
      b += `<circle cx="${f(60 + R() * 280)}" cy="${f(40 + R() * 30)}" r="12" fill="#FFF6DC"/>`;
      let city = '';
      [['#1A1D44', 150, .5], ['#121433', 190, 1]].forEach((L, li) => {
        let x = -10;
        while (x < 410) {
          const w = 18 + R() * 34, h = 30 + R() * (li ? 110 : 80), top = 230 - h;
          city += `<rect x="${f(x)}" y="${f(top)}" width="${f(w)}" height="${f(h)}" fill="${L[0]}"/>`;
          for (let wy = top + 6; wy < 224; wy += 7) for (let wx = x + 4; wx < x + w - 4; wx += 6) if (R() < .32 * L[2] + .08) city += `<rect x="${f(wx)}" y="${f(wy)}" width="2.6" height="3.4" fill="${R() < .8 ? '#FFD27A' : '#BFE3FF'}" opacity="${f(.55 + R() * .45)}"/>`;
          x += w + (li ? 2 : 6);
        }
      });
      b += city + `<rect y="230" width="400" height="70" fill="url(#${id('wat')})"/>`;
      b += `<g transform="translate(0 460) scale(1 -1)" opacity=".35" filter="url(#${id('bl')})">${city}</g>`;
      for (let i = 0; i < 30; i++) b += `<rect x="${f(R() * 400)}" y="${f(234 + R() * 60)}" width="${f(4 + R() * 16)}" height="1.2" fill="#FFD27A" opacity="${f(.2 + R() * .4)}"/>`;
      return { d, b };
    },
    snow(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#9CC2EA', '#B8CBE8', t)], [1, '#F1F5FB']], 0, 1) + lg(id('hill'), [[0, '#FFFFFF'], [1, '#D6E2F1']], 0, 1);
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/>`;
      b += `<path d="${polyD(ridge(R, 150, 50, -30, 430), 300)}" fill="#DCE6F3"/>`;
      b += `<path d="M-10 200 C90 170 200 190 410 168 V310 H-10Z" fill="#EEF3FA"/>`;
      for (let i = 0; i < 14; i++) { const x = R() * 400, y = 188 + R() * 14; b += pine(x, y, 26 + R() * 24, '#2F5543') + `<path d="M${f(x - 5)} ${f(y - 30)} l5 -6 l5 6z" fill="#fff" opacity=".8"/>`; }
      const cx = 220 + R() * 100;
      b += `<rect x="${f(cx)}" y="210" width="44" height="28" fill="#7A4A30"/><path d="M${f(cx - 6)} 212 L${f(cx + 22)} 192 L${f(cx + 50)} 212Z" fill="#fff"/><rect x="${f(cx + 8)}" y="218" width="9" height="8" fill="#FFC86B"/>`;
      b += `<path d="M-10 236 C120 214 260 244 410 222 V310 H-10Z" fill="url(#${id('hill')})"/><path d="M-10 250 C140 236 240 262 410 246" fill="none" stroke="#C3D3E8" stroke-width="5" opacity=".6"/>`;
      for (let i = 0; i < 60; i++) b += `<circle cx="${f(R() * 400)}" cy="${f(R() * 300)}" r="${f(.8 + R() * 1.6)}" fill="#fff" opacity="${f(.5 + R() * .5)}"/>`;
      return { d, b };
    },
    desert(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#7FB8EA', '#8FB0E0', t)], [1, '#F9DDB0']], 0, 1);
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/><circle cx="${f(80 + R() * 240)}" cy="${f(60 + R() * 30)}" r="18" fill="#FFF4D8" opacity=".95"/>`;
      [['#EDBE85', '#D49A5F', 170], ['#E6A462', '#C47A3E', 210], ['#D98A47', '#A85A27', 256]].forEach((L) => {
        const y = L[2], m = 60 + R() * 280;
        b += `<path d="M-10 ${y + 20} Q${f(m - 80)} ${y - 40} ${f(m)} ${y - 30} Q${f(m + 120)} ${y - 18} 410 ${y + 10} V310 H-10Z" fill="${L[0]}"/>`;
        b += `<path d="M${f(m)} ${y - 30} Q${f(m + 120)} ${y - 18} 410 ${y + 10} V310 H${f(m + 30)} Q${f(m + 10)} ${y + 20} ${f(m)} ${y - 30}Z" fill="${L[1]}" opacity=".85"/>`;
      });
      const cx = 60 + R() * 280;
      b += `<path d="M${f(cx)} 280 V226 M${f(cx)} 252 h-12 v-14 M${f(cx)} 244 h12 v-16" fill="none" stroke="#3E5A2C" stroke-width="8" stroke-linecap="round" stroke-linejoin="round"/>`;
      return { d, b };
    },
    flowers(R, id) {
      const t = R();
      const d = lg(id('sky'), [[0, mix('#8CCBF2', '#A3C9F0', t)], [1, '#EAF6FF']], 0, 1) + lg(id('fld'), [[0, '#8CCB68'], [1, '#2C6E32']], 0, 1) + `<filter id="${id('bk')}"><feGaussianBlur stdDeviation="3"/></filter>`;
      let b = `<rect width="400" height="300" fill="url(#${id('sky')})"/>`;
      for (let i = 0; i < 3; i++) b += `<ellipse cx="${f(R() * 400)}" cy="${f(40 + R() * 50)}" rx="${f(50 + R() * 40)}" ry="12" fill="#fff" opacity=".7"/>`;
      b += `<g filter="url(#${id('bk')})">`;
      for (let i = 0; i < 12; i++) b += `<circle cx="${f(i * 36 + R() * 20)}" cy="${f(150 + R() * 8)}" r="${f(18 + R() * 12)}" fill="${R() < .5 ? '#4E8A4A' : '#5E9A50'}"/>`;
      b += `</g><rect y="150" width="400" height="150" fill="url(#${id('fld')})"/>`;
      const hues = ['#FF7FAF', '#FFD34D', '#FFFFFF', '#B48CFF', '#FF6A5A'];
      for (let i = 0; i < 160; i++) {
        const y = 156 + Math.pow(R(), .7) * 144, s = .8 + (y - 156) / 144 * 4.5;
        b += `<circle cx="${f(R() * 400)}" cy="${f(y)}" r="${f(s)}" fill="${hues[Math.floor(R() * hues.length)]}" opacity="${f(.7 + R() * .3)}"/>`;
      }
      for (let i = 0; i < 4; i++) {
        const x = R() * 400, y = 250 + R() * 40, col = hues[Math.floor(R() * 2)];
        b += `<g transform="translate(${f(x)} ${f(y)})" filter="url(#${id('bk')})">${[0, 72, 144, 216, 288].map((g) => `<ellipse cx="0" cy="-10" rx="7" ry="11" fill="${col}" transform="rotate(${g})"/>`).join('')}<circle r="6" fill="#FFC93C"/></g>`;
      }
      return { d, b };
    },
  };

  function photoInner(seed, pfx, o) {
    o = o || {};
    const m = /^([a-z]+)-?(\d*)([a-z]?)$/i.exec(String(seed)) || [];
    let word = (m[1] || '').toLowerCase();
    word = ALIAS[word] || word;
    const known = SCENES.includes(word);
    const scene = known ? word : SCENES[hash(seed) % SCENES.length];
    const base = hash(scene + ':' + (known ? (m[2] || '0') : seed));
    const shot = known && m[3] ? m[3].toLowerCase().charCodeAt(0) - 97 : 0;
    const Q = rng(hash(seed + '#shot'));
    /* a burst: each frame is the same scene, framed, tilted and exposed a little differently */
    const sc = 1.1 + (shot ? Q() * .08 : 0);
    const dx = shot ? (Q() - .5) * 40 : 0, dy = shot ? (Q() - .5) * 20 : 0;
    const tilt = shot ? (Q() - .5) * 3 : 0;
    let exp = shot ? (Q() - .5) * .24 : 0;
    if (o.best) exp = 0;
    const sharp = o.sharp == null ? 5 : o.sharp;
    const id = (n) => pfx + n;
    const r = SCENE[scene](rng(base), id);
    const defs = r.d + rg(id('vig'), [[0, '#000', 0], [.65, '#000', 0], [1, '#000', .32]], .5, .5, .75) +
      `<filter id="${id('soft')}" x="-5%" y="-5%" width="110%" height="110%"><feGaussianBlur stdDeviation="${sharp <= 1 ? 3 : sharp <= 2 ? 2 : 1}"/></filter>` +
      `<filter id="${id('grain')}"><feTurbulence type="fractalNoise" baseFrequency="1.6" numOctaves="2" seed="${base % 97}" stitchTiles="stitch"/><feColorMatrix type="saturate" values="0"/></filter>` +
      (o.best ? `<filter id="${id('pop')}"><feComponentTransfer><feFuncR type="linear" slope="1.12" intercept="-.05"/><feFuncG type="linear" slope="1.12" intercept="-.05"/><feFuncB type="linear" slope="1.12" intercept="-.05"/></feComponentTransfer></filter>` : '');
    const soft = sharp <= 3 && !o.best;
    const body = `<g${o.best ? ` filter="url(#${id('pop')})"` : ''}><g${soft ? ` filter="url(#${id('soft')})"` : ''}><g transform="translate(${f(200 + dx)} ${f(150 + dy)}) rotate(${f(tilt)}) scale(${sc.toFixed(3)}) translate(-200 -150)">${r.b}</g></g></g>` +
      (exp ? `<rect width="400" height="300" fill="${exp > 0 ? '#fff' : '#000'}" opacity="${Math.abs(exp).toFixed(3)}"/>` : '') +
      (!o.best && o.sharp != null ? `<rect width="400" height="300" fill="#C8CCD6" opacity=".07"/>` : '') +
      (o.sharp != null ? `<rect width="400" height="300" filter="url(#${id('grain')})" opacity=".08"/>` : '') +
      `<rect width="400" height="300" fill="url(#${id('vig')})"/>` +
      (o.sharp != null ? `<rect x="1" y="1" width="398" height="298" fill="none" stroke="#fff" stroke-opacity=".16" stroke-width="3"/>` : '');
    return { defs, body, scene };
  }

  S.artPhoto = function (seed, w, h, o) {
    w = w || 160; h = h || 120;
    const p = 'sp' + (++N).toString(36) + '-';
    const ph = photoInner(seed || 'mountains-1a', p, o);
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 300" width="${w}" height="${h}" preserveAspectRatio="xMidYMid slice" class="art-photo" data-scene="${ph.scene}" aria-hidden="true"><defs>${ph.defs}</defs>${ph.body}</svg>`;
  };
  S.artPhotoScenes = SCENES.slice();

  /* ================= APP ICONS (40x40) =================
     A fixed skin per known app: brand-adjacent colours with an original monogram or a category glyph.
     Never a real logo. Unknown apps get a neutral graphite tile with a two-letter monogram. */
  const SQ = 'M12 1 H28 C35 1 39 5 39 12 V28 C39 35 35 39 28 39 H12 C5 39 1 35 1 28 V12 C1 5 5 1 12 1Z';
  /* category glyphs on a 24 grid, drawn as white strokes */
  const GLY = {
    globe: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M3.5 12h17 M12 3.5c2.5 2.6 3.5 5.4 3.5 8.5s-1 5.9-3.5 8.5c-2.5-2.6-3.5-5.4-3.5-8.5s1-5.9 3.5-8.5z',
    game: 'M7 8h10a4 4 0 0 1 4 4v1.5a3 3 0 0 1-5.4 1.8L14.5 14h-5l-1.1 1.3A3 3 0 0 1 3 13.5V12a4 4 0 0 1 4-4z M7.5 10.5v3 M6 12h3 M16 11h.01 M17.5 13h.01',
    code: 'M8.5 7.5L4 12l4.5 4.5 M15.5 7.5L20 12l-4.5 4.5 M13.5 5l-3 14',
    film: 'M4 5h16v14H4z M8 5v14 M16 5v14 M4 9h4 M4 15h4 M16 9h4 M16 15h4',
    chat: 'M4.5 5.5h15a1.5 1.5 0 0 1 1.5 1.5v8.5a1.5 1.5 0 0 1-1.5 1.5H11l-4.5 3.5V17H4.5A1.5 1.5 0 0 1 3 15.5V7a1.5 1.5 0 0 1 1.5-1.5z M8 11.2h.01 M12 11.2h.01 M16 11.2h.01',
    music: 'M9 18V5.5l11-2V16 M4 18a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0 M15 16a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0',
    cloud: 'M7 18.5h10.5a4 4 0 0 0 .6-7.95A5.5 5.5 0 0 0 7.4 9.1 4.7 4.7 0 0 0 7 18.5z',
    camera: 'M3.5 7.5h11v9h-11z M14.5 10.5l5.5-3v9l-5.5-3',
    chip: 'M7 7h10v10H7z M10 10h4v4h-4z M9.5 3.5V7 M14.5 3.5V7 M9.5 17v3.5 M14.5 17v3.5 M3.5 9.5H7 M3.5 14.5H7 M17 9.5h3.5 M17 14.5h3.5',
    box: 'M12 3l8 4.5v9L12 21l-8-4.5v-9z M4 7.5l8 4.5 8-4.5 M12 12v9',
    term: 'M3.5 5h17v14h-17z M7 9.5l3 2.5-3 2.5 M12.5 15h4.5',
    shield: 'M12 2.8l7.5 3v5.6c0 4.6-3.2 8.4-7.5 9.8-4.3-1.4-7.5-5.2-7.5-9.8V5.8z M8.8 12l2.3 2.3 4.2-4.4',
    bag: 'M5 8h14l-1 12H6z M9 8V6.5a3 3 0 0 1 6 0V8',
    sun: 'M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8z M12 2.5v2.5 M12 19v2.5 M2.5 12H5 M19 12h2.5 M5.3 5.3l1.8 1.8 M16.9 16.9l1.8 1.8 M5.3 18.7l1.8-1.8 M16.9 7.1l1.8-1.8',
    check: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M8 12.3l2.8 2.8 5.2-5.6',
    photo: 'M4 5h16v14H4z M4 15.5l4.5-4.5 4 4 2.5-2.5L20 17 M14.5 9a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0',
    wave: 'M3 12h2 M6.5 8v8 M10 5v14 M13.5 9v6 M17 7v10 M20.5 11v2',
    cards: 'M8 4h9a1.5 1.5 0 0 1 1.5 1.5v13A1.5 1.5 0 0 1 17 20H8a1.5 1.5 0 0 1-1.5-1.5v-13A1.5 1.5 0 0 1 8 4z M12.5 9.5l2 2.5-2 2.5-2-2.5z M4 7v11',
    mouse: 'M12 3.5a5.5 5.5 0 0 1 5.5 5.5v6a5.5 5.5 0 0 1-11 0V9A5.5 5.5 0 0 1 12 3.5z M12 6.5v3',
    record: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0',
    branch: 'M7 4v11 M7 15a2.5 2.5 0 1 0 0 5a2.5 2.5 0 1 0 0-5z M17 4a2.5 2.5 0 1 0 0 5a2.5 2.5 0 1 0 0-5z M17 9c0 4-10 3-10 6',
    key: 'M8 10a4 4 0 1 0 0 8a4 4 0 1 0 0-8z M11 12l9-6 M16.5 8.3l2 2.6 M14 10l1.8 2.4',
    speaker: 'M4 9.5h3.5L12 5.5v13L7.5 14.5H4z M15.5 9a4.4 4.4 0 0 1 0 6 M18 6.6a8 8 0 0 1 0 10.8',
    printer: 'M7 9V4h10v5 M5 9h14a1.5 1.5 0 0 1 1.5 1.5V16H17v4H7v-4H3.5v-5.5A1.5 1.5 0 0 1 5 9z M9 15h6',
    mail: 'M3.5 6h17v12h-17z M3.5 7l8.5 6 8.5-6',
    map: 'M9 4.5l-5.5 2v13l5.5-2 6 2 5.5-2v-13l-5.5 2-6-2z M9 4.5v13 M15 6.5v13',
    clock: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M12 7v5l3.5 2',
    calc: 'M6 3.5h12v17H6z M8.5 6.5h7v3h-7z M9 13h.01 M12 13h.01 M15 13h.01 M9 16.5h.01 M12 16.5h.01 M15 16.5h.01',
    note: 'M5 4h11l3 3v13H5z M8.5 9.5h7 M8.5 13h7 M8.5 16.5h4.5',
    pen: 'M4 20l1-4.5L15.5 5a2.1 2.1 0 0 1 3 3L8 18.5z M13.5 7l3 3',
    help: 'M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M9.5 9.5a2.6 2.6 0 1 1 3.6 2.4c-.8.4-1.1.9-1.1 1.7 M12 16.8v.3',
    people: 'M9 11a3.5 3.5 0 1 0 0-7a3.5 3.5 0 1 0 0 7z M3 20c.6-3.4 3-5.5 6-5.5s5.4 2.1 6 5.5 M16 4.6a3.4 3.4 0 0 1 0 6.3 M17.6 14.7c1.9.7 3.1 2.6 3.4 5.3',
    phone: 'M8 3h8a1.5 1.5 0 0 1 1.5 1.5v15A1.5 1.5 0 0 1 16 21H8a1.5 1.5 0 0 1-1.5-1.5v-15A1.5 1.5 0 0 1 8 3z M11 18h2',
    bolt: 'M13 3L5 13.5h6L10 21l8-10.5h-6z',
    news: 'M4 5h13v14H5.5A1.5 1.5 0 0 1 4 17.5z M17 9h3v8.5a1.5 1.5 0 0 1-3 0 M7 8.5h7 M7 12h7 M7 15.5h4',
    lock: 'M6 10.5h12v10H6z M8.5 10.5V7.5a3.5 3.5 0 0 1 7 0v3 M12 14.5v2.5',
    gear: 'M12 8.6a3.4 3.4 0 1 0 0 6.8a3.4 3.4 0 1 0 0-6.8z M19.4 13.5l1.6 1.2-1.8 3.1-1.9-.7a7.4 7.4 0 0 1-1.9 1.1l-.3 2h-3.6l-.3-2a7.4 7.4 0 0 1-1.9-1.1l-1.9.7-1.8-3.1 1.6-1.2a7.6 7.6 0 0 1 0-3l-1.6-1.2 1.8-3.1 1.9.7a7.4 7.4 0 0 1 1.9-1.1l.3-2h3.6l.3 2a7.4 7.4 0 0 1 1.9 1.1l1.9-.7 1.8 3.1-1.6 1.2a7.6 7.6 0 0 1 0 3z',
    pulse: 'M3 12h4l2.5-6 4 12 2.5-6H21',
    bug: 'M8.5 9a3.5 3.5 0 0 1 7 0v5a3.5 3.5 0 0 1-7 0z M12 9v8 M5 10l3.5 1.5 M19 10l-3.5 1.5 M4.5 15.5h4 M15.5 15.5h4 M9.5 5L8 3.5 M14.5 5L16 3.5',
    mic: 'M12 3.5a3 3 0 0 1 3 3V12a3 3 0 0 1-6 0V6.5a3 3 0 0 1 3-3z M6.5 11.5a5.5 5.5 0 0 0 11 0 M12 17v3.5',
    cylinder: 'M5 6.5C5 5 8.1 4 12 4s7 1 7 2.5v11C19 19 15.9 20 12 20s-7-1-7-2.5z M5 6.5C5 8 8.1 9 12 9s7-1 7-2.5',
    worker: 'M12 8.6a3.4 3.4 0 1 0 0 6.8a3.4 3.4 0 1 0 0-6.8z M12 2.8v2.6 M12 18.6v2.6 M2.8 12h2.6 M18.6 12h2.6 M5.5 5.5l1.8 1.8 M16.7 16.7l1.8 1.8 M5.5 18.5l1.8-1.8 M16.7 7.3l1.8-1.8',
    leaf: 'M5 19c0-8 5-13 14-14-1 9-6 14-14 14z M5 19c3-4 6-6.5 10-9',
    trash: 'M4.5 6.5h15 M9.5 6.5V4.5h5v2 M6.5 6.5l1 13.5h9l1-13.5',
    search: 'M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.3 15.3L20 20',
    download: 'M12 3.5v12 M7 11l5 5 5-5 M4.5 20.5h15',
    tile: 'M4.5 4.5h6.5v6.5H4.5z M13 4.5h6.5v6.5H13z M4.5 13h6.5v6.5H4.5z M13 13h6.5v6.5H13z',
  };
  /* [match words, from, to, mark]  mark: ':glyph' or 1–2 letters. Order: specific before general. */
  const APP_SKIN = [
    [['visual c++', 'redistributable'], '#8270DB', '#43319C', 'C+'],
    [['.net'], '#7462D8', '#38289A', '.N'],
    [['thorium', 'librewolf', 'chromium'], '#5A7CF2', '#2B3FB8', ':globe'],
    [['signal'], '#4F86F2', '#2152C6', ':chat'],
    [['thunderbird'], '#4C8DF0', '#1E4FB0', ':mail'],
    [['sharex', 'greenshot', 'snipping'], '#45A6EE', '#1A64C0', ':camera'],
    [['imageglass'], '#4DB6E8', '#1C74B0', ':photo'],
    [['f.lux', 'flux'], '#FFB246', '#E2701A', ':sun'],
    [['.ahk', 'autohotkey'], '#5AAA5A', '#2B6E2B', 'H'],
    [['sound recorder'], '#E85A6B', '#A82038', ':mic'],
    [['media player', 'k-lite', 'codec'], '#FF8A4A', '#D2491A', ':film'],
    [['game bar', 'playnite'], '#4B5466', '#1E222B', ':game'],
    [['gog'], '#9A5CE0', '#53279A', 'GG'],
    [['widgets'], '#4E8FF0', '#1F58C2', ':news'],
    [['window manager', 'search indexer', 'experience host', 'translucenttb', 'runtime broker', 'svchost', 'explorer'], '#5C6B88', '#2C3650', ':gear'],
    [['nvm'], '#7CC261', '#3A7F37', 'JS'],
    [['postman'], '#FF7A45', '#D2441A', 'Pm'],
    [['ruby'], '#E5484D', '#A11A26', 'Rb'],
    [['oh my posh'], '#4B5466', '#1E222B', ':term'],
    [['draw.io', 'drawio'], '#F7A13A', '#D06A12', ':pen'],
    [['temurin', 'jre', 'jdk'], '#F08A3A', '#B44A12', 'Jv'],
    [['everything'], '#F2A93B', '#C7661A', ':search'],
    [['volume mixer'], '#4B5BD0', '#24318C', ':speaker'],
    [['jdownloader', 'qbittorrent', 'torrent'], '#4A90E8', '#1F55B0', ':download'],
    [['keepass'], '#5BC06A', '#257A33', ':key'],
    [['visual studio code', 'vscode', 'code cache', 'vs code'], '#3EA8F2', '#0E63BE', ':code'],
    [['visual studio'], '#B07CF0', '#6427B8', ':code'],
    [['edge', 'msedge'], '#36C9A4', '#1360C9', 'e'],
    [['chrome'], '#5B93F8', '#1D57D0', 'Ch'],
    [['firefox', 'mozilla'], '#FF9B3D', '#B63C9C', 'Fx'],
    [['brave'], '#FF8A4C', '#D7401A', 'Br'],
    [['opera'], '#FF4E5B', '#B5122A', 'Op'],
    [['vivaldi'], '#F2525B', '#A2182F', 'Vi'],
    [['steam'], '#2E5677', '#0F1B2B', ':game'],
    [['epic games', 'fortnite', 'unreal'], '#4A4A52', '#131317', 'EG'],
    [['ea app', 'origin', 'electronic arts'], '#FF5A5F', '#C3142D', 'EA'],
    [['ubisoft'], '#4C7DFF', '#1E3EBE', 'Ub'],
    [['battle.net', 'blizzard'], '#46A7FF', '#1257C2', 'Bn'],
    [['xbox', 'gaming'], '#3DBE5A', '#0F7A1E', ':game'],
    [['minecraft'], '#7FB24B', '#4B7A25', 'Mc'],
    [['wallpaper engine'], '#3E78C8', '#163C78', ':photo'],
    [['solitaire', 'candy crush', 'casual games'], '#FF7AA8', '#D23671', ':cards'],
    [['discord'], '#8190FF', '#4B57D8', ':chat'],
    [['teams'], '#8A90F0', '#4A50B6', 'T'],
    [['slack'], '#7B3A86', '#3E1347', ':chat'],
    [['zoom'], '#4A93FF', '#1A5AE0', ':camera'],
    [['skype'], '#40B4F2', '#0F78C8', 'S'],
    [['whatsapp'], '#4CD97A', '#16A04A', ':chat'],
    [['telegram'], '#4FB6F0', '#1D86C9', ':chat'],
    [['phone link'], '#5AA3F5', '#2160C7', ':phone'],
    [['spotify'], '#3FDD7A', '#14994A', ':music'],
    [['vlc'], '#FFA23A', '#E35A0A', ':film'],
    [['obs'], '#4E5463', '#1F2229', ':record'],
    [['audacity'], '#4D86F5', '#1E4FC0', ':wave'],
    [['handbrake'], '#E9683F', '#A6361B', ':film'],
    [['clipchamp', 'movies', 'netflix', 'disney', 'video'], '#F2545E', '#A51632', ':film'],
    [['tiktok'], '#3A3D46', '#121318', 'Tk'],
    [['instagram'], '#F77A5E', '#B33A9C', ':camera'],
    [['photoshop'], '#2B3A57', '#0E1626', 'Ps'],
    [['premiere'], '#2E2457', '#120E26', 'Pr'],
    [['lightroom'], '#24425E', '#0C1A28', 'Lr'],
    [['acrobat', 'pdf'], '#F25548', '#B0161E', 'Ac'],
    [['creative cloud', 'adobe'], '#F25A52', '#BE1E2E', 'Cc'],
    [['blender'], '#F49A3C', '#2A5B8D', 'Bl'],
    [['gimp', 'paint', 'krita', 'figma'], '#E0A04A', '#8A5A1E', ':pen'],
    [['word'], '#3F86E6', '#1648A8', 'W'],
    [['excel'], '#36B36D', '#11733F', 'X'],
    [['powerpoint'], '#F2774B', '#C23E1D', 'P'],
    [['outlook', 'mail'], '#3C9BF0', '#0F5FB8', ':mail'],
    [['onenote'], '#A066E0', '#6B28A8', 'N'],
    [['onedrive', 'dropbox', 'google drive', 'icloud'], '#4AA7F5', '#1666C8', ':cloud'],
    [['office', 'microsoft 365'], '#F26B4B', '#B92A1F', 'O'],
    [['notepad++'], '#9AD46B', '#4A9628', 'N+'],
    [['notepad', 'sticky notes', 'onenote'], '#F7D26A', '#D69A1F', ':note'],
    [['to do', 'todo'], '#5A9BF5', '#2457C6', ':check'],
    [['github'], '#6A5B8F', '#242833', ':branch'],
    [['git'], '#F57A55', '#C9472A', ':branch'],
    [['docker', 'vmmem', 'wsl'], '#3EA8F2', '#1B5FC0', ':box'],
    [['virtualbox', 'hyper-v', 'vmware'], '#4E7CC7', '#1C3E80', ':box'],
    [['node'], '#7CC261', '#3A7F37', 'JS'],
    [['python', 'pip'], '#4F8DC2', '#25557F', 'Py'],
    [['java'], '#F08A3A', '#B44A12', 'Jv'],
    [['npm', 'nuget'], '#E0545A', '#9E1E2B', ':box'],
    [['powershell', 'terminal', 'command', 'putty', 'winscp'], '#3B4150', '#1C1F27', ':term'],
    [['powertoys'], '#FFB33A', '#E76A1A', 'PT'],
    [['7-zip', '7zip'], '#4A505E', '#1F2229', '7z'],
    [['winrar', 'rar'], '#8E5AC8', '#4E2A86', ':box'],
    [['bitwarden', 'password'], '#3F7BE6', '#1B47A8', ':key'],
    [['nvidia', 'display driver', 'graphics driver'], '#7DC22E', '#447600', ':chip'],
    [['msi afterburner', 'afterburner', 'hwinfo', 'cpu-z', 'cpuid'], '#4D5566', '#20242D', ':chip'],
    [['logi', 'logitech'], '#3CC8F5', '#0F86C6', ':mouse'],
    [['razer'], '#4FD93A', '#1E8F14', 'Rz'],
    [['corsair', 'icue'], '#F5C842', '#C9900F', 'iC'],
    [['realtek', 'audio'], '#4B5BD0', '#24318C', ':speaker'],
    [['hp smart', 'printer'], '#3BA0E8', '#1263A8', ':printer'],
    [['defender', 'antimalware', 'windows security', 'mcafee', 'avast', 'malwarebytes'], '#4D6BD8', '#253A96', ':shield'],
    [['ccleaner'], '#E85D4C', '#A12A1E', ':leaf'],
    [['google updater', 'google'], '#5A8DF5', '#2C5BD0', 'G'],
    [['news', 'bing'], '#4E8FF0', '#1F58C2', ':news'],
    [['weather'], '#FFC24B', '#F08A1A', ':sun'],
    [['photos', 'camera'], '#5CB8F2', '#2570C8', ':photo'],
    [['store'], '#4D8CF0', '#2156C4', ':bag'],
    [['maps'], '#56C48A', '#1E8752', ':map'],
    [['clock', 'alarms'], '#5D6B85', '#2C3447', ':clock'],
    [['calculator'], '#5D6B85', '#2C3447', ':calc'],
    [['get help', 'tips'], '#4E8FF0', '#1F58C2', ':help'],
    [['feedback hub'], '#4E8FF0', '#1F58C2', ':chat'],
    [['people', 'family', 'linkedin'], '#4B87D8', '#1D4E9A', ':people'],
    [['power automate'], '#4C7DF0', '#1E45B8', ':bolt'],
    [['copilot'], '#4C5568', '#22262E', 'Co'],
    [['quick assist'], '#4E8FF0', '#1F58C2', ':help'],
  ];
  const ICON_CACHE = {};
  function skinFor(name) {
    const n = name.toLowerCase();
    if (ICON_CACHE[n] !== undefined) return ICON_CACHE[n];
    let hit = null;
    for (const sk of APP_SKIN) { if (sk[0].some((w) => n.includes(w))) { hit = sk; break; } }
    ICON_CACHE[n] = hit; return hit;
  }
  function monogram(name) {
    const words = name.replace(/\(.*?\)/g, ' ').replace(/[^A-Za-z0-9+ ]/g, ' ').split(/\s+/).filter((w) => w && !/^(the|and|for|of|microsoft|app|x64|64-bit|\d[\d.]*)$/i.test(w));
    if (!words.length) return (name.trim()[0] || '?').toUpperCase();
    if (words.length === 1) return words[0].slice(0, 2).replace(/^./, (c) => c.toUpperCase());
    return (words[0][0] + words[1][0]).toUpperCase();
  }
  S.artIcon = function (name, hue, size) {
    name = String(name == null ? '?' : name);
    const p = 'si' + (++N).toString(36) + '-';
    const sk = skinFor(name);
    const g1 = sk ? sk[1] : '#3A3F4B', g2 = sk ? sk[2] : '#22262E';
    const mark = sk ? sk[3] : monogram(name);
    let gly;
    if (mark[0] === ':') {
      gly = `<g transform="translate(9 9) scale(.917)" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="${GLY[mark.slice(1)] || GLY.tile}"/></g>`;
    } else {
      const fs = mark.length === 1 ? (/[a-z]/.test(mark) ? 22 : 19) : 15;
      gly = `<text x="20" y="${mark.length === 1 ? (/[a-z]/.test(mark) ? 26.6 : 26.6) : 25.4}" text-anchor="middle" font-family="'Segoe UI Variable Display','Segoe UI',system-ui,-apple-system,'Helvetica Neue',Arial,sans-serif" font-weight="${mark.length === 1 ? 700 : 650}" font-size="${fs}" letter-spacing="${mark.length === 1 ? 0 : -.3}" fill="#fff">${mark.replace(/&/g, '&amp;').replace(/</g, '&lt;')}</text>`;
    }
    const s = size || 40;
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40" width="${s}" height="${s}" class="art-icon" aria-hidden="true">` +
      `<defs><linearGradient id="${p}g" x1="0" y1="0" x2=".6" y2="1"><stop offset="0" stop-color="${g1}"/><stop offset="1" stop-color="${g2}"/></linearGradient>` +
      `<linearGradient id="${p}o" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".30"/><stop offset=".46" stop-color="#fff" stop-opacity="0"/><stop offset=".8" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".16"/></linearGradient>` +
      `<filter id="${p}d" x="-20%" y="-20%" width="140%" height="140%"><feDropShadow dx="0" dy=".8" stdDeviation=".7" flood-color="#000" flood-opacity=".25"/></filter></defs>` +
      `<path d="${SQ}" fill="url(#${p}g)"/><path d="${SQ}" fill="url(#${p}o)"/>` +
      `<g filter="url(#${p}d)">${gly}</g>` +
      `<path d="${SQ}" fill="none" stroke="#fff" stroke-opacity=".22" stroke-width=".8"/>` +
      `<path d="${SQ}" fill="none" stroke="#000" stroke-opacity=".1" stroke-width=".6" transform="translate(20 20) scale(1.012) translate(-20 -20)"/></svg>`;
  };
  S.artIconKnown = (name) => !!skinFor(String(name || ''));

  /* small glyph tiles for things that are not apps (cache types, settings): 28px squircle, white 10% fill */
  S.artGlyph = function (kind, size) {
    const s = size || 28;
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 28 28" width="${s}" height="${s}" class="art-glyph" aria-hidden="true">` +
      `<rect x=".5" y=".5" width="27" height="27" rx="8" fill="rgba(255,255,255,.10)" stroke="rgba(255,255,255,.14)"/>` +
      `<g transform="translate(6 6) scale(.667)" fill="none" stroke="#fff" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><path d="${GLY[kind] || GLY.tile}"/></g></svg>`;
  };
  S.artGlyphs = Object.keys(GLY);

  /* ================= SIDEBAR ICONS =================
     S.artMini(id) -> 40x40 glossy 3D icon for a module row (shown at ~30 px). Same palette as the big art. */
  S.artMini = function (id) {
    const p = 'mi' + (++N).toString(36) + '-', U = (n) => `url(#${p}${n})`;
    const L = (n, a, b, x2, y2) => `<linearGradient id="${p}${n}" x1="0" y1="0" x2="${x2 == null ? .5 : x2}" y2="${y2 == null ? 1 : y2}"><stop offset="0" stop-color="${a}"/><stop offset="1" stop-color="${b}"/></linearGradient>`;
    const Rd = (n, a, b, c2) => `<radialGradient id="${p}${n}" cx=".36" cy=".3" r=".78"><stop offset="0" stop-color="${a}"/><stop offset=".5" stop-color="${b}"/><stop offset="1" stop-color="${c2}"/></radialGradient>`;
    const gloss = (x, y, w, h, r, o) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${r}" fill="#fff" opacity="${o || .5}"/>`;
    const white = L('w', '#FFFFFF', '#DCE0EE');
    let d = '', b = '';
    switch (id) {
      case 'smart':
        d = white + L('s', '#B48CFF', '#E2468E', 1, 1);
        b = `<path d="M16.5 29h7l1.4 5h-9.8z" fill="${U('w')}"/><rect x="11" y="33" width="18" height="3.6" rx="1.8" fill="${U('w')}"/>` +
          `<rect x="3" y="6" width="34" height="24" rx="6" fill="${U('w')}"/><rect x="6" y="9" width="28" height="17" rx="3" fill="${U('s')}"/>` +
          `<path d="M6 21c6-3 11 2 17-1s8-1 11 0v3a3 3 0 0 1-3 3H9a3 3 0 0 1-3-3z" fill="#fff" opacity=".22"/>` +
          `<rect x="9" y="12" width="5" height="5" rx="1.5" fill="#FFD36B"/><rect x="16" y="14" width="5" height="5" rx="1.5" fill="#7CE3B0"/><rect x="24" y="11.5" width="5" height="5" rx="1.5" fill="#fff" opacity=".9"/>` +
          gloss(6, 7.2, 22, 1.6, .8, .9);
        break;
      case 'cleanup':
        d = Rd('b', '#E6FFF3', '#46DB93', '#0E8A55');
        b = [[16, 23, 11], [29, 13.5, 6.5], [30.5, 29, 4.5]].map((q) => `<circle cx="${q[0]}" cy="${q[1]}" r="${q[2]}" fill="${U('b')}"/><circle cx="${q[0]}" cy="${q[1]}" r="${q[2] - .5}" fill="none" stroke="#fff" stroke-opacity=".55"/><ellipse cx="${q[0] - q[2] * .35}" cy="${q[1] - q[2] * .42}" rx="${q[2] * .34}" ry="${q[2] * .2}" fill="#fff" opacity=".9" transform="rotate(-30 ${q[0] - q[2] * .35} ${q[1] - q[2] * .42})"/>`).join('');
        break;
      case 'protection':
        d = L('r', '#FF7B83', '#C21A3A', .6, 1) + white;
        b = `<path d="M20 3.5c4.6 2.4 9.2 3.5 13.6 3.5V18c0 8.8-5.8 14.5-13.6 18-7.8-3.5-13.6-9.2-13.6-18V7c4.4 0 9-1.1 13.6-3.5z" fill="${U('r')}"/>` +
          `<path d="M20 3.5c4.6 2.4 9.2 3.5 13.6 3.5V18c0 8.8-5.8 14.5-13.6 18z" fill="#000" opacity=".08"/>` +
          `<path d="M16 18.5v-2.6a4 4 0 0 1 8 0v2.6" fill="none" stroke="#fff" stroke-width="2.6" stroke-linecap="round"/><rect x="13.5" y="18" width="13" height="10" rx="3" fill="${U('w')}"/><circle cx="20" cy="22.4" r="1.6" fill="#C21A3A"/>` +
          `<path d="M9.5 9c3.5 0 7-1 10.5-2.8" stroke="#fff" stroke-opacity=".7" stroke-width="1.8" stroke-linecap="round" fill="none"/>`;
        break;
      case 'performance':
        d = L('g', '#FFFFFF', '#D9DBF5') + L('a', '#62E6C0', '#FF6A7A', 1, 0);
        b = `<circle cx="20" cy="21" r="16" fill="${U('g')}"/><circle cx="20" cy="21" r="16" fill="none" stroke="#8F7EFF" stroke-opacity=".35"/>` +
          `<path d="${arcD(20, 21, 10.5, 150, 390)}" fill="none" stroke="${U('a')}" stroke-width="4" stroke-linecap="round"/>` +
          `<path d="M20 21L27.5 13.8" stroke="#E2304E" stroke-width="2.6" stroke-linecap="round"/><circle cx="20" cy="21" r="3" fill="#3F3BC8"/><circle cx="19" cy="20" r="1" fill="#fff"/>` +
          `<path d="${arcD(20, 21, 13.5, 200, 245)}" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round"/>`;
        break;
      case 'applications':
        d = L('p', '#5CCBF6', '#1270C8', .6, 1);
        b = `<rect x="4" y="4" width="32" height="32" rx="9" fill="${U('p')}"/>` +
          [[9, 9, '#FFD36B'], [21, 9, '#7CE3B0'], [9, 21, '#FF9BB5'], [21, 21, '#FFFFFF']].map((q) => `<rect x="${q[0]}" y="${q[1]}" width="10" height="10" rx="3" fill="${q[2]}"/><rect x="${q[0] + 1.5}" y="${q[1] + 1.2}" width="7" height="2.4" rx="1.2" fill="#fff" opacity=".55"/>`).join('') +
          gloss(7, 5.5, 26, 2, 1, .45);
        break;
      case 'clutter':
        d = L('k', '#2FB3A8', '#0B6F6E') + L('f', '#7CF0DF', '#16A59A', .4, 1) + white;
        b = `<path d="M4 11a3 3 0 0 1 3-3h8l3 3h15a3 3 0 0 1 3 3v17a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3z" fill="${U('k')}"/>` +
          `<rect x="10" y="7" width="20" height="16" rx="2.5" fill="${U('w')}" transform="rotate(-6 20 15)"/><rect x="13" y="11" width="11" height="2" rx="1" fill="#16A59A" opacity=".5" transform="rotate(-6 20 15)"/>` +
          `<path d="M3 17a3 3 0 0 1 3-3h28a3 3 0 0 1 3 3l-1.2 14a3 3 0 0 1-3 2.8H7.2a3 3 0 0 1-3-2.8z" fill="${U('f')}"/>` +
          `<rect x="15" y="20" width="10" height="3" rx="1.5" fill="#fff" opacity=".8"/>` + gloss(6, 15.4, 28, 1.6, .8, .6);
        break;
      case 'lens':
        d = L('o', '#FFD36A', '#EC6E1A', .6, 1) + white;
        b = `<circle cx="17" cy="17" r="13" fill="${U('o')}"/>` +
          `<path d="${sector(17, 17, 6, 13, -90, 40)}" fill="#FF5A3C"/><path d="${sector(17, 17, 6, 13, 40, 150)}" fill="#FFB21F"/><path d="${sector(17, 17, 6, 13, 150, 230)}" fill="#FF7FA6"/>` +
          `<circle cx="17" cy="17" r="6" fill="#fff"/>` +
          `<path d="M29 29l7 7" stroke="#C25A14" stroke-width="5" stroke-linecap="round"/><path d="M29 29l7 7" stroke="#F59A3C" stroke-width="3" stroke-linecap="round"/>` +
          `<circle cx="24" cy="24" r="8.5" fill="#fff" fill-opacity=".35" stroke="${U('w')}" stroke-width="3.4"/><path d="${arcD(24, 24, 5.6, 200, 260)}" stroke="#fff" stroke-width="1.6" fill="none" stroke-linecap="round"/>`;
        break;
      case 'tweaks':
        d = L('t', '#8592AA', '#3B4252', .5, 1) + L('a', '#86A6FF', '#3D63DD', 1, 0);
        b = `<rect x="4" y="5" width="32" height="30" rx="8" fill="${U('t')}"/>` +
          `<rect x="9" y="11" width="16" height="8" rx="4" fill="${U('a')}"/><circle cx="21" cy="15" r="3.1" fill="#fff"/>` +
          `<rect x="9" y="22" width="16" height="8" rx="4" fill="#fff" opacity=".28"/><circle cx="13" cy="26" r="3.1" fill="#fff"/>` +
          `<circle cx="30" cy="15" r="2.4" fill="#fff" opacity=".85"/><circle cx="30" cy="26" r="2.4" fill="#fff" opacity=".5"/>` + gloss(8, 6.4, 24, 1.6, .8, .45);
        break;
      default:
        return `<svg viewBox="0 0 40 40"></svg>`;
    }
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40" width="30" height="30" class="art-mini" aria-hidden="true"><defs>${d}</defs>${b}</svg>`;
  };

  /* ================= PUBLIC ================= */
  S.artModules = ['smart', 'cleanup', 'protection', 'privacy', 'performance', 'applications', 'clutter', 'lens', 'tweaks'];
  S.artNamed = ['shield-ok', 'trash-full', 'trash-empty', 'box', 'helper-lock', 'gift', 'tree', 'empty-search', 'drive', 'photo-stack', 'tray-icon'];
  S.artPalette = PAL;
  if (typeof S.art !== 'function') {
    S.art = function (id, opts) {
      opts = Object.assign({}, opts || {});
      if (opts.holiday == null) opts.holiday = !!(S.state && S.state.holiday);
      const fn = REG[id] || REG[id && String(id).replace(/^art-/, '')] || REG['empty-search'];
      return fn(opts);
    };
  }
})(window.S);
