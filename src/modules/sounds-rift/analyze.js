'use strict';
// Numerical QA for a sound pack folder: prints a table and (optionally) renders waveform/spectrogram contact sheets.
// Usage: node analyze.js <packDir> [pngOutDir]
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');
const { kWeight } = require('./dsp');

const dir = process.argv[2] || path.resolve(__dirname, '..', '..', '..', 'sounds', 'rift');
const pngDir = process.argv[3] || null;

function readWav(file) {
  const b = fs.readFileSync(file);
  if (b.toString('ascii', 0, 4) !== 'RIFF' || b.toString('ascii', 8, 12) !== 'WAVE') throw new Error('not wav');
  let p = 12, fmt = null, data = null;
  while (p + 8 <= b.length) {
    const id = b.toString('ascii', p, p + 4), sz = b.readUInt32LE(p + 4);
    if (id === 'fmt ') fmt = { tag: b.readUInt16LE(p + 8), ch: b.readUInt16LE(p + 10), sr: b.readUInt32LE(p + 12), bits: b.readUInt16LE(p + 22) };
    if (id === 'data') data = b.subarray(p + 8, p + 8 + sz);
    p += 8 + sz + (sz & 1);
  }
  const n = data.length / 4, L = new Float64Array(n), R = new Float64Array(n), Li = new Int16Array(n), Ri = new Int16Array(n);
  for (let i = 0; i < n; i++) { Li[i] = data.readInt16LE(i * 4); Ri[i] = data.readInt16LE(i * 4 + 2); L[i] = Li[i] / 32768; R[i] = Ri[i] / 32768; }
  return { fmt, n, L, R, Li, Ri };
}

function fft(re, im) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) { let bit = n >> 1; for (; j & bit; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; } }
  for (let len = 2; len <= n; len <<= 1) {
    const ang = -2 * Math.PI / len, wr = Math.cos(ang), wi = Math.sin(ang);
    for (let i = 0; i < n; i += len) {
      let cr = 1, ci = 0;
      for (let k = 0; k < len / 2; k++) {
        const ar = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci, ai = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr;
        re[i + k + len / 2] = re[i + k] - ar; im[i + k + len / 2] = im[i + k] - ai; re[i + k] += ar; im[i + k] += ai;
        const t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
      }
    }
  }
}

const db = (x) => 20 * Math.log10(Math.max(x, 1e-12));
const NOTES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
function noteName(f) { const m = 69 + 12 * Math.log2(f / 440); const r = Math.round(m); const c = Math.round((m - r) * 100); return `${NOTES[r % 12]}${Math.floor(r / 12) - 1}${c >= 0 ? '+' : ''}${c}`; }

function loudWin(kl, kr, w, pad) {
  const n = kl.length; const W = pad ? w : Math.min(n, w);
  let acc = 0, best = 0;
  for (let i = 0; i < n; i++) { acc += kl[i] * kl[i] + kr[i] * kr[i]; if (i >= W) acc -= kl[i - W] * kl[i - W] + kr[i - W] * kr[i - W]; if (i >= Math.min(W, n) - 1 && acc > best) best = acc; }
  return -0.691 + 10 * Math.log10(Math.max(best / W, 1e-20));
}

function truePeak(x) { // 4x oversampled (windowed-sinc, 32 taps) estimate
  let pk = 0; const T = 16;
  for (let i = 0; i < x.length; i++) {
    pk = Math.max(pk, Math.abs(x[i]));
    for (let ph = 1; ph < 4; ph++) {
      const frac = ph / 4; let s = 0;
      for (let k = -T + 1; k <= T; k++) {
        const j = i + k; if (j < 0 || j >= x.length) continue;
        const d = k - frac; const w = 0.5 + 0.5 * Math.cos(Math.PI * d / T);
        s += x[j] * (Math.sin(Math.PI * d) / (Math.PI * d)) * w;
      }
      pk = Math.max(pk, Math.abs(s));
    }
  }
  return pk;
}

