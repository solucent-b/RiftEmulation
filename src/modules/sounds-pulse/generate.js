'use strict';
// "Pulse" sound pack generator. Pure synthesis, deterministic (seeded PRNG), no dependencies.
// Key: C major pentatonic (C D E G A), chords are Cmaj9-flavoured. Run: node generate.js [outDir]
const fs = require('fs');
const path = require('path');

const SR = 48000;
const OUT = process.argv[2] || path.join(__dirname, '..', '..', '..', 'sounds', 'pulse');
const TAU = Math.PI * 2;

// ---- note table (C major pentatonic) ----
const N = { C2: 65.41, G2: 98.0, C3: 130.81, D3: 146.83, G3: 196.0, C4: 261.63, D4: 293.66, E4: 329.63, G4: 392.0, A4: 440.0,
  C5: 523.25, D5: 587.33, E5: 659.25, G5: 783.99, A5: 880.0, C6: 1046.5, E6: 1318.5 };

// ---- deterministic noise ----
function rng(seed) { let s = seed >>> 0; return () => { s = (s + 0x6D2B79F5) >>> 0; let t = s; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296 * 2 - 1; }; }

class Buf {
  constructor(sec) { this.n = Math.ceil(sec * SR); this.L = new Float32Array(this.n); this.R = new Float32Array(this.n); }
}
const lerp = (a, b, t) => a + (b - a) * t;
// exponential-ish AD envelope: linear attack, exponential decay
function env(t, a, d) { if (t < 0) return 0; if (t < a) return t / a; return Math.exp(-(t - a) / d); }
function panGains(p) { const a = (p + 1) * Math.PI / 4; return [Math.cos(a), Math.sin(a)]; }

// Soft FM/sine/triangle voice. opts: f, f2 (end freq, exp sweep), dur (render length), a, d (env), amp, pan,
// ratio, idx (FM index), idxDecay, wave 'sine'|'tri', vib, harm (add 2nd harmonic amt)
function voice(b, t0, o) {
  const f1 = o.f, f2 = o.f2 || o.f, dur = o.dur, a = o.a || 0.004, d = o.d || 0.08, amp = o.amp == null ? 1 : o.amp;
  const ratio = o.ratio || 2, idx = o.idx || 0, idxD = o.idxDecay || d * 0.6, harm = o.harm || 0;
  const [gl, gr] = panGains(o.pan || 0);
  const i0 = Math.floor(t0 * SR), n = Math.min(Math.floor(dur * SR), b.n - i0);
  let ph = 0, pm = 0;
  for (let i = 0; i < n; i++) {
    const t = i / SR;
    const k = dur > 0 ? t / dur : 0;
    const f = f2 === f1 ? f1 : f1 * Math.pow(f2 / f1, Math.min(1, t / (o.sweepT || dur)));
    const vf = o.vib ? f * (1 + 0.003 * Math.sin(TAU * 5.5 * t)) : f;
    ph += TAU * vf / SR; pm += TAU * vf * ratio / SR;
    const mod = idx * Math.exp(-t / idxD) * Math.sin(pm);
    let s;
    if (o.wave === 'tri') { const p = ((ph + mod) / TAU) % 1; const q = p < 0 ? p + 1 : p; s = 4 * Math.abs(q - 0.5) - 1; s = s * 0.8 + 0.2 * Math.sin(ph + mod); }
    else s = Math.sin(ph + mod) + harm * Math.sin(2 * (ph + mod));
    const e = env(t, a, d) * (o.hold ? 1 : 1);
    // release taper so every voice ends at zero
    const rel = Math.min(1, (dur - t) / 0.006);
    s *= e * amp * Math.max(0, rel);
    b.L[i0 + i] += s * gl; b.R[i0 + i] += s * gr;
  }
}

