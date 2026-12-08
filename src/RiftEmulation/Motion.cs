using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace RiftEmulation
{
    /// <summary>
    /// A damped spring driven by the render loop. Interruptible: changing the target mid-flight keeps the velocity,
    /// which is what makes focus changes feel physical rather than canned.
    /// </summary>
    public sealed class Spring
    {
        public double Value { get; private set; }
        public double Velocity { get; private set; }
        public double Target { get; private set; }
        public double Stiffness;   // k
        public double Damping;     // c  (critical = 2*sqrt(k))
        public double Epsilon;
        private readonly Action<double> _apply;
        internal bool Active;

        public Spring(double initial, Action<double> apply, double stiffness = 320, double damping = 24, double epsilon = 0.001)
        {
            Value = Target = initial;
            Stiffness = stiffness;
            Damping = damping;
            Epsilon = epsilon;
            _apply = apply;
            _apply(initial);
        }

        public void To(double target)
        {
            Target = target;
            if (Math.Abs(Target - Value) > Epsilon || Math.Abs(Velocity) > Epsilon) SpringLoop.Add(this);
        }

        public void Kick(double velocity)
        {
            Velocity += velocity;
            SpringLoop.Add(this);
        }

        public void Snap(double value)
        {
            Value = Target = value;
            Velocity = 0;
            _apply(value);
        }

        /// <returns>false once settled.</returns>
        internal bool Step(double dt)
        {
            double a = -Stiffness * (Value - Target) - Damping * Velocity;
            Velocity += a * dt;
            Value += Velocity * dt;
            if (Math.Abs(Value - Target) < Epsilon && Math.Abs(Velocity) < Epsilon * 10)
            {
                Value = Target;
                Velocity = 0;
                _apply(Value);
                return false;
            }
            return true;
        }

        internal void Apply() => _apply(Value);
    }

    internal static class SpringLoop
    {
        private static readonly List<Spring> Active = new();
        private static readonly Stopwatch Clock = new();
        private static double _last;
        private static bool _hooked;

        public static void Add(Spring s)
        {
            if (s.Active) return;
            s.Active = true;
            Active.Add(s);
            if (!_hooked)
            {
                _hooked = true;
                if (!Clock.IsRunning) Clock.Start();
                _last = Clock.Elapsed.TotalSeconds;
                CompositionTarget.Rendering += OnRendering;
            }
        }

        private static void OnRendering(object? sender, EventArgs e)
        {
            double now = Clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _last, 0, 0.05);
            _last = now;
            const double step = 1.0 / 480;
            int n = Math.Max(1, (int)Math.Ceiling(dt / step));
            double h = dt / n;
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var s = Active[i];
                bool alive = true;
                for (int k = 0; k < n && alive; k++) alive = s.Step(h);
                if (alive) s.Apply();
                else { s.Active = false; Active.RemoveAt(i); }
            }
            if (Active.Count == 0)
            {
                CompositionTarget.Rendering -= OnRendering;
                _hooked = false;
            }
        }
    }
}
