'use strict';
// RiftEmulation - "rift" sound pack generator.
// Usage: node generate.js [outDir]     (default: <launcher>/sounds/rift)
// Fully deterministic: same code -> bit-identical WAVs. 48 kHz / 16-bit / stereo PCM.
//
// Musical frame: everything lives in D major pentatonic (D E F# A B), A4 = 440 Hz.
// Timbre family: "gold glass" modal chimes + soft FM mallets (gold), low sine swells (purple), airy band-passed noise.

const fs = require('fs');
const path = require('path');
const D = require('./dsp');
const SR = D.SR;
const { hz, stereo, mix, mixSt, chime, fmPluck, sine, noiseHit, whoosh, reverb, saturate, finalize, filt, filtSt, expLerp, envAD, rng } = D;

const OUT = process.argv[2] || path.resolve(__dirname, '..', '..', '..', 'sounds', 'rift');

// Shared gesture: a struck gold note = FM mallet (attack/body) + gold glass modes (ring) + tiny felt click.
function goldNote(f, dur, o = {}) {
  const out = D.mono(dur);
  const ring = chime(f, dur, { decay: o.decay ?? 0.2, bright: o.bright ?? 1, glide: o.glide, att: o.att });
  const mallet = fmPluck(f, dur, { ratio: o.ratio ?? 2, index: o.index ?? 1.2, indexDecay: o.indexDecay ?? 0.008, decay: (o.decay ?? 0.2) * 0.35, glide: o.glide, att: o.att });
  const click = noiseHit(Math.min(dur, 0.02), o.seed ?? 7, { fc: Math.min(f * 4, 9000), q: 1.2, decay: 0.0012 });
  const mr = o.malletMix ?? 0.45, cm = o.click ?? 0.12;
  for (let i = 0; i < out.length; i++) out[i] = ring[i] * (1 - mr) + mallet[i] * mr + (i < click.length ? click[i] * cm : 0);
  if (o.lp) filt(out, 'lp', o.lp, 0.707);
  return out;
}

// Shimmer cloud: many tiny high pentatonic pings scattered in time/space.
function shimmer(bus, start, len, count, seed, o = {}) {
  const r = rng(seed);
  const pool = o.notes || ['D6', 'E6', 'F#6', 'A6', 'B6', 'D7', 'E7', 'F#7', 'A7'];
  for (let k = 0; k < count; k++) {
    const u = Math.pow(r(), o.skew ?? 1.6); // denser early
    const t = start + u * len;
    const f = hz(pool[Math.floor(r() * pool.length)]);
    const g = (o.gain ?? 0.08) * (0.5 + 0.5 * r()) * (1 - 0.6 * u);
    const p = (r() * 2 - 1) * (o.spread ?? 0.5);
    mix(bus, chime(f, 0.25, { decay: 0.05 + 0.08 * r(), bright: 0.6, att: 0.002 }), t, g, p);
  }
}

const S = {};

// ---------------------------------------------------------------- move
S.move = () => {
  const dur = 0.072, b = stereo(dur);
  mix(b, fmPluck(hz('A5'), dur, { ratio: 2, index: 1.1, indexDecay: 0.005, decay: 0.014, att: 0.0006 }), 0, 0.8, 0);
  mix(b, chime(hz('A5'), dur, { decay: 0.03, bright: 0.5 }), 0, 0.35, 0);
  mix(b, sine(hz('D4'), dur, { att: 0.001, decay: 0.012 }), 0, 0.25, 0);
  mix(b, noiseHit(0.01, 11, { fc: 5200, q: 1.2, decay: 0.0008 }), 0, 0.22, 0);
  reverb(b, { room: 0.5, damp: 0.5, wet: 0.08, predelay: 0.004, size: 0.6 });
  return { bus: b, target: -24, ceiling: -14, tail: 0.03 };
};

