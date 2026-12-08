'use strict';
// RiftEmulation "rift" sound pack - tiny deterministic DSP toolkit (no dependencies).
// Everything renders offline in float64 at 48 kHz, then gets finalised to 16-bit stereo PCM.

const SR = 48000;
const TAU = Math.PI * 2;

// ---------- deterministic randomness ----------
function rng(seed) {
  let a = seed >>> 0;
  return function () {
    a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// ---------- pitch ----------
const NOTE_INDEX = { C: 0, 'C#': 1, D: 2, 'D#': 3, E: 4, F: 5, 'F#': 6, G: 7, 'G#': 8, A: 9, 'A#': 10, B: 11 };
function hz(name) {
  const m = /^([A-G]#?)(-?\d)$/.exec(name);
  if (!m) throw new Error('bad note ' + name);
  const midi = (parseInt(m[2], 10) + 1) * 12 + NOTE_INDEX[m[1]];
  return 440 * Math.pow(2, (midi - 69) / 12);
}

// ---------- buffers ----------
function mono(sec) { return new Float64Array(Math.max(1, Math.round(sec * SR))); }
function stereo(sec) { const n = Math.max(1, Math.round(sec * SR)); return { L: new Float64Array(n), R: new Float64Array(n), n }; }

// Equal-power pan, normalised so centre = unity in both channels.
function panGains(p) {
  const a = (Math.max(-1, Math.min(1, p)) + 1) * Math.PI / 4;
  return [Math.cos(a) * Math.SQRT2, Math.sin(a) * Math.SQRT2];
}

// Mix a mono layer into a stereo bus. pan may be a number or a function of time (s, relative to layer start).
function mix(bus, src, startSec, gain, pan) {
  const off = Math.round(startSec * SR);
  const fixed = typeof pan === 'function' ? null : panGains(pan || 0);
  for (let i = 0; i < src.length; i++) {
    const j = off + i;
    if (j < 0) continue;
    if (j >= bus.n) break;
    const g = fixed || panGains(pan(i / SR));
    bus.L[j] += src[i] * gain * g[0];
    bus.R[j] += src[i] * gain * g[1];
  }
}
// Mix a stereo layer into a stereo bus.
function mixSt(bus, src, startSec, gain) {
  const off = Math.round(startSec * SR);
  for (let i = 0; i < src.n; i++) {
    const j = off + i;
    if (j < 0) continue;
    if (j >= bus.n) break;
    bus.L[j] += src.L[i] * gain;
    bus.R[j] += src.R[i] * gain;
  }
}

// ---------- envelopes ----------
// Smooth (raised-sine) attack then exponential decay. Times in seconds.
function envAD(t, att, dec) {
  if (t < 0) return 0;
  if (t < att) return Math.sin((t / att) * Math.PI / 2);
  return Math.exp(-(t - att) / dec);
}
// Exponential interpolation between a and b with progress u in [0,1] and curve shaping.
function expLerp(a, b, u) { u = Math.max(0, Math.min(1, u)); return a * Math.pow(b / a, u); }

// ---------- filters ----------
// Zavalishin TPT state-variable filter, modulatable per sample.
class SVF {
  constructor() { this.ic1 = 0; this.ic2 = 0; }
  // returns {lp, bp, hp}
  tick(x, fc, q) {
    fc = Math.max(10, Math.min(fc, SR * 0.45));
    const g = Math.tan(Math.PI * fc / SR);
    const k = 1 / q;
    const a1 = 1 / (1 + g * (g + k));
    const a2 = g * a1;
    const a3 = g * a2;
    const v3 = x - this.ic2;
    const v1 = a1 * this.ic1 + a2 * v3;
    const v2 = this.ic2 + a2 * this.ic1 + a3 * v3;
    this.ic1 = 2 * v1 - this.ic1;
    this.ic2 = 2 * v2 - this.ic2;
    return { lp: v2, bp: v1, hp: x - k * v1 - v2 };
  }
}
// Filter a mono buffer in place. mode: 'lp' | 'bp' | 'hp' | 'bpn' (unity-peak bandpass). fc may be function of t.
function filt(buf, mode, fc, q) {
  const f = new SVF();
  const fcf = typeof fc === 'function' ? fc : () => fc;
  for (let i = 0; i < buf.length; i++) {
    const o = f.tick(buf[i], fcf(i / SR), q);
    buf[i] = mode === 'bpn' ? o.bp / q : o[mode];
  }
  return buf;
}
function filtSt(bus, mode, fc, q) { filt(bus.L, mode, fc, q); filt(bus.R, mode, fc, q); return bus; }

// 2nd-order Butterworth high-pass (RBJ biquad) for DC/sub-sonic cleanup.
function highpass(buf, fc) {
  const w = TAU * fc / SR, cs = Math.cos(w), al = Math.sin(w) / (2 * Math.SQRT1_2);
  const a0 = 1 + al;
  const b0 = (1 + cs) / 2 / a0, b1 = -(1 + cs) / a0, b2 = (1 + cs) / 2 / a0, a1 = -2 * cs / a0, a2 = (1 - al) / a0;
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  for (let i = 0; i < buf.length; i++) {
    const x = buf[i];
    const y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x; y2 = y1; y1 = y; buf[i] = y;
  }
  return buf;
}

// ---------- voices ----------
// "Gold glass" modal partial set: slightly stretched harmonics with faster decay up the series,
// plus a faint inharmonic glass mode. Each mode is a pair of slightly detuned sines -> gentle shimmer/beating.
const GOLD = [
  { r: 1.000, a: 1.00, d: 1.00 },
  { r: 2.004, a: 0.32, d: 0.55 },
  { r: 3.012, a: 0.11, d: 0.32 },
  { r: 4.230, a: 0.07, d: 0.16 },   // glass mode (inharmonic)
  { r: 5.410, a: 0.035, d: 0.09 },
  { r: 6.870, a: 0.02, d: 0.05 },
];
// chime(f, dur, {decay, att, bright, beat, glide, partials})
//  decay  : fundamental decay time constant (s)
//  bright : 0..1 scales upper partial amplitudes
//  glide  : function t -> frequency multiplier (optional)
function chime(f, dur, o = {}) {
  const decay = o.decay ?? 0.2, att = o.att ?? 0.0012, bright = o.bright ?? 1, beat = o.beat ?? 0.0015;
  const parts = o.partials || GOLD;
  const out = mono(dur);
  const glide = o.glide || null;
  for (let p = 0; p < parts.length; p++) {
    const pr = parts[p];
    const fp = f * pr.r;
    if (fp > 17000) continue;
    const amp = pr.a * (p === 0 ? 1 : bright);
    const d = decay * pr.d;
    let ph1 = 0, ph2 = (p * 0.37) % 1 * 0; // start at zero phase -> no click
    for (let i = 0; i < out.length; i++) {
      const t = i / SR;
      const m = glide ? glide(t) : 1;
      ph1 += fp * m / SR; ph2 += fp * m * (1 + beat * (p + 1)) / SR;
      const e = envAD(t, att * (1 + p * 0.15), d);
      if (e < 1e-6 && t > att) break;
      out[i] += amp * e * (0.6 * Math.sin(TAU * ph1) + 0.4 * Math.sin(TAU * ph2));
    }
  }
  return out;
}

// Soft FM mallet/pluck: modulation index decays fast -> bright attack mellowing to a pure tone.
function fmPluck(f, dur, o = {}) {
  const mr = o.ratio ?? 2, i0 = o.index ?? 1.5, di = o.indexDecay ?? 0.01, att = o.att ?? 0.0008, dec = o.decay ?? 0.05;
  const glide = o.glide || null;
  const out = mono(dur);
  let pc = 0, pm = 0;
  for (let i = 0; i < out.length; i++) {
    const t = i / SR;
    const m = glide ? glide(t) : 1;
    pc += f * m / SR; pm += f * m * mr / SR;
    const idx = i0 * Math.exp(-t / di);
    out[i] = envAD(t, att, dec) * Math.sin(TAU * pc + idx * Math.sin(TAU * pm));
  }
  return out;
}

// Plain sine voice with optional glide, attack/decay or custom env function.
function sine(f, dur, o = {}) {
  const out = mono(dur);
  const glide = o.glide || null, env = o.env || ((t) => envAD(t, o.att ?? 0.002, o.decay ?? 0.1));
  const harm = o.harmonics || [1];
  const ph = new Float64Array(harm.length);
  for (let i = 0; i < out.length; i++) {
    const t = i / SR;
    const m = glide ? glide(t) : 1;
    let s = 0;
    for (let h = 0; h < harm.length; h++) { ph[h] += f * m * (h + 1) / SR; s += harm[h] * Math.sin(TAU * ph[h]); }
    out[i] = env(t) * s;
  }
  return out;
}

// Seeded white noise.
function noise(dur, seed) { const r = rng(seed); const out = mono(dur); for (let i = 0; i < out.length; i++) out[i] = r() * 2 - 1; return out; }

// Filtered noise burst (transient click / knock / air).
function noiseHit(dur, seed, o = {}) {
  const n = noise(dur, seed);
  filt(n, o.mode || 'bpn', o.fc ?? 4000, o.q ?? 1);
  const att = o.att ?? 0.0003, dec = o.decay ?? 0.002;
  for (let i = 0; i < n.length; i++) n[i] *= envAD(i / SR, att, dec);
  return n;
}

// Stereo whoosh: band-passed noise with partially correlated channels (width 0..1) and a swept centre.
function whoosh(dur, seed, o = {}) {
  const out = stereo(dur);
  const c = noise(dur, seed), l = noise(dur, seed + 101), r = noise(dur, seed + 202);
  const w = o.width ?? 0.5;
  const a = Math.sqrt(1 - w * w * 0.5), b = Math.sqrt(w * w * 0.5);
  const fc = o.fc, q = o.q ?? 1.5, env = o.env;
  const fL = new SVF(), fR = new SVF(), fL2 = new SVF(), fR2 = new SVF();
  const qf = typeof q === 'function' ? q : () => q;
  for (let i = 0; i < out.n; i++) {
    const t = i / SR;
    const f = fc(t), qq = qf(t), e = env(t);
    // two cascaded bandpasses -> smoother, "airier" band
    const xl = fL2.tick(fL.tick(a * c[i] + b * l[i], f, qq).bp, f, qq).bp;
    const xr = fR2.tick(fR.tick(a * c[i] + b * r[i], f, qq).bp, f, qq).bp;
    out.L[i] = xl * e; out.R[i] = xr * e;
  }
  return out;
}

// ---------- effects ----------
// Freeverb-style stereo room built from scratch: 8 damped combs + 4 allpasses per side,
// with pre-delay and a high-passed send so the low end stays dry and clean.
const COMBS = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
const APS = [556, 441, 341, 225];
function reverb(bus, o = {}) {
  const room = o.room ?? 0.75, damp = o.damp ?? 0.4, wet = o.wet ?? 0.2, pre = o.predelay ?? 0.01, size = o.size ?? 1;
  const spread = 23, scale = SR / 44100 * size;
  const n = bus.n;
  const send = new Float64Array(n);
  const pd = Math.round(pre * SR);
  for (let i = 0; i < n; i++) { const j = i - pd; send[i] = j >= 0 ? (bus.L[j] + bus.R[j]) * 0.5 : 0; }
  highpass(send, o.sendHP ?? 280);
  const side = (extra) => {
    const out = new Float64Array(n);
    for (const len0 of COMBS) {
      const len = Math.max(8, Math.round((len0 + extra) * scale));
      const dl = new Float64Array(len); let idx = 0, store = 0;
      for (let i = 0; i < n; i++) {
        const y = dl[idx];
        store = y * (1 - damp) + store * damp;
        dl[idx] = send[i] * 0.015 + store * room;
        if (++idx >= len) idx = 0;
        out[i] += y;
      }
    }
    for (const len0 of APS) {
      const len = Math.max(4, Math.round((len0 + extra) * scale));
      const dl = new Float64Array(len); let idx = 0;
      for (let i = 0; i < n; i++) {
        const bo = dl[idx];
        const x = out[i];
        dl[idx] = x + bo * 0.5;
        out[i] = bo - x;
        if (++idx >= len) idx = 0;
      }
    }
    return out;
  };
  const wl = side(0), wr = side(spread);
  // width 0.6: blend sides so the wet signal stays mono-compatible
  const wd = o.width ?? 0.6, w1 = wet * (wd / 2 + 0.5), w2 = wet * ((1 - wd) / 2);
  for (let i = 0; i < n; i++) {
    bus.L[i] += wl[i] * w1 + wr[i] * w2;
    bus.R[i] += wr[i] * w1 + wl[i] * w2;
  }
  return bus;
}

// Gentle tanh saturation around a reference level (adds warmth/density, rounds peaks).
function saturate(bus, drive) {
  let pk = 1e-9;
  for (let i = 0; i < bus.n; i++) pk = Math.max(pk, Math.abs(bus.L[i]), Math.abs(bus.R[i]));
  const k = drive / pk, norm = Math.tanh(drive);
  for (let i = 0; i < bus.n; i++) {
    bus.L[i] = Math.tanh(bus.L[i] * k) / norm * pk;
    bus.R[i] = Math.tanh(bus.R[i] * k) / norm * pk;
  }
  return bus;
}

// ---------- loudness (ITU-R BS.1770 K-weighting, 48 kHz coefficients) ----------
function kWeight(x) {
  const y = new Float64Array(x.length);
  let a1 = 0, a2 = 0, b1 = 0, b2 = 0;
  const s1b = [1.53512485958697, -2.69169618940638, 1.19839281085285], s1a = [-1.69065929318241, 0.73248077421585];
  for (let i = 0; i < x.length; i++) { const v = s1b[0] * x[i] + s1b[1] * a1 + s1b[2] * a2 - s1a[0] * b1 - s1a[1] * b2; a2 = a1; a1 = x[i]; b2 = b1; b1 = v; y[i] = v; }
  const z = new Float64Array(x.length);
  a1 = a2 = b1 = b2 = 0;
  const s2a = [-1.99004745483398, 0.99007225036621];
  for (let i = 0; i < y.length; i++) { const v = y[i] - 2 * a1 + a2 - s2a[0] * b1 - s2a[1] * b2; a2 = a1; a1 = y[i]; b2 = b1; b1 = v; z[i] = v; }
  return z;
}
// Max K-weighted loudness over a sliding window (default 200 ms; whole file if shorter). Returns LUFS-like value.
function windowLoudness(L, R, winSec = 0.2) {
  const kl = kWeight(L), kr = kWeight(R);
  const n = L.length, w = Math.min(n, Math.round(winSec * SR));
  let acc = 0;
  for (let i = 0; i < w; i++) acc += kl[i] * kl[i] + kr[i] * kr[i];
  let best = acc;
  for (let i = w; i < n; i++) { acc += kl[i] * kl[i] + kr[i] * kr[i] - kl[i - w] * kl[i - w] - kr[i - w] * kr[i - w]; if (acc > best) best = acc; }
  return -0.691 + 10 * Math.log10(Math.max(best / w, 1e-20));
}

// ---------- mastering ----------
// Offline look-ahead brickwall limiter: gain = moving average of a look-ahead minimum, so the gain
// is fully down by the time any over-ceiling sample arrives; smooth exponential release.
function limit(bus, ceiling, laSec = 0.0015, relSec = 0.06) {
  const n = bus.n, la = Math.round(laSec * SR);
  const req = new Float64Array(n);
  for (let i = 0; i < n; i++) { const a = Math.max(Math.abs(bus.L[i]), Math.abs(bus.R[i])); req[i] = a > ceiling ? ceiling / a : 1; }
  const mn = new Float64Array(n);
  for (let i = 0; i < n; i++) { let m = 1; for (let k = i; k <= Math.min(n - 1, i + la); k++) if (req[k] < m) m = req[k]; mn[i] = m; }
  const sm = new Float64Array(n);
  let acc = 0;
  for (let i = 0; i < n; i++) { acc += mn[i]; if (i - la - 1 >= 0) acc -= mn[i - la - 1]; sm[i] = acc / Math.min(i + 1, la + 1); }
  // sm[i] <= req[p] for any p in [i, i+la] ... and smoothing window ensures sm[p] <= req[p]
  const rel = Math.exp(-1 / (relSec * SR));
  let g = 1, minG = 1;
  for (let i = 0; i < n; i++) {
    const released = 1 - (1 - g) * rel;
    g = Math.min(sm[i], released, req[i]);
    if (g < minG) minG = g;
    bus.L[i] *= g; bus.R[i] *= g;
  }
  return 20 * Math.log10(minG);
}

function peakOf(bus) { let p = 0; for (let i = 0; i < bus.n; i++) p = Math.max(p, Math.abs(bus.L[i]), Math.abs(bus.R[i])); return p; }
function scaleBus(bus, g) { for (let i = 0; i < bus.n; i++) { bus.L[i] *= g; bus.R[i] *= g; } }

// finalize: DC/sub cleanup, tail shaping, loudness normalisation with a peak ceiling, limiting, fades.
//   target : desired max 200 ms K-weighted loudness (LUFS)
//   ceiling: max sample peak (dBFS)
function finalize(bus, o) {
  highpass(bus.L, o.hp ?? 30); highpass(bus.R, o.hp ?? 30);
  const n = bus.n;
  // tail shaping: raised-cosine over the last `tail` seconds so reverb ends naturally
  const tail = Math.min(o.tail ?? 0.3 * n / SR, n / SR * 0.6);
  const tn = Math.round(tail * SR);
  for (let i = 0; i < tn; i++) { const u = i / tn; const g = 0.5 + 0.5 * Math.cos(Math.PI * u); const j = n - tn + i; bus.L[j] *= g; bus.R[j] *= g; }
  const ceil = Math.pow(10, o.ceiling / 20);
  let gr = 0;
  // iterate: normalise loudness, limit to ceiling, re-measure (limiter may shave a little loudness)
  for (let it = 0; it < 4; it++) {
    const lu = windowLoudness(bus.L, bus.R);
    const g = Math.pow(10, (o.target - lu) / 20);
    scaleBus(bus, g);
    gr = limit(bus, ceil * 0.995);
    if (Math.abs(o.target - windowLoudness(bus.L, bus.R)) < 0.1) break;
  }
  // fade in 0.4 ms (click guard), fade out (default 6 ms, raised cosine)
  const fi = Math.round(0.0004 * SR), fo = Math.round((o.fadeOut ?? 0.006) * SR);
  for (let i = 0; i < fi; i++) { const g = Math.sin((i / fi) * Math.PI / 2); bus.L[i] *= g; bus.R[i] *= g; }
  for (let i = 0; i < fo; i++) { const g = 0.5 + 0.5 * Math.cos(Math.PI * (i + 1) / fo); const j = n - fo + i; bus.L[j] *= g; bus.R[j] *= g; }
  return { limiterGR: gr };
}

// TPDF-dithered 16-bit stereo WAV encoder.
function toWav(bus, seed) {
  const r = rng(seed);
  const n = bus.n, data = Buffer.alloc(n * 4);
  for (let i = 0; i < n; i++) {
    for (let c = 0; c < 2; c++) {
      const x = (c ? bus.R : bus.L)[i] * 32767;
      const d = (r() - r()); // TPDF, +-1 LSB
      let v = Math.round(x + d);
      v = Math.max(-32767, Math.min(32767, v));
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

module.exports = {
  SR, TAU, rng, hz, mono, stereo, panGains, mix, mixSt, envAD, expLerp, SVF, filt, filtSt, highpass,
  GOLD, chime, fmPluck, sine, noise, noiseHit, whoosh, reverb, saturate, kWeight, windowLoudness,
  limit, peakOf, scaleBus, finalize, toWav,
};
