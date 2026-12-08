using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RiftEmulation
{
    public sealed class EmulatorEntry
    {
        public string Id = "";
        public string System = "";
        public string Name = "";
        public string Folder = "";
        public string Exe = "";
        public List<string> Args = new();
        public HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase);
        public bool Ready = true;
        public bool AcceptsZip;
        /// <summary>Extensions accepted only inside one of this entry's own folders (see FolderKeys).</summary>
        public HashSet<string> FolderExtensions = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Normalised folder names that route games to this entry: folderNames + id + system.</summary>
        public HashSet<string> FolderKeys = new(StringComparer.OrdinalIgnoreCase);
        public string NotReadyReason = "";

        public string ExePath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Exe)) return "";
                try { return Path.GetFullPath(Path.IsPathRooted(Exe) ? Exe : Path.Combine(Folder, Exe)); }
                catch { return Path.Combine(Folder, Exe); }
            }
        }

        public bool MentionsDisc =>
            Contains(System, "gamecube") || Contains(System, "wii") && !Contains(System, "wii u") ||
            Contains(Id, "dolphin");

        private static bool Contains(string s, string what) => s.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public sealed class GameItem
    {
        public string Path = "";
        public string FileName = "";
        public string Title = "";
        public string System = "";
        public string? DiscId;
        public EmulatorEntry? Emulator;
        public string? MissingEmulatorReason;
        public string? Note;
        public string? CoverPath;
        public DateTime? LastPlayed;
        public double PlaySeconds;

        public string Key => FileName.ToLowerInvariant();
        /// <summary>Set when no installed emulator can play this file; it is shown but never launched.</summary>
        public string? IncompatibleReason;
        public bool IsIncompatible => IncompatibleReason != null;
        /// <summary>No emulator yet, but one in the setup catalog plays it.</summary>
        public string? NeedsComponentId;
        public bool NeedsComponent => NeedsComponentId != null;
        public bool IsReady => !IsIncompatible && Emulator != null && Emulator.Ready;
    }

    public sealed class AppSettings
    {
        public List<string> GameFolders = new();
        public bool StartFullscreen = true;
        // RiftEmulation additions (all optional in settings.json)
        public string? Theme;
        public string? SoundPack;
        public double? Volume;
        public bool? Sound;
        /// <summary>settings.json names at least one games folder (false on a fresh data root).</summary>
        public bool GameFoldersConfigured;
        /// <summary>Set when the user picked a games folder, so SaveUiSettings writes gameFolders too.</summary>
        public bool GameFoldersDirty;
    }

    public sealed class ScanResult
    {
        public List<GameItem> Games = new();
        public List<EmulatorEntry> Emulators = new();
        public List<string> GameFolders = new();
        public List<string> Warnings = new();
        public string EmulatorsFolder = "";
    }

    internal static class Json
    {
        public static readonly JsonDocumentOptions Lenient = new()
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };

        public static string? Str(JsonElement o, string name)
        {
            if (o.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in o.EnumerateObject())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    return p.Value.ValueKind switch
                    {
                        JsonValueKind.String => p.Value.GetString(),
                        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => p.Value.GetRawText(),
                        _ => null,
                    };
            return null;
        }

        public static bool? Bool(JsonElement o, string name)
        {
            if (!TryGet(o, name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => bool.TryParse(v.GetString(), out bool b) ? b : null,
                JsonValueKind.Number => v.TryGetInt32(out int n) ? n != 0 : null,
                _ => null,
            };
        }

        public static bool TryGet(JsonElement o, string name, out JsonElement value)
        {
            value = default;
            if (o.ValueKind != JsonValueKind.Object) return false;
            foreach (var p in o.EnumerateObject())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
            return false;
        }
    }

    public static class LibraryService
    {
        public static string DefaultGamesFolder(string root)
        {
            try
            {
                var parent = Directory.GetParent(root);
                return parent != null ? Path.Combine(parent.FullName, "Games") : Path.Combine(root, "Games");
            }
            catch { return Path.Combine(root, "Games"); }
        }

        public static AppSettings LoadSettings(string root, List<string> warnings)
        {
            string path = Path.Combine(root, "settings.json");
            var s = new AppSettings();
            if (!File.Exists(path))
            {
                // Fresh data root: first-run setup asks where the games are and writes settings.json then.
                s.GameFolders.Add(DefaultGamesFolder(root));
                return s;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), Json.Lenient);
                var r = doc.RootElement;
                if (Json.TryGet(r, "gameFolders", out var gf))
                {
                    if (gf.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var e in gf.EnumerateArray())
                            if (e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
                                s.GameFolders.Add(ResolveFolder(root, e.GetString()!));
                    }
                    else if (gf.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gf.GetString()))
                        s.GameFolders.Add(ResolveFolder(root, gf.GetString()!));
                }
                s.GameFoldersConfigured = s.GameFolders.Count > 0;
                s.StartFullscreen = Json.Bool(r, "startFullscreen") ?? true;
                s.Theme = Blank(Json.Str(r, "theme"));
                s.SoundPack = Blank(Json.Str(r, "soundPack"));
                s.Sound = Json.Bool(r, "sound");
                if (Json.TryGet(r, "volume", out var vol))
                {
                    double v = double.NaN;
                    if (vol.ValueKind == JsonValueKind.Number) v = vol.GetDouble();
                    else if (vol.ValueKind == JsonValueKind.String)
                        double.TryParse(vol.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                    if (!double.IsNaN(v) && !double.IsInfinity(v))
                        s.Volume = Math.Clamp(v > 1.0 ? v / 100.0 : v, 0, 1); // tolerate a 0-100 value written by hand
                }
            }
            catch (Exception)
            {
                warnings.Add("settings.json couldn't be read, so default settings are being used.");
            }
            if (s.GameFolders.Count == 0) s.GameFolders.Add(DefaultGamesFolder(root));
            return s;
        }

        /// <summary>
        /// Writes only RiftEmulation's own optional keys (theme, soundPack, volume, sound) into settings.json,
        /// keeping every other key exactly as it is, so the older launcher sharing the file keeps working.
        /// If the file exists but can't be parsed it is left alone.
        /// </summary>
        public static bool SaveUiSettings(string root, AppSettings s)
        {
            string path = Path.Combine(root, "settings.json");
            try
            {
                System.Text.Json.Nodes.JsonObject obj;
                if (File.Exists(path))
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path),
                        documentOptions: Json.Lenient);
                    if (node is not System.Text.Json.Nodes.JsonObject o) return false;
                    obj = o;
                }
                else
                {
                    // gameFolders is only written once the user has chosen one (first-run setup)
                    obj = new System.Text.Json.Nodes.JsonObject { ["startFullscreen"] = s.StartFullscreen };
                }
                void Set(string key, System.Text.Json.Nodes.JsonNode? value)
                {
                    // replace case-insensitively so a hand-written "Theme" doesn't end up duplicated
                    foreach (var k in obj.Select(p => p.Key).ToList())
                        if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) obj.Remove(k);
                    obj[key] = value;
                }
                if (s.GameFoldersDirty)
                    Set("gameFolders", new System.Text.Json.Nodes.JsonArray(s.GameFolders.Select(f => (System.Text.Json.Nodes.JsonNode?)f).ToArray()));
                if (s.Theme != null) Set("theme", s.Theme);
                if (s.SoundPack != null) Set("soundPack", s.SoundPack);
                if (s.Volume is double v) Set("volume", Math.Round(Math.Clamp(v, 0, 1), 2));
                if (s.Sound is bool b) Set("sound", b);

                string json = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                string tmp = path + ".rift.tmp";
                File.WriteAllText(tmp, json + Environment.NewLine);
                File.Move(tmp, path, true);
                return true;
            }
            catch { return false; }
        }

        private static string ResolveFolder(string root, string folder)
        {
            folder = Environment.ExpandEnvironmentVariables(folder.Trim());
            try { return Path.GetFullPath(Path.IsPathRooted(folder) ? folder : Path.Combine(root, folder)); }
            catch { return folder; }
        }

        public static List<EmulatorEntry> LoadEmulators(string root, List<string> warnings)
        {
            var list = new List<EmulatorEntry>();
            string dir = Path.Combine(root, "emulators");
            if (!Directory.Exists(dir)) return list;

            IEnumerable<string> folders;
            try { folders = Directory.EnumerateDirectories(dir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch { return list; }

            foreach (var folder in folders)
            {
                string file = Path.Combine(folder, "launcher-entry.json");
                if (!File.Exists(file)) continue;
                try
                {
                    var e = ParseEntry(file, folder);
                    if (e == null) continue;
                    if (list.Any(x => string.Equals(x.Id, e.Id, StringComparison.OrdinalIgnoreCase)))
                        e.Id = e.Id + "-" + Path.GetFileName(folder);
                    list.Add(e);
                }
                catch (Exception)
                {
                    warnings.Add($"Skipped the emulator in \"{Path.GetFileName(folder)}\": its setup file couldn't be read.");
                }
            }
            return list;
        }

        private static EmulatorEntry? ParseEntry(string file, string folder)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), Json.Lenient);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) throw new FormatException("not an object");

            var e = new EmulatorEntry { Folder = folder };
            e.Id = (Json.Str(r, "id") ?? "").Trim();
            if (e.Id.Length == 0) e.Id = Path.GetFileName(folder).ToLowerInvariant();
            e.System = (Json.Str(r, "system") ?? "").Trim();
            e.Name = (Json.Str(r, "emulatorName") ?? Json.Str(r, "name") ?? "").Trim();
            if (e.Name.Length == 0) e.Name = Path.GetFileName(folder);
            e.Exe = (Json.Str(r, "exe") ?? "").Trim();
            e.Ready = Json.Bool(r, "ready") ?? true;
            e.AcceptsZip = Json.Bool(r, "acceptsZip") ?? false;
            e.NotReadyReason = (Json.Str(r, "notReadyReason") ?? "").Trim();

            if (Json.TryGet(r, "args", out var args))
            {
                if (args.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in args.EnumerateArray())
                        if (a.ValueKind == JsonValueKind.String) e.Args.Add(a.GetString() ?? "");
                        else if (a.ValueKind is JsonValueKind.Number) e.Args.Add(a.GetRawText());
                }
                else if (args.ValueKind == JsonValueKind.String)
                    e.Args.AddRange(SplitCommandLine(args.GetString() ?? ""));
            }
            else e.Args.Add("{game}");

            foreach (var t in StringList(r, "extensions", true))
            {
                var x = NormExt(t);
                if (x != null) e.Extensions.Add(x);
            }
            foreach (var t in StringList(r, "folderExtensions", true))
            {
                var x = NormExt(t);
                if (x != null) e.FolderExtensions.Add(x);
            }
            foreach (var t in StringList(r, "folderNames"))
            {
                var n = NormName(t);
                if (n.Length > 0) e.FolderKeys.Add(n);
            }
            if (NormName(e.Id) is { Length: > 0 } idKey) e.FolderKeys.Add(idKey);
            if (NormName(e.System) is { Length: > 0 } sysKey) e.FolderKeys.Add(sysKey);

            if (e.Exe.Length == 0 && e.Ready)
            {
                e.Ready = false;
                if (e.NotReadyReason.Length == 0) e.NotReadyReason = "The emulator's setup file doesn't say which program to start.";
            }
            return e;
        }

        private static IEnumerable<string> SplitCommandLine(string s)
        {
            var sb = new StringBuilder();
            bool q = false, any = false;
            foreach (char c in s)
            {
                if (c == '"') { q = !q; any = true; continue; }
                if (char.IsWhiteSpace(c) && !q)
                {
                    if (any || sb.Length > 0) { yield return sb.ToString(); sb.Clear(); any = false; }
                    continue;
                }
                sb.Append(c);
            }
            if (any || sb.Length > 0) yield return sb.ToString();
        }

        private sealed class Override
        {
            public string? Title, System, Emulator, Note;
            public bool Hidden;
        }

        private static Dictionary<string, Override> LoadOverrides(string root, List<string> warnings)
        {
            var map = new Dictionary<string, Override>(StringComparer.OrdinalIgnoreCase);
            string path = Path.Combine(root, "library.json");
            if (!File.Exists(path)) return map;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), Json.Lenient);
                var r = doc.RootElement;
                if (!Json.TryGet(r, "games", out var games) || games.ValueKind != JsonValueKind.Object) return map;
                foreach (var g in games.EnumerateObject())
                {
                    if (g.Value.ValueKind != JsonValueKind.Object) continue;
                    var v = g.Value;
                    map[g.Name.Trim()] = new Override
                    {
                        Title = Blank(Json.Str(v, "title")),
                        System = Blank(Json.Str(v, "system")),
                        Emulator = Blank(Json.Str(v, "emulator")),
                        Note = Blank(Json.Str(v, "note")),
                        Hidden = Json.Bool(v, "hidden") ?? false,
                    };
                }
            }
            catch (Exception)
            {
                warnings.Add("library.json couldn't be read, so custom titles and notes are skipped.");
            }
            return map;
        }

        private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        public static ScanResult Scan(string root, AppSettings settings, GameStateStore state, List<string> warnings)
        {
            var result = new ScanResult { EmulatorsFolder = Path.Combine(root, "emulators") };
            result.Warnings.AddRange(warnings);
            result.GameFolders.AddRange(settings.GameFolders);
            result.Emulators = LoadEmulators(root, result.Warnings);
            var overrides = LoadOverrides(root, result.Warnings);

            var claimed = new HashSet<string>(result.Emulators.SelectMany(e => e.Extensions), StringComparer.OrdinalIgnoreCase);
            // Files named in library.json with a forced emulator count too, even if no entry claims the extension.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var zipEmus = result.Emulators.Where(e => e.AcceptsZip).ToList();
            var zipClaimed = new HashSet<string>(zipEmus.SelectMany(e => e.Extensions).Where(x => x != ".zip"), StringComparer.OrdinalIgnoreCase);

            foreach (var folder in settings.GameFolders)
            {
                if (!Directory.Exists(folder)) continue;
                var files = EnumerateGameFiles(folder).ToList();
                // Multi-file discs: where a .cue/.gdi sits, its track files are not separate games.
                var sheetDirs = new HashSet<string>(files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cue" or ".gdi")
                                                         .Select(f => Path.GetDirectoryName(f) ?? ""), StringComparer.OrdinalIgnoreCase);
                string folderFull = SafeFull(folder);
                foreach (var file in files)
                {
                    string name = Path.GetFileName(file);
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    string dir = Path.GetDirectoryName(file) ?? "";
                    if (ext is ".bin" or ".raw" or ".img" or ".iso" && sheetDirs.Contains(dir)) continue;
                    overrides.TryGetValue(name, out var ov);

                    // Folder hint: a subfolder named after an entry routes the files that entry can take to it.
                    EmulatorEntry? routed = null;
                    if (ov?.Emulator == null && !string.Equals(SafeFull(dir), folderFull, StringComparison.OrdinalIgnoreCase))
                    {
                        string key = NormName(Path.GetFileName(dir));
                        if (key.Length > 0)
                            routed = result.Emulators.FirstOrDefault(e => e.FolderKeys.Contains(key) &&
                                         (e.Extensions.Contains(ext) || e.FolderExtensions.Contains(ext)));
                    }
                    if (routed != null)
                    {
                        if (ov?.Hidden == true) continue;
                        if (!seen.Add(Path.GetFullPath(file))) continue;
                        try { result.Games.Add(BuildGame(root, file, ext, ov, result.Emulators, false, routed)); }
                        catch { }
                        continue;
                    }

                    bool zipped = false;
                    if (ext == ".zip" && !claimed.Contains(ext) && ov?.Emulator == null && zipClaimed.Count > 0)
                    {
                        // A zip counts as a game if its directory lists a file an acceptsZip entry can play.
                        string? inner = ZipInnerExtension(file, zipClaimed);
                        if (inner == null) continue;
                        ext = inner;
                        zipped = true;
                    }
                    else if (!claimed.Contains(ext) && ov?.Emulator == null)
                    {
                        // Nothing can play it. Recognisable games are still shown, marked incompatible.
                        if (ov?.Hidden == true) continue;
                        var inc = Incompatible(root, file, ext);
                        if (inc != null && seen.Add(Path.GetFullPath(file))) result.Games.Add(inc);
                        continue;
                    }
                    if (ov?.Hidden == true) continue;
                    if (!seen.Add(Path.GetFullPath(file))) continue;
                    try { result.Games.Add(BuildGame(root, file, ext, ov, zipped ? zipEmus : result.Emulators, zipped)); }
                    catch { /* unreadable file: skip it */ }
                }
            }

            foreach (var g in result.Games) state.Apply(g);
            result.Games.Sort((a, b) =>
            {
                int c = a.IsIncompatible.CompareTo(b.IsIncompatible); // incompatible games go last
                return c != 0 ? c : string.Compare(SortKey(a.Title), SortKey(b.Title), StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        /// <summary>System label → name of an installable (not yet installed) emulator that plays it, or null.</summary>
        public static Func<string, (string Id, string Name)?>? CatalogLookup;

        /// <summary>Unambiguous game formats for systems that may have no emulator; used only when no entry claims them.</summary>
        private static readonly Dictionary<string, string> KnownFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            [".nsp"] = "Nintendo Switch", [".xci"] = "Nintendo Switch", [".nsz"] = "Nintendo Switch", [".xcz"] = "Nintendo Switch",
            [".nup"] = "Nintendo Switch 2",
            [".3ds"] = "Nintendo 3DS", [".cci"] = "Nintendo 3DS", [".cia"] = "Nintendo 3DS", [".cxi"] = "Nintendo 3DS",
            [".nds"] = "Nintendo DS",
            [".wud"] = "Wii U", [".wux"] = "Wii U", [".wua"] = "Wii U", [".rpx"] = "Wii U",
            [".rvz"] = "GameCube / Wii", [".wbfs"] = "Wii", [".gcz"] = "GameCube / Wii",
            [".n64"] = "Nintendo 64", [".z64"] = "Nintendo 64", [".v64"] = "Nintendo 64",
            [".sfc"] = "SNES", [".smc"] = "SNES", [".nes"] = "NES",
            [".gb"] = "Game Boy", [".gbc"] = "Game Boy Color", [".gba"] = "Game Boy Advance",
            [".md"] = "Sega Genesis", [".gen"] = "Sega Genesis", [".sms"] = "Master System", [".gg"] = "Game Gear",
            [".gdi"] = "Dreamcast", [".cso"] = "PSP", [".vpk"] = "PlayStation Vita",
            [".pkg"] = "PlayStation 3/4", [".xiso"] = "Xbox",
        };

        private const string UnknownDiscReason = "RiftEmulation can't tell which console this disc is for. Put it in that console's folder inside your games folder.";
        private const string PlayStationDiscReason = "PlayStation discs go in the PlayStation folder. PlayStation 2 games aren't supported.";
        private const string Encrypted3dsReason = "This copy is encrypted. The 3DS emulator can only play decrypted copies.";

        /// <summary>A "needs setup" item when an installable emulator plays this system; otherwise null.</summary>
        private static GameItem? NeedsSetup(string root, string file, string label)
        {
            if (CatalogLookup?.Invoke(label) is not (string compId, string comp)) return null;
            string bn = Path.GetFileNameWithoutExtension(file);
            return new GameItem
            {
                Path = Path.GetFullPath(file), FileName = Path.GetFileName(file),
                Title = TitleCleaner.FromFileName(bn), System = label, CoverPath = FindCover(root, file, bn),
                MissingEmulatorReason = $"{comp} plays {label} games and isn't installed yet. Get it in Options → Emulators.",
                NeedsComponentId = compId,
            };
        }

        /// <summary>An unclaimed file that is recognisably a game, as an incompatible shelf item; null for anything else.</summary>
        private static GameItem? Incompatible(string root, string file, string ext)
        {
            string? system = null, reason = null;
            if (KnownFormats.TryGetValue(ext, out var label))
            {
                // An emulator we can install plays it: that's "needs setup", not incompatible.
                if (NeedsSetup(root, file, label) is GameItem ns) return ns;
                system = label;
                reason = $"RiftEmulation doesn't have an emulator for {label} games.";
            }
            else if (ext is ".chd" or ".cue" or ".pbp" or ".iso")
            {
                if (ext == ".iso")
                {
                    var dh = DiscHeader.TryRead(file);
                    if (dh != null) return NeedsSetup(root, file, dh.IsWii ? "Wii" : "GameCube");
                    if (IsPspIso(file)) return NeedsSetup(root, file, "PSP");
                }
                bool ps = ext == ".iso" && IsPlayStationIso(file);
                if ((ps || ext is ".cue" or ".pbp") && NeedsSetup(root, file, "PlayStation") is GameItem psx) return psx;
                system = ps ? "PlayStation" : "Disc image";
                reason = ps ? PlayStationDiscReason : UnknownDiscReason;
            }
            if (reason == null) return null;
            return MakeIncompatible(root, file, system!, reason);
        }

        private static GameItem MakeIncompatible(string root, string file, string system, string reason)
        {
            string baseName = Path.GetFileNameWithoutExtension(file);
            return new GameItem
            {
                Path = Path.GetFullPath(file), FileName = Path.GetFileName(file),
                Title = TitleCleaner.FromFileName(baseName), System = system,
                IncompatibleReason = reason, CoverPath = FindCover(root, file, baseName),
            };
        }

        /// <summary>ISO9660 system identifier at 0x8008 starts with "PLAYSTATION".</summary>
        private static bool IsPlayStationIso(string path) => ReadAscii(path, 0x8008, 11) == "PLAYSTATION";

        private static string? ReadAscii(string path, long offset, int count)
        {
            var b = ReadBytes(path, offset, count);
            return b == null ? null : Encoding.ASCII.GetString(b);
        }

        private static byte[]? ReadBytes(string path, long offset, int count)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
                if (fs.Length < offset + count) return null;
                fs.Seek(offset, SeekOrigin.Begin);
                var buf = new byte[count];
                int n = 0;
                while (n < count) { int r = fs.Read(buf, n, count - n); if (r <= 0) return null; n += r; }
                return buf;
            }
            catch { return null; }
        }

        /// <summary>
        /// 3DS cartridge image: "NCSD" at 0x100, first partition at (uint32 LE @0x120) * 0x200, "NCCH" at +0x100,
        /// flags[7] at +0x18F; bit 0x04 set = NoCrypto. Returns true only when the header is recognised and encrypted.
        /// </summary>
        private static bool Is3dsEncrypted(string path)
        {
            var h = ReadBytes(path, 0x100, 0x24);
            if (h == null || Encoding.ASCII.GetString(h, 0, 4) != "NCSD") return false;
            long part = BitConverter.ToUInt32(h, 0x20) * 0x200L;
            if (part <= 0) return false;
            var n = ReadBytes(path, part + 0x100, 0x90);
            if (n == null || Encoding.ASCII.GetString(n, 0, 4) != "NCCH") return false;
            return (n[0x8F] & 0x04) == 0;
        }

        private static string SortKey(string title) =>
            title.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? title.Substring(4) : title;

        private static IEnumerable<string> EnumerateGameFiles(string folder)
        {
            var files = new List<string>();
            try { files.AddRange(Directory.EnumerateFiles(folder)); } catch { }
            List<string> subs = new();
            try { subs.AddRange(Directory.EnumerateDirectories(folder)); } catch { }
            foreach (var sub in subs)
            {
                try
                {
                    var attr = File.GetAttributes(sub);
                    if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    files.AddRange(Directory.EnumerateFiles(sub));
                }
                catch { }
            }
            return files;
        }

        /// <summary>
        /// Reads only the zip's central directory (no extraction) and returns the extension of the first entry
        /// that one of <paramref name="wanted"/> matches, or null. Corrupt or unreadable archives return null.
        /// </summary>
        private static string? ZipInnerExtension(string zipPath, HashSet<string> wanted)
        {
            try
            {
                using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
                using var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read);
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
                    string x = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (x.Length > 0 && wanted.Contains(x)) return x;
                }
            }
            catch { }
            return null;
        }

        private static GameItem BuildGame(string root, string file, string ext, Override? ov, List<EmulatorEntry> emus,
                                          bool zipped = false, EmulatorEntry? routed = null)
        {
            var g = new GameItem { Path = Path.GetFullPath(file), FileName = Path.GetFileName(file) };
            string baseName = Path.GetFileNameWithoutExtension(file);

            DiscHeader? disc = null;
            if (!zipped && ext is ".iso" or ".gcm") disc = DiscHeader.TryRead(file);
            g.DiscId = disc?.GameId;

            // Folder routing beats the extension rules (but not a library.json emulator override, handled by the caller).
            if (routed != null && ov?.Emulator == null) g.Emulator = routed;
            // A PSP UMD image anywhere goes to the "psp" entry when there is one.
            bool psp = !zipped && ext == ".iso" && disc == null && IsPspIso(file);
            if (g.Emulator == null && ov?.Emulator == null && psp)
                g.Emulator = emus.FirstOrDefault(e => string.Equals(e.Id, "psp", StringComparison.OrdinalIgnoreCase));

            // Things no entry can really play even though an extension matches.
            string? incompat = null, incSystem = null;
            if (!zipped && ext is ".3ds" or ".cci" && Is3dsEncrypted(file)) { incompat = Encrypted3dsReason; incSystem = "Nintendo 3DS"; }
            else if (routed == null && ov?.Emulator == null && !zipped && ext == ".iso" && disc == null && !psp && IsPlayStationIso(file))
            { incompat = PlayStationDiscReason; incSystem = "PlayStation"; }
            if (incompat != null)
            {
                var inc = MakeIncompatible(root, file, ov?.System ?? incSystem!, incompat);
                if (ov?.Title != null) inc.Title = ov.Title;
                inc.Note = ov?.Note;
                return inc;
            }

            // Emulator choice: library override > (disc-aware) extension match, preferring ready entries.
            if (ov?.Emulator != null)
            {
                g.Emulator = emus.FirstOrDefault(e => string.Equals(e.Id, ov.Emulator, StringComparison.OrdinalIgnoreCase));
                if (g.Emulator == null)
                    g.MissingEmulatorReason = $"This game is set to use the emulator \"{ov.Emulator}\", but RiftEmulation can't find it in the emulators folder.";
            }
            if (g.Emulator == null && g.MissingEmulatorReason == null)
            {
                var candidates = emus.Where(e => e.Extensions.Contains(ext)).ToList();
                if (candidates.Count > 1)
                {
                    bool isDisc = disc != null;
                    candidates = candidates
                        .OrderByDescending(e => e.MentionsDisc == isDisc)
                        .ThenByDescending(e => e.Ready)
                        .ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                g.Emulator = candidates.FirstOrDefault();
                if (g.Emulator == null)
                    g.MissingEmulatorReason = $"None of the installed emulators can open {ext} files.";
            }

            g.Title = ov?.Title ?? disc?.Title ?? TitleCleaner.FromFileName(baseName);
            g.System = ov?.System ?? disc?.SystemName ?? NiceSystem(g.Emulator?.System) ?? "Game";
            g.Note = ov?.Note;
            g.CoverPath = FindCover(root, file, baseName);
            return g;
        }

        /// <summary>ISO9660 primary volume descriptor (sector 16): system identifier at 0x8008 says "PSP GAME".</summary>
        private static bool IsPspIso(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
                if (fs.Length < 0x8008 + 8) return false;
                fs.Seek(0x8000, SeekOrigin.Begin);
                var buf = new byte[16];
                int n = 0;
                while (n < buf.Length) { int r = fs.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r; }
                if (n < 16) return false;
                // 0x8000: type 1, "CD001"; 0x8008: system identifier
                bool pvd = buf[0] == 1 && Encoding.ASCII.GetString(buf, 1, 5) == "CD001";
                return pvd && Encoding.ASCII.GetString(buf, 8, 8) == "PSP GAME";
            }
            catch { return false; }
        }

        private static string SafeFull(string p)
        {
            try { return Path.GetFullPath(p).TrimEnd('\\', '/'); } catch { return p.TrimEnd('\\', '/'); }
        }

        /// <summary>Case-insensitive, spaces and punctuation stripped: "PS 1" == "ps1", "Wii U" == "wiiu".</summary>
        public static string NormName(string? s) =>
            s == null ? "" : new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private static string? NormExt(string x)
        {
            var t = x.Trim().ToLowerInvariant();
            if (t.StartsWith("*")) t = t.TrimStart('*');
            if (t.Length == 0) return null;
            if (!t.StartsWith(".")) t = "." + t;
            return t;
        }

        private static IEnumerable<string> StringList(JsonElement r, string name, bool spaces = false)
        {
            if (!Json.TryGet(r, name, out var v)) return Array.Empty<string>();
            return v.ValueKind switch
            {
                JsonValueKind.Array => v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList(),
                JsonValueKind.String => (v.GetString() ?? "").Split(spaces ? new[] { ',', ';', ' ' } : new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries),
                _ => Array.Empty<string>(),
            };
        }

        /// <summary>An entry may claim several systems ("GameCube / Wii"); that's fine as a label.</summary>
        private static string? NiceSystem(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static readonly string[] CoverExts = { ".png", ".jpg", ".jpeg" };

        private static string? FindCover(string root, string file, string baseName)
        {
            var dirs = new[] { Path.Combine(root, "covers"), Path.GetDirectoryName(file) ?? "" };
            foreach (var d in dirs)
            {
                if (d.Length == 0) continue;
                foreach (var ext in CoverExts)
                {
                    try
                    {
                        string p = Path.Combine(d, baseName + ext);
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
            }
            return null;
        }
    }

    /// <summary>GameCube / Wii disc header: ID at 0, Wii magic at 0x18, GC magic at 0x1C, title at 0x20.</summary>
    public sealed class DiscHeader
    {
        public string GameId = "";
        public string Title = "";
        public bool IsWii;
        public string SystemName => IsWii ? "Wii" : "GameCube";

        public static DiscHeader? TryRead(string path)
        {
            try
            {
                var buf = new byte[0x60];
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                {
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = fs.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < 0x40) return null;
                }
                bool wii = buf[0x18] == 0x5D && buf[0x19] == 0x1C && buf[0x1A] == 0x9E && buf[0x1B] == 0xA3;
                bool gc = buf[0x1C] == 0xC2 && buf[0x1D] == 0x33 && buf[0x1E] == 0x9F && buf[0x1F] == 0x3D;
                if (!wii && !gc) return null;

                // Title is NUL-terminated at 0x20; 0x40 chars is plenty for display.
                var sb = new StringBuilder();
                for (int i = 0x20; i < buf.Length && buf[i] != 0; i++)
                    if (buf[i] >= 0x20 && buf[i] < 0x7F) sb.Append((char)buf[i]);
                string title = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();

                var id = new StringBuilder();
                for (int i = 0; i < 6; i++)
                    if (buf[i] >= 0x20 && buf[i] < 0x7F) id.Append((char)buf[i]);

                title = TitleCleaner.FromHeader(title);

                return new DiscHeader
                {
                    GameId = id.ToString(),
                    Title = title.Length > 0 ? title : TitleCleaner.FromFileName(Path.GetFileNameWithoutExtension(path)),
                    IsWii = wii,
                };
            }
            catch { return null; }
        }
    }

    public static class TitleCleaner
    {
        private static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase)
            { "a", "an", "and", "as", "at", "but", "by", "for", "in", "of", "on", "or", "the", "to", "vs", "with", "from" };

        private static readonly HashSet<string> Upper = new(StringComparer.OrdinalIgnoreCase)
            { "hd", "3d", "2d", "dx", "ii", "iii", "iv", "vi", "vii", "viii", "ix", "xi", "xii", "xiii", "64", "rpg", "ex", "gb", "gba", "ds", "3ds", "nes", "snes", "usa", "eu", "jp", "uk", "tv", "ufo", "wwe", "nba", "nfl", "fifa", "nhl" };

        public static string FromFileName(string name)
        {
            string s = name;
            s = Regex.Replace(s, @"\[[^\]]*\]|\([^)]*\)|\{[^}]*\}", " ");
            s = s.Trim();
            // Release-group prefix: "v-the_legend…", "fk-lztphd" (lowercase short tag, rest has no more hyphens).
            var m = Regex.Match(s, @"^([a-z0-9]{1,5})-(.+)$");
            if (m.Success && !m.Groups[2].Value.Contains('-')) s = m.Groups[2].Value;
            // Version / update suffixes: _v65536, .v1.2.0, " v131072"
            s = Regex.Replace(s, @"[\s_.\-]+v\d+(\.\d+)*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"[\s_.\-]+(update|dlc|base)$", "", RegexOptions.IgnoreCase);
            s = s.Replace('_', ' ');
            s = Regex.Replace(s, @"(?<=\w)\.(?=\w)", " ");
            if (!s.Contains(' ')) s = s.Replace('-', ' ');
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '.');
            if (s.Length == 0) return name;

            // Opaque short codes ("lztphd") read better as a code than as a word.
            if (!s.Contains(' ') && s.Length <= 8 && s.All(char.IsLetterOrDigit))
            {
                int vowels = s.Count(c => "aeiouAEIOU".IndexOf(c) >= 0);
                if (vowels * 4 < s.Length) return s.ToUpperInvariant();
            }
            return TitleCase(s);
        }

        /// <summary>
        /// Disc headers are mostly fine but sometimes shout ("THE LEGEND OF ZELDA The Wind Waker for USA").
        /// Drop a trailing region phrase and soften ALL-CAPS words, keeping known acronyms.
        /// </summary>
        public static string FromHeader(string title)
        {
            string s = Regex.Replace(title, @"\s+(for|-)\s*(USA|U\.S\.A\.|Europe|EUR|Japan|JPN|PAL|NTSC)$", "", RegexOptions.IgnoreCase).Trim();
            var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int shouty = words.Count(w => w.Length > 1 && w.Any(char.IsLetter) && w == w.ToUpperInvariant() && !Upper.Contains(w.Trim(':', ',', '!', '?')));
            if (shouty == 0) return s;
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                string bare = w.Trim(':', ',', '!', '?', '\'', '"');
                if (Upper.Contains(bare) || !(w.Any(char.IsLetter) && w == w.ToUpperInvariant())) continue;
                bool first = i == 0 || words[i - 1].EndsWith(":");
                words[i] = !first && Small.Contains(bare) ? w.ToLowerInvariant()
                         : char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant();
            }
            return string.Join(" ", words);
        }

        public static string TitleCase(string s)
        {
            var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ti = CultureInfo.CurrentCulture.TextInfo;
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                string bare = w.Trim(':', ',', '!', '?', '\'', '"');
                bool first = i == 0 || words[i - 1].EndsWith(":") || words[i - 1] == "-";
                if (Upper.Contains(bare)) { words[i] = w.ToUpperInvariant(); continue; }
                bool mixed = w.Any(char.IsUpper) && w.Any(char.IsLower);
                if (mixed) continue; // respect existing casing ("McDonald", "Ocarina")
                if (!first && Small.Contains(bare)) { words[i] = w.ToLowerInvariant(); continue; }
                words[i] = w.Length > 0 ? char.ToUpper(w[0], CultureInfo.CurrentCulture) + w.Substring(1).ToLowerInvariant() : w;
            }
            return string.Join(" ", words);
        }
    }

    /// <summary>state.json: last played and accumulated play time per game file name.</summary>
    public sealed class GameStateStore
    {
        private readonly string _path;
        private readonly Dictionary<string, (DateTime? last, double secs)> _map = new(StringComparer.OrdinalIgnoreCase);
        public string? LastFocused;

        public GameStateStore(string root)
        {
            _path = Path.Combine(root, "state.json");
            Load();
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_path), Json.Lenient);
                var r = doc.RootElement;
                LastFocused = Json.Str(r, "lastFocused");
                if (!Json.TryGet(r, "games", out var games) || games.ValueKind != JsonValueKind.Object) return;
                foreach (var g in games.EnumerateObject())
                {
                    DateTime? last = null;
                    var ls = Json.Str(g.Value, "lastPlayed");
                    if (ls != null && DateTime.TryParse(ls, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)) last = d.ToLocalTime();
                    double secs = 0;
                    if (Json.TryGet(g.Value, "playSeconds", out var ps) && ps.ValueKind == JsonValueKind.Number) secs = ps.GetDouble();
                    _map[g.Name] = (last, Math.Max(0, secs));
                }
            }
            catch { /* corrupt state is not worth bothering the user about; it gets rewritten on next save */ }
        }

        public void Apply(GameItem g)
        {
            if (_map.TryGetValue(g.FileName, out var v)) { g.LastPlayed = v.last; g.PlaySeconds = v.secs; }
        }

        public void Record(GameItem g, DateTime started, TimeSpan played)
        {
            _map.TryGetValue(g.FileName, out var v);
            double secs = v.secs + Math.Max(0, played.TotalSeconds);
            _map[g.FileName] = (started, secs);
            g.LastPlayed = started;
            g.PlaySeconds = secs;
            Save();
        }

        public void Save()
        {
            try
            {
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    if (LastFocused != null) w.WriteString("lastFocused", LastFocused);
                    w.WriteStartObject("games");
                    foreach (var kv in _map.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        w.WriteStartObject(kv.Key);
                        if (kv.Value.last is DateTime d) w.WriteString("lastPlayed", d.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                        w.WriteNumber("playSeconds", Math.Round(kv.Value.secs));
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
                string tmp = _path + ".tmp";
                File.WriteAllBytes(tmp, ms.ToArray());
                File.Move(tmp, _path, true);
            }
            catch { }
        }
    }
}
