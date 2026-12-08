using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RiftEmulation
{
    /// <summary>Generated cover tiles and theme swatches. Entirely original artwork: gradients, a light seam, typography.</summary>
    public static class CoverArt
    {
        public const int PixelW = 560, PixelH = 760; // 2x the on-screen card (280 x 380)

        private static readonly Dictionary<string, BitmapSource> Cache = new();

        public static int StableHash(string s)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in s) h = h * 31 + c;
                return h & 0x7FFFFFFF;
            }
        }

        public static BitmapSource? LoadImage(string path)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = PixelW;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        /// <summary>A cover in the active theme's colours for this system.</summary>
        public static BitmapSource Generate(string title, string system, ThemeDef theme)
        {
            string key = theme.Signature + "\u0001" + system + "\u0001" + title;
            if (Cache.TryGetValue(key, out var hit)) return hit;
            if (Cache.Count > 400) Cache.Clear();

            const double W = PixelW, H = PixelH, pad = 46;
            var (ca, cb) = theme.SystemGradient(system);
            int seed = StableHash(title);
            var rnd = new Random(seed);

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var rect = new Rect(0, 0, W, H);
                // Base: the system's two colours, sinking into the theme's darkest tone at the bottom.
                dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Mix(ca, Colors.White, 0.08), 0.0),
                    new GradientStop(ca, 0.18),
                    new GradientStop(cb, 0.62),
                    new GradientStop(Mix(cb, theme.Bg0, 0.55), 1.0),
                }, new Point(0.1, 0), new Point(0.75, 1)), null, rect);

                // The rift: a gently bent seam of light crossing the tile; its angle and height vary per title.
                double y0 = H * (0.12 + rnd.NextDouble() * 0.16);
                double y1 = H * (0.40 + rnd.NextDouble() * 0.18);
                bool flip = (seed & 1) == 0;
                Point p0 = new(flip ? -20 : W + 20, y0), p3 = new(flip ? W + 20 : -20, y1);
                Point p1 = new(W * 0.38, y0 + (y1 - y0) * 0.1 + 40), p2 = new(W * 0.62, y1 - 60);
                var seam = new PathGeometry(new[] { new PathFigure(p0, new[] { new BezierSegment(p1, p2, p3, true) }, false) });
                seam.Freeze();
                Color hi = theme.PrimaryHi, pr = theme.Primary;

                // Light spilling out of the seam.
                var spill = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(WithAlpha(theme.Glow, 0), 0.0),
                    new GradientStop(WithAlpha(theme.Glow, 60), 0.5),
                    new GradientStop(WithAlpha(theme.Glow, 0), 1.0),
                }, new Point(0, (y0 + y1) / 2 / H - 0.2), new Point(0, (y0 + y1) / 2 / H + 0.2));
                foreach (var (w, a) in new[] { (120.0, 16), (60.0, 26), (26.0, 48), (10.0, 110) })
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(WithAlpha(pr, (byte)a)), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, seam);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(WithAlpha(hi, 235)), 3.2), seam);
                dc.DrawRectangle(spill, null, rect);

                // Faint dust of light near the seam.
                for (int i = 0; i < 26; i++)
                {
                    double t = rnd.NextDouble();
                    double x = W * t;
                    double y = y0 + (y1 - y0) * t + (rnd.NextDouble() - 0.5) * 220;
                    double r = 1.2 + rnd.NextDouble() * 2.6;
                    dc.DrawEllipse(new SolidColorBrush(WithAlpha(i % 3 == 0 ? hi : Colors.White, (byte)(40 + rnd.Next(90)))), null, new Point(x, y), r, r);
                }

                // Darken the lower part so the title always reads.
                dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(WithAlpha(theme.Bg0, 0), 0.45),
                    new GradientStop(WithAlpha(theme.Bg0, 200), 1.0),
                }, new Point(0, 0), new Point(0, 1)), null, rect);

                // System label, top-left.
                string label = (system ?? "").ToUpperInvariant();
                double lw = MeasureSpaced(label, 20, FontWeights.Bold, 2.4);
                var pill = new Rect(pad, pad, lw + 34, 40);
                dc.DrawRoundedRectangle(new SolidColorBrush(WithAlpha(theme.Bg0, 120)), new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1.2), pill, 20, 20);
                DrawSpaced(dc, label, 20, FontWeights.Bold, Color.FromArgb(245, 255, 255, 255), pad + 17, pad + 20, 2.4);

                // Title: biggest size that fits in up to 4 lines without splitting words.
                string family = theme.FontFamily;
                double maxW = W - pad * 2, maxH = H * 0.44;
                FormattedText? ft = null;
                for (double size = 70; size >= 30; size -= 2)
                {
                    var t = Text(title, size, FontWeights.Bold, Colors.White, family);
                    t.MaxTextWidth = maxW;
                    t.LineHeight = size * 1.08;
                    if (LongestWord(title, size, family) <= maxW && t.Height <= maxH) { ft = t; break; }
                }
                if (ft == null)
                {
                    ft = Text(title, 30, FontWeights.Bold, Colors.White, family);
                    ft.MaxTextWidth = maxW;
                    ft.MaxTextHeight = maxH;
                    ft.Trimming = TextTrimming.CharacterEllipsis;
                    ft.LineHeight = 33;
                }
                double ty = H - pad - ft.Height;
                dc.DrawRoundedRectangle(new LinearGradientBrush(hi, pr, 0), null, new Rect(pad, ty - 28, 54, 6), 3, 3);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, ft.BuildGeometry(new Point(pad, ty + 3)));
                dc.DrawText(ft, new Point(pad, ty));

                // Hairline inner edge.
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 2), new Rect(1, 1, W - 2, H - 2), 2, 2);
            }

            var rtb = new RenderTargetBitmap(PixelW, PixelH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            Cache[key] = rtb;
            return rtb;
        }

        /// <summary>A small picture of a theme, built only from that theme's own colours (used in the gallery).</summary>
        public static DrawingImage Swatch(ThemeDef t)
        {
            const double W = 176, H = 104;
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                var clip = new RectangleGeometry(new Rect(0, 0, W, H), 12, 12);
                dc.PushClip(clip);
                dc.DrawRectangle(new LinearGradientBrush(t.Bg1, t.Bg0, new Point(0, 0), new Point(0.8, 1)), null, new Rect(0, 0, W, H));
                void Blob(Color c, double x, double y, double r, byte a)
                {
                    var b = new RadialGradientBrush(WithAlpha(c, a), WithAlpha(c, 0));
                    dc.DrawEllipse(b, null, new Point(x, y), r, r * 0.8);
                }
                Blob(t.BackdropA, 30, 20, 90, 170);
                Blob(t.BackdropC, 160, 100, 70, 120);
                Blob(t.BackdropB, 110, 30, 38, 90);
                // seam
                var seam = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(WithAlpha(t.Primary, 0), 0), new GradientStop(t.PrimaryHi, 0.5), new GradientStop(WithAlpha(t.Primary, 0), 1),
                }, new Point(0, 0), new Point(1, 0));
                dc.DrawRectangle(seam, null, new Rect(8, 79, W - 16, 1.6));

                // three mini cards, the middle one focused
                var sys = new List<(string, Color, Color)>(t.Systems);
                for (int i = 0; i < 3; i++)
                {
                    var (_, a, b) = sys.Count > 0 ? sys[(i + 1) % sys.Count] : ("", t.Secondary, t.Bg1);
                    bool f = i == 1;
                    double cw = f ? 36 : 30, ch = f ? 50 : 42;
                    double x = 22 + i * 44 - (f ? 3 : 0), y = f ? 22 : 28;
                    var r = new Rect(x, y, cw, ch);
                    if (f)
                    {
                        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(WithAlpha(t.Glow, 70)), 7), Inflate(r, 3), 8, 8);
                        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(t.Primary), 2), Inflate(r, 3), 7, 7);
                    }
                    dc.DrawRoundedRectangle(new LinearGradientBrush(a, b, new Point(0, 0), new Point(0.7, 1)), null, r, 5, 5);
                    if (!f) dc.DrawRoundedRectangle(new SolidColorBrush(WithAlpha(t.Bg0, 90)), null, r, 5, 5);
                }
                // text lines + primary pill
                dc.DrawRoundedRectangle(new SolidColorBrush(t.Text), null, new Rect(18, 86, 52, 5), 2.5, 2.5);
                dc.DrawRoundedRectangle(new SolidColorBrush(t.TextDim), null, new Rect(74, 86, 26, 5), 2.5, 2.5);
                dc.DrawRoundedRectangle(new LinearGradientBrush(t.PrimaryHi, t.Primary, 0), null, new Rect(132, 82, 30, 12), 6, 6);
                dc.DrawEllipse(new SolidColorBrush(t.Secondary), null, new Point(160, 14), 4, 4);
                dc.DrawEllipse(new SolidColorBrush(t.SecondaryHi), null, new Point(148, 14), 4, 4);
                dc.Pop();
            }
            g.Freeze();
            var img = new DrawingImage(g);
            img.Freeze();
            return img;
        }

        private static Rect Inflate(Rect r, double d) { r.Inflate(d, d); return r; }

        private static FormattedText Text(string s, double size, FontWeight weight, Color c, string family)
        {
            var tf = new Typeface(new FontFamily(family + ", Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal);
            var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size,
                new SolidColorBrush(c), 1.0);
            return ft;
        }

        private static double LongestWord(string s, double size, string family)
        {
            double max = 0;
            foreach (var w in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var t = Text(w, size, FontWeights.Bold, Colors.White, family);
                max = Math.Max(max, t.WidthIncludingTrailingWhitespace);
            }
            return max;
        }

        private static double MeasureSpaced(string s, double size, FontWeight weight, double spacing)
        {
            double x = 0;
            foreach (char ch in s)
                x += Text(ch.ToString(), size, weight, Colors.White, "Segoe UI Variable Text").WidthIncludingTrailingWhitespace + spacing;
            return Math.Max(0, x - spacing);
        }

        private static void DrawSpaced(DrawingContext dc, string s, double size, FontWeight weight, Color c, double x, double centerY, double spacing)
        {
            foreach (char ch in s)
            {
                var t = Text(ch.ToString(), size, weight, c, "Segoe UI Variable Text");
                dc.DrawText(t, new Point(x, centerY - t.Height / 2));
                x += t.WidthIncludingTrailingWhitespace + spacing;
            }
        }

        // ---------- colour helpers ----------
        public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }
}