// ---------------------------------------------------------------- move_edge
S.move_edge = () => {
  const dur = 0.13, b = stereo(dur);
  const thud = (start, g, seed) => {
    const glide = (t) => expLerp(1.12, 1, t / 0.012);
    mix(b, sine(hz('D3'), dur - start, { glide, att: 0.0012, decay: 0.032, harmonics: [1, 0.18] }), start, g, 0);
    mix(b, sine(hz('D3') * 2.31, dur - start, { att: 0.0008, decay: 0.010 }), start, g * 0.22, 0);
    mix(b, noiseHit(0.04, seed, { mode: 'lp', fc: 900, q: 0.8, att: 0.0005, decay: 0.006 }), start, g * 0.55, 0);
  };
  thud(0, 1, 21);
  thud(0.038, 0.32, 22); // tiny rebound: "no further"
  filtSt(b, 'lp', 1800, 0.707);
  reverb(b, { room: 0.45, damp: 0.6, wet: 0.05, predelay: 0.003, size: 0.5, sendHP: 150 });
  return { bus: b, target: -22, ceiling: -12, tail: 0.05 };
};

// ---------------------------------------------------------------- select
S.select = () => {
  const dur = 0.23, b = stereo(dur);
  mix(b, goldNote(hz('A5'), dur, { decay: 0.11, seed: 31 }), 0, 0.62, -0.15);
  mix(b, goldNote(hz('D6'), dur, { decay: 0.15, seed: 32, click: 0.06 }), 0.032, 0.95, 0.15);
  mix(b, fmPluck(hz('D7'), 0.05, { ratio: 1, index: 0.8, decay: 0.012 }), 0.032, 0.08, 0.2);
  mix(b, sine(hz('D4'), dur, { att: 0.002, decay: 0.05 }), 0, 0.14, 0);
  reverb(b, { room: 0.7, damp: 0.4, wet: 0.18, predelay: 0.008, size: 0.8 });
  return { bus: b, target: -19, ceiling: -6, tail: 0.08 };
};

// ---------------------------------------------------------------- back
S.back = () => {
  const dur = 0.17, b = stereo(dur);
  mix(b, goldNote(hz('A5'), dur, { decay: 0.07, bright: 0.6, click: 0.07, seed: 41, lp: 4000 }), 0, 0.6, 0.15);
  mix(b, goldNote(hz('D5'), dur, { decay: 0.1, bright: 0.55, click: 0.04, seed: 42, lp: 3500 }), 0.038, 0.95, -0.15);
  mix(b, sine(hz('D4'), dur, { att: 0.002, decay: 0.04 }), 0.038, 0.12, 0);
  reverb(b, { room: 0.65, damp: 0.5, wet: 0.15, predelay: 0.008, size: 0.8 });
  return { bus: b, target: -20.5, ceiling: -7, tail: 0.06 };
};

// ---------------------------------------------------------------- menu_open / menu_close (mirrors)
function menuGesture(up) {
  const dur = 0.24, b = stereo(dur);
  const fc = up ? (t) => expLerp(700, 5200, t / 0.2) : (t) => expLerp(5200, 700, t / 0.2);
  const env = (t) => (t < 0.03 ? Math.sqrt(t / 0.03) * 0.9 + 0.1 : Math.exp(-(t - 0.03) / 0.06));
  mixSt(b, whoosh(dur, up ? 51 : 52, { fc, q: 1.4, env, width: 0.55 }), 0, 0.9);
  const n1 = up ? hz('D5') : hz('A5'), n2 = up ? hz('A5') : hz('D5');
  const gl = up ? (t) => expLerp(0.97, 1, t / 0.03) : (t) => expLerp(1.03, 1, t / 0.03);
  mix(b, goldNote(n1, dur, { decay: 0.06, bright: 0.5, malletMix: 0.6, click: 0.05, glide: gl, seed: 53, lp: up ? 6000 : 4500 }), 0, 0.55, up ? -0.12 : 0.12);
  mix(b, goldNote(n2, dur, { decay: 0.09, bright: 0.6, malletMix: 0.6, click: 0.03, glide: gl, seed: 54, lp: up ? 6000 : 4500 }), 0.05, 0.75, up ? 0.12 : -0.12);
  reverb(b, { room: 0.7, damp: 0.45, wet: 0.16, predelay: 0.01, size: 0.8 });
  return { bus: b, target: up ? -20 : -20.5, ceiling: -7, tail: 0.07 };
}
S.menu_open = () => menuGesture(true);
S.menu_close = () => menuGesture(false);

