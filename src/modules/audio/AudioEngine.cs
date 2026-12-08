// RiftEmulation audio engine - WASAPI shared-mode output, polyphonic voice mixer, limiter.
//
// Threading model
//   * Any thread (normally the UI thread) calls Enqueue(); it takes a tiny lock, writes a struct into a
//     fixed ring buffer and signals the mixer's wake event. Nothing else is touched.
//   * One dedicated MTA "mixer" thread owns every COM object, every voice and the output buffers.
//     It sleeps on an event when idle (no wake-ups at all), and while sounds play it is driven by the
//     WASAPI event (one wake per engine period, ~10 ms).
//   * Sound packs are immutable LoadedPack objects published through a volatile reference, so a pack can
//     be swapped while voices are still playing clips of the old pack (they keep their own reference).
#nullable enable
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace RiftEmulation.Audio
{
    internal sealed class AudioEngine
    {
        // ---------------------------------------------------------------- tuning
        public const int MaxVoices = 32;          // audible voices
        public const int MaxSlots = 48;           // + voices that are fading out after being stolen
        public const int MaxPerEvent = 6;         // same event stacking cap (rapid Move ticks)
        public const int InitialTargetMs = 25;    // data kept queued in the WASAPI buffer
        public const int MaxTargetMs = 80;        // adaptive ceiling after underruns
        public const int RequestedBufferMs = 100; // WASAPI buffer allocation (headroom only, not latency)
        public const float StealFadeMs = 5f;
        public const float BusHeadroom = 0.8f;
        public const float LimiterThreshold = 0.9f;
        public const float LimiterReleaseMs = 80f;
        public const int IdleStopMs = 1000;       // stop the stream after this much silence
        public const int StaleCommandMs = 500;    // drop Play requests older than this
        public const int RetryOpenMs = 1000;

        // ---------------------------------------------------------------- command queue (any thread -> mixer)
        private struct PlayCmd { public int Evt; public float Pitch, Pan, Gain; public long Stamp; }
        private readonly object _qLock = new object();
        private readonly PlayCmd[] _queue = new PlayCmd[256];
        private int _qHead, _qCount;
        private volatile bool _stopAllRequested;

        // ---------------------------------------------------------------- shared state
        private volatile LoadedPack? _pack;
        private volatile float _masterTarget = 1f;
        private volatile bool _quit;
        private volatile bool _deviceDirty;
        private volatile string? _deviceId;
        private long _nextOpenAttempt;     // Stopwatch ticks; written by mixer and by notification thread
        private readonly IntPtr _wakeEvent;
        private readonly IntPtr _audioEvent;
        private readonly IntPtr[] _waitHandles;
        private Thread? _thread;
        private bool _handlesClosed;

        /// <summary>Raised (on the mixer thread) when the device mix rate changes; packs should be reloaded at the new rate.</summary>
        public Action<int>? RateChanged;

        // ---------------------------------------------------------------- mixer-thread state
        private sealed class Voice
        {
            public bool Active, Releasing;
            public AudioClip? Clip;
            public double Pos, Step;
            public float GL, GR, Score;
            public float Fade, FadeDelta;
            public int Evt;
            public long Seq;
        }
        private readonly Voice[] _voices = new Voice[MaxSlots];
        private long _seq;

        private IMMDeviceEnumerator? _enumerator;
        private DeviceNotificationSink? _sink;
        private IMMDevice? _device;
        private IAudioClient? _client;
        private IAudioRenderClient? _render;
        private bool _running;
        private int _sampleKind;           // 0 float32, 1 int16, 2 int24 packed, 3 int32
        private int _bytesPerSample;
        private int _channels;
        private int _bufferFrames, _periodFrames, _targetFrames, _maxTargetFrames;
        private long _streamLatencyHns;
        private float[] _mix = Array.Empty<float>();
        private float[] _outF = Array.Empty<float>();
        private byte[] _outB = Array.Empty<byte>();
        private float _master;             // current (ramped) master gain
        private float _limGain = 1f, _limRelease;
        private long _silentFrames;
        private int _wakesSinceStart;
        private int _timeouts;

        // ---------------------------------------------------------------- diagnostics (read by anyone)
        private volatile int _rate = 48000;
        public int Rate => _rate;
        public volatile int Channels;
        public volatile int BufferFrames, PeriodFrames, TargetFrames;
        public volatile bool DeviceOpen, Running;
        public volatile int ActiveVoices;
        public long StreamLatencyHns => Interlocked.Read(ref _streamLatencyHns);
        public int Underruns, OpenCount, OpenFailures, DeviceLosses, Steals, DroppedStale, Played, Errors;
        public long HotPathAllocBytes;
        public float MinLimiterGain = 1f;
        public float LastOutputPeak;
        public volatile string LastError = "";
        public volatile string FormatDescription = "";

        public AudioEngine()
        {
            for (int i = 0; i < _voices.Length; i++) _voices[i] = new Voice();
            _wakeEvent = Native.CreateEventW(IntPtr.Zero, false, false, IntPtr.Zero);
            _audioEvent = Native.CreateEventW(IntPtr.Zero, false, false, IntPtr.Zero);
            _waitHandles = new[] { _audioEvent, _wakeEvent };
        }

        public LoadedPack? Pack { get => _pack; set => _pack = value; }

        public void SetMaster(float gain) { _masterTarget = Math.Clamp(gain, 0f, 4f); Signal(); }

        public void StopAll() { _stopAllRequested = true; Signal(); }

        public void Start()
        {
            if (_thread != null) return;
            var t = new Thread(ThreadMain, 256 * 1024)
            {
                IsBackground = true,
                Name = "RiftEmulation.Audio mixer",
                Priority = ThreadPriority.Highest,
            };
            try { t.SetApartmentState(ApartmentState.MTA); } catch { }
            _thread = t;
            t.Start();
        }

        /// <summary>Stops the mixer thread. Returns false if it did not exit within the timeout (it is a background thread, so it never blocks process exit).</summary>
        public bool Stop(int timeoutMs = 1500)
        {
            _quit = true;
            Signal();
            var t = _thread;
            bool joined = t == null || t.Join(timeoutMs);
            if (joined && !_handlesClosed)
            {
                _handlesClosed = true;
                Native.CloseHandle(_wakeEvent);
                Native.CloseHandle(_audioEvent);
            }
            return joined;
        }

        private void Signal()
        {
            if (!_handlesClosed && _wakeEvent != IntPtr.Zero) Native.SetEvent(_wakeEvent);
        }

        public void Enqueue(int evt, float pitch, float pan, float gain)
        {
            if (_quit) return;
            long now = Stopwatch.GetTimestamp();
            lock (_qLock)
            {
                if (_qCount == _queue.Length) { _qHead = (_qHead + 1) % _queue.Length; _qCount--; }
                int idx = (_qHead + _qCount) % _queue.Length;
                _queue[idx].Evt = evt; _queue[idx].Pitch = pitch; _queue[idx].Pan = pan; _queue[idx].Gain = gain; _queue[idx].Stamp = now;
                _qCount++;
            }
            Signal();
        }

        internal void NotifyDeviceEvent(string? deviceId, bool defaultChanged)
        {
            if (defaultChanged || (deviceId != null && deviceId == _deviceId))
            {
                _deviceDirty = true;
                Interlocked.Exchange(ref _nextOpenAttempt, 0);
                Signal();
            }
        }

        /// <summary>Test hook: behave as if the device was invalidated.</summary>
        internal void SimulateDeviceLoss() { _deviceDirty = true; Signal(); }

        /// <summary>Test hook: run the voice mixer + limiter without a device. Only valid on an engine that was never started.</summary>
        internal void OfflineRender(int rate, float[] dstStereo, int frames)
        {
            if (_thread != null) throw new InvalidOperationException("engine is running");
            if (_rate != rate) _rate = rate;
            if (_mix.Length < frames * 2) _mix = new float[frames * 2];
            _limRelease = 1f - (float)Math.Exp(-1.0 / (LimiterReleaseMs * 0.001 * _rate));
            DrainCommands();
            Mix(frames);
            Array.Copy(_mix, dstStereo, frames * 2);
        }

        // =====================================================================================================
        // Mixer thread
        // =====================================================================================================
        private void ThreadMain()
        {
            IntPtr mmcss = IntPtr.Zero;
            bool coInit = false;
            try
            {
                coInit = Native.CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */) >= 0;
                try { uint idx = 0; mmcss = Native.AvSetMmThreadCharacteristicsW("Pro Audio", ref idx); } catch { }

                while (!_quit)
                {
                    try
                    {
                        Step();
                    }
                    catch (Exception ex)
                    {
                        Errors++;
                        LastError = ex.GetType().Name + ": " + ex.Message;
                        SafeReleaseDevice();
                        Interlocked.Exchange(ref _nextOpenAttempt, Stopwatch.GetTimestamp() + MsToTicks(RetryOpenMs));
                        if (!_quit) Native.WaitForSingleObject(_wakeEvent, 200);
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                SafeReleaseDevice();
                try
                {
                    if (_enumerator != null && _sink != null) _enumerator.UnregisterEndpointNotificationCallback(_sink);
                }
                catch { }
                try { if (_enumerator != null) Marshal.ReleaseComObject(_enumerator); } catch { }
                _enumerator = null; _sink = null;
                try { if (mmcss != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(mmcss); } catch { }
                if (coInit) { try { Native.CoUninitialize(); } catch { } }
            }
        }

        private static long MsToTicks(int ms) => ms * Stopwatch.Frequency / 1000;

        private bool HasQueued() { lock (_qLock) return _qCount > 0; }

        private void Step()
        {
            if (!_running)
            {
                if (_deviceDirty && _client != null) { DeviceLosses++; SafeReleaseDevice(); }
                if (!HasQueued() && !_stopAllRequested)
                {
                    Native.WaitForSingleObject(_wakeEvent, AudioConst.INFINITE);   // idle: zero CPU
                    return;
                }
                if (_client == null)
                {
                    long now = Stopwatch.GetTimestamp();
                    long next = Interlocked.Read(ref _nextOpenAttempt);
                    if (now < next)
                    {
                        DiscardQueue();                       // degrade to silence while the device is unavailable
                        long waitMs = (next - now) * 1000 / Stopwatch.Frequency;
                        Native.WaitForSingleObject(_wakeEvent, (uint)Math.Clamp(waitMs, 1, RetryOpenMs));
                        return;
                    }
                    _deviceDirty = false;
                    if (!OpenDevice())
                    {
                        OpenFailures++;
                        SafeReleaseDevice();
                        DiscardQueue();
                        Interlocked.Exchange(ref _nextOpenAttempt, Stopwatch.GetTimestamp() + MsToTicks(RetryOpenMs));
                        return;
                    }
                }
                DrainCommands();
                if (CountActive() == 0) return;

                // Start the stream with a short pre-roll so the first sound comes out quickly.
                _client!.Reset();
                _silentFrames = 0;
                _wakesSinceStart = 0;
                _timeouts = 0;
                int preroll = Math.Min(_targetFrames, _periodFrames + _periodFrames / 2);
                int hr = Fill(preroll);
                if (hr < 0) { Fail(hr); return; }
                hr = _client.Start();
                if (hr < 0) { Fail(hr); return; }
                _running = true;
                Running = true;
                return;
            }

            // Running: wait for the device period (or a Play / device notification).
            uint w = Native.WaitForMultipleObjects(2, _waitHandles, false, 200);
            if (_quit) return;
            if (_deviceDirty) { DeviceLosses++; SafeReleaseDevice(); return; }
            if (w == AudioConst.WAIT_TIMEOUT)
            {
                if (++_timeouts >= 3) { Fail(AudioConst.AUDCLNT_E_DEVICE_INVALIDATED); return; }
            }
            else if (w == AudioConst.WAIT_OBJECT_0) _timeouts = 0;

            long before = GC.GetAllocatedBytesForCurrentThread();
            DrainCommands();
            int r = Fill(_targetFrames);
            if (r < 0) { Fail(r); return; }
            _wakesSinceStart++;
            if (_wakesSinceStart > 8) HotPathAllocBytes += GC.GetAllocatedBytesForCurrentThread() - before;

            if (_silentFrames > (long)_rate * IdleStopMs / 1000 && CountActive() == 0 && !HasQueued())
            {
                _client!.Stop();
                _client.Reset();
                _running = false;
                Running = false;
            }
        }

        private void Fail(int hr)
        {
            Errors++;
            LastError = "HRESULT 0x" + hr.ToString("X8");
            if (hr == AudioConst.AUDCLNT_E_DEVICE_INVALIDATED) DeviceLosses++;
            SafeReleaseDevice();
            Interlocked.Exchange(ref _nextOpenAttempt, Stopwatch.GetTimestamp() + MsToTicks(hr == AudioConst.AUDCLNT_E_DEVICE_INVALIDATED ? 100 : RetryOpenMs));
        }

        private void DiscardQueue()
        {
            lock (_qLock) { _qHead = 0; _qCount = 0; }
            _stopAllRequested = false;
        }

        // ---------------------------------------------------------------- device management
        private bool OpenDevice()
        {
            if (_enumerator == null)
            {
                _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _sink = new DeviceNotificationSink(this);
                try { _enumerator.RegisterEndpointNotificationCallback(_sink); } catch { _sink = null; }
            }

            int hr = _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out _device);
            if (hr < 0 || _device == null) { LastError = "no default render device (0x" + hr.ToString("X8") + ")"; return false; }
            _device.GetId(out string? id);
            _deviceId = id;

            if (!ActivateClient()) return false;

            hr = _client!.GetMixFormat(out IntPtr pMix);
            if (hr < 0 || pMix == IntPtr.Zero) { LastError = "GetMixFormat 0x" + hr.ToString("X8"); return false; }
            WAVEFORMATEX mix;
            WAVEFORMATEXTENSIBLE mixExt = default;
            try
            {
                mix = Marshal.PtrToStructure<WAVEFORMATEX>(pMix);
                if (mix.wFormatTag == AudioConst.WAVE_FORMAT_EXTENSIBLE && mix.cbSize >= 22)
                    mixExt = Marshal.PtrToStructure<WAVEFORMATEXTENSIBLE>(pMix);
            }
            catch { Native.CoTaskMemFree(pMix); throw; }

            int mixRate = (int)mix.nSamplesPerSec;
            if (mixRate < 8000 || mixRate > 384000) mixRate = 48000;
            _client.GetDevicePeriod(out long defPeriod, out _);
            if (defPeriod <= 0) defPeriod = 100000;
            const uint baseFlags = AudioConst.AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
            long bufferHns = RequestedBufferMs * 10000L;

            // Preferred: stereo float32 at the mixer's rate (no OS resampling; OS maps channels if needed).
            var want = new WAVEFORMATEXTENSIBLE();
            want.Format.wFormatTag = AudioConst.WAVE_FORMAT_EXTENSIBLE;
            want.Format.nChannels = 2;
            want.Format.nSamplesPerSec = (uint)mixRate;
            want.Format.wBitsPerSample = 32;
            want.Format.nBlockAlign = 8;
            want.Format.nAvgBytesPerSec = (uint)mixRate * 8;
            want.Format.cbSize = 22;
            want.wValidBitsPerSample = 32;
            want.dwChannelMask = 0x3;
            want.SubFormat = AudioConst.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;

            IntPtr pWant = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEFORMATEXTENSIBLE>());
            try
            {
                Marshal.StructureToPtr(want, pWant, false);
                hr = _client.Initialize(AUDCLNT_SHAREMODE.Shared,
                    baseFlags | AudioConst.AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AudioConst.AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                    bufferHns, 0, pWant, IntPtr.Zero);
                if (hr >= 0)
                {
                    SetOutputFormat(0, 2, mixRate);
                }
                else
                {
                    if (hr == AudioConst.AUDCLNT_E_DEVICE_IN_USE) { LastError = "device in exclusive use"; return false; }
                    // Fallback: the exact mix format on a fresh client.
                    ReleaseClientOnly();
                    if (!ActivateClient()) return false;
                    hr = _client!.Initialize(AUDCLNT_SHAREMODE.Shared, baseFlags, bufferHns, 0, pMix, IntPtr.Zero);
                    if (hr < 0) { LastError = "Initialize 0x" + hr.ToString("X8"); return false; }
                    bool isFloat = mix.wFormatTag == AudioConst.WAVE_FORMAT_IEEE_FLOAT ||
                                   (mix.wFormatTag == AudioConst.WAVE_FORMAT_EXTENSIBLE && mixExt.SubFormat == AudioConst.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                    int kind;
                    if (isFloat && mix.wBitsPerSample == 32) kind = 0;
                    else if (!isFloat && mix.wBitsPerSample == 16) kind = 1;
                    else if (!isFloat && mix.wBitsPerSample == 24) kind = 2;
                    else if (!isFloat && mix.wBitsPerSample == 32) kind = 3;
                    else { LastError = "unsupported mix format"; return false; }
                    SetOutputFormat(kind, Math.Max(1, (int)mix.nChannels), mixRate);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pWant);
                Native.CoTaskMemFree(pMix);
            }

            hr = _client.SetEventHandle(_audioEvent);
            if (hr < 0) { LastError = "SetEventHandle 0x" + hr.ToString("X8"); return false; }
            hr = _client.GetBufferSize(out uint bufFrames);
            if (hr < 0 || bufFrames == 0) { LastError = "GetBufferSize 0x" + hr.ToString("X8"); return false; }
            _client.GetStreamLatency(out long lat);
            Interlocked.Exchange(ref _streamLatencyHns, lat);
            Guid iidRender = AudioConst.IID_IAudioRenderClient;
            hr = _client.GetService(ref iidRender, out object? svc);
            if (hr < 0 || svc == null) { LastError = "GetService 0x" + hr.ToString("X8"); return false; }
            _render = (IAudioRenderClient)svc;

            _bufferFrames = (int)bufFrames;
            _periodFrames = (int)Math.Max(32, defPeriod * _rate / 10000000L);
            int minTarget = _periodFrames * 2 + _rate / 200;  // two periods + 5 ms
            _targetFrames = Math.Min(_bufferFrames, Math.Max(minTarget, _rate * InitialTargetMs / 1000));
            _maxTargetFrames = Math.Min(_bufferFrames, Math.Max(_targetFrames, _rate * MaxTargetMs / 1000));
            if (_mix.Length < _bufferFrames * 2) _mix = new float[_bufferFrames * 2];
            if (_sampleKind == 0) { if (_outF.Length < _bufferFrames * _channels) _outF = new float[_bufferFrames * _channels]; }
            else if (_outB.Length < _bufferFrames * _channels * _bytesPerSample) _outB = new byte[_bufferFrames * _channels * _bytesPerSample];
            _limRelease = 1f - (float)Math.Exp(-1.0 / (LimiterReleaseMs * 0.001 * _rate));

            BufferFrames = _bufferFrames; PeriodFrames = _periodFrames; TargetFrames = _targetFrames; Channels = _channels;
            FormatDescription = $"{_rate} Hz, {_channels} ch, {(_sampleKind == 0 ? "float32" : (_bytesPerSample * 8) + "-bit PCM")}";
            DeviceOpen = true;
            OpenCount++;
            return true;
        }

        private void SetOutputFormat(int kind, int channels, int rate)
        {
            _sampleKind = kind;
            _bytesPerSample = kind == 0 ? 4 : kind == 1 ? 2 : kind == 2 ? 3 : 4;
            _channels = channels;
            if (rate != _rate)
            {
                _rate = rate;
                try { RateChanged?.Invoke(rate); } catch { }
            }
        }

        private bool ActivateClient()
        {
            Guid iid = AudioConst.IID_IAudioClient;
            int hr = _device!.Activate(ref iid, AudioConst.CLSCTX_ALL, IntPtr.Zero, out object? o);
            if (hr < 0 || o == null) { LastError = "Activate 0x" + hr.ToString("X8"); return false; }
            _client = (IAudioClient)o;
            return true;
        }

        private void ReleaseClientOnly()
        {
            try { if (_client != null) Marshal.ReleaseComObject(_client); } catch { }
            _client = null;
        }

        private void SafeReleaseDevice()
        {
            if (_running) { try { _client?.Stop(); } catch { } }
            _running = false; Running = false;
            try { if (_render != null) Marshal.ReleaseComObject(_render); } catch { }
            _render = null;
            ReleaseClientOnly();
            try { if (_device != null) Marshal.ReleaseComObject(_device); } catch { }
            _device = null;
            _deviceId = null;
            DeviceOpen = false;
            for (int i = 0; i < _voices.Length; i++) { _voices[i].Active = false; _voices[i].Clip = null; }
            ActiveVoices = 0;
            _limGain = 1f;
        }

        // ---------------------------------------------------------------- voices
        private int CountActive()
        {
            int n = 0;
            for (int i = 0; i < _voices.Length; i++) if (_voices[i].Active) n++;
            return n;
        }

        private void DrainCommands()
        {
            if (_stopAllRequested)
            {
                _stopAllRequested = false;
                for (int i = 0; i < _voices.Length; i++) if (_voices[i].Active) Release(_voices[i]);
            }
            long now = Stopwatch.GetTimestamp();
            long stale = MsToTicks(StaleCommandMs);
            while (true)
            {
                PlayCmd c;
                lock (_qLock)
                {
                    if (_qCount == 0) break;
                    c = _queue[_qHead];
                    _qHead = (_qHead + 1) % _queue.Length;
                    _qCount--;
                }
                if (now - c.Stamp > stale) { DroppedStale++; continue; }
                StartVoice(in c);
            }
        }

        private void Release(Voice v)
        {
            if (v.Releasing) return;
            v.Releasing = true;
            v.FadeDelta = 1f / Math.Max(1f, StealFadeMs * 0.001f * _rate);
        }

        private void StartVoice(in PlayCmd c)
        {
            var pack = _pack;
            if (pack == null || (uint)c.Evt >= (uint)pack.Clips.Length) return;
            var clip = pack.Clips[c.Evt];
            if (clip == null) return;
            float gain = c.Gain * pack.Gains[c.Evt];
            if (!(gain > 0f)) return;   // also rejects NaN
            gain = Math.Min(gain, 4f);
            float pitch = c.Pitch;
            if (!(pitch > 0f) || float.IsInfinity(pitch)) pitch = 1f;
            pitch = Math.Clamp(pitch, 0.5f, 2f);
            float pan = float.IsNaN(c.Pan) ? 0f : Math.Clamp(c.Pan, -1f, 1f);

            // Per-event cap and global cap: fade out (not cut) the voice that matters least.
            int sameEvt = 0, audible = 0;
            Voice? oldestSame = null, weakest = null;
            for (int i = 0; i < _voices.Length; i++)
            {
                var v = _voices[i];
                if (!v.Active || v.Releasing) continue;
                audible++;
                double remaining = 1.0 - v.Pos / Math.Max(1, v.Clip!.Frames);
                v.Score = (float)(Math.Max(v.GL, v.GR) * remaining);
                if (v.Evt == c.Evt) { sameEvt++; if (oldestSame == null || v.Seq < oldestSame.Seq) oldestSame = v; }
                if (weakest == null || v.Score < weakest.Score || (v.Score == weakest.Score && v.Seq < weakest.Seq)) weakest = v;
            }
            if (sameEvt >= MaxPerEvent && oldestSame != null) { Release(oldestSame); Steals++; audible--; if (weakest == oldestSame) weakest = null; }
            if (audible >= MaxVoices)
            {
                if (weakest == null)
                {
                    for (int i = 0; i < _voices.Length; i++)
                    {
                        var v = _voices[i];
                        if (v.Active && !v.Releasing && (weakest == null || v.Score < weakest.Score)) weakest = v;
                    }
                }
                if (weakest != null) { Release(weakest); Steals++; }
            }

            Voice? slot = null;
            for (int i = 0; i < _voices.Length; i++) if (!_voices[i].Active) { slot = _voices[i]; break; }
            if (slot == null)
            {
                // Every slot busy (mostly fading voices): reuse the quietest fading one.
                for (int i = 0; i < _voices.Length; i++)
                {
                    var v = _voices[i];
                    if (v.Releasing && (slot == null || v.Fade < slot.Fade)) slot = v;
                }
                if (slot == null) return;
            }

            double theta = (pan + 1.0) * Math.PI / 4.0;     // equal-power pan, unity at centre
            slot.GL = (float)(Math.Cos(theta) * Math.Sqrt(2.0)) * gain;
            slot.GR = (float)(Math.Sin(theta) * Math.Sqrt(2.0)) * gain;
            slot.Clip = clip;
            slot.Pos = 0;
            slot.Step = pitch * (double)clip.Rate / _rate;
            slot.Fade = 1f;
            slot.FadeDelta = 0f;
            slot.Releasing = false;
            slot.Evt = c.Evt;
            slot.Seq = ++_seq;
            slot.Active = true;
            Played++;
        }

        // ---------------------------------------------------------------- mixing
        private int Fill(int target)
        {
            var client = _client!;
            int hr = client.GetCurrentPadding(out uint padding);
            if (hr < 0) return hr;
            int pad = (int)padding;
            if (_running && pad == 0 && _wakesSinceStart > 2)
            {
                Underruns++;
                if (_targetFrames < _maxTargetFrames)
                {
                    _targetFrames = Math.Min(_maxTargetFrames, _targetFrames + _rate / 200);
                    TargetFrames = _targetFrames;
                    target = _targetFrames;
                }
            }
            int frames = Math.Min(target - pad, _bufferFrames - pad);
            if (frames <= 0) return 0;

            Mix(frames);

            hr = _render!.GetBuffer((uint)frames, out IntPtr dst);
            if (hr < 0) return hr;
            int ch = _channels;
            var mix = _mix;
            if (_sampleKind == 0)
            {
                var o = _outF;
                if (ch == 2) Array.Copy(mix, o, frames * 2);
                else
                {
                    for (int f = 0, k = 0; f < frames; f++)
                    {
                        float l = mix[2 * f], r = mix[2 * f + 1];
                        if (ch == 1) o[k++] = 0.5f * (l + r);
                        else { o[k++] = l; o[k++] = r; for (int c = 2; c < ch; c++) o[k++] = 0f; }
                    }
                }
                Marshal.Copy(o, 0, dst, frames * ch);
            }
            else
            {
                var o = _outB;
                int k = 0;
                for (int f = 0; f < frames; f++)
                {
                    float l = mix[2 * f], r = mix[2 * f + 1];
                    for (int c = 0; c < ch; c++)
                    {
                        float s = ch == 1 ? 0.5f * (l + r) : c == 0 ? l : c == 1 ? r : 0f;
                        k = WriteInt(o, k, s);
                    }
                }
                Marshal.Copy(o, 0, dst, k);
            }
            hr = _render.ReleaseBuffer((uint)frames, 0);
            return hr < 0 ? hr : 0;
        }

        private int WriteInt(byte[] o, int k, float s)
        {
            if (s > 1f) s = 1f; else if (s < -1f) s = -1f;
            switch (_sampleKind)
            {
                case 1:
                    {
                        int v = (int)Math.Round(s * 32767f);
                        o[k++] = (byte)v; o[k++] = (byte)(v >> 8);
                        break;
                    }
                case 2:
                    {
                        int v = (int)Math.Round(s * 8388607f);
                        o[k++] = (byte)v; o[k++] = (byte)(v >> 8); o[k++] = (byte)(v >> 16);
                        break;
                    }
                default:
                    {
                        int v = (int)Math.Round(s * 2147483520.0);
                        o[k++] = (byte)v; o[k++] = (byte)(v >> 8); o[k++] = (byte)(v >> 16); o[k++] = (byte)(v >> 24);
                        break;
                    }
            }
            return k;
        }

        private void Mix(int frames)
        {
            var mix = _mix;
            Array.Clear(mix, 0, frames * 2);
            int active = 0;
            for (int i = 0; i < _voices.Length; i++)
            {
                var v = _voices[i];
                if (!v.Active) continue;
                MixVoice(v, mix, frames);
                if (v.Active) active++;
            }
            ActiveVoices = active;

            // Master gain ramp (linear across the block: no zipper noise), bus headroom, peak limiter.
            float target = _masterTarget;
            float g0 = _master;
            float dg = (target - g0) / frames;
            float lim = _limGain, rel = _limRelease, minLim = MinLimiterGain, peak = 0f;
            bool silent = active == 0 && g0 == target;
            for (int f = 0; f < frames; f++)
            {
                float g = (g0 + dg * (f + 1)) * BusHeadroom;
                float l = mix[2 * f] * g, r = mix[2 * f + 1] * g;
                float a = Math.Max(Math.Abs(l), Math.Abs(r));
                if (a * lim > LimiterThreshold) lim = LimiterThreshold / a;   // instant attack
                l *= lim; r *= lim;
                if (lim < minLim) minLim = lim;
                lim += (1f - lim) * rel;                                      // smooth release
                // Final safety: gentle soft clip above the threshold (normally never reached).
                if (l > 0.95f) l = 0.95f + 0.05f * MathF.Tanh((l - 0.95f) * 20f); else if (l < -0.95f) l = -0.95f - 0.05f * MathF.Tanh((-l - 0.95f) * 20f);
                if (r > 0.95f) r = 0.95f + 0.05f * MathF.Tanh((r - 0.95f) * 20f); else if (r < -0.95f) r = -0.95f - 0.05f * MathF.Tanh((-r - 0.95f) * 20f);
                if (a > peak) peak = a;
                mix[2 * f] = l; mix[2 * f + 1] = r;
            }
            if (lim > 0.99999f) lim = 1f;
            _limGain = lim;
            MinLimiterGain = minLim;
            _master = target;
            if (peak > 0) LastOutputPeak = peak;
            if (silent || peak == 0f) _silentFrames += frames; else _silentFrames = 0;
        }

        private static void MixVoice(Voice v, float[] mix, int frames)
        {
            var clip = v.Clip!;
            float[] d = clip.Data;
            int clipFrames = clip.Frames;
            double pos = v.Pos, step = v.Step;
            float gl = v.GL, gr = v.GR, fade = v.Fade, fd = v.FadeDelta;
            bool releasing = v.Releasing;
            bool unity = step == 1.0;
            int f = 0;
            for (; f < frames; f++)
            {
                if (pos >= clipFrames) { v.Active = false; break; }
                int ip = (int)pos;
                int b = (ip + AudioClip.PadFront) * 2;
                float l, r;
                if (unity)
                {
                    l = d[b]; r = d[b + 1];
                }
                else
                {
                    // 4-point, 3rd-order Hermite interpolation.
                    float t = (float)(pos - ip);
                    float y0 = d[b - 2], y1 = d[b], y2 = d[b + 2], y3 = d[b + 4];
                    float c1 = 0.5f * (y2 - y0), c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3, c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
                    l = ((c3 * t + c2) * t + c1) * t + y1;
                    y0 = d[b - 1]; y1 = d[b + 1]; y2 = d[b + 3]; y3 = d[b + 5];
                    c1 = 0.5f * (y2 - y0); c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3; c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
                    r = ((c3 * t + c2) * t + c1) * t + y1;
                }
                if (releasing)
                {
                    fade -= fd;
                    if (fade <= 0f) { v.Active = false; break; }
                    l *= fade; r *= fade;
                }
                mix[2 * f] += l * gl;
                mix[2 * f + 1] += r * gr;
                pos += step;
            }
            v.Pos = pos;
            v.Fade = fade;
            if (!v.Active) { v.Clip = null; v.Releasing = false; }
        }
    }
}
