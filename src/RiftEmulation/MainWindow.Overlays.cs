using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using RiftEmulation.Audio;
using Path = System.IO.Path;

namespace RiftEmulation
{
    public partial class MainWindow
    {
        private sealed class Session
        {
            public GameItem Game = null!;
            public Process Process = null!;
            public DateTime Started;
            public bool Ended;
            public bool QuitRequested;
            public DispatcherTimer? KillTimer;
            public bool SaveWarningOpen;
            public DateTime QuitAnywayUntil; // the warning was just seen: the next hold quits
        }

        private enum DialogKind { Warning, Error, Info }

        private Session? _session;
        private bool _starting;
        private bool _launchVisualsActive;
        private bool _dialogOpen;
        private Action? _dialogClosed;
        private readonly DispatcherTimer _toastTimer;
        private Storyboard? _padPulse;
        private bool _introRunning;

        // =====================================================================
        // Startup reveal: the logo, a seam of light, then the rift opens onto the shelf
        // =====================================================================

        private async void PlayIntro()
        {
            _introRunning = true;
            IntroOverlay.Visibility = Visibility.Visible;
            IntroOverlay.Opacity = 1;
            double half = StageH / 2 + 4;
            Play(SfxEvent.Startup);

            var outQ = new QuinticEase { EasingMode = EasingMode.EaseInOut };
            var markOp = new DoubleAnimationUsingKeyFrames();
            markOp.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            markOp.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            markOp.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900))));
            markOp.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1120)), new CubicEase()));
            IntroMark.BeginAnimation(OpacityProperty, markOp);
            IntroMarkScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(620)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
            IntroMarkScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(620)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
            Anim(IntroSeamScale, ScaleTransform.ScaleXProperty, 1, 520, new CubicEase { EasingMode = EasingMode.EaseOut }, true, 260);
            Anim(IntroTopShift, TranslateTransform.YProperty, -half, 640, outQ, true, 980);
            Anim(IntroBottomShift, TranslateTransform.YProperty, half, 640, outQ, true, 980);
            Anim(IntroSeam, OpacityProperty, 0, 380, null, true, 1250);

            // cards rise in one after another as the rift opens
            for (int i = 0; i < _cards.Count; i++)
            {
                var c = _cards[i];
                c.Root.Opacity = 0;
                Anim(c.Root, OpacityProperty, 1, 380, null, true, 1080 + Math.Min(i, 8) * 55);
                c.LiftY.Snap(70);
            }
            TopBarShift.Y = -20; BottomBar.Opacity = 0; Details.Opacity = 0;
            Anim(TopBarShift, TranslateTransform.YProperty, 0, 600, new QuinticEase { EasingMode = EasingMode.EaseOut }, true, 1100);
            Anim(BottomBar, OpacityProperty, 1, 500, null, true, 1250);
            Anim(Details, OpacityProperty, 1, 500, null, true, 1250);

            await Task.Delay(1050);
            if (!_introRunning) return;
            for (int i = 0; i < _cards.Count; i++)
            {
                int k = i;
                var c = _cards[i];
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(Math.Min(k, 8) * 55);
                    if (_cards.Contains(c)) c.LiftY.To(k == _focus ? -Lift : 0);
                });
            }
            await Task.Delay(700);
            if (_introRunning) FinishIntro();
        }

        /// <returns>true if a reveal was running (the button press is consumed).</returns>
        private bool SkipIntro()
        {
            if (!_introRunning) return false;
            FinishIntro();
            return true;
        }

        private void FinishIntro()
        {
            _introRunning = false;
            IntroOverlay.Visibility = Visibility.Collapsed;
            foreach (var el in new IAnimatable[] { IntroMark, IntroSeam, BottomBar, Details })
                el.BeginAnimation(OpacityProperty, null);
            IntroMarkScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            IntroMarkScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            IntroSeamScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            IntroTopShift.BeginAnimation(TranslateTransform.YProperty, null);
            IntroBottomShift.BeginAnimation(TranslateTransform.YProperty, null);
            TopBarShift.BeginAnimation(TranslateTransform.YProperty, null);
            TopBarShift.Y = 0; BottomBar.Opacity = 1; Details.Opacity = 1;
            foreach (var c in _cards) { c.Root.BeginAnimation(OpacityProperty, null); c.Root.Opacity = 1; }
            ApplyFocus(true);
            if (_themeProblems.Count > 0 && (_scan == null || _scan.Warnings.Count == 0)) ShowThemeProblems();
            if (NeedsFirstRun) OpenSetup();
        }

        // =====================================================================
        // Launching
        // =====================================================================

        private async void Launch(GameItem g)
        {
            try
            {
                if (g.IsIncompatible)
                {
                    // Shown so the user knows it's there, but never launched.
                    NotReady(g, "This game can't be played here", g.IncompatibleReason!,
                        "It stays on your shelf so you can see it, but RiftEmulation won't try to start it.", DialogKind.Error);
                    return;
                }
                if (g.NeedsComponent && g.Emulator == null)
                {
                    // straight to the emulator that plays it, already ticked
                    Play(SfxEvent.Select);
                    OpenMenu(EmulatorsPage(fromOptions: true, preselect: g.NeedsComponentId));
                    return;
                }
                var em = g.Emulator;
                if (em == null)
                {
                    NotReady(g, "This game can't start yet",
                        g.MissingEmulatorReason ?? $"None of the installed emulators can open {Path.GetExtension(g.Path)} files.",
                        "Once the right emulator is set up, it will show as Ready.", DialogKind.Warning);
                    return;
                }
                if (!em.Ready)
                {
                    NotReady(g, $"{em.Name} needs setting up",
                        string.IsNullOrWhiteSpace(em.NotReadyReason) ? $"{em.Name} isn't ready to run games yet." : em.NotReadyReason,
                        $"\"{g.Title}\" will be playable as soon as that's sorted.", DialogKind.Warning);
                    return;
                }
                string exe = em.ExePath;
                if (exe.Length == 0 || !File.Exists(exe))
                {
                    NotReady(g, $"Can't find {em.Name}",
                        "RiftEmulation expected to find the emulator here:\n" + (exe.Length == 0 ? em.Folder : exe),
                        "It may have been moved or deleted. Reinstalling it in that folder will fix this.", DialogKind.Error);
                    return;
                }
                if (!File.Exists(g.Path))
                {
                    NotReady(g, "Game file is missing",
                        "This file isn't where it used to be:\n" + g.Path,
                        $"Press {RefreshKey} to refresh the list.", DialogKind.Error);
                    return;
                }

                // No controller switched on: the emulator is set up for the keyboard (and mouse) instead.
                bool keyboard = _pad.ConnectedCount == 0;
                InputSetup.Prepare(em, !keyboard, Log);
                WiiUKeys.Import(em, g.Path, Log); // encrypted .wud/.wux: copy the .key beside it into Cemu's keys.txt
                SetRunHint(keyboard);

                Play(SfxEvent.Launch);
                _starting = true;
                ShowRunOverlay(g);
                await Task.Delay(760);

                Process? p;
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
                        WorkingDirectory = em.Folder,
                        UseShellExecute = false,
                    };
                    foreach (var a in em.Args)
                        psi.ArgumentList.Add(a.Replace("{game}", g.Path, StringComparison.OrdinalIgnoreCase));
                    Log("launch args: " + string.Join(" | ", psi.ArgumentList));
                    p = Process.Start(psi);
                    if (p == null) throw new InvalidOperationException("Windows didn't start the program.");
                }
                catch (Exception ex)
                {
                    _starting = false;
                    HideRunOverlay(false);
                    ShowDialog($"{em.Name} didn't start", "Windows reported: " + ex.Message,
                        "Check that the emulator is installed properly in its folder.", DialogKind.Error);
                    return;
                }

                var s = new Session { Game = g, Process = p, Started = DateTime.Now };
                _session = s;
                _starting = false;
                _pad.ComboEnabled = true;
                _state.LastFocused = g.FileName;
                RunState.Text = keyboard ? "Now playing with keyboard controls" : "Now playing";
                SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                Spinner.Visibility = Visibility.Collapsed;
                UpdateBackdropPause();

                p.EnableRaisingEvents = true;
                p.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() => OnGameExited(s)));
                if (p.HasExited) { OnGameExited(s); return; }

                Log($"started pid={p.Id} exe={exe}");
                await Task.Delay(1300);
                if (_session == s && !s.Ended) WindowState = WindowState.Minimized; // get out of the way
                Log("window state " + WindowState);
            }
            catch (Exception ex)
            {
                _starting = false;
                HideRunOverlay(false);
                ShowError(ex);
            }
        }

        private void NotReady(GameItem g, string title, string msg, string foot, DialogKind kind)
        {
            // a little "no" shake on the card, then explain
            if (_focus < _cards.Count) _cards[_focus].Offset.Kick(900);
            Play(SfxEvent.Error);
            ShowDialog(title, msg, foot, kind);
        }

        private void OnGameExited(Session s)
        {
            if (s.Ended) return;
            s.Ended = true;
            if (_session == s) _session = null;
            _pad.ComboEnabled = _session != null;
            s.KillTimer?.Stop();
            if (s.SaveWarningOpen) CloseDialog();

            var played = DateTime.Now - s.Started;
            int? code = null;
            try { code = s.Process.ExitCode; } catch { }
            try { s.Process.Dispose(); } catch { }
            _state.Record(s.Game, s.Started, played);

            RestoreWindow();
            UpdateBackdropPause();
            Play(SfxEvent.Return);
            Log($"game exited code={code} played={played.TotalSeconds:0.0}s quitRequested={s.QuitRequested} state={WindowState}");

            int idx = _cards.FindIndex(c => ReferenceEquals(c.Game, s.Game));
            if (idx < 0) idx = _cards.FindIndex(c => string.Equals(c.Game.Path, s.Game.Path, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _focus = idx;
            HideRunOverlay(true);
            UpdateDetails(0);

            if (!s.QuitRequested && played.TotalSeconds < 5 && code is int c && c != 0)
            {
                Play(SfxEvent.Error);
                ShowDialog($"{s.Game.Emulator?.Name ?? "The emulator"} closed right away",
                    $"It stopped (error code {c}) before \"{s.Game.Title}\" got going.",
                    "The emulator may need setting up, or it may not support this game file.", DialogKind.Warning);
            }
        }

        private void OnQuitCombo()
        {
            var s = _session;
            if (s == null || s.Ended || s.QuitRequested) return;
            if (!s.SaveWarningOpen && DateTime.Now > s.QuitAnywayUntil
                && DateTime.Now - s.Started > TimeSpan.FromMinutes(1)
                && SaveCheck.SavedSince(s.Game.Emulator, s.Started) == false)
            {
                WarnNotSaved(s);
                return;
            }
            s.QuitRequested = true;
            bool asked = false;
            try { if (!s.Process.HasExited) asked = s.Process.CloseMainWindow(); } catch { }
            s.KillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(asked ? 4 : 1.5) };
            s.KillTimer.Tick += (_, _) =>
            {
                s.KillTimer!.Stop();
                if (s.Ended) return;
                try { if (!s.Process.HasExited) s.Process.Kill(entireProcessTree: true); } catch { }
            };
            s.KillTimer.Start();
        }

        /// <summary>Closing the emulator throws away anything the game hasn't saved, so say so before the first quit.</summary>
        private void WarnNotSaved(Session s)
        {
            Log("quit: nothing saved this session, warning");
            s.SaveWarningOpen = true;
            RestoreWindow();
            Play(SfxEvent.Error);
            ShowDialog("You haven't saved", $"\"{s.Game.Title}\" hasn't saved since you started it. Quit now and you lose that progress.\n\nGo back, save from the game's own menu, and wait until it says it has saved.",
                $"To quit without saving, hold {(_kbm ? "Esc" : "View + Menu")} again.", DialogKind.Warning, () =>
                {
                    s.SaveWarningOpen = false;
                    s.QuitAnywayUntil = DateTime.Now.AddSeconds(10);
                    if (s.Ended || s.QuitRequested) return;
                    WindowState = WindowState.Minimized;
                    try { s.Process.Refresh(); Native.ForceForeground(s.Process.MainWindowHandle); } catch { }
                });
        }

        private void RestoreWindow()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized)
                WindowState = _fullscreen ? WindowState.Maximized : WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Focus();
        }

        /// <summary>The launch transition: the shelf parts, a seam of light tears open and the game card steps forward.</summary>
        private void ShowRunOverlay(GameItem g)
        {
            _launchVisualsActive = true;
            var card = _cards.FirstOrDefault(c => ReferenceEquals(c.Game, g));
            RunCover.Source = card?.Cover;
            RunCoverHost.Clip = new RectangleGeometry(new Rect(0, 0, 230, 312), _theme.CardRadius, _theme.CardRadius);
            RunTitle.Text = g.Title;
            RunState.Text = "Opening the rift";
            Spinner.Visibility = Visibility.Visible;

            // the shelf reacts first
            for (int i = 0; i < _cards.Count; i++)
            {
                var c = _cards[i];
                if (c == card) { c.Scale.To(1.2); c.LiftY.To(-24); }
                else { c.Offset.To(Math.Sign(i - _focus) * 140); Anim(c.Root, OpacityProperty, 0, 300); }
            }
            Anim(Details, OpacityProperty, 0, 200);

            double w = StageW, h = StageH;
            RunOverlay.Visibility = Visibility.Visible;
            RunOverlay.Opacity = 1;
            RunContent.Opacity = 0;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseInOut };
            RunClip.BeginAnimation(RectangleGeometry.RectProperty,
                new RectAnimation(new Rect(w / 2, 0, 0, h), new Rect(0, 0, w, h), TimeSpan.FromMilliseconds(620)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(160) });
            TearEdgeL.Opacity = TearEdgeR.Opacity = 1;
            TearEdgeL.Height = TearEdgeR.Height = h;
            TearShiftL.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, -w / 2 - 10, TimeSpan.FromMilliseconds(620)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(160) });
            TearShiftR.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, w / 2 + 10, TimeSpan.FromMilliseconds(620)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(160) });
            var seamIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
            TearEdgeL.BeginAnimation(HeightProperty, null);
            Anim(RunContent, OpacityProperty, 1, 380, null, true, 520);
            RunContentShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(600))
            { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }, BeginTime = TimeSpan.FromMilliseconds(520) });
            TearEdgeL.BeginAnimation(OpacityProperty, seamIn);
            TearEdgeR.BeginAnimation(OpacityProperty, seamIn);
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        }

        /// <summary>Close the rift again and bring the shelf back.</summary>
        private void HideRunOverlay(bool animate)
        {
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            _launchVisualsActive = false;
            foreach (var c in _cards) { c.Root.BeginAnimation(OpacityProperty, null); c.Root.Opacity = 1; }
            Details.BeginAnimation(OpacityProperty, null);
            Details.Opacity = 1;
            if (!animate || RunOverlay.Visibility != Visibility.Visible)
            {
                RunOverlay.BeginAnimation(OpacityProperty, null);
                RunOverlay.Visibility = Visibility.Collapsed;
                ApplyFocus(true);
                return;
            }
            double w = StageW, h = StageH;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseInOut };
            Anim(RunContent, OpacityProperty, 0, 200);
            var close = new RectAnimation(new Rect(w / 2, 0, 0, h), TimeSpan.FromMilliseconds(520)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(120) };
            close.Completed += (_, _) => { if (_session == null && !_starting) RunOverlay.Visibility = Visibility.Collapsed; };
            RunClip.BeginAnimation(RectangleGeometry.RectProperty, close);
            Anim(TearShiftL, TranslateTransform.XProperty, 0, 520, ease, true, 120);
            Anim(TearShiftR, TranslateTransform.XProperty, 0, 520, ease, true, 120);
            Anim(TearEdgeL, OpacityProperty, 0, 220, null, true, 560);
            Anim(TearEdgeR, OpacityProperty, 0, 220, null, true, 560);
            // cards come back from where they were pushed
            ApplyFocus(true);
        }

        // =====================================================================
        // Dialog, toast, errors
        // =====================================================================

        private void ShowDialog(string title, string message, string? footnote, DialogKind kind, Action? onClose = null)
        {
            if (_menuOpen) HideMenuInstantly();
            Color c = kind switch { DialogKind.Error => _theme.Danger, DialogKind.Info => _theme.SecondaryHi, _ => _theme.Warn };
            DialogIcon.Text = kind switch { DialogKind.Error => "", DialogKind.Info => "", _ => "" };
            DialogIcon.Foreground = new SolidColorBrush(c);
            DialogIconBg.Fill = new SolidColorBrush(CoverArt.WithAlpha(c, 0x26));
            DialogIconRing.Stroke = new SolidColorBrush(CoverArt.WithAlpha(c, 0x66));
            DialogTitle.Text = title;
            DialogMessage.Text = message;
            DialogFootnote.Text = footnote ?? "";
            DialogFootnote.Visibility = string.IsNullOrWhiteSpace(footnote) ? Visibility.Collapsed : Visibility.Visible;
            _dialogClosed = onClose;
            _dialogOpen = true;
            DialogOverlay.Visibility = Visibility.Visible;
            DialogOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            var back = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
            DialogScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = back });
            DialogScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = back });
        }

        private void CloseDialog()
        {
            if (!_dialogOpen) return;
            _dialogOpen = false;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
            a.Completed += (_, _) => { if (!_dialogOpen) DialogOverlay.Visibility = Visibility.Collapsed; };
            DialogOverlay.BeginAnimation(OpacityProperty, a);
            var cb = _dialogClosed;
            _dialogClosed = null;
            cb?.Invoke();
        }

        public void ShowError(Exception ex)
        {
            _starting = false;
            if (_session == null) HideRunOverlay(false);
            Play(SfxEvent.Error);
            ShowDialog("Something went wrong", ex.Message,
                "RiftEmulation is still running, so you can carry on.", DialogKind.Error);
        }

        private void ShowToast(string text, bool warning = false)
        {
            ToastText.Text = text;
            ToastIcon.Text = warning ? "" : "";
            ToastIcon.SetResourceReference(TextBlock.ForegroundProperty, warning ? "WarnBrush" : "PrimaryBrush");
            Anim(Toast, OpacityProperty, 1, 220);
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(420))
            { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(warning ? 5 : 2.6);
            _toastTimer.Start();
        }

        private void HideToast()
        {
            Anim(Toast, OpacityProperty, 0, 320);
            Anim(ToastShift, TranslateTransform.YProperty, 10, 320);
        }

        // =====================================================================
        // Controller pill
        // =====================================================================

        private void UpdatePadPill(int count, bool announce)
        {
            if (count > 0)
            {
                PadDot.SetResourceReference(Shape.FillProperty, "GoodBrush");
                PadText.Text = count == 1 ? "Controller connected" : $"{count} controllers connected";
                _padPulse?.Stop(this);
                _padPulse = null;
                PadDotHalo.Opacity = 0;
                if (announce) { ShowToast("Controller connected"); Play(SfxEvent.ControllerOn); }
            }
            else
            {
                PadDot.SetResourceReference(Shape.FillProperty, "WarnBrush");
                PadText.Text = "No controller: keyboard controls";
                if (_padPulse == null)
                {
                    var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
                    var sx = new DoubleAnimation(1, 2.6, TimeSpan.FromSeconds(1.6)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                    var sy = sx.Clone();
                    var op = new DoubleAnimation(0.6, 0, TimeSpan.FromSeconds(1.6));
                    Storyboard.SetTarget(sx, PadDotHalo); Storyboard.SetTargetProperty(sx, new PropertyPath("RenderTransform.ScaleX"));
                    Storyboard.SetTarget(sy, PadDotHalo); Storyboard.SetTargetProperty(sy, new PropertyPath("RenderTransform.ScaleY"));
                    Storyboard.SetTarget(op, PadDotHalo); Storyboard.SetTargetProperty(op, new PropertyPath(OpacityProperty));
                    sb.Children.Add(sx); sb.Children.Add(sy); sb.Children.Add(op);
                    sb.Begin(this, true);
                    _padPulse = sb;
                }
                if (announce) { ShowToast("Controller disconnected", warning: true); Play(SfxEvent.ControllerOff); }
            }
        }

        // =====================================================================
        // Button hint glyphs (plain letter-in-a-circle vector glyphs, theme coloured)
        // =====================================================================

        private void BuildHints()
        {
            HintBar.Children.Clear();
            HintBar.Children.Add(Hint("A", "Play"));
            HintBar.Children.Add(Hint("Y", "Refresh"));
            HintBar.Children.Add(Hint("menu", "Options"));

            QuitHint.Children.Clear();
            QuitHint.Children.Add(Label("Hold", 0));
            if (_kbm) QuitHint.Children.Add(KeyCap("Esc", 10, false));
            else
            {
                QuitHint.Children.Add(Glyph("view", 28, false, 10));
                QuitHint.Children.Add(Label("+", 8));
                QuitHint.Children.Add(Glyph("menu", 28, false, 8));
            }
            QuitHint.Children.Add(Label("to quit a game", 10));

            if (_session == null && !_starting) SetRunHint(_kbm);

            EmptyHint.Children.Clear();
            EmptyHint.Children.Add(Hint("Y", "Refresh"));
            EmptyHint.Children.Add(Hint("menu", "Options"));
        }

        /// <summary>Swaps every button hint between controller glyphs and keyboard keys.</summary>
        private void RefreshHints()
        {
            BuildHints();
            if (_page != null) BuildMenuHints(_page);
            foreach (var t in new[] { PlayGlyphText, DialogOkGlyph })
            {
                t.Text = _kbm ? "\uE751" : "A"; // the Enter key symbol
                if (_kbm) t.FontFamily = (FontFamily)FindResource("IconFont");
                else t.ClearValue(TextBlock.FontFamilyProperty);
            }
            if (_scan != null && _cards.Count == 0) UpdateEmptyState();
        }

        /// <summary>A keyboard key drawn as a small rounded cap.</summary>
        private static Border KeyCap(string text, double left, bool primary)
        {
            var cap = new Border
            {
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5), Padding = new Thickness(9, 2, 9, 3), MinWidth = 32, Height = 30,
                Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            var t = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (primary)
            {
                cap.SetResourceReference(Border.BackgroundProperty, "PrimaryGradBrush");
                cap.BorderThickness = new Thickness(0);
                cap.Padding = new Thickness(10.5, 3.5, 10.5, 4.5);
                t.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
            }
            else
            {
                cap.SetResourceReference(Border.BorderBrushProperty, "TextMutedBrush");
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            }
            cap.Child = t;
            return cap;
        }

        /// <summary>How to get back to the shelf, for whichever input the game was started with.</summary>
        private void SetRunHint(bool keyboard)
        {
            RunHint.Children.Clear();
            RunHint.Children.Add(Label("Hold", 0, 19, "TextDimBrush"));
            if (keyboard)
            {
                RunHint.Children.Add(KeyCap("Esc", 10, false));
                RunHint.Children.Add(Label("on your keyboard to quit the game", 10, 19, "TextDimBrush"));
            }
            else
            {
                RunHint.Children.Add(Glyph("view", 30, false, 10));
                RunHint.Children.Add(Label("+", 8, 19, "TextDimBrush"));
                RunHint.Children.Add(Glyph("menu", 30, false, 8));
                RunHint.Children.Add(Label("on your controller to quit the game", 10, 19, "TextDimBrush"));
            }
        }

        private static TextBlock Label(string text, double left, double size = 17, string key = "TextMutedBrush")
        {
            var tb = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 0, 1) };
            tb.SetResourceReference(TextBlock.ForegroundProperty, key);
            return tb;
        }

        private FrameworkElement Hint(string glyph, string label, double size = 18)
        {
            // Every hint is also a button: click it to do what it says.
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(30, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            void Click(FrameworkElement el, Command c) => el.MouseLeftButtonUp += (_, e) => { e.Handled = true; Dispatch(c); };
            if (!_kbm) sp.Children.Add(Glyph(glyph, 32, glyph == "A", 0));
            else if (glyph == "lr")
            {
                var l = KeyCap("\u2190", 0, false); Click(l, Command.Left);
                var r = KeyCap("\u2192", 6, false); Click(r, Command.Right);
                sp.Children.Add(l);
                sp.Children.Add(r);
            }
            else sp.Children.Add(KeyCap(glyph switch { "A" => "Enter", "B" => "Esc", "Y" => "F5", "menu" => "Esc", _ => glyph }, 0, glyph == "A"));
            var tb = new TextBlock { Text = label, FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 1) };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            sp.Children.Add(tb);
            switch (glyph)
            {
                case "A": Click(sp, Command.Accept); break;
                case "B": Click(sp, Command.Back); break;
                case "Y": Click(sp, Command.Refresh); break;
                case "menu": Click(sp, Command.Menu); break;
                default: sp.Cursor = null; break;
            }
            return sp;
        }

        /// <summary>An outlined circle with a letter, or a minimal pictogram for View / Menu / left-right.</summary>
        private static FrameworkElement Glyph(string kind, double size, bool filled, double left)
        {
            var g = new Grid { Width = size, Height = size, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            string fgKey = filled ? "OnPrimaryBrush" : "TextDimBrush";
            var ring = new Ellipse { StrokeThickness = Math.Max(1.5, size / 17) };
            if (filled) { ring.SetResourceReference(Shape.FillProperty, "PrimaryGradBrush"); ring.StrokeThickness = 0; }
            else ring.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
            g.Children.Add(ring);
            double u = size / 32.0;
            if (kind == "menu")
            {
                var geo = new GeometryGroup();
                for (int i = -1; i <= 1; i++)
                    geo.Children.Add(new RectangleGeometry(new Rect(10 * u, (16 + i * 4.6 - 0.9) * u, 12 * u, 1.8 * u), 0.9 * u, 0.9 * u));
                var p = new System.Windows.Shapes.Path { Data = geo };
                p.SetResourceReference(Shape.FillProperty, fgKey);
                g.Children.Add(p);
            }
            else if (kind == "view")
            {
                var back = new RectangleGeometry(new Rect(12.5 * u, 9.5 * u, 9 * u, 9 * u), 1.4 * u, 1.4 * u);
                var front = new RectangleGeometry(new Rect(9.5 * u, 13 * u, 9 * u, 9 * u), 1.4 * u, 1.4 * u);
                var p1 = new System.Windows.Shapes.Path { Data = back, StrokeThickness = 1.6 * u };
                p1.SetResourceReference(Shape.StrokeProperty, fgKey);
                var p2 = new System.Windows.Shapes.Path { Data = front, StrokeThickness = 1.6 * u };
                p2.SetResourceReference(Shape.StrokeProperty, fgKey);
                p2.SetResourceReference(Shape.FillProperty, "SurfaceBrush");
                g.Children.Add(p1);
                g.Children.Add(p2);
            }
            else if (kind == "lr")
            {
                var geo = Geometry.Parse($"M{13 * u},{11 * u} L{8 * u},{16 * u} L{13 * u},{21 * u} M{19 * u},{11 * u} L{24 * u},{16 * u} L{19 * u},{21 * u}");
                var p = new System.Windows.Shapes.Path { Data = geo, StrokeThickness = 2 * u, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                p.SetResourceReference(Shape.StrokeProperty, fgKey);
                g.Children.Add(p);
            }
            else
            {
                var tb = new TextBlock
                {
                    Text = kind, FontSize = size * 0.47, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, size * 0.03),
                };
                tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
                g.Children.Add(tb);
            }
            return g;
        }
    }
}
