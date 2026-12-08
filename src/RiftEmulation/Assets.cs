using System;
using System.IO;
using System.Reflection;

namespace RiftEmulation
{
    /// <summary>
    /// Themes and sound packs ship inside the exe. On start, any built-in file that's missing from the data root is
    /// written there, so a fresh root just works and files already on disk (edited or added) always win.
    /// </summary>
    public static class BuiltInAssets
    {
        private const string Prefix = "rift.assets/";

        public static void ExtractMissing(string root)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                    string rel = name.Substring(Prefix.Length).Replace('\\', '/');
                    if (rel.Contains("..")) continue;
                    string target = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    try
                    {
                        if (File.Exists(target)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        using var src = asm.GetManifestResourceStream(name);
                        if (src == null) continue;
                        string tmp = target + ".tmp";
                        using (var dst = File.Create(tmp)) src.CopyTo(dst);
                        File.Move(tmp, target, true);
                    }
                    catch { /* read-only folder etc.: the built-in fallback theme still works */ }
                }
            }
            catch { }
        }
    }
}
