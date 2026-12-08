// RiftEmulation audio engine - WAV decoding and load-time resampling.
#nullable enable
using System;
using System.IO;

namespace RiftEmulation.Audio
{
    /// <summary>
    /// Immutable decoded sound: interleaved stereo float at <see cref="Rate"/>.
    /// The data array carries <see cref="PadFront"/> silent frames before and <see cref="PadBack"/> after,
    /// so the mixer's 4-point interpolator never needs bounds checks.
    /// </summary>
    internal sealed class AudioClip
    {
        public const int PadFront = 2;
        public const int PadBack = 4;
        public readonly float[] Data;
        public readonly int Frames;
        public readonly int Rate;
        public readonly string Name;

        public AudioClip(float[] data, int frames, int rate, string name)
        {
            Data = data; Frames = frames; Rate = rate; Name = name;
        }

        public double DurationSeconds => Rate > 0 ? (double)Frames / Rate : 0;
    }

    internal static class WavLoader
    {
        private const long MaxFileBytes = 64L * 1024 * 1024;
        private const int MaxSeconds = 30;

        /// <summary>Loads a WAV and converts it to stereo float at <paramref name="targetRate"/>. Returns null on any failure.</summary>
        public static AudioClip? Load(string path, int targetRate, out string? error)
        {
            error = null;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) { error = "missing"; return null; }
                if (fi.Length > MaxFileBytes || fi.Length < 44) { error = "bad size"; return null; }
                byte[] bytes = File.ReadAllBytes(path);
                if (!Decode(bytes, out float[] left, out float[] right, out int frames, out int rate, out error))
                    return null;
                if (frames <= 0) { error = "empty"; return null; }

                if (targetRate > 0 && rate != targetRate)
                {
                    left = Resampler.Resample(left, frames, rate, targetRate, out int outFrames);
                    right = Resampler.Resample(right, frames, rate, targetRate, out _);
                    frames = outFrames;
                    rate = targetRate;
                }

                // De-click safety: tiny fade-in and a short fade-out at the clip edges.
                int fin = Math.Min(12, frames / 4);
                for (int i = 0; i < fin; i++) { float g = (i + 1f) / (fin + 1f); left[i] *= g; right[i] *= g; }
                int fout = Math.Min(rate / 500, frames / 4); // 2 ms
                for (int i = 0; i < fout; i++)
                {
                    float g = 0.5f + 0.5f * (float)Math.Cos(Math.PI * (i + 1) / (fout + 1));
                    int k = frames - fout + i;
                    left[k] *= g; right[k] *= g;
                }

                float[] data = new float[(frames + AudioClip.PadFront + AudioClip.PadBack) * 2];
                int o = AudioClip.PadFront * 2;
                for (int i = 0; i < frames; i++)
                {
                    float l = left[i], r = right[i];
                    if (float.IsNaN(l) || float.IsInfinity(l)) l = 0;
                    if (float.IsNaN(r) || float.IsInfinity(r)) r = 0;
                    data[o++] = Math.Clamp(l, -4f, 4f);
                    data[o++] = Math.Clamp(r, -4f, 4f);
                }
                return new AudioClip(data, frames, rate, Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        private static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        private static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));

        private static bool Tag(byte[] b, int o, string t) =>
            b[o] == t[0] && b[o + 1] == t[1] && b[o + 2] == t[2] && b[o + 3] == t[3];

