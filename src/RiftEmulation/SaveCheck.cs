using System;
using System.IO;

namespace RiftEmulation
{
    /// <summary>Has the running game written a save? Only Cemu is checked: its save folder has a fixed layout.</summary>
    public static class SaveCheck
    {
        /// <summary>
        /// true / false when it can be told, null when it can't (another emulator, or no save folder found).
        /// Only the "user" folders count: Cemu rewrites the "meta" files at every start.
        /// </summary>
        public static bool? SavedSince(EmulatorEntry? em, DateTime since)
        {
            try
            {
                string exe = em?.ExePath ?? "";
                if (!string.Equals(Path.GetFileName(exe), "Cemu.exe", StringComparison.OrdinalIgnoreCase)) return null;
                string dir = Path.Combine(Path.GetDirectoryName(exe)!, "portable", "mlc01", "usr", "save");
                if (!Directory.Exists(dir)) return null;

                foreach (var high in Directory.EnumerateDirectories(dir))
                    foreach (var title in Directory.EnumerateDirectories(high))
                    {
                        string user = Path.Combine(title, "user");
                        if (!Directory.Exists(user)) continue;
                        foreach (var f in Directory.EnumerateFiles(user, "*", SearchOption.AllDirectories))
                            if (File.GetLastWriteTime(f) >= since) return true;
                    }
                return false;
            }
            catch { return null; }
        }
    }
}