// Smooth pad voice (slow attack, detuned pair for analogue warmth)
function pad(b, t0, o) {
  const [gl, gr] = panGains(o.pan || 0);
  const i0 = Math.floor(t0 * SR), n = Math.min(Math.floor(o.dur * SR), b.n - i0);
  let p1 = 0, p2 = 0, p3 = 0;
  for (let i = 0; i < n; i++) {
    const t = i / SR;
    const f = o.f2 ? o.f * Math.pow(o.f2 / o.f, Math.min(1, t / (o.sweepT || o.dur))) : o.f;
    p1 += TAU * f / SR; p2 += TAU * f * 1.0045 / SR; p3 += TAU * f * 2 / SR;
    let s = Math.sin(p1) * 0.5 + Math.sin(p2) * 0.5 + 0.18 * Math.sin(p3 + 0.8 * Math.sin(p1));
    const att = o.a, e = t < att ? Math.pow(t / att, 1.6) : Math.exp(-(t - att) / o.d);
    s *= e * o.amp * Math.min(1, (o.dur - t) / 0.01);
    b.L[i0 + i] += s * gl; b.R[i0 + i] += s * gr;
  }
}

// State-variable filtered noise with swept cutoff. mode 'bp' | 'lp' | 'hp'
function noise(b, t0, o) {
  const rand = rng(o.seed || 1), [gl, gr] = panGains(o.pan || 0);
  const i0 = Math.floor(t0 * SR), n = Math.min(Math.floor(o.dur * SR), b.n - i0);
  let lp = 0, bp = 0, lp2 = 0, bp2 = 0, lpR = 0, bpR = 0;
  const q = 1 / (o.q || 1);
  for (let i = 0; i < n; i++) {
    const t = i / SR, u = t / o.dur;
    const fc = o.fc * Math.pow(o.fc2 / o.fc, u);
    const g = 2 * Math.sin(Math.PI * Math.min(fc, 20000) / SR);
    const x = rand();
    lp += g * bp; const hp = x - lp - q * bp; bp += g * hp;
    const y = o.mode === 'lp' ? lp : o.mode === 'hp' ? hp : bp;
    // independent decorrelated right channel for width
    const x2 = rand();
    lp2 += g * bp2; const hp2 = x2 - lp2 - q * bp2; bp2 += g * hp2;
    const y2 = o.mode === 'lp' ? lp2 : o.mode === 'hp' ? hp2 : bp2;
    const e = o.shape ? o.shape(t, u) : env(t, o.a || 0.002, o.d || 0.05);
    const am = o.amp * e * Math.min(1, (o.dur - t) / 0.006);
    const w = o.width == null ? 0.5 : o.width;
    const m = (y + y2) * 0.5;
    b.L[i0 + i] += lerp(m, y, w) * am * gl * 1.4; b.R[i0 + i] += lerp(m, y2, w) * am * gr * 1.4;
  }
}

// ---- effects ----
function comb(src, delay, fb, damp) { const out = new Float32Array(src.length), buf = new Float32Array(delay); let idx = 0, lp = 0;
  for (let i = 0; i < src.length; i++) { const y = buf[idx]; lp = y * (1 - damp) + lp * damp; buf[idx] = src[i] + lp * fb; idx = (idx + 1) % delay; out[i] = y; } return out; }
function allpass(src, delay, g) { const out = new Float32Array(src.length), buf = new Float32Array(delay); let idx = 0;
  for (let i = 0; i < src.length; i++) { const z = buf[idx]; const v = src[i] + z * g; out[i] = z - v * g; buf[idx] = v; idx = (idx + 1) % delay; } return out; }
