using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RiftEmulation.Audio;

namespace RiftEmulation
{
    public partial class MainWindow
    {
        // ---- design units (stage is 1600 x 900, scaled to the window) ----
        private const double CardW = 280, CardH = 380, CardGap = 46, Pitch = CardW + CardGap, ShelfPad = 110;
        private const double FocusScale = 1.1, Push = 16, Lift = 10;

        private sealed class Card
        {
            public GameItem Game = null!;
            public Grid Root = null!;
            public Image Art = null!;
            public Border Ring = null!;
            public Border Dim = null!;
            public BitmapSource Cover = null!;
            public bool Generated;
            public Color Accent;
            public Spring Scale = null!, Offset = null!, LiftY = null!, Parallax = null!, RingOp = null!, DimOp = null!;
        }

        private ScanResult? _scan;
        private readonly List<Card> _cards = new();
        private int _focus;
        private Spring _scroll = null!, _haloX = null!, _haloScale = null!;
        private double _cardTop;

        private GameItem? CurrentGame => _focus >= 0 && _focus < _cards.Count ? _cards[_focus].Game : null;

        private void InitShelfSprings()
        {
            _scroll = new Spring(0, v =>
            {
                ShelfShift.X = v;
                BackdropShift.X = v * 0.05;           // the backdrop drifts slower than the shelf: parallax
                UpdateFloorGlow();
            }, 170, 26, 0.05);
            _haloX = new Spring(0, v => { HaloShift.X = v; UpdateFloorGlow(); }, 260, 26, 0.05);
            _haloScale = new Spring(1, v => { HaloScale.ScaleX = v; HaloScale.ScaleY = v; }, 300, 18, 0.0005);
        }

        private void UpdateFloorGlow()
        {
            if (_scroll == null || _haloX == null) return;
            FloorGlowShift.X =ShelfPad + _haloX.Value + _scroll.Value + CardW / 2 - FloorGlow.Width / 2;
        }

        // =====================================================================
        // Library
        // =====================================================================

        private void Refresh(bool announce, bool initial = false)
        {
            string? keep = CurrentGame?.Path;
            var warnings = new List<string>();
            if (initial) warnings.AddRange(_startupWarnings);
            else
            {
                var fresh = LibraryService.LoadSettings(_opt.Root, warnings);
                // keep the in-memory UI choices; only the library-related keys matter here
                fresh.Theme = _settings.Theme; fresh.SoundPack = _settings.SoundPack;
                fresh.Volume = _settings.Volume; fresh.Sound = _settings.Sound;
                _settings = fresh;
                ReloadThemes();
            }

            _scan = LibraryService.Scan(_opt.Root, _settings, _state, warnings);
            foreach (var sg in _scan.Games) Log($"game \"{sg.Title}\" [{sg.System}] -> {(sg.IsIncompatible ? "INCOMPATIBLE: " + sg.IncompatibleReason : sg.Emulator?.Id ?? "none")} file={sg.Path}");
            BuildCards();

            int idx = -1;
            if (keep != null) idx = _cards.FindIndex(c => string.Equals(c.Game.Path, keep, StringComparison.OrdinalIgnoreCase));
            if (idx < 0 && initial && _state.LastFocused != null)
                idx = _cards.FindIndex(c => string.Equals(c.Game.FileName, _state.LastFocused, StringComparison.OrdinalIgnoreCase));
            _focus = Math.Max(0, idx);

            int n = _cards.Count;
            CountText.Text = n == 0 ? "No games" : n == 1 ? "1 game" : $"{n} games";
            UpdateEmptyState();
            PositionStrip();
            ApplyFocus(false);
            UpdateDetails(0);

            if (_scan.Warnings.Count > 0)
                ShowToast(_scan.Warnings[0], warning: true);
            else if (announce)
                ShowToast(n == 0 ? "No games found" : n == 1 ? "Found 1 game" : $"Found {n} games");
            if (!initial && _scan.Warnings.Count == 0) ShowThemeProblems();
        }

        private void BuildCards()
        {
            foreach (var c in _cards) ShelfStrip.Children.Remove(c.Root);
            _cards.Clear();
            if (_scan == null) return;
            for (int i = 0; i < _scan.Games.Count; i++)
            {
                var c = MakeCard(_scan.Games[i], i);
                _cards.Add(c);
                ShelfStrip.Children.Add(c.Root);
            }
        }

        /// <summary>After a theme switch: regenerate covers and corner shapes, keep focus and position.</summary>
        private void RethemeCards()
        {
            if (_scan == null || _cards.Count == 0) return;
            BuildCards();
            ApplyFocus(false);
            if (_launchVisualsActive) return;
            UpdateDetails(0);
        }