        internal static bool Decode(byte[] b, out float[] left, out float[] right, out int frames, out int rate, out string? error)
        {
            left = right = Array.Empty<float>(); frames = 0; rate = 0; error = null;
            if (b.Length < 12 || !(Tag(b, 0, "RIFF") || Tag(b, 0, "RF64")) || !Tag(b, 8, "WAVE")) { error = "not RIFF/WAVE"; return false; }

            int fmtTag = -1, channels = 0, bits = 0, blockAlign = 0;
            int dataOff = -1; long dataLen = 0;
            int p = 12;
            while (p + 8 <= b.Length)
            {
                uint len = U32(b, p + 4);
                int body = p + 8;
                if (Tag(b, p, "fmt ") && len >= 16 && body + 16 <= b.Length)
                {
                    fmtTag = U16(b, body);
                    channels = U16(b, body + 2);
                    rate = (int)U32(b, body + 4);
                    blockAlign = U16(b, body + 12);
                    bits = U16(b, body + 14);
                    if (fmtTag == AudioConst.WAVE_FORMAT_EXTENSIBLE && len >= 40 && body + 40 <= b.Length)
                    {
                        // SubFormat GUID: first 2 bytes carry the real format tag.
                        fmtTag = U16(b, body + 24);
                    }
                }
                else if (Tag(b, p, "data"))
                {
                    dataOff = body;
                    dataLen = len;
                    if (len == 0xFFFFFFFF || body + (long)len > b.Length) dataLen = b.Length - body; // streaming / truncated files
                    if (fmtTag >= 0) break;
                }
                long next = (long)body + len + (len & 1);
                if (next <= p || next > int.MaxValue) break;
                p = (int)next;
            }

            if (fmtTag < 0) { error = "no fmt chunk"; return false; }
            if (dataOff < 0) { error = "no data chunk"; return false; }
            if (channels < 1 || channels > 32 || rate < 4000 || rate > 768000) { error = "bad format"; return false; }
            int bps = bits / 8;
            bool isFloat = fmtTag == AudioConst.WAVE_FORMAT_IEEE_FLOAT;
            bool isPcm = fmtTag == AudioConst.WAVE_FORMAT_PCM;
            if (!(isPcm && (bits == 8 || bits == 16 || bits == 24 || bits == 32)) && !(isFloat && (bits == 32 || bits == 64)))
            { error = "unsupported encoding tag=" + fmtTag + " bits=" + bits; return false; }
            if (blockAlign < channels * bps) blockAlign = channels * bps;

            long maxFrames = (long)rate * MaxSeconds;
            frames = (int)Math.Min(dataLen / blockAlign, maxFrames);
            left = new float[frames];
            right = new float[frames];
            int rc = channels > 1 ? 1 : 0;
            for (int f = 0; f < frames; f++)
            {
                int o = dataOff + f * blockAlign;
                left[f] = Sample(b, o, bits, isFloat);
                right[f] = rc == 0 ? left[f] : Sample(b, o + bps, bits, isFloat);
            }
            return true;
        }

        private static float Sample(byte[] b, int o, int bits, bool isFloat)
        {
            if (isFloat)
            {
                if (bits == 32) return BitConverter.ToSingle(b, o);
                return (float)BitConverter.ToDouble(b, o);
            }
            switch (bits)
            {
                case 8: return (b[o] - 128) / 128f;
                case 16: return (short)U16(b, o) / 32768f;
                case 24: return ((b[o] << 8 | b[o + 1] << 16 | b[o + 2] << 24) >> 8) / 8388608f;
                default: return (int)U32(b, o) / 2147483648f;
            }
        }
    }

    /// <summary>Offline band-limited resampler (Kaiser-windowed sinc, 24 zero crossings).</summary>
    internal static class Resampler
    {
        private const int Zero = 24;          // zero crossings per side
        private const int Oversample = 512;   // table resolution per zero crossing
        private static readonly float[] Table = BuildTable();

        private static float[] BuildTable()
        {
            const double beta = 9.0;
            int n = Zero * Oversample + 2;
            var t = new float[n];
            double i0b = BesselI0(beta);
            for (int i = 0; i < n; i++)
            {
                double u = (double)i / Oversample; // in zero-crossing units
                double s = u == 0 ? 1.0 : Math.Sin(Math.PI * u) / (Math.PI * u);
                double r = u / Zero;
                double w = r >= 1 ? 0 : BesselI0(beta * Math.Sqrt(1 - r * r)) / i0b;
                t[i] = (float)(s * w);
            }
            return t;
        }

        private static double BesselI0(double x)
        {
            double sum = 1, term = 1, q = x * x / 4;
            for (int k = 1; k < 60; k++) { term *= q / (k * k); sum += term; if (term < 1e-12 * sum) break; }
            return sum;
        }

        public static float[] Resample(float[] input, int inFrames, int inRate, int outRate, out int outFrames)
        {
            double ratio = (double)outRate / inRate;
            outFrames = (int)Math.Max(1, Math.Ceiling(inFrames * ratio));
            var output = new float[outFrames];
            double fc = Math.Min(1.0, ratio) * 0.95;          // cutoff relative to input Nyquist
            double half = Zero / fc;                            // kernel half-width in input samples
            double step = 1.0 / ratio;
            for (int n = 0; n < outFrames; n++)
            {
                double t = n * step;
                int k0 = (int)Math.Ceiling(t - half);
                int k1 = (int)Math.Floor(t + half);
                if (k0 < 0) k0 = 0;
                if (k1 > inFrames - 1) k1 = inFrames - 1;
                double acc = 0;
                for (int k = k0; k <= k1; k++)
                {
                    double pos = Math.Abs(t - k) * fc * Oversample;
                    int idx = (int)pos;
                    if (idx >= Zero * Oversample) continue;
                    double frac = pos - idx;
                    double w = Table[idx] + (Table[idx + 1] - Table[idx]) * frac;
                    acc += input[k] * w;
                }
                // Normalise against the ideal kernel sum (1/fc) so DC gain is exactly unity in the interior.
                output[n] = (float)(acc * fc);
            }
            return output;
        }
    }
}