function analyze(file) {
  const w = readWav(file), { n, L, R } = w, sr = w.fmt.sr;
  const mono = new Float64Array(n); for (let i = 0; i < n; i++) mono[i] = (L[i] + R[i]) / 2;
  let pk = 0, ss = 0, sl = 0, sr2 = 0, slr = 0, ml = 0, mr = 0, clip = 0, mss = 0;
  for (let i = 0; i < n; i++) {
    pk = Math.max(pk, Math.abs(L[i]), Math.abs(R[i]));
    ss += L[i] * L[i] + R[i] * R[i]; ml += L[i]; mr += R[i];
    sl += L[i] * L[i]; sr2 += R[i] * R[i]; slr += L[i] * R[i]; mss += mono[i] * mono[i];
    if (Math.abs(w.Li[i]) >= 32767 || Math.abs(w.Ri[i]) >= 32767) clip++;
  }
  const thr = Math.pow(10, -60 / 20);
  let lead = n; for (let i = 0; i < n; i++) if (Math.abs(L[i]) > thr || Math.abs(R[i]) > thr) { lead = i; break; }
  const lastMs = Math.round(sr * 0.001); let endPk = 0; for (let i = n - lastMs; i < n; i++) endPk = Math.max(endPk, Math.abs(L[i]), Math.abs(R[i]));
  let pre = 0; for (let i = n - Math.round(sr * 0.012); i < n - Math.round(sr * 0.008); i++) pre = Math.max(pre, Math.abs(L[i]), Math.abs(R[i]));
  // biggest sample-to-sample jump (click indicator) relative to peak
  let jump = 0; for (let i = 1; i < n; i++) jump = Math.max(jump, Math.abs(L[i] - L[i - 1]), Math.abs(R[i] - R[i - 1]));
  const kl = kWeight(L), kr = kWeight(R);
  // spectrum
  const N = 8192, hop = 1024; const pow = new Float64Array(N / 2);
  const win = new Float64Array(N); for (let i = 0; i < N; i++) win[i] = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / N);
  for (let s = 0; s < Math.max(1, n - N / 2); s += hop) {
    const re = new Float64Array(N), im = new Float64Array(N);
    for (let i = 0; i < N; i++) { const j = s + i - N / 2; re[i] = j >= 0 && j < n ? mono[j] * win[i] : 0; }
    fft(re, im);
    for (let k = 0; k < N / 2; k++) pow[k] += re[k] * re[k] + im[k] * im[k];
  }
  let cn = 0, cd = 0; for (let k = 1; k < N / 2; k++) { const f = k * sr / N; const m = Math.sqrt(pow[k]); cn += f * m; cd += m; }
  const peaks = [];
  for (let k = 3; k < N / 2 - 1; k++) {
    const f = k * sr / N; if (f < 55 || f > 12000) continue;
    if (pow[k] > pow[k - 1] && pow[k] >= pow[k + 1] && pow[k] > pow[k - 2] && pow[k] >= pow[k + 2]) {
      const a = Math.log(pow[k - 1] + 1e-30), b = Math.log(pow[k] + 1e-30), c = Math.log(pow[k + 1] + 1e-30);
      const d = 0.5 * (a - c) / (a - 2 * b + c);
      peaks.push({ f: (k + d) * sr / N, p: pow[k] });
    }
  }
  peaks.sort((x, y) => y.p - x.p);
  const chosen = [];
  for (const p of peaks) { if (chosen.every((c) => Math.abs(1200 * Math.log2(p.f / c.f)) > 80)) chosen.push(p); if (chosen.length >= 3) break; }
  const tp = Math.max(truePeak(L), truePeak(R));
  return {
    fmt: `${w.fmt.sr}/${w.fmt.bits}/${w.fmt.ch}ch/${w.fmt.tag === 1 ? 'PCM' : 'tag' + w.fmt.tag}`,
    durMs: n / sr * 1000, peak: db(pk), tpk: db(tp), rms: db(Math.sqrt(ss / (2 * n))),
    l200: loudWin(kl, kr, Math.round(0.2 * sr), false), lm: loudWin(kl, kr, Math.round(0.4 * sr), true),
    dc: Math.max(Math.abs(ml / n), Math.abs(mr / n)), leadMs: lead / sr * 1000, endDb: db(endPk), preEndDb: db(pre), clip,
    jumpRel: db(jump / pk), centroid: cn / cd, pitches: chosen.map((c) => noteName(c.f)),
    corr: slr / Math.sqrt(sl * sr2), monoDb: 10 * Math.log10(mss / (ss / 2)),
    data: { L, R, mono, n, sr },
  };
}