// ---------------------------------------------------------------- toggle
S.toggle = () => {
  const dur = 0.085, b = stereo(dur);
  mix(b, noiseHit(0.01, 61, { mode: 'bpn', fc: 6500, q: 0.9, att: 0.0002, decay: 0.0006 }), 0, 0.45, 0);
  mix(b, fmPluck(hz('E6'), dur, { ratio: 1, index: 1.8, indexDecay: 0.003, decay: 0.016, att: 0.0004 }), 0, 0.7, 0);
  mix(b, sine(hz('E5'), dur, { att: 0.0008, decay: 0.011 }), 0, 0.3, 0);
  reverb(b, { room: 0.5, damp: 0.5, wet: 0.06, predelay: 0.004, size: 0.6 });
  return { bus: b, target: -23, ceiling: -14, tail: 0.035 };
};

// ---------------------------------------------------------------- theme_change
S.theme_change = () => {
  const dur = 0.7, b = stereo(dur);
  const env = (t) => (t < 0.22 ? 0.15 + 0.85 * Math.pow(t / 0.22, 1.5) : Math.exp(-(t - 0.22) / 0.12));
  mixSt(b, whoosh(dur, 71, { fc: (t) => expLerp(450, 7500, t / 0.32), q: 2.2, env, width: 0.6 }), 0, 0.5, 0);
  mixSt(b, whoosh(dur, 72, { fc: (t) => expLerp(700, 11000, t / 0.32), q: 3, env, width: 0.6 }), 0, 0.25, 0);
  const notes = ['D5', 'F#5', 'A5', 'D6', 'F#6'];
  notes.forEach((n, i) => mix(b, goldNote(hz(n), 0.5, { decay: 0.2, bright: 0.8, click: 0.05, seed: 73 + i }), i * 0.065, 0.45 - i * 0.03, i % 2 ? 0.3 : -0.3));
  shimmer(b, 0.25, 0.25, 10, 74, { gain: 0.06, spread: 0.45 });
  reverb(b, { room: 0.8, damp: 0.35, wet: 0.24, predelay: 0.012, size: 1 });
  return { bus: b, target: -19, ceiling: -6, tail: 0.18 };
};

// ---------------------------------------------------------------- error
S.error = () => {
  const dur = 0.32, b = stereo(dur);
  const pulse = (start, note, g, dec, seed) => {
    const glide = (t) => expLerp(1.025, 1, t / 0.03);
    mix(b, sine(hz(note), dur - start, { glide, att: 0.004, decay: dec, harmonics: [1, 0.38, 0.14, 0.05] }), start, g, 0);
    mix(b, noiseHit(0.05, seed, { mode: 'lp', fc: 500, q: 0.7, att: 0.001, decay: 0.008 }), start, g * 0.3, 0);
  };
  pulse(0, 'E3', 0.85, 0.05, 81);
  pulse(0.125, 'D3', 1.0, 0.075, 82);
  filtSt(b, 'lp', 1300, 0.707);
  reverb(b, { room: 0.6, damp: 0.6, wet: 0.09, predelay: 0.006, size: 0.7, sendHP: 150 });
  return { bus: b, target: -19.5, ceiling: -7, tail: 0.08 };
};