// small Schroeder reverb, different tunings per channel for decorrelation
function reverb(b, wet, fb, damp) {
  if (!wet) return;
  const tun = [[1117, 1277, 1399, 1559], [1151, 1319, 1451, 1601]];
  [b.L, b.R].forEach((ch, c) => {
    let acc = new Float32Array(b.n);
    for (const d of tun[c]) { const o = comb(ch, Math.round(d * SR / 44100), fb, damp); for (let i = 0; i < b.n; i++) acc[i] += o[i] * 0.25; }
    acc = allpass(acc, Math.round((c ? 233 : 225) * SR / 44100), 0.5);
    acc = allpass(acc, Math.round((c ? 183 : 176) * SR / 44100), 0.5);
    for (let i = 0; i < b.n; i++) ch[i] += acc[i] * wet;
  });
}
// ping-pong delay (adds width, not in dry path)
function pingpong(b, time, fb, mix) {
  if (!mix) return; const d = Math.round(time * SR); const L = b.L.slice(), R = b.R.slice();
  for (let i = d; i < b.n; i++) { const l = L[i - d], r = R[i - d]; L[i] += r * fb; R[i] += l * fb; }
  // feed-back accumulates through the arrays above, then mix in
  for (let i = 0; i < b.n; i++) { b.L[i] += (L[i] - b.L[i]) * mix; b.R[i] += (R[i] - b.R[i]) * mix; }
}
function saturate(b, drive) { const k = Math.tanh(drive); for (const ch of [b.L, b.R]) for (let i = 0; i < b.n; i++) ch[i] = Math.tanh(ch[i] * drive) / k; }
function dcBlock(b) { for (const ch of [b.L, b.R]) { let x1 = 0, y1 = 0; for (let i = 0; i < b.n; i++) { const x = ch[i]; const y = x - x1 + 0.9995 * y1; x1 = x; y1 = y; ch[i] = y; } } }
function lowpassMaster(b, fc) { const a = 1 - Math.exp(-TAU * fc / SR); for (const ch of [b.L, b.R]) { let y = 0; for (let i = 0; i < b.n; i++) { y += a * (ch[i] - y); ch[i] = y; } } }

// Finalise: trim to length, saturate, DC block, normalise to target peak, look-ahead-free hard ceiling, fade-out, 16-bit
function master(b, len, peakDb, o = {}) {
  o = Object.assign({ sat: 1.3, lp: 11000 }, o);
  dcBlock(b); saturate(b, o.sat); lowpassMaster(b, o.lp); dcBlock(b);
  const n = Math.round(len * SR);
  const fade = Math.round((o.fade || 0.008) * SR);
  const ramp = Math.round(0.0008 * SR); // 0.8 ms anti-click onset
  let pk = 0;
  for (let i = 0; i < n; i++) { pk = Math.max(pk, Math.abs(b.L[i]), Math.abs(b.R[i])); }
  const g = Math.pow(10, peakDb / 20) / (pk || 1);
  const out = Buffer.alloc(n * 4);
  for (let i = 0; i < n; i++) {
    let w = 1; if (i < ramp) w = i / ramp; if (i >= n - fade) { const x = (n - 1 - i) / fade; w *= 0.5 - 0.5 * Math.cos(Math.PI * x); }
    const l = Math.max(-1, Math.min(1, b.L[i] * g * w)), r = Math.max(-1, Math.min(1, b.R[i] * g * w));
    out.writeInt16LE(Math.round(l * 32767), i * 4); out.writeInt16LE(Math.round(r * 32767), i * 4 + 2);
  }
  return out;
}
function wav(data) {
  const h = Buffer.alloc(44); h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVEfmt ', 8); h.writeUInt32LE(16, 16);
  h.writeUInt16LE(1, 20); h.writeUInt16LE(2, 22); h.writeUInt32LE(SR, 24); h.writeUInt32LE(SR * 4, 28); h.writeUInt16LE(4, 32); h.writeUInt16LE(16, 34);
  h.write('data', 36); h.writeUInt32LE(data.length, 40); return Buffer.concat([h, data]);
}

// ---- the sounds. Each returns {len, peak, build(b), fx} ----
const S = {};
const pluck = (b, t, f, o = {}) => voice(b, t, Object.assign({ f, dur: 0.5, a: 0.003, d: 0.09, ratio: 2, idx: 0.8, idxDecay: 0.04, amp: 0.8 }, o));