// ---------- PNG rendering ----------
function crc32(buf) { let c, crc = 0xffffffff; for (let n = 0; n < buf.length; n++) { c = (crc ^ buf[n]) & 0xff; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crc = (crc >>> 8) ^ c; } return (crc ^ 0xffffffff) >>> 0; }
function png(w, h, rgb) {
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 3 + 1)] = 0; rgb.copy(raw, y * (w * 3 + 1) + 1, y * w * 3, (y + 1) * w * 3); }
  const chunk = (t, d) => { const l = Buffer.alloc(4); l.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const c = Buffer.alloc(4); c.writeUInt32BE(crc32(td)); return Buffer.concat([l, td, c]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
function colormap(v) { // 0..1 -> dark purple -> magenta -> gold -> white
  const stops = [[8, 4, 20], [70, 20, 110], [180, 50, 140], [240, 170, 50], [255, 250, 220]];
  v = Math.max(0, Math.min(1, v)) * (stops.length - 1); const i = Math.min(stops.length - 2, Math.floor(v)), f = v - i;
  return stops[i].map((c, k) => Math.round(c + (stops[i + 1][k] - c) * f));
}
function drawPanel(img, W, ox, oy, pw, ph, d, maxMs) {
  const set = (x, y, c) => { if (x < 0 || y < 0 || x >= pw || y >= ph) return; const o = ((oy + y) * W + ox + x) * 3; img[o] = c[0]; img[o + 1] = c[1]; img[o + 2] = c[2]; };
  for (let y = 0; y < ph; y++) for (let x = 0; x < pw; x++) set(x, y, [16, 14, 24]);
  const wh = 90; const { L, R, mono, n, sr } = d;
  // time axis shared across panels: maxMs spans full width
  const spp = (maxMs / 1000 * sr) / pw;
  for (let x = 0; x < pw; x++) {
    const a = Math.floor(x * spp), b = Math.floor((x + 1) * spp);
    if (a >= n) { set(x, wh / 2, [40, 40, 50]); continue; }
    for (const [ch, col, off] of [[L, [240, 190, 70], 0], [R, [160, 110, 240], 0]]) {
      let mn = 1, mx = -1; for (let i = a; i < Math.min(b + 1, n); i++) { mn = Math.min(mn, ch[i]); mx = Math.max(mx, ch[i]); }
      for (let y = Math.round(wh / 2 - mx * wh / 2); y <= Math.round(wh / 2 - mn * wh / 2); y++) set(x, y + off, col);
    }
    // -3 / -14 dBFS guide ticks
    if (x % 6 === 0) for (const lv of [0.708, 0.2]) { set(x, Math.round(wh / 2 - lv * wh / 2), [90, 90, 90]); set(x, Math.round(wh / 2 + lv * wh / 2), [90, 90, 90]); }
  }
  // spectrogram (log freq 40 Hz .. 20 kHz), same time axis
  const sh = ph - wh - 4, N = 1024, win = new Float64Array(N);
  for (let i = 0; i < N; i++) win[i] = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / N);
  for (let x = 0; x < pw; x++) {
    const c = Math.floor((x + 0.5) * spp); if (c >= n) continue;
    const re = new Float64Array(N), im = new Float64Array(N);
    for (let i = 0; i < N; i++) { const j = c + i - N / 2; re[i] = j >= 0 && j < n ? mono[j] * win[i] : 0; }
    fft(re, im);
    for (let y = 0; y < sh; y++) {
      const f = 40 * Math.pow(20000 / 40, 1 - y / sh); const k = f * N / sr; const k0 = Math.floor(k), fr = k - k0;
      const m0 = Math.hypot(re[k0], im[k0]), m1 = Math.hypot(re[k0 + 1] || 0, im[k0 + 1] || 0);
      const v = (db((m0 * (1 - fr) + m1 * fr) / (N / 4)) + 90) / 80;
      set(x, wh + 4 + y, colormap(v));
    }
  }
  // octave lines at D notes
  for (const f of [73.42, 146.83, 293.66, 587.33, 1174.66, 2349.3, 4698.6]) { const y = Math.round(sh * (1 - Math.log(f / 40) / Math.log(20000 / 40))); for (let x = 0; x < pw; x += 4) set(x, wh + 4 + y, [70, 200, 200]); }
}

function main() {
  const files = fs.readdirSync(dir).filter((f) => f.endsWith('.wav')).sort();
  const rows = files.map((f) => ({ name: f.replace('.wav', ''), ...analyze(path.join(dir, f)) }));
  const head = ['file', 'format', 'dur ms', 'peak', 'tpk', 'rms', 'LU200', 'LU-M', 'DC', 'lead', 'end1ms', 'clip', 'maxjmp', 'centroid', 'pitches (top3)', 'L/R r', 'mono'];
  const lines = rows.map((r) => [r.name, r.fmt, r.durMs.toFixed(0), r.peak.toFixed(1), r.tpk.toFixed(1), r.rms.toFixed(1), r.l200.toFixed(1), r.lm.toFixed(1), r.dc.toExponential(0), r.leadMs.toFixed(2), r.endDb.toFixed(0), String(r.clip), r.jumpRel.toFixed(0), r.centroid.toFixed(0), r.pitches.join(' '), r.corr.toFixed(2), r.monoDb.toFixed(1)]);
  const widths = head.map((h, i) => Math.max(h.length, ...lines.map((l) => l[i].length)));
  const fmtRow = (r) => '| ' + r.map((c, i) => c.padEnd(widths[i])).join(' | ') + ' |';
  console.log(fmtRow(head)); console.log('|' + widths.map((w) => '-'.repeat(w + 2)).join('|') + '|');
  lines.forEach((l) => console.log(fmtRow(l)));
  console.log('\npeak/tpk/rms/end1ms in dBFS; LU200 = max K-weighted loudness over 200 ms window (LUFS); LU-M = max momentary (400 ms, zero-padded);');
  console.log('lead = ms before first sample > -60 dBFS; maxjmp = largest sample-to-sample step rel. to peak (dB); mono = mono-sum power vs stereo (dB, 0 = fully mono-compatible).');
  if (fs.existsSync(path.join(dir, 'pack.json'))) console.log('pack.json:', JSON.stringify(JSON.parse(fs.readFileSync(path.join(dir, 'pack.json'), 'utf8'))));
  if (pngDir) {
    fs.mkdirSync(pngDir, { recursive: true });
    const groups = [rows.filter((r) => r.durMs <= 300), rows.filter((r) => r.durMs > 300)];
    groups.forEach((g, gi) => {
      const pw = 620, ph = 250, cols = 2, rowsN = Math.ceil(g.length / cols), W = cols * (pw + 6), H = rowsN * (ph + 6);
      const img = Buffer.alloc(W * H * 3);
      const maxMs = Math.max(...g.map((r) => r.durMs));
      g.forEach((r, i) => drawPanel(img, W, (i % cols) * (pw + 6), Math.floor(i / cols) * (ph + 6), pw, ph, r.data, maxMs));
      const out = path.join(pngDir, `sheet${gi + 1}.png`);
      fs.writeFileSync(out, png(W, H, img));
      console.log(`${out}: ${g.map((r) => r.name).join(', ')} (row-major, 2 cols, time axis 0..${maxMs.toFixed(0)} ms)`);
    });
  }
}
main();
