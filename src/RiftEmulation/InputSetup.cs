using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RiftEmulation.Setup;

namespace RiftEmulation
{
    public sealed class ControlLine
    {
        public readonly string Action, Pad, Keys;
        public ControlLine(string action, string pad, string keys) { Action = action; Pad = pad; Keys = keys; }
    }

    public sealed class ControlGroup
    {
        public string Title = "", Emulator = "", Note = "";
        public List<ControlLine> Lines = new();
    }

    /// <summary>
    /// Keyboard controls for every emulator, and the switch that picks keyboard or controller when a game starts.
    ///
    /// One layout everywhere, by position on an Xbox controller:
    ///   left stick W A S D, right stick arrow keys, D-pad T F G H, A/B/X/Y = K/L/J/I,
    ///   LB/RB = Q/E, LT/RT = U/O, Menu = Enter, View = Backspace, stick clicks Z/C.
    ///
    /// Cemu, Dolphin and Azahar take one input device at a time, so their config is swapped just before launch
    /// (the controller setup is kept and put back untouched). RetroArch and PPSSPP read keyboard and controller
    /// together, so they only get the keyboard binds written once.
    /// </summary>
    public static class InputSetup
    {
        /// <summary>Bump when a keyboard layout changes, so installed copies pick the new one up.</summary>
        private const int Version = 1;
        private static readonly UTF8Encoding Utf8 = new(false);