// ---------------------------------------------------------------- refresh
S.refresh = () => {
  const dur = 0.5, b = stereo(dur);
  const notes = ['D6', 'E6', 'F#6', 'A6', 'B6', 'D7'];
  notes.forEach((n, i) => mix(b, chime(hz(n), 0.4, { decay: 0.09, bright: 0.7, att: 0.0012 }), i * 0.042, 0.85 * Math.pow(0.86, i), -0.35 + i * 0.14));
  mix(b, fmPluck(hz('A5'), 0.1, { ratio: 2, index: 1, decay: 0.02 }), 0, 0.3, -0.2);
  const env = (t) => (t < 0.18 ? 0.2 + 0.8 * (t / 0.18) : Math.exp(-(t - 0.18) / 0.08));
  mixSt(b, whoosh(dur, 91, { fc: (t) => expLerp(3000, 9000, t / 0.25), q: 1.5, env, width: 0.6 }), 0, 0.18, 0);
  reverb(b, { room: 0.76, damp: 0.35, wet: 0.24, predelay: 0.01, size: 0.9 });
  return { bus: b, target: -20, ceiling: -7, tail: 0.15 };
};

// ---------------------------------------------------------------- controller_on / controller_off
function controllerMotif(on) {
  const dur = 0.45, b = stereo(dur);
  const [n1, n2] = on ? ['D5', 'A5'] : ['A5', 'D5'];
  const lp = on ? 9000 : 3800;
  mix(b, goldNote(hz(n1), dur, { decay: 0.1, ratio: 1, index: 1.6, malletMix: 0.5, seed: 101, lp }), 0, 0.72, on ? -0.2 : 0.2);
  mix(b, goldNote(hz(n2), dur, { decay: 0.17, ratio: 1, index: 1.6, malletMix: 0.5, seed: 102, lp }), 0.12, 1.0, on ? 0.2 : -0.2);
  if (on) mix(b, chime(hz('D7'), 0.2, { decay: 0.04, bright: 0.4 }), 0.12, 0.07, 0.25);
  // purple sub swell under the motif
  mix(b, sine(hz('D3'), dur, { env: (t) => envAD(t, 0.04, 0.12) }), 0, on ? 0.12 : 0.14, 0);
  reverb(b, { room: 0.74, damp: on ? 0.35 : 0.5, wet: 0.18, predelay: 0.01, size: 0.9 });
  return { bus: b, target: on ? -18.5 : -19.5, ceiling: -6, tail: 0.13 };
}
S.controller_on = () => controllerMotif(true);
S.controller_off = () => controllerMotif(false);

// ---------------------------------------------------------------- return
S.return = () => {
  const dur = 0.6, b = stereo(dur);
  mix(b, goldNote(hz('F#5'), dur, { decay: 0.12, bright: 0.6, click: 0.05, seed: 111, lp: 5000 }), 0, 0.55, 0.18);
  mix(b, goldNote(hz('D5'), dur, { decay: 0.24, bright: 0.6, click: 0.04, seed: 112, lp: 5000 }), 0.09, 0.9, -0.12);
  mix(b, goldNote(hz('A4'), dur, { decay: 0.2, bright: 0.4, click: 0.0, seed: 113, lp: 3000 }), 0.09, 0.3, 0);
  mix(b, sine(hz('D3'), dur, { env: (t) => envAD(t, 0.05, 0.18) }), 0, 0.16, 0);
  const env = (t) => (t < 0.02 ? 0.3 + 0.7 * t / 0.02 : Math.exp(-(t - 0.02) / 0.12));
  mixSt(b, whoosh(dur, 114, { fc: (t) => expLerp(2400, 600, t / 0.35), q: 1.2, env, width: 0.5 }), 0, 0.12, 0);
  reverb(b, { room: 0.78, damp: 0.45, wet: 0.22, predelay: 0.012, size: 1 });
  return { bus: b, target: -19, ceiling: -6, tail: 0.18 };
};

