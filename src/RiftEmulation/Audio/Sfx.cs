// RiftEmulation audio engine - public facade used by the UI.
#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace RiftEmulation.Audio
{
    public enum SfxEvent { Move, MoveEdge, Select, Launch, Back, MenuOpen, MenuClose, Toggle, ThemeChange, Error, Refresh, ControllerOn, ControllerOff, Startup, Return }

    public sealed class SoundPackInfo { public string Id = ""; public string Name = ""; public string Description = ""; public string Folder = ""; }

    public static class Sfx
    {
        public const string DefaultPackId = "rift";

        private static readonly object Gate = new object();
        private static AudioEngine? _engine;
        private static IReadOnlyList<SoundPackInfo> _packs = new ReadOnlyCollection<SoundPackInfo>(new List<SoundPackInfo>());
        private static volatile string _currentPackId = "";
        private static float _volume = 0.8f;
        private static volatile bool _enabled = true;
        private static int _loadGeneration;
        private static int _pendingLoads;

        /// <summary>Scans &lt;root&gt;\sounds\*\pack.json, loads the default pack and starts the mixer. Never throws.</summary>
        public static void Init(string rootFolder)
        {
            try
            {
                lock (Gate)
                {
                    var packs = SoundPacks.Scan(rootFolder);
                    _packs = new ReadOnlyCollection<SoundPackInfo>(packs);

                    if (_engine == null)
                    {
                        var engine = new AudioEngine();
                        engine.RateChanged = OnRateChanged;
                        engine.SetMaster(MasterGain());
                        _engine = engine;
                        engine.Start();
                    }

                    SoundPackInfo? pick = Find(_currentPackId) ?? Find(DefaultPackId) ?? (packs.Count > 0 ? packs[0] : null);
                    Interlocked.Increment(ref _loadGeneration);
                    if (pick == null)
                    {
                        _currentPackId = "";
                        _engine.Pack = null;
                    }
                    else
                    {
                        _currentPackId = pick.Id;
                        // Synchronous so that an immediate Play(SfxEvent.Startup) is heard; packs are a few short clips.
                        _engine.Pack = SoundPacks.Load(pick, _engine.Rate);
                    }
                }
            }
            catch { }
        }

        public static IReadOnlyList<SoundPackInfo> Packs => _packs;

        public static string CurrentPackId => _currentPackId;

        /// <summary>Selects a pack by id. Decoding happens on a worker thread; until it finishes the previous pack keeps playing.</summary>
        public static bool SetPack(string id)
        {
            try
            {
                lock (Gate)
                {
                    var info = Find(id);
                    if (info == null) return false;
                    _currentPackId = info.Id;
                    var engine = _engine;
                    if (engine == null) return true;
                    BeginLoad(engine, info);
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>Master volume 0..1. Mapped with a cubic taper (0.5 is about -18 dB), ramped in the mixer.</summary>
        public static float Volume
        {
            get => _volume;
            set
            {
                float v = float.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);
                _volume = v;
                try { _engine?.SetMaster(MasterGain()); } catch { }
            }
        }

        public static bool Enabled
        {
            get => _enabled;
            set
            {
                _enabled = value;
                try
                {
                    var e = _engine;
                    if (e == null) return;
                    e.SetMaster(MasterGain());
                    if (!value) e.StopAll();
                }
                catch { }
            }
        }

        /// <summary>Fire-and-forget. Safe from any thread at any rate; never blocks on audio work.</summary>
        public static void Play(SfxEvent e, float pitch = 1f, float pan = 0f, float gain = 1f)
        {
            if (!_enabled) return;
            var engine = _engine;
            if (engine == null || (uint)e >= (uint)SoundPacks.EventCount) return;
            try { engine.Enqueue((int)e, pitch, pan, gain); } catch { }
        }

        /// <summary>Stops the mixer and releases the device. Bounded wait; never hangs process exit.</summary>
        public static void Shutdown()
        {
            AudioEngine? engine;
            lock (Gate)
            {
                engine = _engine;
                _engine = null;
                Interlocked.Increment(ref _loadGeneration);
            }
            if (engine == null) return;
            try { engine.RateChanged = null; engine.Stop(1500); } catch { }
        }

        // ------------------------------------------------------------------ internals

        internal static AudioEngine? Engine => _engine;
        internal static bool IsLoading => Volatile.Read(ref _pendingLoads) > 0;

        private static SoundPackInfo? Find(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var p in _packs) if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        private static float MasterGain()
        {
            if (!_enabled) return 0f;
            float v = _volume;
            return v * v * v;
        }

        private static void BeginLoad(AudioEngine engine, SoundPackInfo info)
        {
            int gen = Interlocked.Increment(ref _loadGeneration);
            Interlocked.Increment(ref _pendingLoads);
            Task.Run(() =>
            {
                try
                {
                    var loaded = SoundPacks.Load(info, engine.Rate);
                    if (Volatile.Read(ref _loadGeneration) == gen && ReferenceEquals(_engine, engine))
                        engine.Pack = loaded;
                }
                catch { }
                finally { Interlocked.Decrement(ref _pendingLoads); }
            });
        }

        private static void OnRateChanged(int rate)
        {
            // Called on the mixer thread when the device rate differs from the rate clips were decoded at.
            // Voices compensate immediately (step = pitch * clipRate / deviceRate); re-decode for best quality.
            try
            {
                var engine = _engine;
                var pack = engine?.Pack;
                if (engine == null || pack == null || pack.Rate == rate) return;
                var info = pack.Info;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    lock (Gate)
                    {
                        if (ReferenceEquals(_engine, engine) && string.Equals(_currentPackId, info.Id, StringComparison.OrdinalIgnoreCase))
                            BeginLoad(engine, info);
                    }
                });
            }
            catch { }
        }
    }
}
