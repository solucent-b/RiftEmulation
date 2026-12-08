using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace RiftEmulation
{
    /// <summary>One theme file (<root>\themes\&lt;id&gt;.json). Everything but id, name and colors is optional.</summary>
    public sealed class ThemeDef
    {
        public string Id = "";
        public string Name = "";
        public string Description = "";
        public string BackdropStyle = "rift";
        public double Intensity = 0.8, Speed = 1.0;

        public Color Bg0, Bg1, Surface, SurfaceHi, Stroke, Text, TextDim, TextMuted,
                     Primary, PrimaryHi, OnPrimary, Secondary, SecondaryHi, Glow, Good, Warn, Danger,
                     BackdropA, BackdropB, BackdropC;

        public readonly List<(string Key, Color A, Color B)> Systems = new();
        public double CardRadius = 22, PanelRadius = 26, FocusRing = 4, GlowRadius = 56;
        public string FontFamily = "Segoe UI Variable Display";
        public int TitleWeight = 700;
        public bool BuiltIn;

        /// <summary>A short signature of everything that affects generated art (for caches).</summary>
        public string Signature => Id + "|" + string.Join(",", Systems.Select(s => s.Key + s.A + s.B)) + Primary + PrimaryHi + Bg0 + Text + FontFamily;

        /// <summary>Gradient for a system label: exact key, then a key contained in the label, then "default".</summary>
        public (Color A, Color B) SystemGradient(string system)
        {
            string s = (system ?? "").Trim();
            foreach (var e in Systems)
                if (string.Equals(e.Key, s, StringComparison.OrdinalIgnoreCase)) return (e.A, e.B);
            // longest key first so "Switch 2" beats "Switch" and "Wii U" beats "Wii"
            foreach (var e in Systems.Where(x => !x.Key.Equals("default", StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Key.Length))
                if (ContainsWord(s, e.Key)) return (e.A, e.B);
            (Color A, Color B) def = (Secondary, Bg1);
            foreach (var e in Systems)
                if (string.Equals(e.Key, "default", StringComparison.OrdinalIgnoreCase)) { def = (e.A, e.B); break; }
            if (s.Length == 0 || s.Equals("Game", StringComparison.OrdinalIgnoreCase)) return def;
            // A system the theme doesn't name: hue-shift the default pair by a stable amount from the name, so a
            // mixed shelf isn't uniform, and keep it dark enough for white title text.
            int h = CoverArt.StableHash(s.ToLowerInvariant());
            double shift = 40 + (h % 280);            // 40..319 degrees away from the default hue
            return (Derive(def.A, shift, 0.30, 0.52), Derive(def.B, shift, 0.08, 0.22));
        }

        private static Color Derive(Color c, double shift, double minL, double maxL)
        {
            ToHsl(c, out double hue, out double sat, out double l);
            return FromHsl(hue + shift, Math.Max(0.45, sat), Math.Clamp(l, minL, maxL));
        }

        private static void ToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (max == min) { h = 0; s = 0; return; }
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
        }

        private static Color FromHsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            double r, g, b;
            if (s == 0) { r = g = b = l; }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                double p = 2 * l - q;
                double Hue(double t)
                {
                    if (t < 0) t += 1;
                    if (t > 1) t -= 1;
                    if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                    if (t < 0.5) return q;
                    if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                    return p;
                }
                r = Hue(h + 1.0 / 3); g = Hue(h); b = Hue(h - 1.0 / 3);
            }
            return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }

        private static bool ContainsWord(string hay, string word)
        {
            int i = hay.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            while (i >= 0)
            {
                int end = i + word.Length;
                bool startOk = i == 0 || !char.IsLetterOrDigit(hay[i - 1]);
                bool endOk = end >= hay.Length || !char.IsLetterOrDigit(hay[end]);
                if (startOk && endOk) return true;
                i = hay.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
    }

    public static class ThemeStore
    {
        /// <summary>The flagship theme, compiled in so the app always has a look even without a themes folder.</summary>
        public const string BuiltInRiftJson = @"{
  ""id"": ""rift"",
  ""name"": ""Rift"",
  ""description"": ""Midnight violet split by a seam of molten gold."",
  ""backdrop"": { ""style"": ""rift"", ""intensity"": 0.85, ""speed"": 1.0 },
  ""colors"": {
    ""bg0"": ""#09050F"",        ""bg1"": ""#1A0D30"",
    ""surface"": ""#1D1131"",    ""surfaceHi"": ""#2C1A4B"",   ""stroke"": ""#3E2A66"",
    ""text"": ""#FBF7FF"",       ""textDim"": ""#C7B8E3"",     ""textMuted"": ""#8C7DB0"",
    ""primary"": ""#F4C24F"",    ""primaryHi"": ""#FFE7A6"",   ""onPrimary"": ""#1B0B30"",
    ""secondary"": ""#9A66FF"",  ""secondaryHi"": ""#C8A6FF"",
    ""glow"": ""#FFC845"",
    ""good"": ""#5FE3A1"", ""warn"": ""#FFB84D"", ""danger"": ""#FF6F86"",
    ""backdropA"": ""#5B22C9"", ""backdropB"": ""#F4B93E"", ""backdropC"": ""#B8338C""
  },
  ""systems"": {
    ""default"":  [""#6A34D6"", ""#1E0D42""],
    ""Wii U"":    [""#3D63E0"", ""#141448""],
    ""Wii"":      [""#9A82E6"", ""#2A1C5C""],
    ""GameCube"": [""#7C3CEB"", ""#250C55""],
    ""Switch"":   [""#D83F86"", ""#3B0E40""],
    ""Switch 2"": [""#E2893A"", ""#401236""]
  },
  ""shape"": { ""cardRadius"": 22, ""panelRadius"": 26, ""focusRing"": 4, ""glowRadius"": 56 },
  ""font"": { ""family"": ""Segoe UI Variable Display"", ""titleWeight"": 700 }
}";

        private static ThemeDef? _builtIn;
        public static ThemeDef BuiltIn
        {
            get
            {
                if (_builtIn == null)
                {
                    _builtIn = Parse(BuiltInRiftJson, null) ?? throw new InvalidOperationException("built-in theme");
                    _builtIn.BuiltIn = true;
                }
                return _builtIn;
            }
        }

        /// <summary>Loads every *.json in &lt;root&gt;\themes. Bad files are skipped and named in <paramref name="problems"/>.</summary>
        public static List<ThemeDef> LoadAll(string root, List<string> problems)
        {
            var list = new List<ThemeDef>();
            string dir = Path.Combine(root, "themes");
            if (Directory.Exists(dir))
            {
                List<string> files;
                try { files = Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
                catch { files = new List<string>(); }
                foreach (var f in files)
                {
                    string why = "";
                    ThemeDef? t = null;
                    try
                    {
                        var info = new FileInfo(f);
                        if (info.Length > 256 * 1024) why = "too large";
                        else t = Parse(File.ReadAllText(f), m => why = m);
                    }
                    catch (Exception) { why = "couldn't be read"; }
                    if (t == null) { problems.Add($"{Path.GetFileName(f)} ({(why.Length > 0 ? why : "not a theme")})"); continue; }
                    if (list.Any(x => string.Equals(x.Id, t.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        problems.Add($"{Path.GetFileName(f)} (id \"{t.Id}\" is used twice)");
                        continue;
                    }
                    list.Add(t);
                }
            }
            if (!list.Any(t => string.Equals(t.Id, "rift", StringComparison.OrdinalIgnoreCase)))
                list.Add(BuiltIn);

            // Flagship first, then by name.
            return list.OrderBy(t => string.Equals(t.Id, "rift", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                       .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

        public static ThemeDef? Parse(string json, Action<string>? fail)
        {
            try
            {
                using var doc = JsonDocument.Parse(json, Lenient);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) { fail?.Invoke("not an object"); return null; }
                var t = new ThemeDef
                {
                    Id = (Json.Str(r, "id") ?? "").Trim(),
                    Name = (Json.Str(r, "name") ?? "").Trim(),
                    Description = (Json.Str(r, "description") ?? "").Trim(),
                };
                if (t.Id.Length == 0) { fail?.Invoke("no id"); return null; }
                if (t.Name.Length == 0) { fail?.Invoke("no name"); return null; }
                if (!Json.TryGet(r, "colors", out var c) || c.ValueKind != JsonValueKind.Object) { fail?.Invoke("no colors"); return null; }

                Color? Col(string key) => TryColor(Json.Str(c, key));
                // Core colours: if a file leaves one out we derive it from its neighbours rather than reject the theme.
                var bg0 = Col("bg0"); var primary = Col("primary"); var text = Col("text");
                if (bg0 == null || primary == null) { fail?.Invoke("needs at least bg0 and primary colours"); return null; }
                t.Bg0 = bg0.Value;
                t.Bg1 = Col("bg1") ?? Mix(t.Bg0, Colors.White, 0.06);
                t.Surface = Col("surface") ?? Mix(t.Bg1, Colors.White, 0.05);
                t.SurfaceHi = Col("surfaceHi") ?? Mix(t.Surface, Colors.White, 0.08);
                t.Stroke = Col("stroke") ?? Mix(t.SurfaceHi, Colors.White, 0.1);
                t.Text = text ?? Color.FromRgb(0xF8, 0xF6, 0xFF);
                t.TextDim = Col("textDim") ?? Mix(t.Text, t.Bg0, 0.25);
                t.TextMuted = Col("textMuted") ?? Mix(t.Text, t.Bg0, 0.5);
                t.Primary = primary.Value;
                t.PrimaryHi = Col("primaryHi") ?? Mix(t.Primary, Colors.White, 0.4);
                t.OnPrimary = Col("onPrimary") ?? (Luma(t.Primary) > 0.55 ? t.Bg0 : Colors.White);
                t.Secondary = Col("secondary") ?? t.Primary;
                t.SecondaryHi = Col("secondaryHi") ?? Mix(t.Secondary, Colors.White, 0.35);
                t.Glow = Col("glow") ?? t.Primary;
                t.Good = Col("good") ?? Color.FromRgb(0x5F, 0xE3, 0xA1);
                t.Warn = Col("warn") ?? Color.FromRgb(0xFF, 0xB8, 0x4D);
                t.Danger = Col("danger") ?? Color.FromRgb(0xFF, 0x6F, 0x86);
                t.BackdropA = Col("backdropA") ?? t.Secondary;
                t.BackdropB = Col("backdropB") ?? t.Primary;
                t.BackdropC = Col("backdropC") ?? t.SecondaryHi;

                if (Json.TryGet(r, "backdrop", out var bd) && bd.ValueKind == JsonValueKind.Object)
                {
                    t.BackdropStyle = (Json.Str(bd, "style") ?? "rift").Trim().ToLowerInvariant();
                    t.Intensity = Clamp(Num(bd, "intensity") ?? 0.8, 0, 1);
                    t.Speed = Clamp(Num(bd, "speed") ?? 1.0, 0, 4);
                }

                if (Json.TryGet(r, "systems", out var sys) && sys.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in sys.EnumerateObject())
                    {
                        if (p.Value.ValueKind != JsonValueKind.Array) continue;
                        var cols = p.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? TryColor(x.GetString()) : null)
                                          .Where(x => x != null).Select(x => x!.Value).ToList();
                        if (cols.Count == 0) continue;
                        t.Systems.Add((p.Name.Trim(), cols[0], cols.Count > 1 ? cols[1] : Mix(cols[0], t.Bg0, 0.6)));
                    }
                }
                if (!t.Systems.Any(s => s.Key.Equals("default", StringComparison.OrdinalIgnoreCase)))
                    t.Systems.Add(("default", t.Secondary, Mix(t.Secondary, t.Bg0, 0.75)));

                if (Json.TryGet(r, "shape", out var sh) && sh.ValueKind == JsonValueKind.Object)
                {
                    t.CardRadius = Clamp(Num(sh, "cardRadius") ?? t.CardRadius, 0, 60);
                    t.PanelRadius = Clamp(Num(sh, "panelRadius") ?? t.PanelRadius, 0, 60);
                    t.FocusRing = Clamp(Num(sh, "focusRing") ?? t.FocusRing, 1, 12);
                    t.GlowRadius = Clamp(Num(sh, "glowRadius") ?? t.GlowRadius, 0, 160);
                }
                if (Json.TryGet(r, "font", out var fo) && fo.ValueKind == JsonValueKind.Object)
                {
                    var fam = (Json.Str(fo, "family") ?? "").Trim();
                    if (fam.Length > 0 && fam.Length < 100) t.FontFamily = fam;
                    t.TitleWeight = (int)Clamp(Num(fo, "titleWeight") ?? 700, 100, 950);
                }
                return t;
            }
            catch (JsonException) { fail?.Invoke("not valid JSON"); return null; }
            catch (Exception) { fail?.Invoke("couldn't be read"); return null; }
        }

        private static double? Num(JsonElement o, string name)
        {
            if (!Json.TryGet(o, name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            return null;
        }

        private static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : Math.Clamp(v, lo, hi);

        public static Color? TryColor(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            if (!s.StartsWith("#")) return null;
            string h = s.Substring(1);
            if (h.Length is not (6 or 8) || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return null;
            if (h.Length == 6) return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public static Color Mix(Color a, Color b, double t) => CoverArt.Mix(a, b, t);
        public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
    }

    /// <summary>Pushes a theme into application resources. Everything in the UI uses DynamicResource on these keys.</summary>
    public static class ThemeResources
    {
        public static void Apply(ResourceDictionary res, ThemeDef t)
        {
            void C(string name, Color c)
            {
                res[name + "Color"] = c;
                var b = new SolidColorBrush(c); b.Freeze();
                res[name + "Brush"] = b;
            }
            C("Bg0", t.Bg0); C("Bg1", t.Bg1); C("Surface", t.Surface); C("SurfaceHi", t.SurfaceHi); C("Stroke", t.Stroke);
            C("Text", t.Text); C("TextDim", t.TextDim); C("TextMuted", t.TextMuted);
            C("Primary", t.Primary); C("PrimaryHi", t.PrimaryHi); C("OnPrimary", t.OnPrimary);
            C("Secondary", t.Secondary); C("SecondaryHi", t.SecondaryHi); C("Glow", t.Glow);
            C("Good", t.Good); C("Warn", t.Warn); C("Danger", t.Danger);

            Color W(Color c, byte a) => CoverArt.WithAlpha(c, a);
            Brush F(Brush b) { b.Freeze(); return b; }

            res["PageBrush"] = F(new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(t.Bg1, 0), new GradientStop(t.Bg0, 0.62), new GradientStop(t.Bg0, 1),
            }, new Point(0.2, 0), new Point(0.8, 1)));
            res["PrimaryGradBrush"] = F(new LinearGradientBrush(t.PrimaryHi, t.Primary, new Point(0, 0), new Point(0.9, 1)));
            res["PrimarySoftBrush"] = F(new SolidColorBrush(W(t.Primary, 0x26)));
            res["PrimaryLineBrush"] = F(new SolidColorBrush(W(t.Primary, 0x66)));
            res["SecondarySoftBrush"] = F(new SolidColorBrush(W(t.Secondary, 0x2E)));
            res["GlassBrush"] = F(new LinearGradientBrush(t.SurfaceHi, t.Surface, new Point(0, 0), new Point(0, 1)));
            res["GlassSoftBrush"] = F(new SolidColorBrush(W(t.Surface, 0xB8)));
            res["HairlineBrush"] = F(new SolidColorBrush(W(t.Stroke, 0xB0)));
            res["ChipBrush"] = F(new SolidColorBrush(W(t.SurfaceHi, 0x99)));
            res["DimBrush"] = F(new SolidColorBrush(t.Bg0));
            res["OverlayBrush"] = F(new SolidColorBrush(W(t.Bg0, 0xB8)));
            res["OverlayLightBrush"] = F(new SolidColorBrush(W(t.Bg0, 0x55)));
            res["SolidOverlayBrush"] = F(new RadialGradientBrush(CoverArt.Mix(t.Bg1, t.Bg0, 0.3), t.Bg0) { RadiusX = 0.75, RadiusY = 0.9 });
            res["SeamBrush"] = F(new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(W(t.Primary, 0), 0), new GradientStop(W(t.Primary, 0xAA), 0.22),
                new GradientStop(t.PrimaryHi, 0.5), new GradientStop(W(t.Primary, 0xAA), 0.78), new GradientStop(W(t.Primary, 0), 1),
            }, new Point(0, 0), new Point(1, 0)));
            res["SeamVBrush"] = F(new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(W(t.Primary, 0), 0), new GradientStop(W(t.Primary, 0xCC), 0.2),
                new GradientStop(t.PrimaryHi, 0.5), new GradientStop(W(t.Primary, 0xCC), 0.8), new GradientStop(W(t.Primary, 0), 1),
            }, new Point(0, 0), new Point(0, 1)));
            res["SeamGlowBrush"] = F(new RadialGradientBrush(W(t.Glow, 0x70), W(t.Glow, 0)));
            res["ScrimBrush"] = F(new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(W(t.Bg0, 0x80), 0), new GradientStop(W(t.Bg0, 0x00), 0.16),
                new GradientStop(W(t.Bg0, 0x00), 0.52), new GradientStop(W(t.Bg0, 0xA8), 0.74), new GradientStop(W(t.Bg0, 0xEC), 1),
            }, new Point(0, 0), new Point(0, 1)));
            res["VignetteBrush"] = F(new RadialGradientBrush(new GradientStopCollection
            {
                new GradientStop(W(t.Bg0, 0), 0.55), new GradientStop(W(t.Bg0, 0x99), 1),
            }) { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.78, RadiusY = 0.85 });
            res["SheetEdgeBrush"] = F(new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(W(t.Primary, 0), 0), new GradientStop(t.PrimaryHi, 0.35),
                new GradientStop(t.Primary, 0.6), new GradientStop(W(t.Secondary, 0), 1),
            }, new Point(0, 0), new Point(0, 1)));

            res["CardCorner"] = new CornerRadius(t.CardRadius);
            res["PanelCorner"] = new CornerRadius(t.PanelRadius);
            res["RowCorner"] = new CornerRadius(Math.Max(4, t.PanelRadius * 0.62));
            res["SmallCorner"] = new CornerRadius(Math.Max(3, t.PanelRadius * 0.4));
            res["FocusRingThickness"] = new Thickness(t.FocusRing);
            res["GlowRadius"] = t.GlowRadius;

            string fam = t.FontFamily;
            res["DisplayFont"] = new FontFamily(fam + ", Segoe UI Variable Display, Segoe UI");
            res["TextFont"] = new FontFamily(fam.Contains("Segoe UI Variable Display", StringComparison.OrdinalIgnoreCase)
                ? "Segoe UI Variable Text, Segoe UI" : fam + ", Segoe UI Variable Text, Segoe UI");
            res["TitleWeight"] = FontWeight.FromOpenTypeWeight(t.TitleWeight);
            res["SubWeight"] = FontWeight.FromOpenTypeWeight(Math.Clamp(t.TitleWeight - 100, 400, 700));
        }
    }
}
