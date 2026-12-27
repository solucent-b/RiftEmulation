using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace RiftEmulation
{
    /// <summary>The handful of things the launcher can be asked to do. Keyboard, mouse and controller all funnel into this.</summary>
    public enum Command { Left, Right, Up, Down, Accept, Back, Refresh, Menu }

    /// <summary>
    /// Polls every XInput slot (0-3) on the UI thread. No configuration: any connected Xbox-compatible pad drives the UI.
    /// - Connected slots are read every tick (~60 Hz). Empty slots are only probed once a second, because
    ///   XInputGetState on an empty slot is comparatively expensive. That probe is what gives hot-plug.
    /// - Buttons fire on the press edge. Edges are tracked even while the window is inactive, so a button that is
    ///   already held when the launcher regains focus does not fire.
    /// - Directions (D-pad or left stick past a deadzone, with hysteresis) fire once, then repeat after an initial delay.
    /// - Commands are only raised while <see cref="IsActive"/> returns true (the launcher is the foreground window).
    /// - The View+Menu hold combo is reported regardless of focus, but only while <see cref="ComboEnabled"/> is true
    ///   (i.e. while a game we launched is running).
    /// </summary>
    public sealed class GamepadPoller
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private const uint ERROR_SUCCESS = 0;
        private const int VK_ESCAPE = 0x1B;

        public const ushort DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008,
                            StartBtn = 0x0010, BackBtn = 0x0020, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

        private const ushort DirMask = DPadUp | DPadDown | DPadLeft | DPadRight;

        // Stick: engage past ~55% deflection, release below ~40% (hysteresis stops flicker at the edge).
        private const double StickEngage = 0.55, StickRelease = 0.40;
        private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(380);
        private static readonly TimeSpan RepeatRate = TimeSpan.FromMilliseconds(105);
        private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan ComboHold = TimeSpan.FromMilliseconds(1500);

        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly bool[] _connected = new bool[4];
        private readonly TimeSpan[] _nextProbe = new TimeSpan[4];
        private readonly ushort[] _stickDir = new ushort[4];
        private bool _available = true;

        private ushort _prevButtons;
        private ushort _heldDir;          // direction currently held (single bit), 0 if none
        private bool _dirSuppressed;      // held since before the window became active: wait for release
        private TimeSpan _nextRepeat;
        private TimeSpan? _comboSince;
        private bool _comboFired;
        private bool _escHeld;

        public event Action<Command>? CommandRaised;
        public event Action<int>? ConnectedCountChanged;
        public event Action? ComboHeld;
        /// <summary>Raised for any real controller activity (used to hide the mouse cursor).</summary>
        public event Action? Activity;

        public Func<bool> IsActive { get; set; } = () => true;
        public bool ComboEnabled { get; set; }
        /// <summary>The quit combo fired and is still being held.</summary>
        public bool ComboDown => _comboFired;
        public int ConnectedCount { get; private set; }

        public GamepadPoller(Dispatcher dispatcher)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += (_, _) => Poll();
        }

        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();

        private void Poll()
        {
            TimeSpan now = _clock.Elapsed;
            // Keyboard players quit a game by holding Esc (read system-wide, like the controller combo).
            _escHeld = ComboEnabled && (GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0;
            if (!_available) { Process(0, now); return; }
            ushort buttons = 0;
            int count = 0;

            for (uint i = 0; i < 4; i++)
            {
                if (!_connected[i] && now < _nextProbe[i]) continue;

                uint rc;
                XInputState st;
                try { rc = XInputGetState(i, out st); }
                catch (DllNotFoundException) { _available = false; SetCount(0); Process(0, now); return; }
                catch (EntryPointNotFoundException) { _available = false; SetCount(0); Process(0, now); return; }

                if (rc != ERROR_SUCCESS)
                {
                    _connected[i] = false;
                    _stickDir[i] = 0;
                    _nextProbe[i] = now + ProbeInterval;
                    continue;
                }

                _connected[i] = true;
                count++;
                buttons |= st.Gamepad.wButtons;
                buttons |= StickToDir(i, st.Gamepad.sThumbLX, st.Gamepad.sThumbLY);
            }

            SetCount(count);
            Process(buttons, now);
        }

        private ushort StickToDir(uint slot, short rawX, short rawY)
        {
            double x = Math.Max(-1.0, rawX / 32767.0);
            double y = Math.Max(-1.0, rawY / 32767.0);
            ushort current = _stickDir[slot];
            double threshold = current != 0 ? StickRelease : StickEngage;
            ushort dir = 0;
            if (Math.Abs(x) >= Math.Abs(y))
            {
                if (x > threshold) dir = DPadRight;
                else if (x < -threshold) dir = DPadLeft;
            }
            else
            {
                if (y > threshold) dir = DPadUp;
                else if (y < -threshold) dir = DPadDown;
            }
            _stickDir[slot] = dir;
            return dir;
        }

        private void SetCount(int count)
        {
            if (count == ConnectedCount) return;
            ConnectedCount = count;
            ConnectedCountChanged?.Invoke(count);
        }

        private void Process(ushort buttons, TimeSpan now)
        {
            bool active = IsActive();
            ushort pressed = (ushort)(buttons & ~_prevButtons);
            _prevButtons = buttons;

            if (buttons != 0) Activity?.Invoke();

            // --- quit combo (works even when the launcher is in the background) ---
            bool combo = (buttons & (StartBtn | BackBtn)) == (StartBtn | BackBtn) || _escHeld;
            if (ComboEnabled && combo)
            {
                _comboSince ??= now;
                if (!_comboFired && now - _comboSince.Value >= ComboHold)
                {
                    _comboFired = true;
                    ComboHeld?.Invoke();
                }
            }
            else
            {
                _comboSince = null;
                _comboFired = false;
            }

            // --- directions with initial delay + repeat ---
            ushort dirs = (ushort)(buttons & DirMask);
            ushort dir = PickDirection(dirs);
            if (dir == 0)
            {
                _heldDir = 0;
                _dirSuppressed = false;
            }
            else if (dir != _heldDir)
            {
                _heldDir = dir;
                _dirSuppressed = !active;
                _nextRepeat = now + RepeatDelay;
                if (active) Raise(DirToCommand(dir));
            }
            else if (!active)
            {
                _dirSuppressed = true;
            }
            else if (!_dirSuppressed && now >= _nextRepeat)
            {
                _nextRepeat = now + RepeatRate;
                Raise(DirToCommand(dir));
            }

            if (!active || pressed == 0) return;
            // While View is held, Menu is part of the quit combo, not "Options".
            if ((pressed & A) != 0) Raise(Command.Accept);
            if ((pressed & B) != 0) Raise(Command.Back);
            if ((pressed & Y) != 0) Raise(Command.Refresh);
            if ((pressed & StartBtn) != 0 && (buttons & BackBtn) == 0) Raise(Command.Menu);
        }

        private ushort PickDirection(ushort dirs)
        {
            if (dirs == 0) return 0;
            if (_heldDir != 0 && (dirs & _heldDir) != 0) return _heldDir; // keep the one we're already repeating
            if ((dirs & DPadLeft) != 0) return DPadLeft;
            if ((dirs & DPadRight) != 0) return DPadRight;
            if ((dirs & DPadUp) != 0) return DPadUp;
            return DPadDown;
        }

        private static Command DirToCommand(ushort d) => d switch
        {
            DPadLeft => Command.Left,
            DPadRight => Command.Right,
            DPadUp => Command.Up,
            _ => Command.Down,
        };

        private void Raise(Command c) => CommandRaised?.Invoke(c);

        /// <summary>Test hook: inject a controller button through the same dispatch as real input.</summary>
        public void Simulate(string button)
        {
            switch (button.ToLowerInvariant())
            {
                case "a": Raise(Command.Accept); break;
                case "b": Raise(Command.Back); break;
                case "y": Raise(Command.Refresh); break;
                case "start": case "menu": Raise(Command.Menu); break;
                case "left": Raise(Command.Left); break;
                case "right": Raise(Command.Right); break;
                case "up": Raise(Command.Up); break;
                case "down": Raise(Command.Down); break;
                case "combo": if (ComboEnabled) ComboHeld?.Invoke(); break;
            }
        }
    }
}
