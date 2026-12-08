// RiftEmulation audio engine - sound pack discovery and loading.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RiftEmulation.Audio
{
    /// <summary>A fully decoded pack, immutable once published to the mixer.</summary>
    internal sealed class LoadedPack
    {
        public readonly SoundPackInfo Info;
        public readonly AudioClip?[] Clips;
        public readonly float[] Gains;
        public readonly int Rate;
        public readonly string[] Errors;

        public LoadedPack(SoundPackInfo info, AudioClip?[] clips, float[] gains, int rate, string[] errors)
        {
            Info = info; Clips = clips; Gains = gains; Rate = rate; Errors = errors;
        }
    }

    internal static class SoundPacks
    {
        public static readonly int EventCount = Enum.GetValues(typeof(SfxEvent)).Length;

        /// <summary>snake_case file stem for each event, indexed by (int)SfxEvent.</summary>
        public static readonly string[] Stems = BuildStems();

        private static string[] BuildStems()
        {
            var names = Enum.GetNames(typeof(SfxEvent));
            var stems = new string[names.Length];
            foreach (var n in names)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < n.Length; i++)
                {
                    char c = n[i];
                    if (char.IsUpper(c) && i > 0) sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                stems[(int)Enum.Parse(typeof(SfxEvent), n)] = sb.ToString();
            }
            return stems;
        }

        private static readonly JsonDocumentOptions JsonOpts = new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };

        /// <summary>Scans &lt;root&gt;\sounds\*\pack.json. Never throws.</summary>
        public static List<SoundPackInfo> Scan(string? rootFolder)
        {
            var list = new List<SoundPackInfo>();
            try
            {
                if (string.IsNullOrWhiteSpace(rootFolder)) return list;
                string soundsDir = Path.Combine(rootFolder, "sounds");
                if (!Directory.Exists(soundsDir)) return list;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] dirs;
                try { dirs = Directory.GetDirectories(soundsDir); } catch { return list; }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (var dir in dirs)
                {
                    try
                    {
                        string json = Path.Combine(dir, "pack.json");
                        if (!File.Exists(json)) continue;
                        string folderName = Path.GetFileName(dir);
                        var info = new SoundPackInfo { Id = folderName, Name = folderName, Folder = dir };
                        try
                        {
                            using var doc = JsonDocument.Parse(File.ReadAllText(json), JsonOpts);
                            var rootEl = doc.RootElement;
                            if (rootEl.ValueKind == JsonValueKind.Object)
                            {
                                info.Id = Str(rootEl, "id") ?? folderName;
                                info.Name = Str(rootEl, "name") ?? info.Id;
                                info.Description = Str(rootEl, "description") ?? "";
                            }
                        }
                        catch { continue; /* malformed pack.json: not offered as a pack */ }
                        if (string.IsNullOrWhiteSpace(info.Id)) info.Id = folderName;
                        if (!seen.Add(info.Id)) continue;
                        list.Add(info);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        private static string? Str(JsonElement obj, string name)
        {
            foreach (var p in obj.EnumerateObject())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                {
                    var s = p.Value.GetString();
                    return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
                }
            return null;
        }

        /// <summary>Decodes every event WAV of a pack at the given mix rate. Never throws.</summary>
        public static LoadedPack Load(SoundPackInfo info, int rate)
        {
            var clips = new AudioClip?[EventCount];
            var gains = new float[EventCount];
            var errors = new List<string>();
            for (int i = 0; i < gains.Length; i++) gains[i] = 1f;

            try
            {
                string json = Path.Combine(info.Folder, "pack.json");
                if (File.Exists(json))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(json), JsonOpts);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        foreach (var p in doc.RootElement.EnumerateObject())
                        {
                            if (!string.Equals(p.Name, "gains", StringComparison.OrdinalIgnoreCase) || p.Value.ValueKind != JsonValueKind.Object) continue;
                            foreach (var g in p.Value.EnumerateObject())
                            {
                                int idx = EventIndex(g.Name);
                                if (idx >= 0 && g.Value.ValueKind == JsonValueKind.Number && g.Value.TryGetDouble(out double v)
                                    && !double.IsNaN(v) && !double.IsInfinity(v))
                                    gains[idx] = (float)Math.Clamp(v, 0.0, 4.0);
                            }
                        }
                }
            }
            catch (Exception ex) { errors.Add("pack.json: " + ex.Message); }

            for (int i = 0; i < EventCount; i++)
            {
                string path = Path.Combine(info.Folder, Stems[i] + ".wav");
                var clip = WavLoader.Load(path, rate, out string? err);
                clips[i] = clip;
                if (clip == null && err != null) errors.Add(Stems[i] + ".wav: " + err);
            }
            return new LoadedPack(info, clips, gains, rate, errors.ToArray());
        }

        public static int EventIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            string norm = name.Replace("_", "").Replace("-", "");
            for (int i = 0; i < Stems.Length; i++)
                if (string.Equals(Stems[i].Replace("_", ""), norm, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }
}