S.move = { len: 0.07, peak: -14, rev: 0, build(b) {
  pluck(b, 0, N.E5, { dur: 0.07, d: 0.025, idx: 0.5, idxDecay: 0.015, f2: N.E5 * 0.985, sweepT: 0.06 });
  voice(b, 0, { f: N.E5 / 2, dur: 0.07, d: 0.02, amp: 0.3 }); } };

S.move_edge = { len: 0.15, peak: -10, rev: 0.05, build(b) {
  voice(b, 0, { f: 120, f2: N.C2, sweepT: 0.1, dur: 0.15, a: 0.002, d: 0.05, amp: 1, harm: 0.15 });
  voice(b, 0, { f: N.G2 * 2, f2: N.G2, sweepT: 0.05, dur: 0.1, d: 0.02, amp: 0.25, idx: 0.5, idxDecay: 0.02 });
  noise(b, 0, { dur: 0.03, mode: 'lp', fc: 900, fc2: 300, q: 0.7, amp: 0.25, d: 0.01, seed: 3 }); } };

S.select = { len: 0.24, peak: -8, rev: 0.14, delay: 0.1, build(b) {
  pluck(b, 0, N.E5, { dur: 0.14, d: 0.05, pan: -0.1 });
  pluck(b, 0.075, N.A5, { dur: 0.17, d: 0.07, pan: 0.1, amp: 1, idx: 1.0 });
  voice(b, 0.075, { f: N.A5 * 2, dur: 0.08, d: 0.02, amp: 0.12, a: 0.001 }); } };

S.back = { len: 0.17, peak: -9, rev: 0.12, delay: 0.1, build(b) {
  pluck(b, 0, N.A5, { dur: 0.1, d: 0.04, amp: 0.8, idx: 0.5 });
  pluck(b, 0.06, N.E5, { dur: 0.11, d: 0.05, amp: 0.9, idx: 0.4, f2: N.E5 * 0.97, sweepT: 0.1 }); } };

function gesture(b, up) {
  const a = up ? N.C5 : N.G5, c = up ? N.G5 : N.C5;
  voice(b, 0, { f: a, f2: c, sweepT: 0.16, dur: 0.22, a: 0.004, d: 0.1, amp: 0.7, idx: 0.5, idxDecay: 0.08, wave: 'tri' });
  voice(b, up ? 0.1 : 0.0, { f: up ? N.G5 : N.G5, dur: 0.14, d: 0.05, amp: up ? 0.5 : 0.0, a: 0.003, idx: 0.6 });
  voice(b, up ? 0 : 0.1, { f: N.C5, dur: 0.14, d: 0.06, amp: up ? 0 : 0.5, a: 0.003, idx: 0.5 });
  noise(b, 0, { dur: 0.2, mode: 'bp', q: 1.2, fc: up ? 500 : 3000, fc2: up ? 3000 : 500, amp: 0.1, seed: up ? 11 : 12,
    shape: (t, u) => Math.sin(Math.PI * Math.min(1, u)) ** 1.5 });
}
S.menu_open = { len: 0.26, peak: -9, rev: 0.15, delay: 0.1, build: b => gesture(b, true) };
S.menu_close = { len: 0.26, peak: -9.5, rev: 0.15, delay: 0.1, build: b => gesture(b, false) };

S.toggle = { len: 0.07, peak: -14, rev: 0, build(b) {
  voice(b, 0, { f: N.C6, f2: N.G5, sweepT: 0.012, dur: 0.07, a: 0.001, d: 0.012, amp: 0.8, idx: 0.7, idxDecay: 0.01 });
  voice(b, 0, { f: N.C4, dur: 0.04, a: 0.001, d: 0.012, amp: 0.4 });
  noise(b, 0, { dur: 0.012, mode: 'hp', fc: 4000, fc2: 4000, q: 0.5, amp: 0.15, a: 0.0005, d: 0.003, seed: 5 }); } };

