#!/usr/bin/env node
/*
 * Spruce: render every UI sound to 48 kHz / 16-bit / stereo WAV. No dependencies.
 *
 *   node tools/render-sounds.mjs            render into assets/sounds/
 *   node tools/render-sounds.mjs --check    read assets/sounds/*.wav back and print a table
 *   node tools/render-sounds.mjs --out DIR  render somewhere else
 *
 * The voices are a straight port of the prototype's WebAudio synth (mockup/core.js, S.sfx):
 * the same notes, partials, envelopes, filter sweeps and pans. WebAudio's nodes are
 * re-implemented here: oscillators (sine, band-limited triangle), white noise, RBJ biquads
 * with per-block coefficient sweeps, linear/exponential envelopes, an equal-power panner,
 * a high shelf, a feedback-delay-network reverb (8 lines, Householder matrix, damped),
 * a soft-knee compressor and a look-ahead soft limiter.
 *
 * Levels: each file is set to a loudness target (BS.1770 K-weighted, gated), with its true
 * sample peak held at or under -3 dBFS by the limiter. UI clicks sit lower than the
 * feature sounds, so nothing jumps out. Every file starts and ends on a short fade.
 * Random parts use a seeded generator, so a re-render gives the same bytes.
 * All sounds are original (see assets/README.md).
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const SR = 48000;
const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const outIdx = args.indexOf('--out');
const OUT = outIdx >= 0 ? path.resolve(args[outIdx + 1]) : path.join(ROOT, 'assets', 'sounds');

const PEAK_CEIL_DB = -3.0;
const dbToLin = (db) => Math.pow(10, db / 20);
const linToDb = (x) => (x > 0 ? 20 * Math.log10(x) : -Infinity);
const N = (n) => 440 * Math.pow(2, (n - 69) / 12);

/* ------------------------------------------------------------------ seeded random */
function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
function seedOf(s) {
  let h = 2166136261 >>> 0;
  for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

/* ------------------------------------------------------------------ biquad (RBJ cookbook, WebAudio semantics) */
// WebAudio: lowpass/highpass Q is in dB; bandpass Q is linear.
function biquadCoefs(type, f, q, gainDb) {
  f = Math.min(Math.max(f, 10), SR / 2 - 100);
  const w = (2 * Math.PI * f) / SR, cw = Math.cos(w), sw = Math.sin(w);
  let b0, b1, b2, a0, a1, a2;
  if (type === 'lowpass' || type === 'highpass') {
    const Q = Math.pow(10, q / 20), al = sw / (2 * Q);
    if (type === 'lowpass') { b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = b0; }
    else { b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = b0; }
    a0 = 1 + al; a1 = -2 * cw; a2 = 1 - al;
  } else if (type === 'bandpass') {
    const al = sw / (2 * q);
    b0 = al; b1 = 0; b2 = -al; a0 = 1 + al; a1 = -2 * cw; a2 = 1 - al;
  } else if (type === 'highshelf') {
    const A = Math.pow(10, gainDb / 40), al = (sw / 2) * Math.sqrt(2), sA = 2 * Math.sqrt(A) * al; // S = 1
    b0 = A * ((A + 1) + (A - 1) * cw + sA);
    b1 = -2 * A * ((A - 1) + (A + 1) * cw);
    b2 = A * ((A + 1) + (A - 1) * cw - sA);
    a0 = (A + 1) - (A - 1) * cw + sA;
    a1 = 2 * ((A - 1) - (A + 1) * cw);
    a2 = (A + 1) - (A - 1) * cw - sA;
  } else throw new Error('biquad type ' + type);
  return [b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0];
}
class Biquad {
  constructor(type, f, q = 1, gainDb = 0) { this.type = type; this.q = q; this.g = gainDb; this.set(f); this.x1 = this.x2 = this.y1 = this.y2 = 0; }
  set(f) { [this.b0, this.b1, this.b2, this.a1, this.a2] = biquadCoefs(this.type, f, this.q, this.g); }
  run(x) {
    const y = this.b0 * x + this.b1 * this.x1 + this.b2 * this.x2 - this.a1 * this.y1 - this.a2 * this.y2;
    this.x2 = this.x1; this.x1 = x; this.y2 = this.y1; this.y1 = y;
    return y;
  }
}

/* ------------------------------------------------------------------ the mix: dry stereo + mono reverb send */
class Mix {
  constructor(seconds, seed) {
    this.len = Math.ceil(seconds * SR);
    this.L = new Float64Array(this.len);
    this.R = new Float64Array(this.len);
    this.S = new Float64Array(this.len); // reverb send (mono)
    this.rand = mulberry32(seed);
  }
  rnd(a, b) { return a + this.rand() * (b - a); }
}

// gain envelope as WebAudio: 0 at t, linear to peak at t+a, exponential to 1e-4 at t+a+dec, then hold.
function envAt(tt, a, peak, dec) {
  if (tt < 0) return 0;
  if (tt < a) return peak * (tt / a);
  const k = Math.min((tt - a) / dec, 1);
  return peak * Math.pow(1e-4 / peak, k);
}
// equal-power StereoPanner gains for a mono source
function panGains(p) {
  if (p == null || p === 0) return [1, 1]; // the prototype skips the panner at pan 0 (mono fans out to both sides)
  const x = (Math.max(-1, Math.min(1, p)) + 1) / 2;
  return [Math.cos(x * Math.PI / 2), Math.sin(x * Math.PI / 2)];
}
// 3 ms fade at a voice's hard stop so the stop itself never clicks
const stopFade = (i, n) => Math.min(1, (n - i) / (0.003 * SR));

function writeVoice(m, t, n, sampleFn, panFn, send) {
  const i0 = Math.round(t * SR);
  for (let i = 0; i < n; i++) {
    const j = i0 + i;
    if (j < 0) continue;
    if (j >= m.len) break;
    const v = sampleFn(i) * stopFade(i, n);
    const [gl, gr] = panFn(i);
    const l = v * gl, r = v * gr;
    m.L[j] += l; m.R[j] += r;
    if (send) m.S[j] += (l + r) * 0.5 * send;
  }
}

/* tone(f, t, dur, peak, {type, to, glide, detune, lp, lpTo, attack, pan, send}) */
function tone(m, f, t, dur, peak, o = {}) {
  const attack = o.attack || 0.004;
  const send = o.send == null ? 0.22 : o.send;
  const n = Math.round((attack + dur + 0.05) * SR);
  const f1 = o.to || f, glide = o.glide || dur;
  const det = o.detune ? Math.pow(2, o.detune / 1200) : 1;
  const tri = o.type === 'triangle';
  const lp = o.lp ? new Biquad('lowpass', o.lp, 1) : null;
  const lpTo = o.lpTo || o.lp;
  let ph = 0;
  const pg = panGains(o.pan || 0);
  writeVoice(m, t, n, (i) => {
    const tt = i / SR;
    const fr = (o.to ? f * Math.pow(f1 / f, Math.min(tt / glide, 1)) : f) * det;
    ph += fr / SR; ph -= Math.floor(ph);
    let x;
    if (tri) {
      // band-limited triangle: odd harmonics with 1/k^2, alternating sign, below 20 kHz
      x = 0;
      const kmax = Math.min(Math.floor(20000 / fr), 61);
      for (let k = 1; k <= kmax; k += 2) x += (((k - 1) / 2) % 2 ? -1 : 1) * Math.sin(2 * Math.PI * k * ph) / (k * k);
      x *= 8 / (Math.PI * Math.PI);
    } else x = Math.sin(2 * Math.PI * ph);
    if (lp) {
      if ((i & 15) === 0) lp.set(o.lp * Math.pow(lpTo / o.lp, Math.min(tt / dur, 1)));
      x = lp.run(x);
    }
    return x * envAt(tt, attack, peak, dur);
  }, () => pg, send);
}

/* noise(t, dur, peak, f0, f1, {type, q, pan, panTo, attackFrac, send}) */
function noise(m, t, dur, peak, f0, f1, o = {}) {
  const type = o.type || 'bandpass';
  const send = o.send == null ? 0.15 : o.send;
  const af = o.attackFrac == null ? 0.35 : o.attackFrac;
  const bf = new Biquad(type, f0, o.q || 1);
  const n = Math.round((dur + 0.05) * SR);
  const p0 = o.pan || 0.0001, p1 = o.panTo == null ? p0 : o.panTo;
  writeVoice(m, t, n, (i) => {
    const tt = i / SR;
    if ((i & 15) === 0) bf.set(f0 * Math.pow(f1 / f0, Math.min(tt / dur, 1)));
    return bf.run(m.rand() * 2 - 1) * envAt(tt, dur * af, peak, dur * (1 - af));
  }, (i) => panGains(p0 + (p1 - p0) * Math.min(i / SR / dur, 1)), send);
}

/* ------------------------------------------------------------------ instruments (same partials as the prototype) */
const bell = (m, f, t, peak, dur, pan) =>
  [[1, 1, 1], [2.0, 0.42, 0.6], [2.76, 0.3, 0.45], [5.4, 0.1, 0.22], [8.93, 0.04, 0.12]]
    .forEach(([k, a, d]) => tone(m, f * k, t, dur * d, peak * a, { pan, send: 0.35 }));
const marimba = (m, f, t, peak, pan) => {
  tone(m, f, t, 0.55, peak, { pan, send: 0.25 });
  tone(m, f * 4, t, 0.07, peak * 0.28, { pan, send: 0.1 });
  tone(m, f * 10, t, 0.012, peak * 0.12, { pan, send: 0 });
};
const celesta = (m, f, t, peak, pan) => {
  tone(m, f, t, 1.3, peak, { pan, send: 0.4 });
  tone(m, f * 2, t, 0.45, peak * 0.32, { pan, send: 0.3 });
  tone(m, f * 3.01, t, 0.2, peak * 0.12, { pan, send: 0.2 });
  tone(m, f * 8, t, 0.015, peak * 0.1, { type: 'triangle', pan, send: 0 });
};
const glock = (m, f, t, peak, pan) =>
  [[1, 1, 1.6], [2.76, 0.35, 0.5], [5.4, 0.14, 0.22]].forEach(([k, a, d]) => tone(m, f * k, t, d, peak * a, { pan, send: 0.45 }));
const pluck = (m, f, t, peak, pan) => tone(m, f, t, 0.38, peak, { type: 'triangle', lp: 2800, lpTo: 380, pan, send: 0.2 });
const thump = (m, t, peak) => tone(m, 150, t, 0.26, peak, { to: 46, glide: 0.2, send: 0.05 });
function sleigh(m, t, len, peak) {
  const shakes = Math.max(3, Math.round(len / 0.07));
  for (let i = 0; i < shakes; i++) {
    const tt = t + (i / shakes) * len + m.rnd(-0.008, 0.008), acc = (i % 3 === 0 ? 1 : 0.65) * peak;
    [2870, 4110, 5340, 7620].forEach((f) =>
      tone(m, f * m.rnd(0.97, 1.03), tt, m.rnd(0.06, 0.13), acc * m.rnd(0.5, 1), { pan: m.rnd(-0.3, 0.3), send: 0.3 }));
    noise(m, tt, 0.05, acc * 0.55, 7500, 9500, { type: 'highpass', q: 0.7, attackFrac: 0.1, send: 0.2 });
  }
}

/* ------------------------------------------------------------------ events
 * len: seconds of voice time (the reverb tail is added after).  lufs: loudness target.
 * Targets: feature sounds around -20 LUFS (DESIGN.md §6 says "below -18"), UI clicks lower.
 */
const T0 = 0.004; // a few ms of headroom so the first attack is not cut
const EVENTS = {
  tock: { len: 0.1, lufs: -26, fn: (m, t) => {
    tone(m, N(88), t, 0.05, 0.085, { type: 'sine', send: 0.12 });
    tone(m, N(76), t, 0.035, 0.03, { type: 'triangle', send: 0 });
    noise(m, t, 0.03, 0.035, 2600, 1800, { q: 3, attackFrac: 0.1, send: 0.05 });
  } },
  tick: { len: 0.08, lufs: -32, fn: (m, t) => tone(m, 2300, t, 0.022, 0.02, { send: 0.08 }) },
  select: { len: 0.12, lufs: -27, fn: (m, t) => {
    tone(m, 900, t, 0.07, 0.05, { to: 1400, glide: 0.04, send: 0.12 });
    tone(m, N(91), t + 0.01, 0.03, 0.018, { send: 0.05 });
  } },
  'toggle-on': { len: 0.18, lufs: -26, fn: (m, t) => {
    tone(m, N(81), t, 0.05, 0.05, { send: 0.1 });
    tone(m, N(88), t + 0.045, 0.07, 0.06, { send: 0.15 });
  } },
  'toggle-off': { len: 0.18, lufs: -27, fn: (m, t) => {
    tone(m, N(86), t, 0.05, 0.05, { send: 0.1 });
    tone(m, N(79), t + 0.045, 0.07, 0.045, { send: 0.12 });
  } },
  open: { len: 0.62, lufs: -26, fn: (m, t) => {
    noise(m, t, 0.22, 0.045, 700, 2600, { q: 0.8, attackFrac: 0.6, send: 0.2 });
    tone(m, N(84), t + 0.06, 0.5, 0.028, { send: 0.5 });
  } },
  close: { len: 0.25, lufs: -27, fn: (m, t) => noise(m, t, 0.18, 0.035, 2400, 700, { q: 0.8, attackFrac: 0.2, send: 0.15 }) },
  poof: { len: 0.16, lufs: -28, fn: (m, t) => {
    noise(m, t, 0.12, 0.06, 1700, 500, { type: 'lowpass', q: 0.8, attackFrac: 0.15, send: 0.2 });
    noise(m, t, 0.08, 0.015, 6000, 8000, { type: 'highpass', attackFrac: 0.1, send: 0.1 });
  } },
  scan: { len: 0.7, lufs: -21, fn: (m, t, hol) => {
    noise(m, t, 0.62, 0.15, 400, 3000, { q: 0.9, attackFrac: 0.55, send: 0.3 });
    noise(m, t + 0.1, 0.5, 0.03, 4000, 9000, { type: 'highpass', q: 0.5, attackFrac: 0.6, send: 0.4 });
    thump(m, t, 0.24);
    tone(m, N(64), t + 0.02, 0.5, 0.025, { send: 0.5 });
    tone(m, N(71), t + 0.08, 0.5, 0.02, { send: 0.5 });
    if (hol) sleigh(m, t + 0.06, 0.42, 0.045);
  } },
  found: { len: 1.6, lufs: -21, fn: (m, t, hol) => {
    if (hol) {
      glock(m, N(76), t, 0.12); celesta(m, N(76), t, 0.1);
      glock(m, N(83), t + 0.18, 0.12); celesta(m, N(83), t + 0.18, 0.11);
    } else {
      bell(m, N(76), t, 0.09, 1.1, -0.15); marimba(m, N(76), t, 0.1, -0.15);
      bell(m, N(83), t + 0.18, 0.09, 1.3, 0.15); marimba(m, N(83), t + 0.18, 0.1, 0.15);
    }
  } },
  sweep: { len: 0.6, lufs: -22, fn: (m, t, hol) => {
    noise(m, t, 0.5, 0.12, 900, 5200, { q: 0.7, pan: -0.85, panTo: 0.85, attackFrac: 0.4, send: 0.25 });
    noise(m, t + 0.03, 0.48, 0.05, 2500, 8000, { type: 'highpass', q: 0.6, pan: -0.7, panTo: 0.9, attackFrac: 0.5, send: 0.25 });
    if (hol) sleigh(m, t + 0.32, 0.2, 0.025);
  } },
  done: { len: 2.0, lufs: -20, fn: (m, t, hol) => {
    if (hol) {
      // Original 4-bar jingle in 3/4 (written for Spruce, not a carol): celesta lead,
      // pizzicato bass, sleigh bells on the beats, a shimmer under the last chord.
      const b = 0.27;
      const mel = [[67, 0], [76, 1], [74, 2], [72, 2.5], [69, 3], [77, 4], [76, 5], [74, 5.5], [71, 6], [74, 6.5], [79, 7], [77, 8], [74, 8.5], [76, 9], [79, 9.5], [84, 10]];
      mel.forEach(([n, d], i) => celesta(m, N(n), t + d * b, i === mel.length - 1 ? 0.13 : 0.1, i % 2 ? 0.12 : -0.12));
      [[64, 10], [67, 10]].forEach(([n, d]) => celesta(m, N(n), t + d * b, 0.05));
      [[48, 0], [55, 1.5], [53, 3], [57, 4.5], [55, 6], [50, 7.5], [48, 9], [43, 10], [36, 10.02]].forEach(([n, d]) => pluck(m, N(n), t + d * b, 0.12));
      [0, 1.5, 3, 4.5, 6, 7.5, 9].forEach((d) => sleigh(m, t + d * b, 0.16, 0.022));
      sleigh(m, t + 10 * b, 0.5, 0.03);
      noise(m, t + 10 * b, 1.6, 0.02, 6000, 9500, { type: 'highpass', q: 0.5, attackFrac: 0.2, send: 0.6 });
    } else {
      [72, 76, 79, 84].forEach((n, i) => bell(m, N(n), t + i * 0.11, 0.085, 1.6, -0.3 + i * 0.2));
      [72, 76, 79, 84].forEach((n, i) => marimba(m, N(n), t + i * 0.11, 0.05, -0.3 + i * 0.2));
      tone(m, N(60), t + 0.33, 1.2, 0.03, { type: 'triangle', attack: 0.08, send: 0.5 });
      noise(m, t + 0.4, 1.1, 0.022, 6000, 9500, { type: 'highpass', q: 0.5, attackFrac: 0.25, send: 0.6 });
    }
  } },
  error: { len: 0.55, lufs: -22, fn: (m, t) => {
    tone(m, N(55), t, 0.22, 0.09, { type: 'triangle', lp: 900, send: 0.2 });
    tone(m, N(50), t + 0.17, 0.3, 0.09, { type: 'triangle', lp: 800, send: 0.25 });
  } },
};
const HOLIDAY = { 'scan-holiday': ['scan', 0.7], 'found-holiday': ['found', 1.6], 'sweep-holiday': ['sweep', 0.7], 'done-holiday': ['done', 4.4] };
// longest tail allowed after the voices end (reverb); trimmed earlier once it is inaudible
const MAX_TAIL = { tock: 0.35, tick: 0.25, select: 0.35, 'toggle-on': 0.4, 'toggle-off': 0.4, close: 0.45, poof: 0.35, open: 0.9 };

/* ------------------------------------------------------------------ FDN reverb (8 lines, Householder feedback, damped) */
function reverb(send, len, seed, rt60 = 2.0, damp = 4200) {
  const D = [1031, 1327, 1523, 1801, 2063, 2347, 2617, 2903].map((d) => Math.round(d * SR / 44100));
  const pre = Math.round(0.014 * SR); // the prototype's 14 ms pre-delay
  const K = D.length;
  const bufs = D.map((d) => new Float64Array(d)), idx = new Int32Array(K);
  const g = D.map((d) => Math.pow(10, (-3 * d) / (rt60 * SR))); // per-line gain for the RT60
  const lpA = Math.exp((-2 * Math.PI * damp) / SR), lp = new Float64Array(K);
  const hp = new Biquad('highpass', 280, 0); // the prototype high-passes the send at 280 Hz
  const rand = mulberry32(seed);
  const inSign = D.map(() => (rand() < 0.5 ? -1 : 1));
  const outL = [1, -1, 1, -1, 1, 1, -1, -1], outR = [1, 1, -1, -1, -1, 1, 1, -1];
  const L = new Float64Array(len), R = new Float64Array(len), y = new Float64Array(K);
  for (let n = 0; n < len; n++) {
    const x = hp.run(n >= pre ? send[n - pre] : 0);
    let sum = 0;
    for (let k = 0; k < K; k++) {
      let v = bufs[k][idx[k]];
      lp[k] = (1 - lpA) * v + lpA * lp[k]; // one-pole damping: darker as it decays
      v = lp[k] * g[k];
      y[k] = v; sum += v;
    }
    const h = (2 / K) * sum;
    let l = 0, r = 0;
    for (let k = 0; k < K; k++) {
      l += outL[k] * y[k]; r += outR[k] * y[k];
      bufs[k][idx[k]] = y[k] - h + inSign[k] * x;
      if (++idx[k] >= D[k]) idx[k] = 0;
    }
    L[n] = l; R[n] = r;
  }
  return [L, R];
}
// Calibrate: the prototype's convolver impulse has an energy gain of about 0.445 (normalized
// noise IR, 2.6 s), then a 0.3 wet gain. Scale the FDN to the same energy.
let REV_SCALE = null;
function revScale() {
  if (REV_SCALE != null) return REV_SCALE;
  const len = Math.round(3 * SR), imp = new Float64Array(len);
  imp[0] = 1;
  const [L, R] = reverb(imp, len, 1);
  let e = 0;
  for (let i = 0; i < len; i++) e += (L[i] * L[i] + R[i] * R[i]) / 2;
  // the impulse passed the 280 Hz high-pass; white-noise energy through it is ~0.99 of flat
  REV_SCALE = 0.445 / Math.sqrt(e);
  return REV_SCALE;
}

/* ------------------------------------------------------------------ dynamics */
function compress(L, R, thrDb = -24, kneeDb = 18, ratio = 3.2, atk = 0.003, rel = 0.25) {
  const aA = Math.exp(-1 / (atk * SR)), aR = Math.exp(-1 / (rel * SR));
  let env = 0;
  for (let i = 0; i < L.length; i++) {
    const x = Math.max(Math.abs(L[i]), Math.abs(R[i]));
    env = x > env ? aA * env + (1 - aA) * x : aR * env + (1 - aR) * x;
    const lv = linToDb(env + 1e-12);
    let over = lv - thrDb, red = 0;
    if (over > kneeDb / 2) red = over - over / ratio;
    else if (over > -kneeDb / 2) { const z = over + kneeDb / 2; red = (1 - 1 / ratio) * z * z / (2 * kneeDb); }
    const gn = dbToLin(-red);
    L[i] *= gn; R[i] *= gn;
  }
}
// look-ahead limiter: gain follows the peak 2 ms early, recovers over 60 ms, then a gentle
// tanh knee above 90% of the ceiling so nothing ever crosses it.
function limit(L, R, ceil) {
  const n = L.length, look = Math.round(0.002 * SR), aR = Math.exp(-1 / (0.06 * SR));
  const need = new Float64Array(n);
  for (let i = 0; i < n; i++) {
    const p = Math.max(Math.abs(L[i]), Math.abs(R[i]));
    need[i] = p > ceil ? ceil / p : 1;
  }
  // running minimum over the look-ahead window, then smooth
  const gmin = new Float64Array(n);
  for (let i = 0; i < n; i++) { let m = 1; for (let j = i; j < Math.min(n, i + look); j++) if (need[j] < m) m = need[j]; gmin[i] = m; }
  let g = 1;
  const aA = Math.exp(-1 / (look * 0.5));
  for (let i = 0; i < n; i++) {
    g = gmin[i] < g ? aA * g + (1 - aA) * gmin[i] : aR * g + (1 - aR) * gmin[i];
    const k = 0.9 * ceil;
    const soft = (x) => { const a = Math.abs(x); if (a <= k) return x; return Math.sign(x) * (k + (ceil - k) * Math.tanh((a - k) / (ceil - k))); };
    L[i] = soft(L[i] * g); R[i] = soft(R[i] * g);
  }
}

/* ------------------------------------------------------------------ loudness (ITU-R BS.1770-4, 48 kHz K-weighting) */
function lufs(L, R) {
  const kw = (x) => {
    const s1 = { b: [1.53512485958697, -2.69169618940638, 1.19839281085285], a: [-1.69065929318241, 0.73248077421585] };
    const s2 = { b: [1, -2, 1], a: [-1.99004745483398, 0.99007225036621] };
    const y = new Float64Array(x.length);
    for (const s of [s1, s2]) {
      let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
      const src = s === s1 ? x : y.slice();
      for (let i = 0; i < x.length; i++) {
        const v = s.b[0] * src[i] + s.b[1] * x1 + s.b[2] * x2 - s.a[0] * y1 - s.a[1] * y2;
        x2 = x1; x1 = src[i]; y2 = y1; y1 = v; y[i] = v;
      }
    }
    return y;
  };
  const kL = kw(L), kR = kw(R), n = L.length;
  const blk = Math.min(Math.round(0.4 * SR), n), hop = Math.max(1, Math.round(blk / 4));
  const ms = [];
  for (let s = 0; s + blk <= n; s += hop) {
    let a = 0;
    for (let i = s; i < s + blk; i++) a += kL[i] * kL[i] + kR[i] * kR[i];
    ms.push(a / blk);
  }
  const L_ = (z) => -0.691 + 10 * Math.log10(z);
  let g = ms.filter((z) => L_(z) > -70);
  if (!g.length) return -Infinity;
  const rel = L_(g.reduce((a, b) => a + b, 0) / g.length) - 10;
  g = g.filter((z) => L_(z) > rel);
  return L_(g.reduce((a, b) => a + b, 0) / g.length);
}

/* ------------------------------------------------------------------ render one event */
function render(name, base, hol, tailMax) {
  const ev = EVENTS[base];
  const voiceLen = hol ? HOLIDAY[name][1] : ev.len;
  const tail = tailMax != null ? tailMax : 1.6;
  const m = new Mix(T0 + voiceLen + tail, seedOf(name));
  ev.fn(m, T0, hol);
  // master: dry -> high shelf -4 dB @ 8.5 kHz; send -> FDN (280 Hz HP inside) x 0.3 wet
  const shL = new Biquad('highshelf', 8500, 1, -4), shR = new Biquad('highshelf', 8500, 1, -4);
  const [rL, rR] = reverb(m.S, m.len, seedOf(name + '/rev'));
  const sc = revScale() * 0.3;
  for (let i = 0; i < m.len; i++) {
    m.L[i] = shL.run(m.L[i]) + rL[i] * sc;
    m.R[i] = shR.run(m.R[i]) + rR[i] * sc;
  }
  compress(m.L, m.R);
  // remove DC (the thump and pluck bass leave a little)
  for (const ch of [m.L, m.R]) { const hp = new Biquad('highpass', 25, -3); for (let i = 0; i < ch.length; i++) ch[i] = hp.run(ch[i]); }

  // trim the tail where it falls below -60 dB under the file's peak
  let pk = 0;
  for (let i = 0; i < m.len; i++) pk = Math.max(pk, Math.abs(m.L[i]), Math.abs(m.R[i]));
  const thr = pk * dbToLin(-60);
  let end = m.len - 1;
  while (end > 0 && Math.abs(m.L[end]) < thr && Math.abs(m.R[end]) < thr) end--;
  const minEnd = Math.round((T0 + voiceLen) * SR);
  end = Math.min(m.len, Math.max(end + Math.round(0.02 * SR), minEnd));
  let L = m.L.subarray(0, end), R = m.R.subarray(0, end);

  // fades: 1 ms in, 15-60 ms out (equal-power-ish cosine)
  const fin = Math.round(0.001 * SR), fout = Math.round(Math.min(0.06, Math.max(0.015, (end / SR) * 0.08)) * SR);
  for (let i = 0; i < fin; i++) { const w = 0.5 - 0.5 * Math.cos((Math.PI * i) / fin); L[i] *= w; R[i] *= w; }
  for (let i = 0; i < fout; i++) { const w = 0.5 - 0.5 * Math.cos((Math.PI * i) / fout); L[end - 1 - i] *= w; R[end - 1 - i] *= w; }

  // level: loudness target, then the limiter holds the ceiling
  const ceil = dbToLin(PEAK_CEIL_DB - 0.1);
  const target = hol ? ev.lufs + 0.5 : ev.lufs; // holiday versions are fuller; a touch more level keeps them even
  for (let pass = 0; pass < 3; pass++) {
    const gain = dbToLin(target - lufs(L, R));
    for (let i = 0; i < end; i++) { L[i] *= gain; R[i] *= gain; }
    limit(L, R, ceil);
  }
  return { L, R };
}

/* ------------------------------------------------------------------ WAV I/O */
function wav16(L, R, seed) {
  const n = L.length, data = Buffer.alloc(n * 4), rand = mulberry32(seed);
  for (let i = 0; i < n; i++) {
    for (let c = 0; c < 2; c++) {
      const x = (c ? R : L)[i];
      // TPDF dither, except in the fade-out's last 2 ms so the file ends on true zero
      const d = i < n - 96 && i > 48 ? (rand() - rand()) : 0;
      const v = Math.max(-32768, Math.min(32767, Math.round(x * 32767 + d)));
      data.writeInt16LE(v, i * 4 + c * 2);
    }
  }
  const h = Buffer.alloc(44);
  h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8);
  h.write('fmt ', 12); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(2, 22);
  h.writeUInt32LE(SR, 24); h.writeUInt32LE(SR * 4, 28); h.writeUInt16LE(4, 32); h.writeUInt16LE(16, 34);
  h.write('data', 36); h.writeUInt32LE(data.length, 40);
  return Buffer.concat([h, data]);
}
function readWav(buf) {
  const err = (m) => { throw new Error(m); };
  if (buf.toString('ascii', 0, 4) !== 'RIFF' || buf.toString('ascii', 8, 12) !== 'WAVE') err('not RIFF/WAVE');
  if (buf.readUInt32LE(4) !== buf.length - 8) err('RIFF size mismatch');
  let p = 12, fmt = null, data = null;
  while (p + 8 <= buf.length) {
    const id = buf.toString('ascii', p, p + 4), sz = buf.readUInt32LE(p + 4);
    if (id === 'fmt ') fmt = { tag: buf.readUInt16LE(p + 8), ch: buf.readUInt16LE(p + 10), sr: buf.readUInt32LE(p + 12), bps: buf.readUInt16LE(p + 22), align: buf.readUInt16LE(p + 20), brate: buf.readUInt32LE(p + 16) };
    if (id === 'data') data = buf.subarray(p + 8, p + 8 + sz);
    p += 8 + sz + (sz & 1);
  }
  if (!fmt || !data) err('missing fmt or data');
  const n = data.length / 4, L = new Float64Array(n), R = new Float64Array(n);
  for (let i = 0; i < n; i++) { L[i] = data.readInt16LE(i * 4) / 32768; R[i] = data.readInt16LE(i * 4 + 2) / 32768; }
  return { fmt, L, R };
}

