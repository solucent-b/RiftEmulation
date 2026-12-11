using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RiftEmulation.Setup;

namespace RiftEmulation
{
    /// <summary>
    /// Encrypted Wii U disc images (.wud / .wux) only open in Cemu when their disc key is listed in Cemu's keys.txt.
    /// Disc dumps usually come with that key as a .key file beside the image, so just before Cemu starts we copy it
    /// into keys.txt. Without this Cemu reports that it could not decrypt the game.
    /// </summary>
    public static class WiiUKeys
    {
        private static readonly UTF8Encoding Utf8 = new(false);
        private static readonly Regex HexKey = new("^[0-9a-fA-F]{32}$", RegexOptions.Compiled);

        /// <summary>Called right before an emulator starts. Never throws: a game must still launch if this fails.</summary>
        public static void Import(EmulatorEntry em, string gamePath, Action<string> log)
        {
            try
            {
                string exe = em.ExePath;
                if (!string.Equals(Path.GetFileName(exe), "cemu.exe", StringComparison.OrdinalIgnoreCase)) return;
                string ext = Path.GetExtension(gamePath).ToLowerInvariant();
                if (ext != ".wud" && ext != ".wux") return;

                string? keyFile = FindKeyFile(gamePath);
                if (keyFile == null) return;

                string? key = ReadKey(keyFile);
                if (key == null)
                {
                    log("wii u keys: " + Path.GetFileName(keyFile) + " is not a 16-byte disc key, skipped");
                    return;
                }

                string dir = Path.GetDirectoryName(exe) ?? "";
                string keysTxt = Directory.Exists(Path.Combine(dir, "portable"))
                    ? Path.Combine(dir, "portable", "keys.txt")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cemu", "keys.txt");

                string existing = File.Exists(keysTxt) ? File.ReadAllText(keysTxt) : "";
                if (existing.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return; // already known

                Directory.CreateDirectory(Path.GetDirectoryName(keysTxt)!);
                var sb = new StringBuilder();
                if (existing.Length > 0 && !existing.EndsWith("\n", StringComparison.Ordinal)) sb.Append("\r\n");
                sb.Append(key).Append(" # ").Append(Path.GetFileNameWithoutExtension(gamePath)).Append(" (added by RiftEmulation)\r\n");
                File.AppendAllText(keysTxt, sb.ToString(), Utf8);
                log("wii u keys: added the disc key from " + Path.GetFileName(keyFile) + " to " + keysTxt);
            }
            catch (Exception ex)
            {
                log("wii u keys: could not import the disc key: " + ex.Message);
            }
        }

        /// <summary>"Game.key" or "Game.wud.key" beside the image; or "game.key" when the image is alone in its folder (disc dumper layout).</summary>
        private static string? FindKeyFile(string gamePath)
        {
            string folder = Path.GetDirectoryName(gamePath) ?? "";
            var candidates = new List<string> { Path.ChangeExtension(gamePath, ".key"), gamePath + ".key" };

            int images = Directory.EnumerateFiles(folder)
                .Count(f => f.EndsWith(".wud", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wux", StringComparison.OrdinalIgnoreCase));
            if (images == 1) candidates.Add(Path.Combine(folder, "game.key"));

            return candidates.FirstOrDefault(File.Exists);
        }

        /// <summary>The key as 32 lower-case hex characters: from a 16-byte binary file or a text file holding the hex.</summary>
        private static string? ReadKey(string path)
        {
            var info = new FileInfo(path);
            if (info.Length == 16)
                return string.Concat(File.ReadAllBytes(path).Select(b => b.ToString("x2")));
            if (info.Length > 256) return null;

            string text = File.ReadAllText(path).Trim().Replace(" ", "").Replace("-", "");
            return HexKey.IsMatch(text) ? text.ToLowerInvariant() : null;
        }
    }
}