        private Card MakeCard(GameItem g, int index)
        {
            var (accent, _) = _theme.SystemGradient(g.System);
            BitmapSource? loaded = g.CoverPath != null ? CoverArt.LoadImage(g.CoverPath) : null;
            BitmapSource cover = loaded ?? CoverArt.Generate(g.Title, g.System, _theme);
            double r = _theme.CardRadius, ring = _theme.FocusRing;

            var scaleT = new ScaleTransform(1, 1);
            var moveT = new TranslateTransform();
            var tg = new TransformGroup();
            tg.Children.Add(scaleT);
            tg.Children.Add(moveT);
            var root = new Grid
            {
                Width = CardW, Height = CardH,
                RenderTransformOrigin = new Point(0.5, 0.55),
                RenderTransform = tg,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
            };
            Canvas.SetLeft(root, index * Pitch);

            var shadow = new Border
            {
                CornerRadius = new CornerRadius(r),
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 16, Direction = 270, Color = Colors.Black, Opacity = 0.6 },
            };
            shadow.SetResourceReference(Border.BackgroundProperty, "Bg0Brush");

            var parT = new TranslateTransform();
            var art = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, CardW, CardH), r, r) };
            var img = new Image
            {
                Source = cover, Stretch = Stretch.UniformToFill, Width = CardW, Height = CardH,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var imgT = new TransformGroup();
            imgT.Children.Add(new ScaleTransform(1.06, 1.06));
            imgT.Children.Add(parT);
            img.RenderTransform = imgT;
            art.Children.Add(img);
            art.Children.Add(new Border
            {
                Background = new LinearGradientBrush(Color.FromArgb(30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255),
                                                     new Point(0, 0), new Point(0.5, 0.5)),
            });
            var dim = new Border { Opacity = 0.5 };
            dim.SetResourceReference(Border.BackgroundProperty, "DimBrush");
            art.Children.Add(dim);

            var edge = new Border
            {
                CornerRadius = new CornerRadius(r),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
            };
            var ringB = new Border
            {
                CornerRadius = new CornerRadius(r + ring + 5),
                BorderThickness = new Thickness(ring),
                Margin = new Thickness(-(ring + 5)),
                Opacity = 0,
            };
            ringB.SetResourceReference(Border.BorderBrushProperty, "PrimaryGradBrush");

            root.Children.Add(shadow);
            root.Children.Add(art);
            root.Children.Add(edge);
            root.Children.Add(ringB);

            if (g.IsIncompatible)
            {
                // A clear stamp across the middle of the (dimmed) card.
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 7, 18, 8), BorderThickness = new Thickness(1.5),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 120, 0, 0), ToolTip = "Incompatible",
                };
                pill.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                pill.SetResourceReference(Border.BorderBrushProperty, "DangerBrush");
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var ic = new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0),
                };
                ic.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                var tx = new TextBlock { Text = "Incompatible", FontSize = 17, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
                tx.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                sp.Children.Add(ic);
                sp.Children.Add(tx);
                pill.Child = sp;
                root.Children.Add(pill);
            }
            else if (!g.IsReady)
            {
                var badge = new Grid
                {
                    Width = 38, Height = 38,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 16, 16, 0),
                    ToolTip = "Needs setup",
                };
                var bg = new Ellipse { StrokeThickness = 1.5 };
                bg.SetResourceReference(Shape.FillProperty, "SurfaceBrush");
                bg.SetResourceReference(Shape.StrokeProperty, "WarnBrush");
                badge.Children.Add(bg);
                var ic = new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 17,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0),
                };
                ic.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                badge.Children.Add(ic);
                root.Children.Add(badge);
            }

            var card = new Card { Game = g, Root = root, Art = img, Ring = ringB, Dim = dim, Cover = cover, Generated = loaded == null, Accent = accent };
            card.Scale = new Spring(1, v => { scaleT.ScaleX = v; scaleT.ScaleY = v; }, 340, 17, 0.0004);
            card.Offset = new Spring(0, v => moveT.X = v, 300, 22, 0.05);
            card.LiftY = new Spring(0, v => moveT.Y = v, 280, 20, 0.05);
            card.Parallax = new Spring(0, v => parT.X = v, 160, 22, 0.05);
            card.RingOp = new Spring(0, v => ringB.Opacity = v, 420, 40, 0.002);
            card.DimOp = new Spring(0.5, v => dim.Opacity = v, 300, 36, 0.002);

            root.MouseMove += (_, _) =>
            {
                if (!_realMouseMove || _cursorHidden || AnyOverlay || _focus == index) return;
                SetFocus(index);
            };
            root.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (AnyOverlay) return;
                if (_focus != index) SetFocus(index);
                Dispatch(Command.Accept);
            };
            return card;
        }

        private void PositionStrip()
        {
            double vh = ShelfViewport.ActualHeight;
            _cardTop = Math.Max(10, (vh - CardH) / 2 + 2);
            Canvas.SetLeft(ShelfStrip, ShelfPad);
            Canvas.SetTop(ShelfStrip, _cardTop);
            FocusHalo.Width = CardW - 24;
            FocusHalo.Height = CardH - 24;
            Canvas.SetLeft(FocusHalo, 12);
            Canvas.SetTop(FocusHalo, 22);
            FloorSeam.Width = Math.Max(0, ShelfViewport.ActualWidth);
            Canvas.SetTop(FloorSeam, _cardTop + CardH + 36);
            Canvas.SetTop(FloorGlow, _cardTop + CardH + 37 - FloorGlow.Height / 2);
        }

        // =====================================================================
        // Focus, scrolling, details
        // =====================================================================

        private void Move(int delta)
        {
            if (_cards.Count == 0) return;
            int next = Math.Clamp(_focus + delta, 0, _cards.Count - 1);
            if (next == _focus)
            {
                // bump against the end of the shelf
                var c = _cards[_focus];
                c.Offset.Kick(delta * 520);
                _scroll.Kick(-delta * 260);
                Play(SfxEvent.MoveEdge, 1f, PanFor(_focus));
                return;
            }
            SetFocus(next, delta);
        }

        private float PanFor(int index)
        {
            if (StageW <= 0) return 0;
            double x = ShelfPad + index * Pitch + _scroll.Target + CardW / 2;
            return (float)Math.Clamp((x / StageW * 2 - 1) * 0.7, -1, 1);
        }

        private void SetFocus(int index, int dir = 0)
        {
            if (dir == 0) dir = Math.Sign(index - _focus);
            _focus = index;
            ApplyFocus(true);
            UpdateDetails(dir);
            Play(SfxEvent.Move, Jitter(), PanFor(index));
        }

        private double ScrollTarget()
        {
            double viewW = ShelfViewport.ActualWidth;
            if (viewW <= 0 || _cards.Count == 0) return 0;
            double total = _cards.Count * Pitch - CardGap;
            double avail = viewW - 2 * ShelfPad;
            double max = Math.Max(0, total - avail);
            return -Math.Clamp((_focus - 1) * Pitch, 0, max);
        }

        private void ApplyFocus(bool animate)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                var c = _cards[i];
                bool f = i == _focus;
                int d = i - _focus;
                double scale = f ? FocusScale : 1;
                double offset = f ? 0 : Math.Sign(d) * Push;
                double lift = f ? -Lift : 0;
                double par = Math.Clamp(-d * 5, -8, 8);
                double dimTo = c.Game.IsIncompatible ? (f ? 0.38 : 0.72) : (f ? 0 : Math.Min(0.62, 0.42 + Math.Abs(d) * 0.06));
                if (animate)
                {
                    c.Scale.To(scale); c.Offset.To(offset); c.LiftY.To(lift); c.Parallax.To(par);
                    c.RingOp.To(f ? 1 : 0); c.DimOp.To(dimTo);
                }
                else
                {
                    c.Scale.Snap(scale); c.Offset.Snap(offset); c.LiftY.Snap(lift); c.Parallax.Snap(par);
                    c.RingOp.Snap(f ? 1 : 0); c.DimOp.Snap(dimTo);
                }
                Panel.SetZIndex(c.Root, f ? 10 : 1);
            }
            Panel.SetZIndex(FocusHalo, 0);
            bool any = _cards.Count > 0;
            FocusHalo.Opacity = any ? 0.5 : 0;
            FloorGlow.Opacity = any ? 1 : 0;
            FloorSeam.Opacity = any ? 0.55 : 0;
            double haloX = _focus * Pitch;
            if (animate)
            {
                _scroll.To(ScrollTarget());
                _haloX.To(haloX);
                _haloScale.Snap(0.86); _haloScale.To(FocusScale); // the glow blooms as it arrives
            }
            else
            {
                _scroll.Snap(ScrollTarget());
                _haloX.Snap(haloX);
                _haloScale.Snap(FocusScale);
            }
        }

        private void UpdateDetails(int dir)
        {
            var g = CurrentGame;
            if (g == null) return;
            var card = _cards[_focus];

            SystemText.Text = Spaced(g.System.ToUpperInvariant());
            TitleText.FontSize = g.Title.Length > 52 ? 40 : g.Title.Length > 40 ? 46 : 54;
            TitleText.Text = g.Title;

            Color status;
            bool inc = g.IsIncompatible;
            MetaDot.Visibility = PlayedText.Visibility = inc ? Visibility.Collapsed : Visibility.Visible;
            EmuText.TextTrimming = TextTrimming.CharacterEllipsis;
            EmuText.MaxWidth = inc ? 1050 : double.PositiveInfinity;
            if (inc)
            {
                status = _theme.Danger;
                StatusText.Text = "Incompatible";
                EmuText.Text = g.IncompatibleReason;
            }
            else if (g.Emulator == null)
            {
                status = _theme.Warn;
                StatusText.Text = "Needs setup";
                EmuText.Text = g.NeedsComponent ? $"Get {Setup.Installer.Catalog.FirstOrDefault(c => c.Id == g.NeedsComponentId)?.Name ?? "its emulator"} in Options → Emulators" : "No emulator for this game yet";
            }
            else if (!g.Emulator.Ready)
            {
                status = _theme.Warn;
                StatusText.Text = "Needs setup";
                EmuText.Text = $"Plays in {g.Emulator.Name}";
            }
            else
            {
                status = _theme.Good;
                StatusText.Text = "Ready to play";
                EmuText.Text = $"Plays in {g.Emulator.Name}";
            }
            StatusChip.Background = new SolidColorBrush(CoverArt.WithAlpha(status, 0x22));
            StatusChip.BorderBrush = new SolidColorBrush(CoverArt.WithAlpha(status, 0x55));
            StatusDot.Fill = new SolidColorBrush(status);
            StatusText.Foreground = new SolidColorBrush(CoverArt.Mix(status, Colors.White, 0.3));

            PlayedText.Text = FormatPlayed(g);
            NoteRow.Visibility = string.IsNullOrWhiteSpace(g.Note) ? Visibility.Collapsed : Visibility.Visible;
            NoteText.Text = g.Note ?? "";

            bool ready = g.IsReady;
            if (ready)
            {
                PlayButton.SetResourceReference(Border.BackgroundProperty, "PrimaryGradBrush");
                PlayButton.BorderBrush = Brushes.Transparent;
                PlayGlyphBg.SetResourceReference(Shape.FillProperty, "OnPrimaryBrush");
                PlayGlyphText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryBrush");
                PlayLabel.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
                PlayLabel.Text = "Play";
                PlayGlowBorder.Opacity = 0.55;
            }
            else
            {
                PlayButton.SetResourceReference(Border.BackgroundProperty, "ChipBrush");
                PlayButton.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                PlayGlyphBg.SetResourceReference(Shape.FillProperty, "TextBrush");
                if (inc) PlayButton.SetResourceReference(Border.BorderBrushProperty, "DangerBrush");
                PlayGlyphText.SetResourceReference(TextBlock.ForegroundProperty, "Bg0Brush");
                PlayLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                PlayLabel.Text = inc ? "Learn why" : g.NeedsComponent ? "Get emulator" : "How to set up";
                PlayGlowBorder.Opacity = 0;
            }

            try { BackdropLayer.SetAccent(card.Accent); } catch { }

            if (dir != 0)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                Details.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
                DetailsShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 26, 0, TimeSpan.FromMilliseconds(420))
                { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        private void UpdateEmptyState()
        {
            bool empty = _cards.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ShelfViewport.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            Details.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (HintBar.Children.Count > 0) HintBar.Children[0].Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!empty || _scan == null) return;

            if (_scan.Emulators.Count == 0)
            {
                EmptyIcon.Text = "";
                EmptyTitle.Text = "No emulators set up yet";
                EmptyBody.Text = "RiftEmulation plays your games with free emulators. " +
                                 "Get them in Options → Emulators and your games will appear here.";
                EmptyPath.Text = _settings.GameFolders.FirstOrDefault() ?? _scan.EmulatorsFolder;
            }
            else
            {
                var exts = _scan.Emulators.SelectMany(e => e.Extensions).Distinct(StringComparer.OrdinalIgnoreCase)
                                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                bool missing = _scan.GameFolders.All(f => !Directory.Exists(f));
                EmptyIcon.Text = "";
                EmptyTitle.Text = "No games found";
                EmptyBody.Text = (missing
                        ? $"The games folder doesn't exist yet. Create it, put your games inside, then press {RefreshKey} to look again."
                        : $"Put your game files in this folder, then press {RefreshKey} to look again.")
                    + (exts.Count > 0 ? $"\nRiftEmulation can play {JoinNice(exts)} files." : "");
                var foldered = _scan.Emulators.FirstOrDefault(e => e.FolderExtensions.Count > 0 && e.System.Length > 0);
                if (foldered != null)
                    EmptyBody.Text += $"\nSome systems, like {foldered.System}, go in a folder of their own inside it.";
                EmptyPath.Text = string.Join("\n", _scan.GameFolders);
            }
        }
    }
}