const ORDER = ['tock', 'tick', 'select', 'toggle-on', 'toggle-off', 'open', 'close', 'poof', 'scan', 'found', 'sweep', 'done', 'error', 'scan-holiday', 'found-holiday', 'sweep-holiday', 'done-holiday'];

function check(dir) {
  const rows = [];
  let bad = 0;
  for (const name of ORDER) {
    const file = path.join(dir, name + '.wav');
    if (!fs.existsSync(file)) { rows.push([name, 'MISSING']); bad++; continue; }
    const { fmt, L, R } = readWav(fs.readFileSync(file));
    let pk = 0, dc = 0;
    for (let i = 0; i < L.length; i++) { pk = Math.max(pk, Math.abs(L[i]), Math.abs(R[i])); dc += L[i] + R[i]; }
    dc /= 2 * L.length;
    const first = Math.max(Math.abs(L[0]), Math.abs(R[0])) * 32768, last = Math.max(Math.abs(L[L.length - 1]), Math.abs(R[R.length - 1])) * 32768;
    const fmtOk = fmt.tag === 1 && fmt.ch === 2 && fmt.sr === 48000 && fmt.bps === 16 && fmt.align === 4 && fmt.brate === 192000;
    const pkDb = linToDb(pk), lu = lufs(L, R);
    const ok = fmtOk && pkDb <= -2.9 && pkDb >= -24 && first <= 1 && last <= 1 && Math.abs(dc) < 1e-3;
    if (!ok) bad++;
    rows.push([name, fmtOk ? 'PCM 48k/16/2' : 'BAD FMT', (L.length / SR * 1000).toFixed(0) + ' ms', pkDb.toFixed(2), lu.toFixed(1), `${first.toFixed(0)}/${last.toFixed(0)}`, dc.toExponential(1), ok ? 'ok' : 'FAIL']);
  }
  const head = ['file', 'format', 'length', 'peak dBFS', 'LUFS', 'edge first/last (LSB)', 'DC', 'result'];
  const w = head.map((h, i) => Math.max(h.length, ...rows.map((r) => String(r[i] ?? '').length)));
  const line = (r) => '| ' + r.map((c, i) => String(c ?? '').padEnd(w[i])).join(' | ') + ' |';
  console.log(line(head));
  console.log('|' + w.map((x) => '-'.repeat(x + 2)).join('|') + '|');
  rows.forEach((r) => console.log(line(r)));
  console.log(bad ? `\n${bad} file(s) failed` : `\nall ${rows.length} files pass`);
  return bad;
}