// ---------------------------------------------------------------- launch (hero)
S.launch = () => {
  const dur = 1.45, b = stereo(dur), T = 0.55; // T = bloom time
  // A) rising swell
  const swellEnv = (t) => (t < T ? 0.12 + 0.88 * Math.pow(t / T, 2.2) : Math.exp(-(t - T) / 0.05));
  mixSt(b, whoosh(dur, 121, { fc: (t) => expLerp(250, 6500, t / T), q: 1.3, env: swellEnv, width: 0.65 }), 0, 0.42, 0);
  // riser: stacked D/A partials gliding up an octave, brightening (FM index grows)
  const riser = (f, det, pan) => {
    const out = D.mono(dur); let pc = 0, pm = 0;
    for (let i = 0; i < out.length; i++) {
      const t = i / SR;
      const m = expLerp(1, 2, Math.min(1, t / T)) * det;
      pc += f * m / SR; pm += f * m * 2 / SR;
      const idx = 0.3 + 1.7 * Math.min(1, t / T);
      out[i] = swellEnv(t) * Math.sin(2 * Math.PI * pc + idx * Math.sin(2 * Math.PI * pm));
    }
    mix(b, out, 0, 0.14, pan);
  };
  riser(hz('D4'), 1.0012, -0.3); riser(hz('D4'), 0.9988, 0.3); riser(hz('A4'), 1.0, 0);
  mix(b, sine(hz('D2'), dur, { env: (t) => (t < T ? 0.1 + 0.9 * Math.pow(t / T, 2) : Math.exp(-(t - T) / 0.08)) }), 0, 0.2, 0);
  mix(b, goldNote(hz('D5'), 0.4, { decay: 0.08, bright: 0.5, click: 0.06, seed: 122 }), 0, 0.18, 0); // soft first-frame tick
  // B) bloom
  const chord = ['D5', 'F#5', 'A5', 'D6', 'E6'];
  chord.forEach((n, i) => mix(b, goldNote(hz(n), dur - T, { decay: 0.42 - i * 0.03, bright: 0.9, click: 0.06, seed: 123 + i }), T + i * 0.009, 0.42, [-0.3, 0.3, 0, -0.35, 0.35][i]));
  mix(b, sine(hz('D2'), dur - T, { glide: (t) => expLerp(2, 1, t / 0.04), att: 0.002, decay: 0.22, harmonics: [1, 0.15] }), T, 0.5, 0);
  shimmer(b, T + 0.02, 0.7, 34, 129, { gain: 0.09, spread: 0.55 });
  mixSt(b, whoosh(dur - T, 130, { fc: (t) => expLerp(9000, 4000, t / 0.5), q: 0.9, env: (t) => envAD(t, 0.004, 0.18), width: 0.7 }), T, 0.22, 0);
  saturate(b, 1.2);
  reverb(b, { room: 0.84, damp: 0.33, wet: 0.28, predelay: 0.016, size: 1.1 });
  return { bus: b, target: -14, ceiling: -3.2, tail: 0.38 };
};