S.theme_change = { len: 0.65, peak: -7, rev: 0.25, delay: 0.18, build(b) {
  const bell = (t, u) => Math.sin(Math.PI * Math.min(1, u)) ** 1.3;
  voice(b, 0, { f: N.E5, dur: 0.05, a: 0.0008, d: 0.015, amp: 0.3 });
  noise(b, 0, { dur: 0.6, mode: 'bp', q: 3, fc: 250, fc2: 3500, amp: 0.45, seed: 21, shape: bell, width: 0.8 });
  [N.C4, N.G4, N.E5].forEach((f, i) => pad(b, 0.0, { f, f2: f * 1.5 > f ? f * (i === 0 ? 2 : 1) : f, sweepT: 0.4, dur: 0.6, a: 0.25, d: 0.15, amp: 0.3, pan: (i - 1) * 0.5 }));
  pluck(b, 0.4, N.G5, { dur: 0.22, d: 0.08, amp: 0.5 }); } };

S.error = { len: 0.34, peak: -8, rev: 0.06, build(b) {
  voice(b, 0, { f: N.G3, f2: N.G3 * 0.96, sweepT: 0.15, dur: 0.14, a: 0.004, d: 0.06, amp: 1, wave: 'tri', harm: 0.1 });
  voice(b, 0.15, { f: N.D3, f2: N.D3 * 0.95, sweepT: 0.17, dur: 0.19, a: 0.004, d: 0.08, amp: 1, wave: 'tri', harm: 0.1 });
  voice(b, 0, { f: N.G3 / 2, dur: 0.1, d: 0.04, amp: 0.4 }); voice(b, 0.15, { f: N.D3 / 2, dur: 0.12, d: 0.05, amp: 0.4 }); } };

S.refresh = { len: 0.5, peak: -8, rev: 0.2, delay: 0.14, build(b) {
  [N.C5, N.E5, N.G5, N.A5, N.C6].forEach((f, i) => pluck(b, i * 0.065, f, { dur: 0.3, d: 0.06 + i * 0.01, amp: 0.55 + i * 0.1, pan: (i - 2) * 0.12, idx: 0.7 })); } };

S.controller_on = { len: 0.42, peak: -8, rev: 0.2, delay: 0.14, build(b) {
  pluck(b, 0, N.C5, { dur: 0.25, d: 0.08, amp: 0.8 }); pluck(b, 0.12, N.G5, { dur: 0.3, d: 0.11, amp: 1, idx: 1.0 });
  voice(b, 0.12, { f: N.G4, dur: 0.3, d: 0.1, amp: 0.3 }); } };
S.controller_off = { len: 0.42, peak: -8.5, rev: 0.2, delay: 0.14, build(b) {
  pluck(b, 0, N.G5, { dur: 0.25, d: 0.08, amp: 0.8 }); pluck(b, 0.12, N.C5, { dur: 0.3, d: 0.11, amp: 1, idx: 0.6, f2: N.C5 * 0.985, sweepT: 0.25 });
  voice(b, 0.12, { f: N.C4, dur: 0.3, d: 0.1, amp: 0.35 }); } };

S.return = { len: 0.6, peak: -8, rev: 0.28, delay: 0.17, build(b) {
  pluck(b, 0, N.G5, { dur: 0.2, d: 0.06, amp: 0.5 }); pluck(b, 0.09, N.E5, { dur: 0.25, d: 0.08, amp: 0.6 });
  [N.C4, N.G4, N.C5].forEach((f, i) => pad(b, 0.17, { f, dur: 0.43, a: 0.05, d: 0.16, amp: 0.4 - i * 0.08, pan: (i - 1) * 0.3 }));
  voice(b, 0.17, { f: N.C3, dur: 0.4, a: 0.02, d: 0.14, amp: 0.4 }); } };

