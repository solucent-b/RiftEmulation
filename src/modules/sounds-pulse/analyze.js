'use strict';
// Analysis: duration, peak, RMS, DC, leading silence, clipping, spectral centroid, dominant pitches. Optional PNG-less ASCII envelope.
const fs = require('fs'), path = require('path');
const dir = process.argv[2] || path.join(__dirname, '..', '..', '..', 'sounds', 'pulse');
function fft(re, im) { const n = re.length;
  for (let i = 1, j = 0; i < n; i++) { let bit = n >> 1; for (; j & bit; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; } }
  for (let len = 2; len <= n; len <<= 1) { const a = -2 * Math.PI / len; for (let i = 0; i < n; i += len) for (let k = 0; k < len / 2; k++) {
    const c = Math.cos(a * k), s = Math.sin(a * k); const ur = re[i + k], ui = im[i + k]; const vr = re[i + k + len / 2] * c - im[i + k + len / 2] * s, vi = re[i + k + len / 2] * s + im[i + k + len / 2] * c;
    re[i + k] = ur + vr; im[i + k] = ui + vi; re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi; } } }
const names = ['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'];
const noteName = f => { const m = Math.round(69 + 12 * Math.log2(f / 440)); return names[((m % 12) + 12) % 12] + (Math.floor(m / 12) - 1); };
const rows = [];
for (const f of fs.readdirSync(dir).filter(f => f.endsWith('.wav')).sort()) {
  const d = fs.readFileSync(path.join(dir, f)); const sr = d.readUInt32LE(24), ch = d.readUInt16LE(22), bits = d.readUInt16LE(34);
  const n = (d.length - 44) / 4; const L = new Float64Array(n), R = new Float64Array(n);
  for (let i = 0; i < n; i++) { L[i] = d.readInt16LE(44 + i * 4) / 32768; R[i] = d.readInt16LE(46 + i * 4) / 32768; }
  let pk = 0, ss = 0, dc = 0, clip = 0, lead = n;
  for (let i = 0; i < n; i++) { const m = (L[i] + R[i]) / 2; pk = Math.max(pk, Math.abs(L[i]), Math.abs(R[i])); ss += (L[i] * L[i] + R[i] * R[i]) / 2; dc += m;
    if (Math.abs(L[i]) >= 0.9999 || Math.abs(R[i]) >= 0.9999) clip++; if (lead === n && Math.abs(m) > 0.003) lead = i; }
  // mono-compat: RMS of mid vs RMS of L
  let ms = 0; for (let i = 0; i < n; i++) { const m = (L[i] + R[i]) / 2; ms += m * m; }
  const monoDb = 10 * Math.log10(ms / (ss || 1));
  let tail = 0; for (let i = n - 1; i >= 0 && Math.abs(L[i]) < 1e-4; i--) tail++;
  // spectrum of whole file (mid), Hann, zero-padded
  const N = 1 << Math.ceil(Math.log2(Math.max(n, 4096))); const re = new Float64Array(N), im = new Float64Array(N);
  for (let i = 0; i < n; i++) re[i] = (L[i] + R[i]) / 2 * (0.5 - 0.5 * Math.cos(2 * Math.PI * i / (n - 1)));
  fft(re, im); const mag = []; for (let k = 1; k < N / 2; k++) mag.push(Math.hypot(re[k], im[k]));
  let sw = 0, s = 0; mag.forEach((m, i) => { sw += m * (i + 1) * sr / N; s += m; });
  const peaks = []; for (let k = 2; k < mag.length - 2; k++) if (mag[k] > mag[k - 1] && mag[k] >= mag[k + 1] && mag[k] > mag[k - 2] && mag[k] >= mag[k + 2] && (k + 1) * sr / N > 60 && (k + 1) * sr / N < 3000) peaks.push([mag[k], (k + 1) * sr / N]);
  peaks.sort((a, b) => b[0] - a[0]); const top = []; for (const p of peaks) { if (top.every(q => Math.abs(Math.log2(p[1] / q[1])) > 0.08)) top.push(p); if (top.length === 3) break; }
  rows.push({ file: f, fmt: `${sr}/${bits}/${ch}ch`, dur: (n / sr * 1000).toFixed(0) + 'ms', peak: (20 * Math.log10(pk)).toFixed(1), rms: (10 * Math.log10(ss / n)).toFixed(1),
    dc: (dc / n).toExponential(0), lead: (lead / sr * 1000).toFixed(1) + 'ms', clip, mono: monoDb.toFixed(1), cent: (sw / s).toFixed(0) + 'Hz', pitches: top.map(p => noteName(p[1])).join(' '), lastSamp: Math.max(Math.abs(L[n - 1]), Math.abs(R[n - 1])).toFixed(4) });
}
console.table(rows);
