using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RiftEmulation.Backdrops
{
    /// <summary>Linear-ish float colour (sRGB values 0..1), used only while baking textures.</summary>
    internal struct Rgb
    {
        public float R, G, B;
        public Rgb(float r, float g, float b) { R = r; G = g; B = b; }
        public static Rgb From(Color c) { return new Rgb(c.R / 255f, c.G / 255f, c.B / 255f); }
        public static readonly Rgb White = new Rgb(1, 1, 1);
        public float Max { get { return Math.Max(R, Math.Max(G, B)); } }
        public static Rgb operator *(Rgb a, float k) { return new Rgb(a.R * k, a.G * k, a.B * k); }
        public static Rgb operator +(Rgb a, Rgb b) { return new Rgb(a.R + b.R, a.G + b.G, a.B + b.B); }
        public static Rgb Lerp(Rgb a, Rgb b, float t) { return new Rgb(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t); }

        /// <summary>Scales a (possibly very dark) colour so its brightest channel reaches at least <paramref name="minMax"/>.</summary>
        public Rgb Lift(float minMax)
        {
            float m = Max;
            if (m <= 0.001f) return new Rgb(minMax * 0.6f, minMax * 0.4f, minMax);
            return m >= minMax ? this : this * (minMax / m);
        }
    }

    /// <summary>Float accumulation buffer baked to frozen premultiplied BGRA bitmaps (with dithering).</summary>
    internal sealed class PixelCanvas
    {
        public readonly int W, H;
        private readonly float[] _r, _g, _b, _a;

        public PixelCanvas(int w, int h)
        {
            W = Math.Max(1, w); H = Math.Max(1, h);
            int n = W * H;
            _r = new float[n]; _g = new float[n]; _b = new float[n]; _a = new float[n];
        }

        /// <summary>Adds emitted light (col*k) and optional coverage (tints/occludes what is underneath).</summary>
        public void Add(int i, Rgb col, float k, float cover)
        {
            if (k > 0) { _r[i] += col.R * k; _g[i] += col.G * k; _b[i] += col.B * k; }
            if (cover > 0) _a[i] += cover;
        }

        public void Add(int x, int y, Rgb col, float k)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
            Add(y * W + x, col, k, 0);
        }

        /// <summary>Gaussian splat (for stars). Wraps when <paramref name="wrap"/> is true.</summary>
        public void Splat(float cx, float cy, float sigma, Rgb col, float k, bool wrap)
        {
            int r = (int)Math.Ceiling(sigma * 3.2f);
            int x0 = (int)Math.Floor(cx) - r, y0 = (int)Math.Floor(cy) - r;
            float inv = 1f / (2 * sigma * sigma);
            for (int y = y0; y <= y0 + 2 * r + 1; y++)
                for (int x = x0; x <= x0 + 2 * r + 1; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float g = (float)Math.Exp(-(dx * dx + dy * dy) * inv);
                    if (g < 0.004f) continue;
                    int xx = x, yy = y;
                    if (wrap) { xx = ((xx % W) + W) % W; yy = ((yy % H) + H) % H; }
                    Add(xx, yy, col, k * g);
                }
        }

        public BitmapSource ToBitmap() { return ToBitmap(0, W); }

        public BitmapSource ToBitmap(int x0, int w)
        {
            byte[] px = new byte[w * H * 4];
            uint s = 0x9E3779B9u ^ (uint)(x0 * 7919 + W * 31 + H);
            for (int y = 0; y < H; y++)
            {
                int row = y * W + x0, o = y * w * 4;
                for (int x = 0; x < w; x++, o += 4)
                {
                    int i = row + x;
                    float r = _r[i], g = _g[i], b = _b[i];
                    float a = Math.Max(_a[i], Math.Max(r, Math.Max(g, b)));
                    if (a > 1f) { a = 1f; }
                    if (r > a) r = a; if (g > a) g = a; if (b > a) b = a;
                    float d = (Rnd(ref s) + Rnd(ref s) - 1f);  // triangular dither, +-1 LSB
                    int a8 = Q(a, d);
                    if (a8 <= 0) continue;
                    int r8 = Math.Min(a8, Q(r, d)), g8 = Math.Min(a8, Q(g, d)), b8 = Math.Min(a8, Q(b, d));
                    px[o] = (byte)b8; px[o + 1] = (byte)g8; px[o + 2] = (byte)r8; px[o + 3] = (byte)a8;
                }
            }
            BitmapSource bmp = BitmapSource.Create(w, H, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>Splits the canvas into equal vertical strips (for the strip-warp renderer).</summary>
        public BitmapSource[] ToStrips(int count)
        {
            var res = new BitmapSource[count];
            int sw = W / count;
            for (int i = 0; i < count; i++) res[i] = ToBitmap(i * sw, sw);
            return res;
        }

        private static int Q(float v, float d)
        {
            int q = (int)(v * 255f + 0.5f + d);
            return q < 0 ? 0 : (q > 255 ? 255 : q);
        }

        private static float Rnd(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return (s >> 8) * (1f / 16777216f);
        }
    }

    internal static class Noise
    {
        public static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 0x27D4EB2Du;
                h ^= (uint)x * 0x165667B1u;
                h = ((h << 13) | (h >> 19)) * 0x9E3779B1u;
                h ^= (uint)y * 0x85EBCA77u;
                h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
                h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return (h >> 8) * (1f / 16777216f);
            }
        }

        public static float Value(float x, float y, int seed, int px, int py)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = x - xi, fy = y - yi;
            int x0 = xi, x1 = xi + 1, y0 = yi, y1 = yi + 1;
            if (px > 0) { x0 = Mod(x0, px); x1 = Mod(x1, px); }
            if (py > 0) { y0 = Mod(y0, py); y1 = Mod(y1, py); }
            float ux = fx * fx * fx * (fx * (fx * 6 - 15) + 10);
            float uy = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
            float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), d = Hash(x1, y1, seed);
            float ab = a + (b - a) * ux, cd = c + (d - c) * ux;
            return ab + (cd - ab) * uy;
        }

        /// <summary>Fractal value noise in 0..1. Periods (if &gt; 0) make it tile.</summary>
        public static float Fbm(float x, float y, int octaves, int seed, int px = 0, int py = 0)
        {
            float sum = 0, amp = 0.5f, norm = 0; int f = 1;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Value(x * f, y * f, seed + i * 101, px * f, py * f);
                norm += amp; amp *= 0.5f; f *= 2;
            }
            return sum / norm;
        }

        private static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }
    }

    internal static class Fx
    {
        public static float Smooth(float e0, float e1, float x)
        {
            float t = (x - e0) / (e1 - e0);
            t = t < 0 ? 0 : (t > 1 ? 1 : t);
            return t * t * (3 - 2 * t);
        }

        public static double Frac(double x) { return x - Math.Floor(x); }

        /// <summary>1 at the top/bottom edges, dipping to (1-depth) across the central band where cards sit.</summary>
        public static float Calm(float v, float depth)
        {
            float d = (v - 0.54f) / 0.2f;
            return 1f - depth * (float)Math.Exp(-d * d);
        }

        /// <summary>Overall brightness multiplier from intensity (0 = almost invisible).</summary>
        public static float Master(double intensity) { return (float)(0.07 + 0.93 * Math.Pow(intensity, 0.85)); }
    }

    /// <summary>
    /// A glow sprite pre-baked at N opacity levels, so per-particle fades need no PushOpacity layer.
    /// </summary>
    internal sealed class SpriteSet
    {
        private readonly BitmapSource[] _levels;

        private SpriteSet(BitmapSource[] levels) { _levels = levels; }

        public void Draw(DrawingContext dc, double cx, double cy, double size, double alpha)
        {
            int n = _levels.Length;
            int idx = (int)(alpha * n + 0.5);
            if (idx <= 0 || size <= 0.1) return;
            if (idx > n) idx = n;
            double hs = size * 0.5;
            dc.DrawImage(_levels[idx - 1], new Rect(cx - hs, cy - hs, size, size));
        }

        /// <summary>Round glow: soft halo in <paramref name="col"/> with a hot core.</summary>
        public static SpriteSet Glow(Rgb col, Rgb core, float coreAmt, float haloWidth, float master, int levels = 32, int size = 32)
        {
            return Build(levels, size, master, (dx, dy) =>
            {
                float r2 = dx * dx + dy * dy;
                if (r2 >= 1) return default(Rgb);
                float win = (1 - r2) * (1 - r2);
                float halo = (float)Math.Exp(-r2 / (haloWidth * haloWidth)) * win;
                float c = (float)Math.Exp(-r2 / 0.012f) * coreAmt;
                return col * halo + core * c;
            });
        }

        /// <summary>Four-point flare (star twinkle peak).</summary>
        public static SpriteSet Flare(Rgb col, float master, int levels = 24, int size = 48)
        {
            return Build(levels, size, master, (dx, dy) =>
            {
                float ax = Math.Abs(dx), ay = Math.Abs(dy);
                float r2 = dx * dx + dy * dy;
                if (r2 >= 1) return default(Rgb);
                float win = (1 - r2) * (1 - r2);
                float spikes = (float)(Math.Exp(-ax / 0.35) * Math.Exp(-(ay * ay) / 0.0012) + Math.Exp(-ay / 0.35) * Math.Exp(-(ax * ax) / 0.0012));
                float core = (float)Math.Exp(-r2 / 0.006) + 0.35f * (float)Math.Exp(-r2 / 0.05);
                return col * ((spikes * 0.7f + core) * win);
            });
        }

        private static SpriteSet Build(int levels, int size, float master, Func<float, float, Rgb> f)
        {
            var baseCanvas = new Rgb[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    baseCanvas[y * size + x] = f((x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1);
            var res = new BitmapSource[levels];
            for (int l = 0; l < levels; l++)
            {
                float k = (l + 1f) / levels * master;
                var pc = new PixelCanvas(size, size);
                for (int i = 0; i < baseCanvas.Length; i++) pc.Add(i, baseCanvas[i], k, 0);
                res[l] = pc.ToBitmap();
            }
            return new SpriteSet(res);
        }
    }
}
