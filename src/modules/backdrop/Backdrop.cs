using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace RiftEmulation.Backdrops
{
    /// <summary>
    /// Animated, transparent backdrop for RiftEmulation. Draws over whatever the app paints underneath.
    /// Textures are baked on a worker thread at Configure time; each frame only issues a few dozen
    /// DrawImage calls of frozen bitmaps. The frame hook is detached whenever nothing moves
    /// (Paused, unloaded, hidden, speed 0, or "plain" once its fade completes).
    /// </summary>
    public sealed class Backdrop : FrameworkElement
    {
        private static readonly ReadOnlyCollection<string> _styles =
            Array.AsReadOnly(new[] { "rift", "aurora", "starfield", "embers", "grid", "waves", "plain" });

        /// <summary>The supported style names.</summary>
        public static IReadOnlyList<string> Styles { get { return _styles; } }

        private const double SceneFadeSeconds = 0.6;
        private const double AccentFadeSeconds = 0.5;
        private const int MaxScenes = 3;

        private readonly VisualCollection _children;
        private readonly List<Scene> _scenes = new List<Scene>();
        private readonly List<AccentLayer> _accents = new List<AccentLayer>();
        private SceneSpec _spec;
        private int _gen;
        private double _builtAspect;
        private Color? _accent;
        private double _accentStrength = 0.75, _accentTarget = 0.75;
        private bool _paused, _hooked, _loaded, _resetClock = true;
        private TimeSpan _lastRenderingTime;
        private long _lastTicks;
        private DispatcherTimer _resizeTimer, _frameTimer;
        private bool _useVsync;
        private int _maxFps = 30;

        public Backdrop()
        {
            _children = new VisualCollection(this);
            IsHitTestVisible = false;
            Focusable = false;
            ClipToBounds = true;
            Loaded += (s, e) => { _loaded = true; RedrawAll(); UpdateHook(); };
            Unloaded += (s, e) => { _loaded = false; UpdateHook(); };
            IsVisibleChanged += (s, e) => UpdateHook();
        }

        /// <summary>
        /// Animation update rate (extra, optional). Default 30: a render-priority timer drives updates, so WPF
        /// only renders when the backdrop changes (about half the CPU of a vsync loop; motion is slow enough
        /// that 30 Hz reads as smooth). 60 or more hooks CompositionTarget.Rendering for vsync-locked updates,
        /// which costs roughly 4-5% of a core in WPF overhead alone. Clamped to 10..60.
        /// </summary>
        public int MaxFramesPerSecond
        {
            get { return _maxFps; }
            set
            {
                value = Math.Max(10, Math.Min(60, value));
                if (value == _maxFps) return;
                bool was = _hooked;
                if (was) { _hooked = true; SetHooked(false); }
                _maxFps = value;
                UpdateHook();
            }
        }

        /// <summary>True stops all per-frame work and timers; false resumes smoothly.</summary>
        public bool Paused
        {
            get { return _paused; }
            set
            {
                if (_paused == value) return;
                _paused = value;
                if (!value) _resetClock = true;
                else if (_resizeTimer != null) _resizeTimer.Stop();
                UpdateHook();
            }
        }

        /// <summary>
        /// Sets the look. Unknown styles fall back to "plain". intensity 0..1, speed 0..2.
        /// The change cross-fades over ~0.6 s from whatever is showing.
        /// </summary>
        public void Configure(string style, Color a, Color b, Color c, double intensity, double speed)
        {
            VerifyAccess();
            string s = style == null ? "plain" : style.Trim().ToLowerInvariant();
            if (!_styles.Contains(s)) s = "plain";
            intensity = double.IsNaN(intensity) ? 0.7 : Math.Max(0, Math.Min(1, intensity));
            speed = double.IsNaN(speed) ? 1 : Math.Max(0, Math.Min(2, speed));
            var spec = new SceneSpec(s, a, b, c, intensity, speed);
            if (spec.Equals(_spec)) return;
            _spec = spec;
            _accentTarget = 0.35 + 0.65 * intensity;
            StartBuild(spec);
        }

        /// <summary>Tints the backdrop with a subtle wash of the focused game's colour (eased ~0.5 s).</summary>
        public void SetAccent(Color accent)
        {
            VerifyAccess();
            if (_accent.HasValue && _accent.Value == accent) return;
            _accent = accent;
            var layer = new AccentLayer(accent);
            layer.Draw(ActualWidth, ActualHeight);
            foreach (var l in _accents) l.FadeOut(AccentFadeSeconds);
            layer.FadeIn(AccentFadeSeconds);
            _accents.Add(layer);
            _children.Add(layer.Visual);
            while (_accents.Count > MaxScenes) RemoveAccent(0);
            if (!CanAnimate) SnapAll();
            else ApplyAccentOpacity();
            UpdateHook();
        }

        // ------------------------------------------------------------------ building / installing

        private async void StartBuild(SceneSpec spec)
        {
            int gen = ++_gen;
            double aspect = CurrentAspect();
            _builtAspect = aspect;
            Scene scene = await Task.Run(() =>
            {
                if (gen != Volatile.Read(ref _gen)) return null;
                try { return Scene.Create(spec, aspect); }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Backdrop: build failed, using plain: " + ex);
                    try { return Scene.Create(new SceneSpec("plain", spec.A, spec.B, spec.C, spec.Intensity, 0), aspect); }
                    catch { return null; }
                }
            });
            if (scene == null || gen != _gen) return;
            Install(scene);
        }

        private void Install(Scene scene)
        {
            // Continue the timeline when only colours/intensity change, so layouts line up and the fade is a morph.
            Scene prev = _scenes.Count > 0 ? _scenes[_scenes.Count - 1] : null;
            if (prev != null) scene.T = prev.T;

            scene.CreateVisual();
            scene.Draw(ActualWidth, ActualHeight);
            foreach (var s in _scenes) BeginFade(s, 0);
            scene.Fade = 0;
            BeginFade(scene, 1);
            _scenes.Add(scene);
            _children.Insert(_scenes.Count - 1, scene.Visual);
            while (_scenes.Count > MaxScenes) RemoveScene(0);
            if (!CanAnimate) SnapAll();
            else scene.Visual.Opacity = 0;
            UpdateHook();
        }

        private static void BeginFade(Scene s, double to)
        {
            s.FadeFrom = s.Fade; s.FadeTo = to; s.FadeElapsed = 0; s.FadeDur = SceneFadeSeconds;
        }

        /// <summary>Applies all pending transitions instantly (used while paused/unloaded so nothing waits on frames).</summary>
        private void SnapAll()
        {
            for (int i = _scenes.Count - 1; i >= 0; i--)
            {
                Scene s = _scenes[i];
                if (s.FadeTo <= 0) { RemoveScene(i); continue; }
                s.Fade = s.FadeTo; s.FadeElapsed = s.FadeDur; s.Visual.Opacity = s.Fade;
            }
            for (int i = _accents.Count - 1; i >= 0; i--)
            {
                AccentLayer l = _accents[i];
                if (l.To <= 0) { RemoveAccent(i); continue; }
                l.Fade = l.To; l.Elapsed = l.Dur;
            }
            _accentStrength = _accentTarget;
            ApplyAccentOpacity();
        }

        private void RemoveScene(int i)
        {
            _children.Remove(_scenes[i].Visual);
            _scenes.RemoveAt(i);
        }

        private void RemoveAccent(int i)
        {
            _children.Remove(_accents[i].Visual);
            _accents.RemoveAt(i);
        }

        // ------------------------------------------------------------------ frame loop

        private bool CanAnimate { get { return _loaded && IsVisible && !_paused; } }

        private bool NeedsFrames()
        {
            foreach (var s in _scenes)
                if (s.Animated || s.FadeElapsed < s.FadeDur) return true;
            foreach (var l in _accents)
                if (l.Elapsed < l.Dur) return true;
            return Math.Abs(_accentStrength - _accentTarget) > 0.002;
        }

        private void UpdateHook()
        {
            bool want = CanAnimate && NeedsFrames();
            if (want == _hooked) return;
            SetHooked(want);
        }

        private void SetHooked(bool want)
        {
            if (want)
            {
                _hooked = true;
                _resetClock = true;
                _useVsync = _maxFps >= 60;
                if (_useVsync) CompositionTarget.Rendering += OnRendering;
                else
                {
                    if (_frameTimer == null)
                    {
                        _frameTimer = new DispatcherTimer(DispatcherPriority.Render);
                        _frameTimer.Tick += OnFrameTimer;
                    }
                    _frameTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / _maxFps);
                    _frameTimer.Start();
                }
            }
            else
            {
                _hooked = false;
                CompositionTarget.Rendering -= OnRendering;
                if (_frameTimer != null) _frameTimer.Stop();
            }
        }

        private void OnFrameTimer(object sender, EventArgs e)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = _resetClock ? 0 : (now - _lastTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
            _resetClock = false;
            _lastTicks = now;
            if (dt > 0.1) dt = 0.1;
            Tick(dt);
        }

        private void OnRendering(object sender, EventArgs e)
        {
            var re = e as RenderingEventArgs;
            TimeSpan now = re != null ? re.RenderingTime : TimeSpan.Zero;
            if (!_resetClock && now == _lastRenderingTime) return;   // Rendering can fire twice per frame
            double dt = _resetClock ? 0 : (now - _lastRenderingTime).TotalSeconds;
            _resetClock = false;
            _lastRenderingTime = now;
            if (dt < 0) dt = 0;
            if (dt > 0.1) dt = 0.1;
            Tick(dt);
        }

        private void Tick(double dt)
        {
            double w = ActualWidth, h = ActualHeight;
            for (int i = _scenes.Count - 1; i >= 0; i--)
            {
                Scene s = _scenes[i];
                if (s.FadeElapsed < s.FadeDur)
                {
                    s.FadeElapsed += dt;
                    double p = Math.Min(1, s.FadeElapsed / s.FadeDur);
                    p = p * p * (3 - 2 * p);
                    s.Fade = s.FadeFrom + (s.FadeTo - s.FadeFrom) * p;
                    s.Visual.Opacity = s.Fade;
                    if (s.FadeElapsed >= s.FadeDur && s.FadeTo <= 0) { RemoveScene(i); continue; }
                }
                if (s.Animated)
                {
                    s.T += dt * s.Spec.Speed;
                    s.Draw(w, h);
                }
            }
            for (int i = _accents.Count - 1; i >= 0; i--)
            {
                AccentLayer l = _accents[i];
                if (l.Elapsed < l.Dur)
                {
                    l.Elapsed += dt;
                    double p = Math.Min(1, l.Elapsed / l.Dur);
                    p = p * p * (3 - 2 * p);
                    l.Fade = l.From + (l.To - l.From) * p;
                    if (l.Elapsed >= l.Dur && l.To <= 0) { RemoveAccent(i); continue; }
                }
            }
            if (Math.Abs(_accentStrength - _accentTarget) > 0.002)
                _accentStrength += (_accentTarget - _accentStrength) * Math.Min(1, dt * 6);
            else _accentStrength = _accentTarget;
            ApplyAccentOpacity();
            if (!NeedsFrames()) UpdateHook();
        }

        private void ApplyAccentOpacity()
        {
            foreach (var l in _accents) l.Visual.Opacity = l.Fade * _accentStrength;
        }

        // ------------------------------------------------------------------ layout

        private double CurrentAspect()
        {
            double w = ActualWidth, h = ActualHeight;
            return (w > 1 && h > 1) ? w / h : 16.0 / 9.0;
        }

        private void RedrawAll()
        {
            double w = ActualWidth, h = ActualHeight;
            foreach (var s in _scenes) s.Draw(w, h);
            foreach (var l in _accents) l.Draw(w, h);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            RedrawAll();
            if (_spec != null && _builtAspect > 0 && Math.Abs(CurrentAspect() / _builtAspect - 1) > 0.04)
            {
                if (_resizeTimer == null)
                {
                    _resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
                    _resizeTimer.Tick += (s, e) => { _resizeTimer.Stop(); if (_spec != null) StartBuild(_spec); };
                }
                _resizeTimer.Stop();
                _resizeTimer.Start();
            }
        }

        protected override Size MeasureOverride(Size availableSize) { return new Size(0, 0); }
        protected override Size ArrangeOverride(Size finalSize) { return finalSize; }
        protected override int VisualChildrenCount { get { return _children.Count; } }
        protected override Visual GetVisualChild(int index) { return _children[index]; }

        // ------------------------------------------------------------------ accent wash

        private sealed class AccentLayer
        {
            public readonly DrawingVisual Visual = new DrawingVisual();
            private readonly Brush _bottom, _top;
            public double Fade, From, To, Elapsed, Dur;

            public AccentLayer(Color c)
            {
                var rb = new RadialGradientBrush
                {
                    Center = new Point(0.5, 1.0), GradientOrigin = new Point(0.5, 1.0), RadiusX = 0.6, RadiusY = 0.9,
                };
                rb.GradientStops.Add(new GradientStop(Color.FromArgb(56, c.R, c.G, c.B), 0));
                rb.GradientStops.Add(new GradientStop(Color.FromArgb(24, c.R, c.G, c.B), 0.45));
                rb.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                rb.Freeze();
                _bottom = rb;
                var lb = new LinearGradientBrush(Color.FromArgb(22, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
                lb.Freeze();
                _top = lb;
            }

            public void Draw(double w, double h)
            {
                using (DrawingContext dc = Visual.RenderOpen())
                {
                    if (w <= 0 || h <= 0) return;
                    dc.DrawRectangle(_bottom, null, new Rect(-0.1 * w, 0.3 * h, 1.2 * w, 0.7 * h));
                    dc.DrawRectangle(_top, null, new Rect(0, 0, w, 0.28 * h));
                }
            }

            public void FadeIn(double dur) { From = 0; Fade = 0; To = 1; Elapsed = 0; Dur = dur; }
            public void FadeOut(double dur) { From = Fade; To = 0; Elapsed = 0; Dur = dur; }
        }
    }
}
