using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RiftEmulation.Audio;
using RiftEmulation.Setup;

namespace RiftEmulation
{
    public partial class MainWindow
    {
        private sealed class Row
        {
            public FrameworkElement Visual = null!;
            public double Height;
            public Action? Accept;
            public Action<int>? Adjust;
            public Action? Focused;
            public Action? Update;
            public readonly List<(TextBlock Tb, string Key)> Texts = new();
        }

        private sealed class Page
        {
            public string Id = "";
            public string Title = "";
            public string Subtitle = "";
            public bool Solid;
            public List<Row> Rows = new();
            public Action? Back;
            public int Index;
            public string? Crumb, HintA, HintB, HintLR, Footnote;
            public FrameworkElement? Header;
        }

        private bool _menuOpen;
        private Page? _page;
        private Spring _sheetX = null!, _hlY = null!, _hlH = null!, _pageScroll = null!;
        private ThemeDef? _themeBeforePreview;
        private int _mainIndex;

        private void InitSheetSprings()
        {
            _sheetX = new Spring(700, v => SheetShift.X = v, 300, 30, 0.1);
            _hlY = new Spring(0, v => HighlightShift.Y = v, 520, 34, 0.05);
            _hlH = new Spring(72, v => Highlight.Height = Math.Max(0, v), 520, 34, 0.05);
            _pageScroll = new Spring(0, v => PageScroll.Y = v, 260, 32, 0.05);
        }

        // =====================================================================
        // Open / close
        // =====================================================================

        private void OpenMenu(Page? first = null)
        {
            if (_dialogOpen) return;
            if (!_setupMode) SetSheetLayout(false);
            _menuOpen = true;
            _mainIndex = 0;
            MenuOverlay.Visibility = Visibility.Visible;
            MenuScrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            Sheet.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            _sheetX.Snap(160);
            _sheetX.To(0);
            ShowPage(first ?? MainPage(), 0);
            Play(SfxEvent.MenuOpen);
        }

        private void CloseMenu(bool revertTheme)
        {
            if (!_menuOpen) return;
            if (revertTheme && _themeBeforePreview != null && _themeBeforePreview != _theme)
                ApplyTheme(_themeBeforePreview, fade: true);
            _themeBeforePreview = null;
            _menuOpen = false;
            _setupMode = false;
            Play(SfxEvent.MenuClose);
            _sheetX.To(140);
            MenuScrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            a.Completed += (_, _) => { if (!_menuOpen) MenuOverlay.Visibility = Visibility.Collapsed; };
            Sheet.BeginAnimation(OpacityProperty, a);
        }

        private void HideMenuInstantly()
        {
            _menuOpen = false;
            _themeBeforePreview = null;
            MenuOverlay.Visibility = Visibility.Collapsed;
        }

        private void SheetCommand(Command c)
        {
            var p = _page;
            if (p == null) return;
            switch (c)
            {
                case Command.Up: MoveRow(-1); break;
                case Command.Down: MoveRow(1); break;
                case Command.Left:
                case Command.Right:
                    var adj = p.Rows.Count > 0 ? p.Rows[p.Index].Adjust : null;
                    adj?.Invoke(c == Command.Left ? -1 : 1);
                    break;
                case Command.Accept:
                    if (p.Rows.Count > 0) p.Rows[p.Index].Accept?.Invoke();
                    break;
                case Command.Back:
                    if (_installing && p.Id != "progress") break;
                    if (p.Back != null) p.Back();
                    else CloseMenu(revertTheme: true);
                    break;
                case Command.Menu:
                    if (_setupMode || _installing) { Play(SfxEvent.MoveEdge, 1f, 0.5f); break; }
                    CloseMenu(revertTheme: true);
                    break;
                case Command.Refresh:
                    break;
            }
        }

        // =====================================================================
        // Page machinery
        // =====================================================================