S.launch = { len: 1.45, peak: -3.5, rev: 0.32, delay: 0.2, sat: 2.4, build(b) {
  const T = 0.72; // bloom time
  voice(b, 0, { f: N.C5, dur: 0.05, a: 0.0008, d: 0.012, amp: 0.5, idx: 0.5 }); // onset tick
  // rising swell: gliding detuned pads + filtered noise whoosh + FM sweep
  [[N.C3, N.C4], [N.G3, N.G4], [N.C4, N.E5 / 1]].forEach(([a, c], i) => pad(b, 0, { f: a, f2: c, sweepT: T, dur: T + 0.03, a: 0.5, d: 0.5, amp: 0.38, pan: (i - 1) * 0.4 }));
  voice(b, 0, { f: N.C4, f2: N.C6, sweepT: T, dur: T + 0.02, a: 0.2, d: 0.6, amp: 0.3, idx: 1.2, idxDecay: 1, ratio: 1 });
  noise(b, 0, { dur: T, mode: 'bp', q: 2, fc: 200, fc2: 5000, amp: 0.4, seed: 31, width: 0.9, shape: (t, u) => Math.pow(u, 1.6) });
  // bloom: warm Cmaj9 chord (C E G D) + sub thump + sparkle
  voice(b, T, { f: 100, f2: N.C2, sweepT: 0.12, dur: 0.5, a: 0.003, d: 0.12, amp: 0.7 });
  [N.C4, N.E4, N.G4, N.C5, N.D5, N.E5, N.G5].forEach((f, i) => pad(b, T, { f, dur: 0.7, a: 0.012, d: 0.3, amp: 0.34 - i * 0.02, pan: ((i % 5) - 2) * 0.25 }));
  [N.C6, N.G5, N.E6].forEach((f, i) => pluck(b, T + 0.03 + i * 0.05, f, { dur: 0.4, d: 0.12, amp: 0.3, pan: (i - 1) * 0.5, idx: 1.0 })); } };

S.startup = { len: 1.8, peak: -4, rev: 0.35, delay: 0.24, build(b) {
  voice(b, 0, { f: N.G4, dur: 0.06, a: 0.0008, d: 0.015, amp: 0.4 }); // onset tick
  // warm swell underneath
  [N.C3, N.G3, N.C4, N.E4].forEach((f, i) => pad(b, 0, { f, dur: 1.75, a: 0.5, d: 0.7, amp: 0.3, pan: (i - 1.5) * 0.3 }));
  voice(b, 0.0, { f: N.C2, dur: 1.2, a: 0.25, d: 0.5, amp: 0.4 });
  // signature motif: G4 C5 E5 -> A5 resolving
  [[0.3, N.G4], [0.5, N.C5], [0.7, N.E5], [0.95, N.A5]].forEach(([t, f], i) => pluck(b, t, f, { dur: 0.7, d: 0.14 + i * 0.03, amp: 0.55 + i * 0.1, idx: 0.9, pan: (i - 1.5) * 0.2 }));
  [N.G5, N.C6].forEach((f, i) => pad(b, 0.95, { f, dur: 0.8, a: 0.03, d: 0.4, amp: 0.2, pan: i ? 0.4 : -0.4 })); } };

// ---- render ----
fs.mkdirSync(OUT, { recursive: true });
for (const [name, s] of Object.entries(S)) {
  const tail = 0.5;
  const b = new Buf(s.len + tail);
  s.build(b);
  if (s.delay) pingpong(b, s.delay, 0.35, 0.5);
  reverb(b, s.rev || 0, 0.78, 0.35);
  fs.writeFileSync(path.join(OUT, name + '.wav'), wav(master(b, s.len, s.peak, s.sat ? { sat: s.sat } : {})));
}
const gains = {};
fs.writeFileSync(path.join(OUT, 'pack.json'), JSON.stringify({ id: 'pulse', name: 'Pulse',
  description: 'Soft, rounded analogue-style synth blips in C major pentatonic: warm, friendly and minimal.', gains }, null, 2) + '\n');
console.log('rendered', Object.keys(S).length, 'sounds to', OUT);
