using System;
using System.Windows;
using System.Windows.Media;

namespace RiftEmulation.Branding
{
    /// <summary>
    /// RiftEmulation logo: a violet rounded tile torn open by a diagonal seam of gold light.
    /// All geometry lives in a 0..100 by 0..100 box.
    /// </summary>
    public static class BrandMark
    {
        // The tile (squircle-ish rounded square).
        private const string TileData = "M 26,2 L 74,2 C 92,2 98,8 98,26 L 98,74 C 98,92 92,98 74,98 L 26,98 C 8,98 2,92 2,74 L 2,26 C 2,8 8,2 26,2 Z";
        // The rift: a slender curved lens (portal slit), running top-right to bottom-left.
        private const string RiftData = "M 82,3 C 58,16 60,36 44,50 C 32,61 26,80 14,97 C 32,84 46,76 58,60 C 74,40 66,24 82,3 Z";

        private static readonly Geometry _logo = BuildLogo();

        /// <summary>Silhouette of the mark: tile with the rift cut out. Frozen, 0..100 box.</summary>
        public static Geometry Logo { get { return _logo; } }

        private static Geometry Parse(string d)
        {
            Geometry g = Geometry.Parse(d);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private static Geometry BuildLogo()
        {
            Geometry g = new CombinedGeometry(GeometryCombineMode.Exclude, Parse(TileData), Parse(RiftData));
            g.Freeze();
            return g;
        }

        private static Color WithAlpha(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }

        public static Drawing CreateLogoDrawing(Color gold, Color goldHi, Color purple, Color purpleDeep)
        {
            return CreateLogoDrawing(gold, goldHi, purple, purpleDeep, 0.0);
        }

        /// <summary>boldness 0..1 thickens the rift for tiny sizes (16-24 px).</summary>
        public static Drawing CreateLogoDrawing(Color gold, Color goldHi, Color purple, Color purpleDeep, double boldness)
        {
            DrawingGroup group = new DrawingGroup();
            Geometry tile = Parse(TileData);
            Geometry rift = Parse(RiftData);

            // Tile: violet gradient, lighter top-left to deep bottom-right.
            LinearGradientBrush tileBrush = new LinearGradientBrush(purple, purpleDeep, new Point(0.1, 0), new Point(0.9, 1));
            Pen rim = new Pen(Frozen(new LinearGradientBrush(WithAlpha(goldHi, 110), WithAlpha(gold, 20), new Point(0, 0), new Point(1, 1))), 1.6);
            rim.Freeze();
            group.Children.Add(new GeometryDrawing(Frozen(tileBrush), rim, tile));

            // Everything light is clipped to the tile.
            DrawingGroup lit = new DrawingGroup();
            lit.ClipGeometry = tile;

            // Soft halo: stacked translucent strokes of falling width.
            for (int i = 0; i < 7; i++)
            {
                double w = 24 - i * 2.9 + 5 * boldness;
                Pen hp = new Pen(Frozen(new SolidColorBrush(WithAlpha(gold, (byte)(14 + i * 7)))), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                hp.Freeze();
                lit.Children.Add(new GeometryDrawing(null, hp, rift));
            }

            // The seam itself: gold to bright gold, thickened with an own-colour stroke when tiny.
            LinearGradientBrush riftBrush = new LinearGradientBrush(goldHi, gold, new Point(0.9, 0), new Point(0.1, 1));
            Pen body = null;
            if (boldness > 0)
            {
                body = new Pen(Frozen(riftBrush.Clone()), 4.5 * boldness) { LineJoin = PenLineJoin.Round };
                body.Freeze();
            }
            lit.Children.Add(new GeometryDrawing(Frozen(riftBrush), body, rift));

            // Hot core line down the middle of the seam.
            Pen core = new Pen(Frozen(new SolidColorBrush(WithAlpha(Colors.White, 170))), 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            core.Freeze();
            if (boldness < 0.5)
                lit.Children.Add(new GeometryDrawing(null, core, Geometry.Parse("M 77,10 C 62,24 62,38 51,53 C 40,66 32,80 21,89")));

            // Motes of light drifting out of the tear (dropped at tiny sizes).
            if (boldness < 0.5)
            {
                Brush mote = Frozen(new SolidColorBrush(goldHi));
                lit.Children.Add(new GeometryDrawing(mote, null, new EllipseGeometry(new Point(26, 30), 2.4, 2.4)));
                lit.Children.Add(new GeometryDrawing(mote, null, new EllipseGeometry(new Point(76, 72), 3.0, 3.0)));
                lit.Children.Add(new GeometryDrawing(Frozen(new SolidColorBrush(WithAlpha(goldHi, 150))), null, new EllipseGeometry(new Point(84, 56), 1.7, 1.7)));
            }
            lit.Freeze();
            group.Children.Add(lit);

            // Fix the logical size to the 0..100 box.
            group.Children.Insert(0, new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
            group.Freeze();
            return group;
        }
    }
}