        private void ShowPage(Page p, int dir)
        {
            _page = p;
            PageTitle.Text = p.Title;
            PageSubtitle.Text = p.Subtitle;
            PageSubtitle.Visibility = string.IsNullOrEmpty(p.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
            PageCrumb.Text = Spaced(p.Crumb ?? (p.Id == "main" ? "RIFTEMULATION" : "OPTIONS"));
            PageHeader.Content = p.Header;
            PageHeader.Visibility = p.Header == null ? Visibility.Collapsed : Visibility.Visible;
            MenuFootnote.Text = p.Footnote ?? "";
            RowsPanel.Children.Clear();
            for (int i = 0; i < p.Rows.Count; i++)
            {
                int index = i;
                var r = p.Rows[i];
                r.Visual.Height = r.Height;
                r.Visual.Cursor = Cursors.Hand;
                r.Visual.MouseMove += (_, _) =>
                {
                    if (!_realMouseMove || _cursorHidden || _page != p || p.Index == index) return;
                    FocusRow(index, true);
                };
                r.Visual.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (_page != p) return;
                    if (p.Index != index) FocusRow(index, true);
                    r.Accept?.Invoke();
                };
                RowsPanel.Children.Add(r.Visual);
                r.Update?.Invoke();
            }

            if (p.Solid)
            {
                Highlight.SetResourceReference(Border.BackgroundProperty, "PrimaryGradBrush");
                Highlight.BorderThickness = new Thickness(0);
            }
            else
            {
                Highlight.SetResourceReference(Border.BackgroundProperty, "SurfaceHiBrush");
                Highlight.SetResourceReference(Border.BorderBrushProperty, "PrimaryBrush");
                Highlight.BorderThickness = new Thickness(Math.Max(2, _theme.FocusRing - 1));
            }
            HighlightGlow.Opacity = p.Solid ? 0.45 : 0.3;
            // a header changes the viewport height: settle the scroll once layout has caught up
            Dispatcher.BeginInvoke(new Action(() => { if (_page == p) FocusRow(p.Index, true); }), System.Windows.Threading.DispatcherPriority.Loaded);

            Highlight.Visibility = p.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FocusRow(p.Index, false);
            BuildMenuHints(p);
            // while browsing themes, lift the dimming so the live preview of the shelf is easy to judge
            Anim(MenuScrim, OpacityProperty, p.Id == "themes" ? 0.2 : 1, 320);

            if (dir != 0)
            {
                PageLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                PageSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 48, 0, TimeSpan.FromMilliseconds(380))
                { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        private double RowTop(int index)
        {
            double y = 6;
            for (int i = 0; i < index && _page != null && i < _page.Rows.Count; i++) y += _page.Rows[i].Height;
            return y;
        }

        private void MoveRow(int d)
        {
            var p = _page;
            if (p == null || p.Rows.Count == 0) return;
            int next = Math.Clamp(p.Index + d, 0, p.Rows.Count - 1);
            if (next == p.Index) { Play(SfxEvent.MoveEdge, 1f, 0.55f); _hlY.Kick(d * 300); return; }
            FocusRow(next, true);
            if (p.Id != "themes") Play(SfxEvent.Move, Jitter(), 0.55f);
        }

        private void FocusRow(int index, bool animate)
        {
            var p = _page;
            if (p == null || p.Rows.Count == 0) return;
            index = Math.Clamp(index, 0, p.Rows.Count - 1);
            bool changed = index != p.Index;
            p.Index = index;
            if (p.Id == "main") _mainIndex = index;
            double y = RowTop(index), h = p.Rows[index].Height;

            double vh = PageViewport.ActualHeight > 0 ? PageViewport.ActualHeight : 560;
            double total = RowTop(p.Rows.Count) + 12;
            double scroll = Math.Clamp(y + h / 2 - vh / 2, 0, Math.Max(0, total - vh));
            if (animate) { _hlY.To(y); _hlH.To(h); _pageScroll.To(-scroll); }
            else { _hlY.Snap(y); _hlH.Snap(h); _pageScroll.Snap(-scroll); }
            RefreshRowStates();
            if (changed || !animate) p.Rows[index].Focused?.Invoke();
        }

        private void RefreshRowStates()
        {
            var p = _page;
            if (p == null) return;
            for (int i = 0; i < p.Rows.Count; i++)
            {
                bool f = i == p.Index;
                foreach (var (tb, key) in p.Rows[i].Texts)
                    tb.SetResourceReference(TextBlock.ForegroundProperty, f && p.Solid ? "OnPrimaryBrush" : key);
                p.Rows[i].Update?.Invoke();
            }
        }

        private void BuildMenuHints(Page p)
        {
            MenuHints.Children.Clear();
            string? lr = p.HintLR ?? (p.Id == "sound" ? "Change" : null);
            if (lr != null) MenuHints.Children.Add(Hint("lr", lr, 17));
            if (p.HintA != "") MenuHints.Children.Add(Hint("A", p.HintA ?? (p.Id == "themes" ? "Keep" : "Select"), 17));
            if (p.HintB != "") MenuHints.Children.Add(Hint("B", p.HintB ?? (p.Id == "themes" ? "Undo" : "Back"), 17));
        }

        // ---------------------------------------------------------------------
        // Row builders
        // ---------------------------------------------------------------------

        private TextBlock T(Row r, string text, double size, string key, FontWeight? weight = null, bool display = false)
        {
            var tb = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (weight is FontWeight w) tb.FontWeight = w;
            if (display) tb.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            tb.SetResourceReference(TextBlock.ForegroundProperty, key);
            r.Texts.Add((tb, key));
            return tb;
        }

        private Row MenuRow(string icon, string label, Func<string>? value, Action accept)
        {
            var r = new Row { Height = 78, Accept = accept };
            var g = new Grid { Margin = new Thickness(22, 0, 24, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = T(r, icon, 22, "PrimaryBrush");
            ic.FontFamily = (FontFamily)FindResource("IconFont");
            ic.Width = 34;
            var lb = T(r, label, 23, "TextBrush", FontWeights.SemiBold);
            lb.Margin = new Thickness(16, 0, 0, 2);
            Grid.SetColumn(lb, 1);
            g.Children.Add(ic);
            g.Children.Add(lb);
            if (value != null)
            {
                var v = T(r, "", 19, "TextDimBrush");
                v.Margin = new Thickness(12, 0, 0, 1);
                Grid.SetColumn(v, 2);
                g.Children.Add(v);
                var chev = T(r, "", 14, "TextMutedBrush");
                chev.FontFamily = (FontFamily)FindResource("IconFont");
                chev.Margin = new Thickness(12, 2, 0, 0);
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                g.Children.Remove(v);
                sp.Children.Add(v);
                sp.Children.Add(chev);
                Grid.SetColumn(sp, 2);
                g.Children.Add(sp);
                r.Update = () => v.Text = value();
            }
            r.Visual = g;
            return r;
        }

        // =====================================================================
        // Main page
        // =====================================================================

        private Page MainPage()
        {
            var p = new Page { Id = "main", Title = "Options", Solid = true, Index = _mainIndex };
            p.Rows.Add(MenuRow("", "Themes", () => _theme.Name, () => { Play(SfxEvent.Select); ShowPage(ThemesPage(), 1); }));
            p.Rows.Add(MenuRow("", "Sound", () => !Sfx.Enabled ? "Off" : $"{PackName()}  ·  {VolumePct()}%",
                () => { Play(SfxEvent.Select); ShowPage(SoundPage(), 1); }));
            p.Rows.Add(MenuRow(IconGame, "Emulators",
                () => _installing ? "Installing…" : $"{Installer.Catalog.Count(c => Installer.IsInstalled(c.Id))} of {Installer.Catalog.Count} installed",
                () => { Play(SfxEvent.Select); ShowPage(EmulatorsPage(fromOptions: true), 1); }));
            p.Rows.Add(MenuRow("\uE765", "Controls", () => _pad.ConnectedCount > 0 ? "Controller" : "Keyboard",
                () => { Play(SfxEvent.Select); ShowPage(ControlsPage(), 1); }));
            p.Rows.Add(MenuRow(IconFolder, "Games folder", () => ShortFolder(_settings.GameFolders.FirstOrDefault()),
                () => { Play(SfxEvent.Select); ShowPage(GamesFolderOptionsPage(), 1); }));
            p.Rows.Add(MenuRow("", "Refresh games", null, () => { CloseMenu(false); Play(SfxEvent.Refresh); Refresh(announce: true); }));
            p.Rows.Add(MenuRow("", "Open games folder", null, () => { Play(SfxEvent.Select); CloseMenu(false); OpenGamesFolder(); }));
            p.Rows.Add(MenuRow("", "Fullscreen", () => _fullscreen ? "On" : "Off", () =>
            {
                ToggleFullscreen();
                Play(SfxEvent.Toggle);
                RefreshRowStates();
            }));
            p.Rows.Add(MenuRow(IconHeart, "Credits", null, () => { Play(SfxEvent.Select); ShowPage(CreditsPage(), 1); }));
            p.Rows.Add(MenuRow("", "Quit RiftEmulation", null, () => { Play(SfxEvent.Back); Close(); }));
            return p;
        }

        private static string ShortFolder(string? f)
        {
            if (string.IsNullOrEmpty(f)) return "Not set";
            string n = System.IO.Path.GetFileName(f.TrimEnd('\\', '/'));
            return n.Length > 0 ? n : f;
        }

        private static string PackName() => Sfx.Packs.FirstOrDefault(x => x.Id == Sfx.CurrentPackId)?.Name ?? "No pack";
        private static int VolumePct() => (int)Math.Round(Math.Clamp(Sfx.Volume, 0, 1) * 100);

        private void BackToMain(int dir = -1) => ShowPage(MainPage(), dir);

        // =====================================================================
        // Themes gallery: moving previews live, A keeps, B reverts
        // =====================================================================

        private Page ThemesPage()
        {
            _themeBeforePreview = _theme;
            var p = new Page { Id = "themes", Title = "Themes", Subtitle = "Move to try a theme on.", Solid = false };
            p.Index = Math.Max(0, _themes.FindIndex(t => t.Id == _theme.Id));
            p.Back = () =>
            {
                if (_themeBeforePreview != null && _themeBeforePreview != _theme) ApplyTheme(_themeBeforePreview, fade: true);
                _themeBeforePreview = null;
                Play(SfxEvent.Back);
                BackToMain();
            };
            foreach (var t in _themes)
            {
                var theme = t;
                var r = new Row { Height = 128 };
                var g = new Grid { Margin = new Thickness(16, 0, 20, 0), Background = Brushes.Transparent };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var sw = new Border
                {
                    Width = 176, Height = 104, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
                    Child = new Image { Source = CoverArt.Swatch(theme), Width = 176, Height = 104 },
                    BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                };
                g.Children.Add(sw);
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 2) };
                Grid.SetColumn(info, 1);
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                var name = T(r, theme.Name, 24, "TextBrush", FontWeights.SemiBold, display: true);
                head.Children.Add(name);
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 10, 3), Margin = new Thickness(12, 2, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                chip.SetResourceReference(Border.BackgroundProperty, "PrimarySoftBrush");
                var chipT = new TextBlock { Text = "In use", FontSize = 13, FontWeight = FontWeights.Bold };
                chipT.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryHiBrush");
                chip.Child = chipT;
                head.Children.Add(chip);
                info.Children.Add(head);
                var desc = T(r, theme.Description.Length > 0 ? theme.Description : "A RiftEmulation theme.", 16, "TextDimBrush");
                desc.TextWrapping = TextWrapping.Wrap;
                desc.MaxHeight = 46;
                desc.Margin = new Thickness(0, 6, 0, 0);
                info.Children.Add(desc);
                g.Children.Add(info);
                r.Visual = g;
                r.Update = () => chip.Visibility = (_themeBeforePreview ?? _theme).Id == theme.Id ? Visibility.Visible : Visibility.Collapsed;
                r.Focused = () =>
                {
                    if (_page != p || theme == _theme) return;
                    ApplyTheme(theme, fade: true);
                    Play(SfxEvent.ThemeChange);
                };
                r.Accept = () =>
                {
                    if (theme != _theme) ApplyTheme(theme, fade: true);
                    _settings.Theme = theme.Id;
                    SaveUiSettings();
                    _themeBeforePreview = null;
                    Play(SfxEvent.Select);
                    ShowToast($"Theme set to {theme.Name}");
                    BackToMain();
                };
                p.Rows.Add(r);
            }
            return p;
        }

        // =====================================================================
        // Sound page
        // =====================================================================

        private Page SoundPage()
        {
            var p = new Page { Id = "sound", Title = "Sound", Subtitle = "Use left and right to change a setting.", Solid = false };
            p.Back = () => { Play(SfxEvent.Back); BackToMain(); };

            // --- on / off ---
            {
                var r = new Row { Height = 96 };
                var g = RowGrid();
                var txt = Labels(r, "Sound effects", "Clicks and chimes as you move around");
                g.Children.Add(txt);
                var track = new Border { Width = 70, Height = 38, CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center };
                var knob = new Ellipse { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 0, 0, 0) };
                var knobT = new TranslateTransform();
                knob.RenderTransform = knobT;
                track.Child = knob;
                var state = T(r, "", 18, "TextDimBrush", FontWeights.SemiBold);
                state.Width = 44;
                state.TextAlignment = TextAlignment.Right;
                state.Margin = new Thickness(0, 0, 14, 1);
                var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                right.Children.Add(state);
                right.Children.Add(track);
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
                var knobSpring = new Spring(Sfx.Enabled ? 32 : 0, v => knobT.X = v, 500, 26, 0.05);
                r.Update = () =>
                {
                    bool on = Sfx.Enabled;
                    state.Text = on ? "On" : "Off";
                    track.SetResourceReference(Border.BackgroundProperty, on ? "PrimaryGradBrush" : "Bg0Brush");
                    track.SetResourceReference(Border.BorderBrushProperty, on ? "PrimaryBrush" : "StrokeBrush");
                    knob.SetResourceReference(Shape.FillProperty, on ? "OnPrimaryBrush" : "TextDimBrush");
                    knobSpring.To(on ? 32 : 0);
                };
                void Toggle()
                {
                    bool on = !Sfx.Enabled;
                    if (!on) Play(SfxEvent.Toggle, 0.9f);
                    Sfx.Enabled = on;
                    _settings.Sound = on;
                    if (on) Play(SfxEvent.Toggle, 1.1f);
                    QueueSave();
                    RefreshRowStates();
                }
                r.Accept = Toggle;
                r.Adjust = d => { if ((d > 0) != Sfx.Enabled) Toggle(); else Play(SfxEvent.MoveEdge, 1f, 0.55f); };
                r.Visual = g;
                p.Rows.Add(r);
            }

            // --- volume ---
            {
                var r = new Row { Height = 96 };
                var g = RowGrid();
                g.Children.Add(Labels(r, "Volume", "How loud the sound effects are"));
                var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var pips = new List<Border>();
                // the bars are also a slider for the mouse: click one to set that level
                var bar = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Height = 44 };
                for (int i = 0; i < 10; i++)
                {
                    var b = new Border { Width = 9, Height = 12 + i * 2.2, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 5, 6), VerticalAlignment = VerticalAlignment.Bottom };
                    pips.Add(b);
                    bar.Children.Add(b);
                }
                bar.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    int nv = Math.Clamp((int)(e.GetPosition(bar).X / 14) + 1, 1, 10) * 10;
                    if (nv == VolumePct()) return;
                    Sfx.Volume = nv / 100f;
                    _settings.Volume = nv / 100.0;
                    QueueSave();
                    RefreshRowStates();
                    Play(SfxEvent.Toggle, 0.8f + nv / 100f * 0.5f, 0.55f);
                };
                right.Children.Add(bar);
                var num = T(r, "", 20, "TextBrush", FontWeights.SemiBold);
                num.Width = 46;
                num.TextAlignment = TextAlignment.Right;
                num.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
                right.Children.Add(num);
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
                r.Update = () =>
                {
                    int v = VolumePct();
                    num.Text = v.ToString();
                    right.Opacity = Sfx.Enabled ? 1 : 0.4;
                    for (int i = 0; i < pips.Count; i++)
                        pips[i].SetResourceReference(Border.BackgroundProperty, v >= (i + 1) * 10 ? "PrimaryGradBrush" : "StrokeBrush");
                };
                r.Adjust = d =>
                {
                    int v = VolumePct();
                    int nv = Math.Clamp((int)Math.Round(v / 10.0) * 10 + d * 10, 0, 100);
                    if (nv == v) { Play(SfxEvent.MoveEdge, 1f, 0.55f); return; }
                    Sfx.Volume = nv / 100f;
                    _settings.Volume = nv / 100.0;
                    QueueSave();
                    RefreshRowStates();
                    Play(SfxEvent.Toggle, 0.8f + nv / 100f * 0.5f, 0.55f); // the tick rises with the level
                };
                r.Accept = () => r.Adjust(VolumePct() >= 100 ? -10 : 1);
                r.Visual = g;
                p.Rows.Add(r);
            }