// ---------------------------------------------------------------- startup (signature: "the rift opening")
S.startup = () => {
  const dur = 1.8, b = stereo(dur), T = 0.6;
  // the seam: a thin, centred band of light that widens and opens
  const seamEnv = (t) => (t < T ? 0.25 + 0.75 * Math.pow(t / T, 1.6) : Math.exp(-(t - T) / 0.22));
  mixSt(b, whoosh(dur, 141, { fc: (t) => expLerp(2600, 1400, t / T), q: (t) => expLerp(9, 1.2, Math.min(1, t / T)), env: seamEnv, width: 0.15 }), 0, 0.45, 0);
  mixSt(b, whoosh(dur, 142, { fc: (t) => expLerp(5000, 9000, t / 1.0), q: 1.0, env: (t) => (t < T ? 0.1 + 0.9 * Math.pow(t / T, 2) : Math.exp(-(t - T) / 0.3)), width: 0.75 }), 0, 0.14, 0);
  // purple depth: sub swell + low mallet
  mix(b, sine(hz('D2'), dur, { env: (t) => (t < T ? 0.15 + 0.85 * Math.pow(t / T, 1.5) : Math.exp(-(t - T) / 0.35)), harmonics: [1, 0.2] }), 0, 0.25, 0);
  mix(b, goldNote(hz('D3'), 0.6, { decay: 0.16, bright: 0.3, click: 0.05, seed: 143, lp: 1500 }), 0, 0.4, 0);
  // motif in rising fifths: D5 - A5 - E6 ... resolving into the bloom
  mix(b, goldNote(hz('D5'), 1.2, { decay: 0.25, bright: 0.7, seed: 144 }), 0.0, 0.32, -0.2);
  mix(b, goldNote(hz('A5'), 1.2, { decay: 0.28, bright: 0.75, seed: 145 }), 0.19, 0.38, 0.2);
  mix(b, goldNote(hz('E6'), 1.2, { decay: 0.3, bright: 0.8, seed: 146 }), 0.38, 0.4, -0.05);
  // bloom chord (D add9), with warm FM pad underlay
  const chord = ['D4', 'A4', 'D5', 'F#5', 'A5', 'D6'];
  chord.forEach((n, i) => mix(b, goldNote(hz(n), dur - T, { decay: 0.6 - i * 0.04, bright: 0.8, click: 0.04, seed: 147 + i }), T + i * 0.012, i < 2 ? 0.32 : 0.36, [0, 0, -0.3, 0.3, -0.2, 0.25][i]));
  const pad = (f, det, pan) => mix(b, fmPluck(f * det, dur - T, { ratio: 1, index: 0.9, indexDecay: 0.2, att: 0.03, decay: 0.45 }), T, 0.13, pan);
  pad(hz('D4'), 1.0015, -0.35); pad(hz('D4'), 0.9985, 0.35); pad(hz('A4'), 1.0, 0);
  mix(b, sine(hz('D2'), dur - T, { glide: (t) => expLerp(1.5, 1, t / 0.05), att: 0.003, decay: 0.3, harmonics: [1, 0.12] }), T, 0.32, 0);
  shimmer(b, T + 0.03, 0.9, 30, 159, { gain: 0.075, spread: 0.55, skew: 1.3 });
  saturate(b, 1.1);
  reverb(b, { room: 0.86, damp: 0.32, wet: 0.3, predelay: 0.018, size: 1.15 });
  return { bus: b, target: -14.5, ceiling: -3.2, tail: 0.45 };
};

// ---------------------------------------------------------------- render
const ORDER = ['move', 'move_edge', 'select', 'launch', 'back', 'menu_open', 'menu_close', 'toggle', 'theme_change', 'error', 'refresh', 'controller_on', 'controller_off', 'startup', 'return'];

function main() {
  fs.mkdirSync(OUT, { recursive: true });
  ORDER.forEach((name, idx) => {
    const spec = S[name]();
    const info = finalize(spec.bus, { target: spec.target, ceiling: spec.ceiling, tail: spec.tail });
    fs.writeFileSync(path.join(OUT, name + '.wav'), D.toWav(spec.bus, 9000 + idx));
    console.log(`${name.padEnd(15)} target ${spec.target} LUFS(200ms)  ceiling ${spec.ceiling} dBFS  limiter GR ${info.limiterGR.toFixed(2)} dB`);
  });
  const pack = {
    id: 'rift',
    name: 'Rift',
    description: 'Warm gold-glass chimes and soft mallets over deep purple swells, all in D major pentatonic: the sound of the rift opening.',
  };
  fs.writeFileSync(path.join(OUT, 'pack.json'), JSON.stringify(pack, null, 2) + '\n');
  console.log('wrote', OUT);
}

main();
