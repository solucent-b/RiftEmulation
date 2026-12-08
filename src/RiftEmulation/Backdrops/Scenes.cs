using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RiftEmulation.Backdrops
{
    internal sealed class SceneSpec : IEquatable<SceneSpec>
    {
        public readonly string Style;
        public readonly Color A, B, C;
        public readonly double Intensity, Speed;

        public SceneSpec(string style, Color a, Color b, Color c, double intensity, double speed)
        {
            Style = style; A = a; B = b; C = c; Intensity = intensity; Speed = speed;
        }

        public bool Equals(SceneSpec o)
        {
            return o != null && o.Style == Style && o.A == A && o.B == B && o.C == C
                && Math.Abs(o.Intensity - Intensity) < 1e-6 && Math.Abs(o.Speed - Speed) < 1e-6;
        }
        public override bool Equals(object obj) { return Equals(obj as SceneSpec); }
        public override int GetHashCode() { return Style.GetHashCode() ^ A.GetHashCode() ^ (B.GetHashCode() * 3) ^ (C.GetHashCode() * 7); }
    }

    /// <summary>
    /// One style instance. Assets (frozen bitmaps, particle tables) are baked off the UI thread in the
    /// constructor; the DrawingVisual is created on the UI thread. Every frame is a pure function of T,
    /// so pausing, resuming and cross-fading need no particle state.
    /// </summary>
    internal abstract class Scene
    {
        public readonly SceneSpec Spec;
        public DrawingVisual Visual;
        public double T = 40;          // scene time, already scaled by speed
        public double Fade, FadeFrom, FadeTo, FadeElapsed, FadeDur;
        protected readonly float Master;
        protected readonly Rgb A, B, C, ALift, Hot;

        protected Scene(SceneSpec spec)
        {
            Spec = spec;
            Master = Fx.Master(spec.Intensity);
            A = Rgb.From(spec.A); B = Rgb.From(spec.B); C = Rgb.From(spec.C);
            ALift = A.Lift(0.42f);
            Hot = Rgb.Lerp(B, Rgb.White, 0.6f);
        }

        public virtual bool Animated { get { return Spec.Speed > 1e-4; } }
        protected virtual bool AliasedEdges { get { return false; } }

        public void CreateVisual()
        {
            Visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(Visual, BitmapScalingMode.Linear);
            if (AliasedEdges) RenderOptions.SetEdgeMode(Visual, EdgeMode.Aliased);
        }

        public void Draw(double w, double h)
        {
            if (Visual == null) return;
            using (DrawingContext dc = Visual.RenderOpen())
            {
                if (w > 0 && h > 0) Render(dc, w, h, T);
            }
        }

        protected abstract void Render(DrawingContext dc, double w, double h, double t);

        public static Scene Create(SceneSpec spec, double aspect)
        {
            switch (spec.Style)
            {
                case "rift": return new RiftScene(spec, aspect);
                case "aurora": return new AuroraScene(spec, aspect);
                case "starfield": return new StarfieldScene(spec, aspect);
                case "embers": return new EmbersScene(spec, aspect);
                case "grid": return new GridScene(spec, aspect);
                case "waves": return new WavesScene(spec, aspect);
                default: return new PlainScene(spec, aspect);
            }
        }

        protected static int TexH(int tw, double aspect) { return Math.Max(16, (int)Math.Round(tw / Math.Max(0.3, aspect))); }

        /// <summary>Soft corner/edge glow used as a quiet ambient layer by several styles.</summary>
        protected BitmapSource Ambient(double aspect, Rgb tl, Rgb tr, Rgb bottom, float k, float calmDepth)
        {
            int tw = 320, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            float asp = (float)aspect;
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th, calm = Fx.Calm(v, calmDepth);
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    float n = 0.6f + 0.4f * Noise.Fbm(u * asp * 2.5f, v * 2.5f, 3, 911);
                    float g1 = G2((u - 0.0f) * asp, v - 0.0f, 0.55f);
                    float g2 = G2((u - 1.0f) * asp, v - 0.05f, 0.5f);
                    float g3 = G2((u - 0.5f) * asp * 0.55f, v - 1.08f, 0.38f);
                    Rgb col = tl * g1 + tr * g2 + bottom * g3;
                    float m = n * calm * k * Master;
                    pc.Add(y * tw + x, col, m, ALift.Max * 0.0f);
                }
            }
            return pc.ToBitmap();
        }

        protected static float G2(float dx, float dy, float s) { return (float)Math.Exp(-(dx * dx + dy * dy) / (s * s)); }
    }

    // ------------------------------------------------------------------------------------------
    // RIFT: nebula + luminous jagged seam (echoing the brand mark) + energy pulses + drifting motes.
    // ------------------------------------------------------------------------------------------
    internal sealed class RiftScene : Scene
    {
        private const int Samples = 512;
        private readonly BitmapSource _neb1, _neb2, _seamA, _seamB;
        private readonly SpriteSet _moteGold, _moteViolet, _moteHot, _pulse;
        private readonly float[] _seamX = new float[Samples + 1];
        private readonly float[] _mLife, _mPhase, _mSize, _mSpread;
        private readonly byte[] _mKind;
        private readonly int _motes;

        public RiftScene(SceneSpec spec, double aspect) : base(spec)
        {
            for (int i = 0; i <= Samples; i++) _seamX[i] = (float)SeamX(i / (double)Samples, 1);

            BuildNebulae(aspect, out _neb1, out _neb2);
            _seamA = BuildSeam(aspect, 1, 17);
            _seamB = BuildSeam(aspect, 2, 29);

            _moteGold = SpriteSet.Glow(B, Hot, 0.9f, 0.35f, Master);
            _moteViolet = SpriteSet.Glow(Rgb.Lerp(C, ALift, 0.2f), Rgb.Lerp(C, Rgb.White, 0.5f), 0.6f, 0.4f, Master);
            _moteHot = SpriteSet.Glow(Hot, Rgb.White, 1f, 0.25f, Master);
            _pulse = SpriteSet.Glow(Rgb.Lerp(B, C, 0.25f), Hot, 0.5f, 0.45f, Master, 32, 64);

            _motes = (int)(24 + 46 * spec.Intensity);
            _mLife = new float[_motes]; _mPhase = new float[_motes]; _mSize = new float[_motes]; _mSpread = new float[_motes];
            _mKind = new byte[_motes];
            for (int i = 0; i < _motes; i++)
            {
                _mLife[i] = 7f + 9f * Noise.Hash(i, 1, 501);
                _mPhase[i] = 100f * Noise.Hash(i, 2, 501);
                _mSize[i] = 7f + 15f * (float)Math.Pow(Noise.Hash(i, 3, 501), 2);
                _mSpread[i] = 0.02f + 0.11f * Noise.Hash(i, 4, 501);
                float k = Noise.Hash(i, 5, 501);
                _mKind[i] = (byte)(k < 0.55f ? 0 : (k < 0.85f ? 1 : 2));
            }
        }

        // Seam centre (fraction of width) at height fraction v: a steep S-diagonal, top-right to bottom-left,
        // with coarse jag (shared) and fine jag (per variant).
        private static double SeamX(double v, int variant)
        {
            double x = 0.70 - 0.40 * v + 0.035 * Math.Sin(2 * Math.PI * (v - 0.05));
            x += Jag(v, 26, 0.0075, 300);
            x += Jag(v, 95, 0.0014, 300 + variant * 37);
            return x;
        }

        private static double Jag(double v, int knots, double amp, int seed)
        {
            double p = (v + 0.1) * knots;
            int k = (int)Math.Floor(p);
            double f = p - k;
            double a = (Noise.Hash(k, 0, seed) - 0.5) * 2 * amp, b = (Noise.Hash(k + 1, 0, seed) - 0.5) * 2 * amp;
            return a + (b - a) * f;
        }

        private double SeamAt(double v)
        {
            double p = v * Samples;
            if (p <= 0) return _seamX[0];
            if (p >= Samples) return _seamX[Samples];
            int i = (int)p; double f = p - i;
            return _seamX[i] + (_seamX[i + 1] - _seamX[i]) * f;
        }

        private void BuildNebulae(double aspect, out BitmapSource n1, out BitmapSource n2)
        {
            int tw = 560, th = TexH(tw, aspect);
            var c1 = new PixelCanvas(tw, th);
            var c2 = new PixelCanvas(tw, th);
            float asp = (float)aspect;
            Rgb deep = ALift, cool = Rgb.Lerp(C, ALift, 0.35f);
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                float sx = (float)SeamAt(v);
                float calm = Fx.Calm(v, 0.55f);
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    float du = (u - sx) * asp;
                    float near = (float)Math.Exp(-du * du / 0.09f);
                    float near2 = (float)Math.Exp(-du * du / 0.012f);
                    float ends = Math.Max(G2((u - 0.82f) * asp, v + 0.05f, 0.55f), G2((u - 0.2f) * asp, v - 1.05f, 0.55f));
                    float px = u * asp * 1.8f, py = v * 1.8f;
                    float q1 = Noise.Fbm(px + 3.1f, py + 1.7f, 3, 11), q2 = Noise.Fbm(px - 2.3f, py + 5.2f, 3, 23);
                    float n = Noise.Fbm(px + 1.8f * q1, py + 1.8f * q2, 5, 37);
                    float cl = Fx.Smooth(0.36f, 0.78f, n);
                    float wisp = Fx.Smooth(0.52f, 0.86f, Noise.Fbm(px * 2.4f + q2 * 2.2f, py * 2.4f + q1 * 2.2f, 4, 53));
                    int i = y * tw + x;

                    float d1 = (0.15f + 0.85f * cl) * (0.2f + 0.8f * Math.Max(near, 0.85f * ends)) * calm;
                    Rgb col1 = Rgb.Lerp(deep, cool, 0.25f + 0.65f * cl * Math.Max(near, ends));
                    c1.Add(i, col1, d1 * 0.42f * Master, d1 * 0.22f * Master);

                    float d2 = (cl * 0.5f + wisp * 0.8f) * (0.25f * near + 0.75f * near2) * Fx.Calm(v, 0.6f);
                    Rgb col2 = Rgb.Lerp(C, B, 0.25f + 0.6f * wisp * near2);
                    c2.Add(i, col2, d2 * 0.33f * Master, 0);
                }
            }
            n1 = c1.ToBitmap();
            n2 = c2.ToBitmap();
        }

        private BitmapSource BuildSeam(double aspect, int variant, int seed)
        {
            int tw = 1280, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            float range = 0.2f * tw;
            float halo = 0.03f * tw, wide = 0.09f * tw;
            Rgb haloCol = Rgb.Lerp(B, C, 0.55f), body = Rgb.Lerp(B, Hot, 0.25f);
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                float xs = (float)(SeamX(v, variant) * tw);
                float slope = (float)((SeamX(v + 0.04, variant) - SeamX(v - 0.04, variant)) * tw / (0.08 * th)); // smoothed px per row
                float cos = 1f / (float)Math.Sqrt(1 + slope * slope);
                float lens = 0.55f + 0.45f * (float)Math.Sin(Math.PI * Math.Min(1, Math.Max(0, v)));
                float wob = Noise.Fbm(v * 5f, 0.37f, 3, seed);
                float width = (1.4f + 5.0f * lens * (0.35f + wob)) * (tw / 1280f);
                float bright = (0.55f + 0.45f * Noise.Fbm(v * 7f, 1.7f, 3, seed + 5));
                float cb = (v - 0.53f) / 0.17f;
                bright *= 1f - 0.5f * (float)Math.Exp(-cb * cb);
                bright *= Master;
                int xa = Math.Max(0, (int)(xs - range)), xb = Math.Min(tw - 1, (int)(xs + range));
                float coreW = 0.6f + 0.2f * width;
                for (int x = xa; x <= xb; x++)
                {
                    float d = Math.Abs(x + 0.5f - xs) * cos;
                    float win = 1f - d / range; win *= win;
                    float core = (float)Math.Exp(-(d / coreW) * (d / coreW));
                    float bd = d / width; bd *= bd;
                    float bodyK = (float)Math.Exp(-bd * bd) * 0.62f;
                    float inner = (float)Math.Exp(-Sq(d / (width * 3.2f + 5f))) * 0.42f;
                    float haloK = 1f / (1f + Sq(d / halo)) * win * 0.26f;
                    float wideK = (float)Math.Exp(-Sq(d / wide)) * 0.2f;
                    Rgb col = Hot * core + body * bodyK + B * inner + haloCol * haloK + C * wideK;
                    pc.Add(y * tw + x, col, bright, 0);
                }
            }
            // A few short cracks branching off the tear.
            for (int k = 0; k < 5; k++)
            {
                float v0 = 0.06f + 0.88f * Noise.Hash(k, variant, 700);
                float cbk = (v0 - 0.53f) / 0.2f;
                if (Math.Abs(cbk) < 0.6f) v0 = v0 < 0.53f ? v0 - 0.15f : v0 + 0.15f;
                float x0 = (float)(SeamX(v0, variant) * tw), y0 = v0 * th;
                float side = Noise.Hash(k, 9, 700) < 0.5f ? -1 : 1;
                float ang = (float)((0.35 + 0.7 * Noise.Hash(k, 10, 700)) * side);
                float len = (0.012f + 0.035f * Noise.Hash(k, 11, 700)) * tw;
                float dx = (float)Math.Cos(ang) * side, dy = (float)Math.Sin(ang) * side * 0.6f;
                float px0 = x0, py0 = y0;
                for (int sgm = 0; sgm < 4; sgm++)
                {
                    float px1 = px0 + dx * len / 4 + (Noise.Hash(k, 20 + sgm, 700) - 0.5f) * len * 0.25f;
                    float py1 = py0 + dy * len / 4 + (Noise.Hash(k, 40 + sgm, 700) - 0.5f) * len * 0.25f;
                    float taper = (1f - sgm / 4f) * 0.8f;
                    Segment(pc, px0, py0, px1, py1, taper * Master);
                    px0 = px1; py0 = py1;
                }
            }
            return pc.ToBitmap();
        }

        private void Segment(PixelCanvas pc, float x0, float y0, float x1, float y1, float k)
        {
            int pad = 8;
            int xa = Math.Max(0, (int)Math.Min(x0, x1) - pad), xb = Math.Min(pc.W - 1, (int)Math.Max(x0, x1) + pad);
            int ya = Math.Max(0, (int)Math.Min(y0, y1) - pad), yb = Math.Min(pc.H - 1, (int)Math.Max(y0, y1) + pad);
            float vx = x1 - x0, vy = y1 - y0, l2 = Math.Max(1e-3f, vx * vx + vy * vy);
            for (int y = ya; y <= yb; y++)
                for (int x = xa; x <= xb; x++)
                {
                    float px = x + 0.5f - x0, py = y + 0.5f - y0;
                    float t = Math.Max(0, Math.Min(1, (px * vx + py * vy) / l2));
                    float ex = px - vx * t, ey = py - vy * t;
                    float d2 = ex * ex + ey * ey;
                    float g = (float)Math.Exp(-d2 / 0.5f) * 0.6f + (float)Math.Exp(-d2 / 9f) * 0.18f;
                    if (g > 0.002f) pc.Add(y * pc.W + x, Rgb.Lerp(Hot, B, 0.4f), g * k, 0);
                }
        }

        private static float Sq(float x) { return x * x; }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            // Nebula layers drift slowly against each other and trade brightness.
            double ox = Math.Sin(t * 0.031) * 0.012 * w, oy = Math.Cos(t * 0.023) * 0.01 * h;
            dc.PushOpacity(0.8 + 0.2 * Math.Sin(t * 0.07));
            dc.DrawImage(_neb1, new Rect(-0.03 * w + ox, -0.03 * h + oy, 1.06 * w, 1.06 * h));
            dc.Pop();
            dc.PushOpacity(0.7 + 0.3 * Math.Sin(t * 0.09 + 2.0));
            dc.DrawImage(_neb2, new Rect(-0.03 * w - ox * 0.8, -0.03 * h - oy * 0.8, 1.06 * w, 1.06 * h));
            dc.Pop();

            // The seam breathes; two jag variants cross-fade so the tear subtly shifts.
            double breathe = 0.82 + 0.12 * Math.Sin(t * 0.55) + 0.06 * Math.Sin(t * 1.37 + 1.3);
            double mix = 0.5 + 0.5 * Math.Sin(t * 0.13);
            var full = new Rect(0, 0, w, h);
            dc.PushOpacity(breathe * (1 - mix)); dc.DrawImage(_seamA, full); dc.Pop();
            dc.PushOpacity(breathe * mix); dc.DrawImage(_seamB, full); dc.Pop();

            // Energy pulses travelling down the tear.
            for (int p = 0; p < 2; p++)
            {
                double ph = Fx.Frac(t / 13.0 + p * 0.5);
                double v = -0.08 + 1.16 * ph;
                double x = SeamAt(v) * w, y = v * h;
                double a = Math.Sin(Math.PI * ph); a *= a;
                a *= Fx.Calm((float)v, 0.65f);
                _pulse.Draw(dc, x, y, 0.16 * h, 0.55 * a);
                _moteHot.Draw(dc, x, y, 0.035 * h, 0.8 * a);
            }

            // Motes: born at the seam, drifting outward and upward, fading.
            double scale = h / 1080.0;
            for (int i = 0; i < _motes; i++)
            {
                double life = _mLife[i];
                double ph = (t + _mPhase[i]) / life;
                double cyc = Math.Floor(ph), age = ph - cyc;
                int cy = (int)cyc;
                double v = 0.02 + 0.96 * Noise.Hash(i, cy, 77);
                double side = Noise.Hash(i, cy, 91) < 0.5 ? -1 : 1;
                double ease = 1 - (1 - age) * (1 - age);
                double x = SeamAt(v) * w + side * (0.004 + _mSpread[i] * ease) * w + Math.Sin(t * 0.6 + i * 1.7) * 4 * scale;
                double y = (v - age * 0.04) * h;
                double a = Math.Sin(Math.PI * age);
                a = a * a * (0.75 + 0.25 * Math.Sin(t * 2.1 + i * 2.3)) * Fx.Calm((float)(y / h), 0.6f);
                double size = _mSize[i] * scale * (0.75 + 0.25 * a);
                SpriteSet s = _mKind[i] == 0 ? _moteGold : (_mKind[i] == 1 ? _moteViolet : _moteHot);
                s.Draw(dc, x, y, size, a);
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // Strip-warp renderer: a horizontally tiling texture drawn as skewed vertical strips so its
    // shape undulates over time (used by aurora and waves). Transforms are pooled: no per-frame allocs.
    // ------------------------------------------------------------------------------------------
    internal sealed class StripLayer
    {
        public BitmapSource[] Strips;
        public double PeriodW = 1.6, Top, Height, Scroll, Amp1, K1, W1, P1, Amp2, K2, W2, P2, Breath, BreathW, BreathP;
        private readonly MatrixTransform[] _pool = new MatrixTransform[40];
        public int Count => Strips.Length;

        public void Render(DrawingContext dc, double w, double h, double t)
        {
            if (_pool[0] == null) for (int i = 0; i < _pool.Length; i++) _pool[i] = new MatrixTransform();
            int s = Strips.Length;
            double pw = PeriodW * w, sw = pw / s;
            double x = Fx.Frac(t * Scroll / PeriodW) * pw - pw;
            double top = Top * h, hh = Height * h;
            int k = 0;
            dc.PushOpacity(1 - Breath + Breath * (0.5 + 0.5 * Math.Sin(t * BreathW + BreathP)));
            for (int n = 0; k < _pool.Length; n++)
            {
                double x0 = x + n * sw;
                if (x0 >= w) break;
                if (x0 + sw <= 0) continue;
                double d0 = Disp(x0, w, h, t), d1 = Disp(x0 + sw, w, h, t);
                double m12 = (d1 - d0) / sw;
                MatrixTransform mt = _pool[k++];
                mt.Matrix = new Matrix(1, m12, 0, 1, 0, d0 - m12 * x0);
                dc.PushTransform(mt);
                dc.DrawImage(Strips[n % s], new Rect(x0, top, sw, hh));
                dc.Pop();
            }
            dc.Pop();
        }

        private double Disp(double x, double w, double h, double t)
        {
            double u = x / w;
            return h * (Amp1 * Math.Sin(u * K1 + t * W1 + P1) + Amp2 * Math.Sin(u * K2 - t * W2 + P2));
        }
    }

    // ------------------------------------------------------------------------------------------
    // AURORA: three undulating curtains of light across the top, quiet glow below.
    // ------------------------------------------------------------------------------------------
    internal sealed class AuroraScene : Scene
    {
        private readonly StripLayer[] _ribbons;
        private readonly BitmapSource _ambient;
        protected override bool AliasedEdges { get { return true; } }

        public AuroraScene(SceneSpec spec, double aspect) : base(spec)
        {
            const double top = -0.06, height = 0.52;
            _ribbons = new[]
            {
                Ribbon(0.50f, C, ALift, 0.40f, 101, top, height),
                Ribbon(0.62f, B, C, 0.55f, 202, top, height),
                Ribbon(0.72f, Rgb.Lerp(B, Rgb.White, 0.35f), B, 0.28f, 303, top, height),
            };
            Set(_ribbons[0], 1.9, -0.010, 0.035, 0.11, 0.6, 0.12, 0.17);
            Set(_ribbons[1], 1.6, 0.014, 0.03, 0.16, 2.1, 0.13, 0.11);
            Set(_ribbons[2], 1.4, 0.021, 0.025, 0.21, 4.0, 0.1, 0.23);
            _ambient = Ambient(aspect, ALift * 0.6f, C * 0.5f, Rgb.Lerp(ALift, C, 0.3f), 0.45f, 0.6f);
        }

        private static void Set(StripLayer l, double period, double scroll, double amp, double w1, double p, double amp2, double bw)
        {
            l.PeriodW = period; l.Scroll = scroll;
            l.Amp1 = amp; l.K1 = 5.2; l.W1 = w1; l.P1 = p;
            l.Amp2 = amp * 0.45; l.K2 = 11.0; l.W2 = w1 * 1.7; l.P2 = p * 2.3;
            l.Breath = 0.35; l.BreathW = bw; l.BreathP = p;
        }

        private StripLayer Ribbon(float baseY, Rgb rim, Rgb tail, float k, int seed, double top, double height)
        {
            int tw = 1024, th = 320, period = 1;
            var pc = new PixelCanvas(tw, th);
            float p1 = Noise.Hash(1, 0, seed) * 6.28f, p2 = Noise.Hash(2, 0, seed) * 6.28f, p3 = Noise.Hash(3, 0, seed) * 6.28f;
            for (int x = 0; x < tw; x++)
            {
                float ph = 6.2831853f * x / tw;
                float yc = baseY + 0.10f * (float)Math.Sin(ph + p1) + 0.05f * (float)Math.Sin(2 * ph + p2) + 0.025f * (float)Math.Sin(3 * ph + p3);
                float stri = Fx.Smooth(0.28f, 0.78f, Noise.Fbm(x / (float)tw * 28f, 0.5f, 3, seed + 7, 28 * period, 0));
                float along = 0.2f + 0.8f * Fx.Smooth(0.3f, 0.75f, Noise.Fbm(x / (float)tw * 3f, 0.3f, 2, seed + 9, 3, 0));
                float ctint = Noise.Fbm(x / (float)tw * 2f, 0.9f, 2, seed + 11, 2, 0);
                Rgb rimC = Rgb.Lerp(rim, Rgb.Lerp(rim, tail, 0.5f), Fx.Smooth(0.4f, 0.7f, ctint));
                for (int y = 0; y < th; y++)
                {
                    float vy = (y + 0.5f) / th;
                    float d = vy - yc;
                    float inten;
                    if (d > 0) inten = (float)Math.Exp(-(d / 0.022f) * (d / 0.022f));
                    else inten = (float)Math.Exp(d / (0.12f + 0.16f * stri)) * (0.3f + 0.7f * stri);
                    inten += (float)Math.Exp(-(d / 0.009f) * (d / 0.009f)) * 0.35f * (0.5f + 0.5f * stri);
                    float win = Fx.Smooth(0f, 0.18f, vy) * (1 - Fx.Smooth(0.9f, 1f, vy));
                    float sv = (float)(top + vy * height);
                    Rgb col = Rgb.Lerp(rimC, tail, Fx.Smooth(0f, 0.3f, -d));
                    pc.Add(y * tw + x, col, inten * along * win * k * Master * Fx.Calm(sv, 0.55f), 0);
                }
            }
            return new StripLayer { Strips = pc.ToStrips(16), Top = top, Height = height };
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            dc.DrawImage(_ambient, new Rect(0, 0, w, h));
            for (int i = 0; i < _ribbons.Length; i++) _ribbons[i].Render(dc, w, h, t);
        }
    }

    // ------------------------------------------------------------------------------------------
    // WAVES: layered luminous swells along the bottom third.
    // ------------------------------------------------------------------------------------------
    internal sealed class WavesScene : Scene
    {
        private readonly StripLayer[] _layers;
        private readonly BitmapSource _ambient;
        protected override bool AliasedEdges { get { return true; } }

        public WavesScene(SceneSpec spec, double aspect) : base(spec)
        {
            _layers = new StripLayer[4];
            for (int i = 0; i < 4; i++)
            {
                float f = i / 3f;
                Rgb line = Rgb.Lerp(C, B, f);
                var l = Wave(0.22f + 0.17f * i, line, 0.12f + 0.16f * i, 0.5f + 0.25f * f, 400 + i);
                l.PeriodW = 1.2 + 0.25 * i; l.Scroll = 0.006 + 0.005 * i;
                l.Amp1 = 0.010 + 0.004 * i; l.K1 = 4.3 + i; l.W1 = 0.25 + 0.06 * i; l.P1 = i * 1.9;
                l.Amp2 = 0.005; l.K2 = 9.1 + 2 * i; l.W2 = 0.37; l.P2 = i * 0.7;
                l.Breath = 0.15; l.BreathW = 0.2 + 0.05 * i; l.BreathP = i;
                _layers[i] = l;
            }
            _ambient = Ambient(aspect, C * 0.5f, ALift * 0.6f, B * 0.25f, 0.4f, 0.6f);
        }

        private StripLayer Wave(float crestBase, Rgb line, float fillA, float k, int seed)
        {
            int tw = 1024, th = 320;
            const double top = 0.6, height = 0.42;
            var pc = new PixelCanvas(tw, th);
            float p1 = Noise.Hash(1, 0, seed) * 6.28f, p2 = Noise.Hash(2, 0, seed) * 6.28f;
            Rgb deep = ALift * 0.35f;
            for (int x = 0; x < tw; x++)
            {
                float ph = 6.2831853f * x / tw;
                float crest = (crestBase + 0.07f * (float)Math.Sin(ph * 2 + p1) + 0.03f * (float)Math.Sin(ph * 5 + p2)) * th;
                float spark = 0.45f + 0.55f * Fx.Smooth(0.3f, 0.75f, Noise.Fbm(x / (float)tw * 6f, 0.5f, 3, seed, 6, 0));
                for (int y = 0; y < th; y++)
                {
                    float d = y + 0.5f - crest;
                    float lineK = (float)Math.Exp(-(d / 1.6f) * (d / 1.6f)) * 0.9f * spark;
                    float glow = d < 0 ? (float)Math.Exp(d / 16f) * 0.22f : (float)Math.Exp(-d / 45f) * 0.3f;
                    float cover = d > 0 ? fillA * Fx.Smooth(0, 3, d) : 0;
                    float sv = (float)(top + (y + 0.5) / th * height);
                    float calm = Fx.Calm(sv, 0.5f);
                    int i = y * tw + x;
                    pc.Add(i, line, (lineK + glow * spark) * k * Master * calm, cover * Master);
                    if (cover > 0) pc.Add(i, deep, cover * Master, 0);
                }
            }
            return new StripLayer { Strips = pc.ToStrips(16), Top = top, Height = height };
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            dc.DrawImage(_ambient, new Rect(0, 0, w, h));
            for (int i = 0; i < _layers.Length; i++) _layers[i].Render(dc, w, h, t);
        }
    }

    // ------------------------------------------------------------------------------------------
    // STARFIELD: faint galactic wash, two parallax star tiles, near stars that twinkle.
    // ------------------------------------------------------------------------------------------
    internal sealed class StarfieldScene : Scene
    {
        private readonly BitmapSource _wash, _far, _mid;
        private readonly SpriteSet _starB, _starC, _flare;
        private readonly float[] _sx, _sy, _ss, _sp;
        private readonly int _near;
        private const int FarTile = 1024, MidTile = 896;

        public StarfieldScene(SceneSpec spec, double aspect) : base(spec)
        {
            float asp = (float)aspect;
            int tw = 400, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    // diagonal band through the upper half
                    float dist = (v - (0.08f + 0.42f * u)) / 0.16f;
                    float band = (float)Math.Exp(-dist * dist);
                    float n = Fx.Smooth(0.3f, 0.8f, Noise.Fbm(u * asp * 3f, v * 3f, 5, 61));
                    float low = G2((u - 0.1f) * asp, v - 1.0f, 0.5f);
                    Rgb col = Rgb.Lerp(ALift, C, n * 0.7f) * (band * (0.3f + 0.7f * n)) + B * (low * 0.25f * n);
                    pc.Add(y * tw + x, col, 0.5f * Master * Fx.Calm(v, 0.5f), 0);
                }
            }
            _wash = pc.ToBitmap();
            _far = StarTile(FarTile, 700, 0.55f, 0.9f, 0.55f, 71);
            _mid = StarTile(MidTile, 130, 0.8f, 1.25f, 0.85f, 83);

            Rgb wb = Rgb.Lerp(Rgb.White, B, 0.35f), wc = Rgb.Lerp(Rgb.White, C, 0.45f);
            _starB = SpriteSet.Glow(wb, Rgb.White, 1f, 0.22f, Master);
            _starC = SpriteSet.Glow(wc, Rgb.White, 1f, 0.22f, Master);
            _flare = SpriteSet.Flare(Rgb.Lerp(Rgb.White, B, 0.2f), Master);
            _near = (int)(22 + 30 * spec.Intensity);
            _sx = new float[_near]; _sy = new float[_near]; _ss = new float[_near]; _sp = new float[_near];
            for (int i = 0; i < _near; i++)
            {
                _sx[i] = Noise.Hash(i, 1, 97); _sy[i] = Noise.Hash(i, 2, 97);
                _ss[i] = 6 + 8 * Noise.Hash(i, 3, 97); _sp[i] = 6.28f * Noise.Hash(i, 4, 97);
            }
        }

        private BitmapSource StarTile(int size, int count, float s0, float s1, float bright, int seed)
        {
            var pc = new PixelCanvas(size, size);
            Rgb wb = Rgb.Lerp(Rgb.White, B, 0.3f), wc = Rgb.Lerp(Rgb.White, C, 0.5f);
            for (int i = 0; i < count; i++)
            {
                float x = Noise.Hash(i, 1, seed) * size, y = Noise.Hash(i, 2, seed) * size;
                float r = Noise.Hash(i, 3, seed);
                float sig = s0 + (s1 - s0) * r;
                float b = bright * (0.3f + 0.7f * Noise.Hash(i, 4, seed));
                Rgb col = Noise.Hash(i, 5, seed) < 0.5f ? wb : wc;
                pc.Splat(x, y, sig, col, b * Master * 1.6f, true);
            }
            return pc.ToBitmap();
        }

        private static void Tile(DrawingContext dc, BitmapSource tile, int size, double w, double h, double ox, double oy)
        {
            double sx = ox - Math.Floor(ox / size) * size - size, sy = oy - Math.Floor(oy / size) * size - size;
            for (double y = sy; y < h; y += size)
                for (double x = sx; x < w; x += size)
                    if (x + size > 0 && y + size > 0) dc.DrawImage(tile, new Rect(x, y, size, size));
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            double ox = Math.Sin(t * 0.02) * 0.01 * w;
            dc.DrawImage(_wash, new Rect(-0.02 * w + ox, -0.02 * h, 1.04 * w, 1.04 * h));
            Tile(dc, _far, FarTile, w, h, -t * 4.0, -t * 1.3);
            Tile(dc, _mid, MidTile, w, h, -t * 9.0, -t * 2.9);
            double scale = h / 1080.0;
            for (int i = 0; i < _near; i++)
            {
                double x = _sx[i] * (w + 80) - t * 18.0, y = _sy[i] * (h + 80) - t * 5.8;
                x = x - Math.Floor(x / (w + 80)) * (w + 80) - 40;
                y = y - Math.Floor(y / (h + 80)) * (h + 80) - 40;
                double calm = Fx.Calm((float)(y / h), 0.45f);
                double tw = 0.7 + 0.3 * Math.Sin(t * (0.8 + _sp[i] * 0.2) + _sp[i]);
                double size = _ss[i] * scale;
                (i % 3 == 0 ? _starC : _starB).Draw(dc, x, y, size, tw * calm);
                double burst = Math.Sin(t * 0.21 + _sp[i] * 3.1);
                if (burst > 0.93)
                {
                    double f = (burst - 0.93) / 0.07;
                    _flare.Draw(dc, x, y, size * 3.2, f * f * calm);
                }
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // EMBERS: warm breathing glow at the bottom, sparks rising and fading, a few soft bokeh.
    // ------------------------------------------------------------------------------------------
    internal sealed class EmbersScene : Scene
    {
        private readonly BitmapSource _glow;
        private readonly SpriteSet _eB, _eC, _eHot, _bokeh;
        private readonly float[] _sp, _ph, _sz, _sw;
        private readonly int _n;

        public EmbersScene(SceneSpec spec, double aspect) : base(spec)
        {
            float asp = (float)aspect;
            int tw = 320, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    float n = 0.55f + 0.45f * Noise.Fbm(u * asp * 3f, v * 2f, 4, 131);
                    float rise = (float)Math.Exp(-(1 - v) / 0.22f);
                    float centre = (float)Math.Exp(-Math.Pow((u - 0.5f) / 0.45f, 2));
                    Rgb col = Rgb.Lerp(C, B, centre) * (rise * n) + ALift * (0.35f * (float)Math.Exp(-(1 - v) / 0.5f));
                    float top = G2((u - 0.95f) * asp, v + 0.05f, 0.45f);
                    col = col + C * (top * 0.25f * n);
                    pc.Add(y * tw + x, col, 0.55f * Master * Fx.Calm(v, 0.5f), 0);
                }
            }
            _glow = pc.ToBitmap();
            _eB = SpriteSet.Glow(B, Hot, 1f, 0.5f, Master);
            _eC = SpriteSet.Glow(C, Rgb.Lerp(C, Rgb.White, 0.5f), 1f, 0.5f, Master);
            _eHot = SpriteSet.Glow(Hot, Rgb.White, 1f, 0.4f, Master);
            _bokeh = SpriteSet.Glow(Rgb.Lerp(B, C, 0.4f), Rgb.Lerp(B, C, 0.4f), 0f, 0.6f, Master * 0.5f);
            _n = (int)(36 + 84 * spec.Intensity);
            _sp = new float[_n]; _ph = new float[_n]; _sz = new float[_n]; _sw = new float[_n];
            for (int i = 0; i < _n; i++)
            {
                _sp[i] = 0.035f + 0.06f * Noise.Hash(i, 1, 141);
                _ph[i] = 100 * Noise.Hash(i, 2, 141);
                _sz[i] = 10 + 18 * (float)Math.Pow(Noise.Hash(i, 3, 141), 2);
                _sw[i] = 8 + 30 * Noise.Hash(i, 4, 141);
            }
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            dc.PushOpacity(0.8 + 0.2 * Math.Sin(t * 0.45) * Math.Sin(t * 0.17 + 1));
            dc.DrawImage(_glow, new Rect(-0.02 * w + Math.Sin(t * 0.05) * 0.015 * w, 0, 1.04 * w, h));
            dc.Pop();
            double scale = h / 1080.0;
            // bokeh: big, slow, faint
            for (int i = 0; i < 8; i++)
            {
                double ph = Fx.Frac((t * 0.012 * (1 + i * 0.13)) + i * 0.37);
                double x = (Noise.Hash(i, (int)Math.Floor(t * 0.012 * (1 + i * 0.13) + i * 0.37), 151) * 1.1 - 0.05) * w;
                double y = (1.1 - ph * 1.25) * h;
                double a = Math.Sin(Math.PI * ph) * Fx.Calm((float)(y / h), 0.6f);
                _bokeh.Draw(dc, x, y, (60 + 50 * Noise.Hash(i, 9, 151)) * scale, a * 0.5);
            }
            for (int i = 0; i < _n; i++)
            {
                double travel = 0.85;
                double life = travel / _sp[i];
                double p = (t + _ph[i]) / life, cyc = Math.Floor(p), age = p - cyc;
                double x0 = Noise.Hash(i, (int)cyc, 161) * 1.1 - 0.05;
                double y = (1.04 - age * travel) * h;
                double x = x0 * w + Math.Sin(t * 0.7 + i * 1.3) * _sw[i] * scale + age * 40 * scale;
                double a = Math.Min(1, age * 8) * (1 - age * age);
                a *= 0.65 + 0.35 * Math.Sin(t * 5.0 + i * 2.9);
                a *= Fx.Calm((float)(y / h), 0.45f);
                double size = _sz[i] * scale * (0.6 + 0.4 * (1 - age));
                SpriteSet s = i % 7 == 0 ? _eHot : (i % 3 == 0 ? _eC : _eB);
                s.Draw(dc, x, y, size, a);
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // GRID: perspective floor grid gliding toward the viewer under a glowing horizon.
    // ------------------------------------------------------------------------------------------
    internal sealed class GridScene : Scene
    {
        private readonly BitmapSource _sky;
        private readonly Color _lineCol;
        private Pen _pen, _glowPen, _horizonPen;
        private double _penW, _penH;
        private const double Horizon = 0.72;

        public GridScene(SceneSpec spec, double aspect) : base(spec)
        {
            float asp = (float)aspect;
            int tw = 400, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            float vh = (float)Horizon;
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    float d = v - vh;
                    float centre = 0.5f + 0.5f * (float)Math.Exp(-Math.Pow((u - 0.5f) / 0.4f, 2));
                    float line = (float)Math.Exp(-(d / 0.006f) * (d / 0.006f)) * 0.3f;
                    float band = (float)Math.Exp(-(d / 0.05f) * (d / 0.05f)) * 0.35f;
                    float sky = d < 0 ? (float)Math.Exp(d / 0.22f) * 0.35f : (float)Math.Exp(-d / 0.1f) * 0.25f;
                    float n = 0.7f + 0.3f * Noise.Fbm(u * asp * 3f, v * 4f, 3, 171);
                    Rgb col = Rgb.Lerp(B, Hot, 0.3f) * (line * centre) + B * (band * centre) + Rgb.Lerp(C, ALift, 0.4f) * (sky * n);
                    col = col + ALift * (0.3f * (float)Math.Pow(1 - v, 3));
                    pc.Add(y * tw + x, col, 0.6f * Master * Fx.Calm(v, 0.35f), 0);
                }
            }
            _sky = pc.ToBitmap();
            Rgb lc = Rgb.Lerp(C, B, 0.35f);
            _lineCol = Color.FromRgb((byte)(lc.R * 255), (byte)(lc.G * 255), (byte)(lc.B * 255));
        }

        private void EnsurePens(double w, double h)
        {
            if (_pen != null && _penW == w && _penH == h) return;
            _penW = w; _penH = h;
            double yh = Horizon * h;
            Pen Make(double width, double peak)
            {
                byte m(double a) => (byte)Math.Round(255 * Math.Min(1, a * Master));
                var br = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, yh), EndPoint = new Point(0, h) };
                br.GradientStops.Add(new GradientStop(Color.FromArgb(0, _lineCol.R, _lineCol.G, _lineCol.B), 0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(m(peak * 0.15), _lineCol.R, _lineCol.G, _lineCol.B), 0.3));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(m(peak), _lineCol.R, _lineCol.G, _lineCol.B), 1));
                br.Freeze();
                var p = new Pen(br, width); p.Freeze();
                return p;
            }
            _pen = Make(1.3 * h / 1080, 0.75);
            _glowPen = Make(6 * h / 1080, 0.16);
            var hb = new SolidColorBrush(Color.FromArgb((byte)(60 * Master), _lineCol.R, _lineCol.G, _lineCol.B)); hb.Freeze();
            _horizonPen = new Pen(hb, 1.0); _horizonPen.Freeze();
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            EnsurePens(w, h);
            dc.PushOpacity(0.85 + 0.15 * Math.Sin(t * 0.3));
            dc.DrawImage(_sky, new Rect(0, 0, w, h));
            dc.Pop();
            double yh = Horizon * h;
            double vx = w * (0.5 + 0.025 * Math.Sin(t * 0.045));
            double spacing = 0.1 * w;
            double cam = Math.Sin(t * 0.06) * spacing * 0.6;
            for (int k = -12; k <= 12; k++)
            {
                double xb = vx + k * spacing * 1.6 - cam;
                var a = new Point(vx, yh);
                var b = new Point(xb, h);
                dc.DrawLine(_pen, a, b);
            }
            double scroll = Fx.Frac(t * 0.32);
            for (int i = 0; i < 26; i++)
            {
                double z = i + 1 - scroll;
                if (z < 0.6) continue;
                double y = yh + (h - yh) * 0.6 / z;
                if (y > h + 4) continue;
                var a = new Point(0, y); var b = new Point(w, y);
                if (z < 5) dc.DrawLine(_glowPen, a, b);
                dc.DrawLine(_pen, a, b);
            }
            dc.DrawLine(_horizonPen, new Point(0, yh), new Point(w, yh));
        }
    }

    // ------------------------------------------------------------------------------------------
    // PLAIN: static soft multi-stop glow; drawn once, no ongoing cost.
    // ------------------------------------------------------------------------------------------
    internal sealed class PlainScene : Scene
    {
        private readonly BitmapSource _tex;
        public override bool Animated { get { return false; } }

        public PlainScene(SceneSpec spec, double aspect) : base(spec)
        {
            float asp = (float)aspect;
            int tw = 640, th = TexH(tw, aspect);
            var pc = new PixelCanvas(tw, th);
            for (int y = 0; y < th; y++)
            {
                float v = (y + 0.5f) / th;
                for (int x = 0; x < tw; x++)
                {
                    float u = (x + 0.5f) / tw;
                    Rgb col = C * (0.26f * G2(u * asp * 0.8f, v, 0.7f))
                            + B * (0.14f * G2((u - 1) * asp * 0.8f, v - 0.1f, 0.55f))
                            + Rgb.Lerp(ALift, C, 0.3f) * (0.4f * G2((u - 0.6f) * asp * 0.6f, v - 1.1f, 0.6f))
                            + ALift * (0.12f * (1 - v));
                    pc.Add(y * tw + x, col, Master * Fx.Calm(v, 0.5f), 0);
                }
            }
            _tex = pc.ToBitmap();
        }

        protected override void Render(DrawingContext dc, double w, double h, double t)
        {
            dc.DrawImage(_tex, new Rect(0, 0, w, h));
        }
    }
}