            // --- pack ---
            {
                var r = new Row { Height = 110 };
                var g = RowGrid();
                var labels = Labels(r, "Sound pack", "");
                var sub = (TextBlock)((StackPanel)labels).Children[1];
                g.Children.Add(labels);
                var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var l = T(r, "", 14, "TextMutedBrush"); l.FontFamily = (FontFamily)FindResource("IconFont");
                var name = T(r, "", 21, "PrimaryHiBrush", FontWeights.SemiBold, display: true);
                name.Margin = new Thickness(12, 0, 12, 2);
                name.MinWidth = 70;
                name.TextAlignment = TextAlignment.Center;
                var rr = T(r, "", 14, "TextMutedBrush"); rr.FontFamily = (FontFamily)FindResource("IconFont");
                right.Children.Add(l); right.Children.Add(name); right.Children.Add(rr);
                // the arrows can be clicked
                foreach (var (arrow, dir) in new[] { (l, -1), (rr, 1) })
                {
                    int d = dir;
                    arrow.Padding = new Thickness(10);
                    arrow.Background = Brushes.Transparent;
                    arrow.MouseLeftButtonUp += (_, e) => { e.Handled = true; r.Adjust?.Invoke(d); };
                }
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
                r.Update = () =>
                {
                    var pk = Sfx.Packs.FirstOrDefault(x => x.Id == Sfx.CurrentPackId);
                    name.Text = pk?.Name ?? "None found";
                    sub.Text = pk == null ? "No sound packs were found in the sounds folder." : (pk.Description.Length > 0 ? pk.Description : "Sound pack");
                };
                r.Adjust = d =>
                {
                    var packs = Sfx.Packs;
                    if (packs.Count <= 1) { Play(SfxEvent.Error); return; }
                    int i = Math.Max(0, packs.ToList().FindIndex(x => x.Id == Sfx.CurrentPackId));
                    i = (i + d + packs.Count) % packs.Count;
                    Sfx.SetPack(packs[i].Id);
                    _settings.SoundPack = packs[i].Id;
                    QueueSave();
                    RefreshRowStates();
                    Play(SfxEvent.Select); // a taste of the new pack
                };
                r.Accept = () => r.Adjust(1);
                r.Visual = g;
                p.Rows.Add(r);
            }
            return p;
        }

        private static Grid RowGrid()
        {
            var g = new Grid { Margin = new Thickness(26, 0, 26, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return g;
        }

        private FrameworkElement Labels(Row r, string title, string sub)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T(r, title, 23, "TextBrush", FontWeights.SemiBold));
            var s = T(r, sub, 16, "TextDimBrush");
            s.Margin = new Thickness(0, 4, 12, 0);
            s.TextWrapping = TextWrapping.Wrap;
            s.MaxHeight = 44;
            sp.Children.Add(s);
            return sp;
        }

        // =====================================================================
        // Controls: what each button is on a controller and on the keyboard
        // =====================================================================

        private int _controlsIndex = 1;

        private Page ControlsPage()
        {
            bool pad = _pad.ConnectedCount > 0;
            var p = new Page
            {
                Id = "controls", Title = "Controls", Index = _controlsIndex,
                Subtitle = "Games use your Xbox controller when one is switched on. With no controller, they start with keyboard and mouse controls instead.",
            };
            p.Back = () => { Play(SfxEvent.Back); _controlsIndex = 1; BackToMain(); };
            p.Rows.Add(InfoRow("\uE765", pad ? "Controller connected" : "No controller connected",
                pad ? "The next game you start will use your controller." : "The next game you start will use the keyboard and mouse.",
                pad ? "GoodBrush" : "WarnBrush"));
            foreach (var g in InputSetup.Groups)
            {
                var group = g;
                p.Rows.Add(MenuRow(IconGame, g.Title, () => group.Emulator, () =>
                {
                    Play(SfxEvent.Select);
                    _controlsIndex = p.Index;
                    ShowPage(ControlsDetailPage(group), 1);
                }));
            }
            return p;
        }

        private Page ControlsDetailPage(ControlGroup g)
        {
            var p = new Page { Id = "controls-detail", Title = g.Title, Subtitle = g.Emulator, Crumb = "CONTROLS", HintA = "" };
            p.Back = () => { Play(SfxEvent.Back); ShowPage(ControlsPage(), -1); };
            if (g.Lines.Count > 0) p.Rows.Add(ControlRow("", "CONTROLLER", "KEYBOARD", header: true));
            foreach (var l in g.Lines) p.Rows.Add(ControlRow(l.Action, l.Pad, l.Keys, header: false));
            if (g.Note.Length > 0)
            {
                var note = InfoRow(IconCheck, "Good to know", g.Note);
                note.Height = 104;
                p.Rows.Add(note);
            }
            if (p.Rows.Count > 1 && g.Lines.Count > 0) p.Index = 1;
            return p;
        }

        private Row ControlRow(string action, string pad, string keys, bool header)
        {
            var r = new Row { Height = header ? 40 : 54 };
            var g = new Grid { Margin = new Thickness(26, 0, 22, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var a = T(r, action, 18, "TextBrush", FontWeights.SemiBold);
            var c = T(r, pad, header ? 13 : 17, header ? "TextMutedBrush" : "TextDimBrush", header ? FontWeights.Bold : null);
            var k = T(r, keys, header ? 13 : 17, header ? "TextMutedBrush" : "PrimaryHiBrush", header ? FontWeights.Bold : FontWeights.SemiBold);
            Grid.SetColumn(c, 1);
            Grid.SetColumn(k, 2);
            g.Children.Add(a);
            g.Children.Add(c);
            g.Children.Add(k);
            r.Visual = g;
            r.Accept = () => Play(SfxEvent.MoveEdge, 1f, 0.5f);
            return r;
        }

        // =====================================================================
        // Games folder
        // =====================================================================

        private void OpenGamesFolder()
        {
            var folders = _settings.GameFolders;
            var existing = folders.FirstOrDefault(Directory.Exists);
            if (existing == null)
            {
                ShowDialog("Games folder not found",
                    "RiftEmulation is set to look for games in:\n" + string.Join("\n", folders),
                    "That folder doesn't exist yet. Create it, put your games inside, then choose Refresh games.",
                    DialogKind.Info);
                return;
            }
            try
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add(existing);
                Process.Start(psi)?.Dispose();
                ShowToast("Opened in File Explorer");
            }
            catch (Exception ex)
            {
                ShowDialog("Couldn't open the folder", ex.Message, existing, DialogKind.Error);
            }
        }
    }
}