        /// <summary>Called right before an emulator starts. Never throws: a game must still launch if this fails.</summary>
        public static void Prepare(EmulatorEntry em, bool controllerConnected, Action<string> log)
        {
            try
            {
                string exe = em.ExePath;
                string dir = Path.GetDirectoryName(exe) ?? "";
                string name = Path.GetFileName(exe).ToLowerInvariant();
                bool kb = !controllerConnected;
                if (dir.Length == 0 || !Directory.Exists(dir)) return;

                if (name == "cemu.exe") Cemu(dir, kb);
                else if (name == "dolphin.exe") Dolphin(dir, kb);
                else if (name == "azahar.exe") Azahar(dir, kb);
                else if (name == "retroarch.exe") RetroArch(dir, em.Id);
                else if (name.StartsWith("ppssppwindows", StringComparison.Ordinal)) Ppsspp(dir);
                else return;
                log($"controls: {name} prepared for {(kb ? "keyboard" : "controller")}");
            }
            catch (Exception ex)
            {
                log("controls: could not prepare input config: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ marker

        private static string MarkerPath(string dir) => Path.Combine(dir, "rift-controls.txt");

        private static string ReadMarker(string dir)
        {
            try { return File.Exists(MarkerPath(dir)) ? File.ReadAllText(MarkerPath(dir)).Trim() : ""; }
            catch { return ""; }
        }

        private static void WriteMarker(string dir, string value) => File.WriteAllText(MarkerPath(dir), value, Utf8);

        private static string Resource(string rel)
        {
            var bytes = CatalogData.ReadResource(rel) ?? throw new FileNotFoundException("Missing built-in file " + rel);
            return Encoding.UTF8.GetString(bytes).TrimStart('﻿');
        }

        // ------------------------------------------------------------------ whole-file switch (Cemu, Dolphin)

        private static void SwitchFiles(string dir, bool kb, params (string Path, string KeyboardRes, string ControllerRes)[] files)
        {
            string want = $"v{Version} {(kb ? "keyboard" : "controller")}";
            string have = ReadMarker(dir);
            if (have == want) return;
            bool wasKb = have.EndsWith("keyboard", StringComparison.Ordinal);

            foreach (var f in files)
            {
                string backup = f.Path + ".rift-controller";
                string current = File.Exists(f.Path) ? File.ReadAllText(f.Path) : "";
                Directory.CreateDirectory(Path.GetDirectoryName(f.Path)!);
                if (kb)
                {
                    // keep the controller setup exactly as it was, so it comes back untouched
                    if (!wasKb && current.Length > 0) File.WriteAllText(backup, current, Utf8);
                    File.WriteAllText(f.Path, Resource(f.KeyboardRes), Utf8);
                }
                else if (File.Exists(backup))
                {
                    File.Copy(backup, f.Path, true);
                }
                else if (wasKb || current.Length == 0)
                {
                    File.WriteAllText(f.Path, Resource(f.ControllerRes), Utf8);
                }
                // otherwise: a controller setup we never touched. Leave it alone.
            }
            WriteMarker(dir, want);
        }

        private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        private static void Cemu(string dir, bool kb)
        {
            string profiles = Directory.Exists(Path.Combine(dir, "portable"))
                ? Path.Combine(dir, "portable", "controllerProfiles")
                : Path.Combine(AppData, "Cemu", "controllerProfiles");
            SwitchFiles(dir, kb,
                (Path.Combine(profiles, "controller0.xml"), "keyboard/cemu/controller0.xml", "templates/cemu/portable/controllerProfiles/controller0.xml"));
        }

        private static void Dolphin(string dir, bool kb)
        {
            string user = File.Exists(Path.Combine(dir, "portable.txt")) ? Path.Combine(dir, "User") : Path.Combine(AppData, "Dolphin Emulator");
            string cfg = Path.Combine(user, "Config");
            SwitchFiles(dir, kb,
                (Path.Combine(cfg, "GCPadNew.ini"), "keyboard/dolphin/GCPadNew.ini", "templates/dolphin/User/Config/GCPadNew.ini"),
                (Path.Combine(cfg, "WiimoteNew.ini"), "keyboard/dolphin/WiimoteNew.ini", "templates/dolphin/User/Config/WiimoteNew.ini"));
        }

        // ------------------------------------------------------------------ Azahar (keys inside qt-config.ini)

        private static readonly Regex ProfileLine = new(@"^profiles\\\d+\\([A-Za-z0-9_]+)=(.*)$", RegexOptions.Compiled);

        private static Dictionary<string, string> ParseProfile(IEnumerable<string> lines, string? onlyPrefix = null)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in lines)
            {
                string l = raw.TrimEnd('\r');
                if (onlyPrefix != null && !l.StartsWith(onlyPrefix, StringComparison.Ordinal)) continue;
                var m = ProfileLine.Match(l);
                if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value;
            }
            return d;
        }

        private static void Azahar(string dir, bool kb)
        {
            string ini = Path.Combine(dir, "user", "config", "qt-config.ini");
            if (!File.Exists(ini)) ini = Path.Combine(AppData, "Azahar", "config", "qt-config.ini");
            if (!File.Exists(ini)) return;

            string want = $"v{Version} {(kb ? "keyboard" : "controller")}";
            string have = ReadMarker(dir);
            if (have == want) return;
            bool wasKb = have.EndsWith("keyboard", StringComparison.Ordinal);

            var lines = File.ReadAllLines(ini).ToList();
            int profile = 1;
            foreach (var l in lines)
                if (l.StartsWith("profile=", StringComparison.Ordinal) && int.TryParse(l.Substring(8).Trim(), out int n)) { profile = n + 1; break; }
            string prefix = $"profiles\\{profile}\\";

            var keyboard = ParseProfile(Resource("keyboard/azahar/controls.ini").Split('\n'));
            var current = ParseProfile(lines, prefix);
            bool currentIsPad = current.TryGetValue("button_a", out var a) && !a.Contains("engine:keyboard", StringComparison.Ordinal);
            string backup = Path.Combine(dir, "rift-controls-controller.ini");

            Dictionary<string, string>? set = null;
            if (kb)
            {
                if (!wasKb && currentIsPad)
                    File.WriteAllLines(backup, keyboard.Keys.Where(current.ContainsKey).Select(k => $"profiles\\1\\{k}={current[k]}"), Utf8);
                set = keyboard;
            }
            else if (File.Exists(backup)) set = ParseProfile(File.ReadAllLines(backup));
            else if (wasKb || !currentIsPad) set = ParseProfile(Resource("templates/azahar/user/config/qt-config.ini").Split('\n'));

            if (set != null)
            {
                foreach (var kv in set)
                {
                    if (!keyboard.ContainsKey(kv.Key)) continue; // only the buttons and sticks
                    SetIniLine(lines, prefix + kv.Key + "\\default", "false");
                    SetIniLine(lines, prefix + kv.Key, kv.Value);
                }
                if (!lines.Any(l => l.StartsWith("profiles\\size=", StringComparison.Ordinal)))
                    SetIniLine(lines, "profiles\\size", "1");
                File.WriteAllText(ini, string.Join("\n", lines) + "\n", Utf8);
            }
            WriteMarker(dir, want);
        }

        private static void SetIniLine(List<string> lines, string key, string value)
        {
            string start = key + "=";
            int i = lines.FindIndex(l => l.StartsWith(start, StringComparison.Ordinal));
            if (i >= 0) { lines[i] = start + value; return; }
            int sec = lines.FindIndex(l => l.Trim() == "[Controls]");
            if (sec < 0) { lines.Add(""); lines.Add("[Controls]"); sec = lines.Count - 1; }
            lines.Insert(sec + 1, start + value);
        }

        // ------------------------------------------------------------------ RetroArch (keyboard works beside the controller)

        private static void RetroArch(string dir, string entryId)
        {
            string cfg = Path.Combine(dir, "retroarch.cfg");
            if (!File.Exists(cfg)) return;

            // "stick": the system's main control is an analog stick. "both": pad and stick share W A S D.
            string id = (entryId ?? "").ToLowerInvariant();
            string layout = id is "n64" or "dreamcast" ? "stick" : id is "ps1" or "psx" or "playstation" ? "both" : "dpad";
            string want = $"v{Version} {layout}";
            if (ReadMarker(dir) == want) return;

            var set = new List<(string Key, string Value)>();
            void P(string bind, string key) => set.Add(("input_player1_" + bind, key));
            P("b", "k"); P("a", "l"); P("y", "j"); P("x", "i");
            P("l", "q"); P("r", "e"); P("l2", "u"); P("r2", "o"); P("l3", "z"); P("r3", "c");
            P("start", "enter"); P("select", "backspace");
            bool dpadOnWasd = layout != "stick", stick = layout != "dpad";
            P("up", dpadOnWasd ? "w" : "t"); P("down", dpadOnWasd ? "s" : "g");
            P("left", dpadOnWasd ? "a" : "f"); P("right", dpadOnWasd ? "d" : "h");
            P("l_y_minus", stick ? "w" : "nul"); P("l_y_plus", stick ? "s" : "nul");
            P("l_x_minus", stick ? "a" : "nul"); P("l_x_plus", stick ? "d" : "nul");
            P("r_y_minus", stick ? "up" : "nul"); P("r_y_plus", stick ? "down" : "nul");
            P("r_x_minus", stick ? "left" : "nul"); P("r_x_plus", stick ? "right" : "nul");
            // RetroArch's own letter-key shortcuts (K = frame advance, L = fast-forward, H = reset...) would fire
            // while playing. F-keys and Esc keep working.
            foreach (var h in new[]
            {
                "toggle_fast_forward", "hold_fast_forward", "toggle_slowmotion", "hold_slowmotion", "rewind", "pause_toggle",
                "frame_advance", "reset", "shader_next", "shader_prev", "shader_toggle", "cheat_index_plus", "cheat_index_minus",
                "cheat_toggle", "netplay_game_watch", "netplay_player_chat", "netplay_ping_toggle", "netplay_host_toggle",
                "netplay_fade_chat_toggle", "toggle_fullscreen", "overlay_next", "disk_eject_toggle", "disk_next", "disk_prev",
                "recording_toggle", "streaming_toggle", "ai_service", "runahead_toggle", "preempt_toggle", "toggle_statistics",
                "toggle_vrr_runloop", "close_content", "turbo_fire_toggle",
            })
                set.Add(("input_" + h, "nul"));

            var lines = File.ReadAllLines(cfg).ToList();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Count; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && !lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal)) index[lines[i].Substring(0, eq).Trim()] = i;
            }
            foreach (var (key, value) in set)
            {
                string line = $"{key} = \"{value}\"";
                if (index.TryGetValue(key, out int at)) lines[at] = line;
                else { index[key] = lines.Count; lines.Add(line); }
            }
            File.WriteAllText(cfg, string.Join("\n", lines) + "\n", Utf8);
            WriteMarker(dir, want);
        }

        // ------------------------------------------------------------------ PPSSPP (keyboard works beside the controller)

        private static void Ppsspp(string dir)
        {
            string ini = Path.Combine(dir, "memstick", "PSP", "SYSTEM", "controls.ini");
            if (!File.Exists(ini)) return; // PPSSPP writes its own defaults on first run
            string want = $"v{Version} keyboard+controller";
            if (ReadMarker(dir) == want) return;

            // device 1 = keyboard; numbers are PPSSPP key codes
            var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Up"] = "1-19,1-48", ["Down"] = "1-20,1-35", ["Left"] = "1-21,1-34", ["Right"] = "1-22,1-36",
                ["Cross"] = "1-39", ["Circle"] = "1-40", ["Square"] = "1-38", ["Triangle"] = "1-37",
                ["L"] = "1-45", ["R"] = "1-33", ["Start"] = "1-66", ["Select"] = "1-67",
                ["An.Up"] = "1-51", ["An.Down"] = "1-47", ["An.Left"] = "1-29", ["An.Right"] = "1-32",
                ["Analog limiter"] = "1-59", ["Pause"] = "1-111", ["Fast-forward"] = "1-61",
            };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var output = new List<string>();
            foreach (var raw in File.ReadAllLines(ini))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0 || raw.TrimStart().StartsWith("[", StringComparison.Ordinal)) { output.Add(raw); continue; }
                string name = raw.Substring(0, eq).Trim();
                var tokens = raw.Substring(eq + 1).Split(',').Select(t => t.Trim())
                    .Where(t => t.Length > 0 && !t.StartsWith("1-", StringComparison.Ordinal)).ToList();
                if (keys.TryGetValue(name, out var mine)) { tokens.Insert(0, mine); seen.Add(name); }
                if (tokens.Count > 0) output.Add(name + " = " + string.Join(",", tokens));
            }
            foreach (var kv in keys)
                if (!seen.Contains(kv.Key)) output.Add(kv.Key + " = " + kv.Value);
            File.WriteAllText(ini, string.Join("\n", output) + "\n", Utf8);
            WriteMarker(dir, want);
        }

        // ------------------------------------------------------------------ what the Controls page shows

        private static List<ControlGroup>? _groups;
        public static IReadOnlyList<ControlGroup> Groups => _groups ??= Build();

        private static List<ControlGroup> Build()
        {
            static ControlGroup G(string title, string emulator, string note, params (string, string, string)[] lines)
            {
                var g = new ControlGroup { Title = title, Emulator = emulator, Note = note };
                foreach (var (a, p, k) in lines) g.Lines.Add(new ControlLine(a, p, k));
                return g;
            }

            return new List<ControlGroup>
            {
                G("RiftEmulation", "The launcher", "The mouse works too: click a game to play it, or click any row in Options.",
                    ("Move", "D-pad or left stick", "Arrow keys"),
                    ("Play / select", "A", "Enter or Space"),
                    ("Back", "B", "Backspace"),
                    ("Options", "Menu", "Esc"),
                    ("Refresh games", "Y", "F5"),
                    ("Fullscreen", "Options menu", "F11"),
                    ("Quit a game", "Hold View + Menu", "Hold Esc")),

                G("Wii U", "Cemu", "",
                    ("Left stick", "Left stick", "W A S D"),
                    ("Right stick", "Right stick", "Arrow keys"),
                    ("D-pad", "D-pad", "T F G H"),
                    ("A", "B", "L"),
                    ("B", "A", "K"),
                    ("X", "Y", "I"),
                    ("Y", "X", "J"),
                    ("L / R", "LB / RB", "Q / E"),
                    ("ZL / ZR", "LT / RT", "U / O"),
                    ("+ / −", "Menu / View", "Enter / Backspace"),
                    ("Stick clicks", "L3 / R3", "Z / C")),

                G("GameCube", "Dolphin", "",
                    ("Control stick", "Left stick", "W A S D"),
                    ("Walk slowly", "Tilt the stick less", "Hold Left Shift"),
                    ("C-stick", "Right stick", "Arrow keys"),
                    ("D-pad", "D-pad", "T F G H"),
                    ("A", "A", "K"),
                    ("B", "B", "L"),
                    ("X", "X", "J"),
                    ("Y", "Y", "I"),
                    ("Z", "RB", "E"),
                    ("L / R", "LT / RT", "U / O"),
                    ("Start", "Menu", "Enter")),

                G("Wii", "Dolphin", "With the keyboard, the mouse is the Wii Remote pointer.",
                    ("Pointer", "Hold RT + right stick", "Mouse"),
                    ("A", "A", "Left click or K"),
                    ("B", "B", "Right click or L"),
                    ("1 / 2", "X / Y", "J / I"),
                    ("+ / −", "Menu / View", "Enter / Backspace"),
                    ("Home", "View + Menu", "Home"),
                    ("D-pad", "D-pad", "T F G H"),
                    ("Nunchuk stick", "Left stick", "W A S D"),
                    ("Nunchuk C", "LB", "Q"),
                    ("Nunchuk Z", "LT", "Left Shift or U"),
                    ("Swing", "Right stick", "Arrow keys"),
                    ("Thrust", "RB", "E"),
                    ("Shake Wii Remote", "—", "R or middle click"),
                    ("Shake Nunchuk", "R3", "C"),
                    ("Tilt", "Hold L3 + right stick", "Hold Z + arrow keys")),

                G("Nintendo 3DS", "Azahar", "",
                    ("Circle Pad", "Left stick", "W A S D"),
                    ("Walk slowly", "Tilt the stick less", "Hold Shift"),
                    ("C-Stick", "Right stick", "Arrow keys"),
                    ("D-pad", "D-pad", "T F G H"),
                    ("A", "B", "L"),
                    ("B", "A", "K"),
                    ("X", "Y", "I"),
                    ("Y", "X", "J"),
                    ("L / R", "LB / RB", "Q / E"),
                    ("ZL / ZR", "LT / RT", "U / O"),
                    ("Start / Select", "Menu / View", "Enter / Backspace"),
                    ("Home", "Xbox button", "B"),
                    ("Touch screen", "—", "Mouse")),

                G("PSP", "PPSSPP", "Keyboard and controller both work at the same time.",
                    ("Analog stick", "Left stick", "W A S D"),
                    ("D-pad", "D-pad", "Arrow keys or T F G H"),
                    ("Cross", "A", "K"),
                    ("Circle", "B", "L"),
                    ("Square", "X", "J"),
                    ("Triangle", "Y", "I"),
                    ("L / R", "LB / RB", "Q / E"),
                    ("Start / Select", "Menu / View", "Enter / Backspace"),
                    ("Pause menu", "LT", "Esc"),
                    ("Fast-forward", "RT", "Tab")),

                G("Classic systems", "RetroArch", "NES, SNES, Game Boy, DS, Genesis, arcade and the rest. Keyboard and controller both work at the same time.",
                    ("D-pad", "D-pad", "W A S D"),
                    ("Bottom button", "A", "K"),
                    ("Right button", "B", "L"),
                    ("Left button", "X", "J"),
                    ("Top button", "Y", "I"),
                    ("L / R", "LB / RB", "Q / E"),
                    ("L2 / R2", "LT / RT", "U / O"),
                    ("Start / Select", "Menu / View", "Enter / Backspace"),
                    ("Touch screen (DS)", "—", "Mouse"),
                    ("RetroArch menu", "—", "F1")),

                G("N64, PlayStation, Dreamcast", "RetroArch", "On PlayStation, W A S D is the D-pad as well as the left stick. On N64, A is K, B is J and Z is U.",
                    ("Stick", "Left stick", "W A S D"),
                    ("Right stick / C-buttons", "Right stick", "Arrow keys"),
                    ("D-pad", "D-pad", "T F G H"),
                    ("Bottom button", "A", "K"),
                    ("Right button", "B", "L"),
                    ("Left button", "X", "J"),
                    ("Top button", "Y", "I"),
                    ("L / R", "LB / RB", "Q / E"),
                    ("L2 / R2", "LT / RT", "U / O"),
                    ("Start / Select", "Menu / View", "Enter / Backspace"),
                    ("Stick clicks", "L3 / R3", "Z / C")),

                G("Switch 2", "Lichii", "Lichii keeps its own controls. Open Lichii, go to its Controls settings and choose keyboard or your controller there."),
            };
        }
    }
}