/* ------------------------------------------------------------------ main */
if (args.includes('--check')) {
  process.exit(check(OUT) ? 1 : 0);
} else {
  fs.mkdirSync(OUT, { recursive: true });
  const t0 = Date.now();
  const manifest = { format: 'PCM 48000 Hz, 16-bit, stereo', generatedBy: 'tools/render-sounds.mjs', sounds: {} };
  for (const name of ORDER) {
    const hol = name in HOLIDAY;
    const base = hol ? HOLIDAY[name][0] : name;
    const { L, R } = render(name, base, hol, MAX_TAIL[name]);
    fs.writeFileSync(path.join(OUT, name + '.wav'), wav16(L, R, seedOf(name + '/dither')));
    let pk = 0;
    for (let i = 0; i < L.length; i++) pk = Math.max(pk, Math.abs(L[i]), Math.abs(R[i]));
    manifest.sounds[name] = {
      file: name + '.wav', holiday: hol, base,
      ms: Math.round((L.length / SR) * 1000),
      peakDbfs: +linToDb(pk).toFixed(2), lufs: +lufs(L, R).toFixed(1),
    };
    console.log(`${name.padEnd(14)} ${(L.length / SR * 1000).toFixed(0).padStart(5)} ms`);
  }
  fs.writeFileSync(path.join(OUT, 'sounds.json'), JSON.stringify(manifest, null, 2) + '\n');
  console.log(`rendered ${ORDER.length} files to ${path.relative(ROOT, OUT) || OUT} in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
}
