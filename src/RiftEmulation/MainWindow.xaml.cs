using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RiftEmulation.Audio;
using RiftEmulation.Branding;
using Path = System.IO.Path;

namespace RiftEmulation
{
    public partial class MainWindow : Window
    {
        private readonly LaunchOptions _opt;
        private readonly GamepadPoller _pad;
        private readonly GameStateStore _state;
        private AppSettings _settings;
        private readonly List<string> _startupWarnings = new();
        private List<ThemeDef> _themes = new();
        private ThemeDef _theme;
        private readonly List<string> _themeProblems = new();
        private bool _fullscreen;
        private Point _lastMouse = new(double.NaN, double.NaN);
        private bool _realMouseMove;
        private bool _cursorHidden;
        private readonly DispatcherTimer _clockTimer;
        private readonly DispatcherTimer _saveTimer;
        private readonly Random _rng = new();
        private readonly System.Diagnostics.Stopwatch _uptime = System.Diagnostics.Stopwatch.StartNew();

        private double StageW => Stage.Width;
        private double StageH => Stage.Height;

        public MainWindow(LaunchOptions opt)
        {
            _opt = opt;
            _state = new GameStateStore(opt.Root);
            _settings = LibraryService.LoadSettings(opt.Root, _startupWarnings);
            InitSetup();

            // Theme first: every brush, radius and font in the XAML is a DynamicResource.
            _themes = ThemeStore.LoadAll(opt.Root, _themeProblems);
            _theme = _themes.FirstOrDefault(t => string.Equals(t.Id, _settings.Theme, StringComparison.OrdinalIgnoreCase))
                     ?? _themes.FirstOrDefault(t => t.Id == "rift") ?? ThemeStore.BuiltIn;
            ThemeResources.Apply(Application.Current.Resources, _theme);

            InitializeComponent();
            ApplyThemeVisuals();

            // Sound
            try
            {
                Sfx.Init(opt.Root);
                if (_settings.SoundPack != null) Sfx.SetPack(_settings.SoundPack);
                Sfx.Volume = (float)(_settings.Volume ?? 0.8);
                Sfx.Enabled = _settings.Sound ?? true;
            }
            catch { }

            if (opt.Width is int w && opt.Height is int h)
            {
                // test hook: exact client size, borderless, windowed
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = 0; Top = 0; Width = w; Height = h;
                _fullscreen = false;
            }
            else
            {
                ApplyFullscreen(opt.Windowed.HasValue ? !opt.Windowed.Value : _settings.StartFullscreen);
            }

            _pad = new GamepadPoller(Dispatcher)
            {
                IsActive = () => IsActive && WindowState != WindowState.Minimized,
            };
            _pad.CommandRaised += c => { HideCursor(); SetInputMode(false); Dispatch(c); };
            _pad.Activity += () => { HideCursor(); SetInputMode(false); };
            _pad.ConnectedCountChanged += n => { SetInputMode(n == 0); UpdatePadPill(n, announce: _uptime.Elapsed.TotalSeconds > 2); };
            _pad.ComboHeld += OnQuitCombo;

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clockTimer.Tick += (_, _) => UpdateClock();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); HideToast(); };
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveUiSettings(); };

            InitShelfSprings();
            InitSheetSprings();
            BuildHints();

            Loaded += OnLoaded;
            WindowRoot.SizeChanged += (_, _) => UpdateScale();
            ShelfViewport.SizeChanged += (_, _) => { PositionStrip(); ApplyFocus(false); };
            PreviewKeyDown += OnPreviewKeyDown;
            PreviewMouseMove += OnPreviewMouseMove;
            PreviewMouseWheel += OnMouseWheel;
            PreviewMouseDown += (_, _) => { if (_opt.Script == null) { ShowCursor(); SetInputMode(true); } };
            // right-click goes back, like B on a controller
            PreviewMouseRightButtonUp += (_, e) => { if (_menuOpen || _dialogOpen) { e.Handled = true; Dispatch(Command.Back); } };
            Closing += OnClosing;
            StateChanged += (_, _) => UpdateBackdropPause();

            PlayButton.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!AnyOverlay) Dispatch(Command.Accept); };
            DialogOk.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_dialogOpen) Dispatch(Command.Accept); };
            DialogOverlay.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == DialogOverlay) Dispatch(Command.Back); };
            MenuScrim.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_menuOpen) CloseMenu(revertTheme: true); };
        }

        private bool AnyOverlay => _menuOpen || _dialogOpen || _starting || _session != null;

        // =====================================================================
        // Startup / layout
        // =====================================================================

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            UpdateClock();
            _clockTimer.Start();
            UpdatePadPill(0, announce: false);
            RefreshHints();
            UpdateScale();
            try { Refresh(announce: false, initial: true); }
            catch (Exception ex) { ShowError(ex); }
            _pad.Start();
            Activate();
            PlayIntro();
            if (!string.IsNullOrEmpty(_opt.Script)) _ = RunScript(_opt.Script!);
            else _ = Updater.RunAsync(v => Dispatcher.InvokeAsync(() => ShowToast($"Updated to {v}. It starts next time you open RiftEmulation.")), Log);
        }

        private void UpdateScale()
        {
            double w = WindowRoot.ActualWidth, h = WindowRoot.ActualHeight;
            if (w < 1 || h < 1) return;
            double s = Math.Min(w / 1600.0, h / 900.0);
            StageScale.ScaleX = s;
            StageScale.ScaleY = s;
            Stage.Width = w / s;
            Stage.Height = h / s;
        }

        private void ApplyFullscreen(bool on)
        {
            _fullscreen = on;
            if (on)
            {
                if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                var wa = SystemParameters.WorkArea;
                Width = Math.Min(1280, wa.Width);
                Height = Math.Min(760, wa.Height);
                Left = wa.Left + (wa.Width - Width) / 2;
                Top = wa.Top + (wa.Height - Height) / 2;
            }
        }

        private void ToggleFullscreen()
        {
            ApplyFullscreen(!_fullscreen);
            Activate();
        }

        private void UpdateBackdropPause()
        {
            try { BackdropLayer.Paused = WindowState == WindowState.Minimized || _session != null; Log("backdrop paused=" + BackdropLayer.Paused); } catch { }
        }

        // =====================================================================
        // Themes
        // =====================================================================

        /// <summary>Switch the whole UI to a theme; with <paramref name="fade"/> the old look dissolves into the new one.</summary>
        private void ApplyTheme(ThemeDef t, bool fade)
        {
            if (fade && IsLoaded) StartCrossfade();
            _theme = t;
            ThemeResources.Apply(Application.Current.Resources, t);
            ApplyThemeVisuals();
            RethemeCards();
            if (_page != null && !_page.Solid) Highlight.BorderThickness = new Thickness(Math.Max(2, t.FocusRing - 1));
            if (_menuOpen) RefreshRowStates();
        }

        private void ApplyThemeVisuals()
        {
            var t = _theme;
            var logo = new DrawingImage(BrandMark.CreateLogoDrawing(t.Primary, t.PrimaryHi, t.Secondary, t.Bg1));
            logo.Freeze();
            LogoImage.Source = logo;
            IntroLogo.Source = logo;
            HaloBlur.Radius = Math.Max(8, t.GlowRadius);
            try
            {
                BackdropLayer.Configure(t.BackdropStyle, t.BackdropA, t.BackdropB, t.BackdropC, t.Intensity, t.Speed);
            }
            catch { }
        }

        private void StartCrossfade()
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                int w = (int)Math.Round(WindowRoot.ActualWidth * dpi.DpiScaleX);
                int h = (int)Math.Round(WindowRoot.ActualHeight * dpi.DpiScaleY);
                if (w < 2 || h < 2) return;
                var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                rtb.Render(WindowRoot);
                rtb.Freeze();
                XfadeImage.Source = rtb;
                XfadeImage.Visibility = Visibility.Visible;
                var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(480)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                a.Completed += (_, _) =>
                {
                    if (XfadeImage.Source == rtb) { XfadeImage.Visibility = Visibility.Collapsed; XfadeImage.Source = null; }
                };
                XfadeImage.BeginAnimation(OpacityProperty, a);
            }
            catch { XfadeImage.Visibility = Visibility.Collapsed; }
        }

        private void ReloadThemes()
        {
            _themeProblems.Clear();
            _themes = ThemeStore.LoadAll(_opt.Root, _themeProblems);
            // keep the current object if its id still exists so nothing visibly changes on refresh
            var same = _themes.FirstOrDefault(t => string.Equals(t.Id, _theme.Id, StringComparison.OrdinalIgnoreCase));
            if (same != null && same.Signature != _theme.Signature) ApplyTheme(same, fade: true);
        }

        private void ShowThemeProblems()
        {
            if (_themeProblems.Count == 0) return;
            string list = string.Join(", ", _themeProblems.Take(2)) + (_themeProblems.Count > 2 ? $" and {_themeProblems.Count - 2} more" : "");
            ShowToast("Skipped theme file " + list, warning: true);
        }

        private void SaveUiSettings()
        {
            if (!LibraryService.SaveUiSettings(_opt.Root, _settings))
                Log("settings save failed");
        }

        private void QueueSave()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        // =====================================================================
        // Sound
        // =====================================================================

        /// <summary>All UI sounds go through here. Nothing plays while a game is running.</summary>
        private void Play(SfxEvent e, float pitch = 1f, float pan = 0f, float gain = 1f)
        {
            if (_session != null) return;
            Log($"sfx {e} pitch={pitch:0.000} pan={pan:0.00}");
            try { Sfx.Play(e, pitch, pan, gain); } catch { }
        }

        private float Jitter(double amount = 0.03) => (float)(1 + (_rng.NextDouble() * 2 - 1) * amount);

        // =====================================================================
        // Input
        // =====================================================================

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return; // let Alt+F4 close
            if (HandleKey(key)) { e.Handled = true; HideCursor(); }
        }

        /// <summary>True while the last input came from the keyboard or mouse: hints then show keys instead of controller buttons.</summary>
        private bool _kbm = true;

        private void SetInputMode(bool keyboardAndMouse)
        {
            if (_kbm == keyboardAndMouse) return;
            _kbm = keyboardAndMouse;
            RefreshHints();
        }

        private string RefreshKey => _kbm ? "F5" : "Y";

        /// <summary>Keyboard → the same commands the controller raises.</summary>
        private bool HandleKey(Key key)
        {
            bool known = key is Key.Left or Key.Right or Key.Up or Key.Down or Key.A or Key.D or Key.W or Key.S
                or Key.Enter or Key.Space or Key.Back or Key.Escape or Key.F5 or Key.F11;
            if (known) SetInputMode(true);
            switch (key)
            {
                case Key.A:
                case Key.Left: Dispatch(Command.Left); return true;
                case Key.D:
                case Key.Right: Dispatch(Command.Right); return true;
                case Key.W:
                case Key.Up: Dispatch(Command.Up); return true;
                case Key.S:
                case Key.Down: Dispatch(Command.Down); return true;
                case Key.Enter:
                case Key.Space: Dispatch(Command.Accept); return true;
                case Key.Back: Dispatch(Command.Back); return true;
                case Key.Escape: Dispatch(_menuOpen || _dialogOpen ? Command.Back : Command.Menu); return true;
                case Key.F5: Dispatch(Command.Refresh); return true;
                case Key.F11:
                    if (_session == null && !_starting) { ToggleFullscreen(); Play(SfxEvent.Toggle); }
                    return true;
            }
            return false;
        }

        private void OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            // WPF also raises MouseMove when content slides under a still cursor (e.g. while the shelf scrolls).
            // Only a real pointer movement of a few pixels counts; the first event just records the position.
            if (_opt.Script != null) { _realMouseMove = false; return; } // scripted test runs ignore the desktop mouse
            var p = e.GetPosition(this);
            bool first = double.IsNaN(_lastMouse.X);
            _realMouseMove = !first && (Math.Abs(p.X - _lastMouse.X) > 3 || Math.Abs(p.Y - _lastMouse.Y) > 3);
            if (first || _realMouseMove) _lastMouse = p;
            if (_realMouseMove) { ShowCursor(); SetInputMode(true); }
        }

        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            ShowCursor();
            if (_opt.Script == null) SetInputMode(true);
            if (_menuOpen) Dispatch(e.Delta > 0 ? Command.Up : Command.Down);
            else if (!AnyOverlay) Dispatch(e.Delta > 0 ? Command.Left : Command.Right);
        }

        private void HideCursor()
        {
            if (_cursorHidden) return;
            _cursorHidden = true;
            Mouse.OverrideCursor = Cursors.None;
        }

        private void ShowCursor()
        {
            if (!_cursorHidden) return;
            _cursorHidden = false;
            Mouse.OverrideCursor = null;
        }

        /// <summary>Every input source ends up here.</summary>
        private void Dispatch(Command c)
        {
            Log("cmd " + c);
            try
            {
                if (_session is { SaveWarningOpen: true })
                {
                    // the buttons still held from the quit combo must not dismiss the warning
                    if (!_pad.ComboDown && (c is Command.Accept or Command.Back or Command.Menu)) { Play(SfxEvent.Select); CloseDialog(); }
                    return;
                }
                if (_starting || _session != null) return; // a game is running: only the quit combo matters
                if (SkipIntro()) return;                    // any button skips the startup reveal

                if (_dialogOpen)
                {
                    if (c == Command.Accept) { Play(SfxEvent.Select); CloseDialog(); }
                    else if (c is Command.Back or Command.Menu) { Play(SfxEvent.Back); CloseDialog(); }
                    return;
                }

                if (_menuOpen) { SheetCommand(c); return; }

                switch (c)
                {
                    case Command.Left: Move(-1); break;
                    case Command.Right: Move(1); break;
                    case Command.Accept: if (CurrentGame is GameItem g) Launch(g); break;
                    case Command.Refresh: Play(SfxEvent.Refresh); Refresh(announce: true); break;
                    case Command.Menu: OpenMenu(); break;
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        // =====================================================================
        // Helpers
        // =====================================================================

        private static readonly IEasingFunction DefaultEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        private static void Anim(IAnimatable target, DependencyProperty dp, double to, int ms, IEasingFunction? ease = null, bool animate = true, int delay = 0)
        {
            if (!animate)
            {
                target.BeginAnimation(dp, null);
                ((DependencyObject)target).SetValue(dp, to);
                return;
            }
            target.BeginAnimation(dp, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease ?? DefaultEase, BeginTime = TimeSpan.FromMilliseconds(delay),
            }, HandoffBehavior.SnapshotAndReplace);
        }

        private static string Spaced(string s) =>
            string.Join(" ", s.Select(ch => ch == ' ' ? " " : ch.ToString()));

        private static string JoinNice(List<string> items)
        {
            if (items.Count <= 1) return string.Join("", items);
            if (items.Count > 8) return string.Join(", ", items.Take(8)) + " and more";
            return string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
        }

        private static string FormatPlayed(GameItem g)
        {
            if (g.LastPlayed is not DateTime d) return "Not played yet";
            int days = (DateTime.Today - d.Date).Days;
            string when = days <= 0 ? "today" : days == 1 ? "yesterday" : days < 7 ? $"{days} days ago"
                        : d.ToString(days < 300 ? "MMM d" : "MMM d, yyyy", CultureInfo.CurrentCulture);
            return $"Played {when}  ·  {FormatDuration(g.PlaySeconds)}";
        }

        private static string FormatDuration(double secs)
        {
            if (secs < 60) return "under a minute";
            var t = TimeSpan.FromSeconds(secs);
            if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} min";
            int h = (int)t.TotalHours;
            return t.Minutes > 0 ? $"{h} h {t.Minutes} min" : $"{h} h";
        }

        private void UpdateClock() => ClockText.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture);

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            try { _installCts?.Cancel(); } catch { }
            try
            {
                _pad.Stop();
                if (_saveTimer.IsEnabled) { _saveTimer.Stop(); SaveUiSettings(); }
                if (CurrentGame != null) _state.LastFocused = CurrentGame.FileName;
                if (_session is { Ended: false } s)
                {
                    // closed while a game is still running: keep the play time so far
                    s.Ended = true;
                    _state.Record(s.Game, s.Started, DateTime.Now - s.Started);
                }
                _state.Save();
            }
            catch { }
        }

        // =====================================================================
        // Test hook: --script "wait:800;key:Right;pad:a;shot:main.png;quit"
        // Keys go through HandleKey and pad buttons through the gamepad's own command event,
        // i.e. exactly the code paths real input uses.
        // =====================================================================

        private async Task RunScript(string script)
        {
            try
            {
                foreach (var raw in script.Split(';'))
                {
                    string step = raw.Trim();
                    if (step.Length == 0) continue;
                    int i = step.IndexOf(':');
                    string cmd = (i < 0 ? step : step[..i]).ToLowerInvariant();
                    string arg = i < 0 ? "" : step[(i + 1)..];
                    switch (cmd)
                    {
                        case "wait": await Task.Delay(int.Parse(arg, CultureInfo.InvariantCulture)); break;
                        case "key": HandleKey((Key)Enum.Parse(typeof(Key), arg, true)); break;
                        case "pad": _pad.Simulate(arg); break;
                        case "shot": SaveShot(arg); break;
                        case "quit": Close(); return;
                    }
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void Log(string msg)
        {
            if (_opt.ShotDir == null) return;
            try
            {
                Directory.CreateDirectory(_opt.ShotDir);
                File.AppendAllText(Path.Combine(_opt.ShotDir, "riftemulation-test.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {msg} focus={_focus} menu={_menuOpen} dialog={_dialogOpen} theme={_theme?.Id} active={IsActive}{Environment.NewLine}");
            }
            catch { }
        }

        private void SaveShot(string name)
        {
            Log("shot " + name);
            string dir = _opt.ShotDir ?? _opt.Root;
            Directory.CreateDirectory(dir);
            var dpi = VisualTreeHelper.GetDpi(this);
            int w = (int)Math.Round(WindowRoot.ActualWidth * dpi.DpiScaleX);
            int h = (int)Math.Round(WindowRoot.ActualHeight * dpi.DpiScaleY);
            var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(WindowRoot);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(dir, name));
            enc.Save(fs);
        }
    }
}
