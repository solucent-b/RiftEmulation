using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RiftEmulation.Setup
{
    /// <summary>Unpacks downloaded archives. Archives are data: nothing inside them is ever run.</summary>
    internal static class Archives
    {
        public static void ExtractZip(string archive, string outDir, Action<double>? onFraction, CancellationToken ct)
        {
            string root = Path.GetFullPath(outDir);
            if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            using var zip = ZipFile.OpenRead(archive);
            long total = 0, done = 0;
            foreach (var e in zip.Entries) total += e.CompressedLength;
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                string name = e.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                string dest = Path.GetFullPath(Path.Combine(root, name));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new SetupException("The download contained an unsafe file path, so it wasn't installed.");
                if (name.EndsWith(Path.DirectorySeparatorChar) || e.Name.Length == 0)
                {
                    Directory.CreateDirectory(dest);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
                done += e.CompressedLength;
                if (total > 0) onFraction?.Invoke((double)done / total);
            }
            onFraction?.Invoke(1);
        }

        private static readonly Regex Percent = new(@"(\d{1,3})%", RegexOptions.Compiled);

        /// <summary>Runs the official 7zr.exe (from tools\, never from inside a download).</summary>
        public static async Task Extract7zAsync(string sevenZr, string archive, string outDir, IList<string>? include,
            Action<double>? onFraction, CancellationToken ct)
        {
            Directory.CreateDirectory(outDir);
            var psi = new ProcessStartInfo(sevenZr)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = outDir,
            };
            psi.ArgumentList.Add("x");
            psi.ArgumentList.Add(archive);
            psi.ArgumentList.Add("-o" + outDir);
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-bso0");
            psi.ArgumentList.Add("-bsp1");
            psi.ArgumentList.Add("-bse2");
            psi.ArgumentList.Add("-sccUTF-8");
            if (include != null) foreach (var i in include) psi.ArgumentList.Add(i);

            using var p = new Process { StartInfo = psi };
            if (!p.Start()) throw new SetupException("The unpacking tool couldn't start.");
            var errTask = p.StandardError.ReadToEndAsync();
            using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch { } });
            var buf = new char[512];
            var sb = new StringBuilder();
            while (true)
            {
                int n = await p.StandardOutput.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
                if (n <= 0) break;
                sb.Append(buf, 0, n);
                if (sb.Length > 4096) sb.Remove(0, sb.Length - 64);
                var ms = Percent.Matches(sb.ToString());
                if (ms.Count > 0 && int.TryParse(ms[^1].Groups[1].Value, out int pct))
                    onFraction?.Invoke(Math.Clamp(pct, 0, 100) / 100.0);
            }
            await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            await errTask.ConfigureAwait(false);
            if (p.ExitCode > 1)
                throw new SetupException(p.ExitCode == 8
                    ? "There isn't enough free disk space to unpack the download."
                    : "The download couldn't be unpacked.");
            onFraction?.Invoke(1);
        }

        /// <summary>If dir holds exactly one folder and no files, returns that folder; else dir.</summary>
        public static string SingleRoot(string dir)
        {
            var dirs = Directory.GetDirectories(dir);
            var files = Directory.GetFiles(dir);
            return dirs.Length == 1 && files.Length == 0 ? dirs[0] : dir;
        }

        /// <summary>Moves everything from src into dst (creating it), replacing files of the same name.</summary>
        public static void MoveContents(string src, string dst)
        {
            if (!Directory.Exists(dst))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dst))!);
                Directory.Move(src, dst);
                return;
            }
            Merge(src, dst, null);
        }

        /// <summary>
        /// Moves files from src into dst. Files whose relative path is in keepIfPresent are not replaced
        /// when dst already has them (existing configs are never overwritten).
        /// </summary>
        public static void Merge(string src, string dst, ISet<string>? keepIfPresent)
        {
            src = Path.GetFullPath(src).TrimEnd(Path.DirectorySeparatorChar);
            Directory.CreateDirectory(dst);
            foreach (var d in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(dst, d.Substring(src.Length + 1)));
            foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(src.Length + 1);
                string target = Path.Combine(dst, rel);
                if (keepIfPresent != null && keepIfPresent.Contains(rel) && File.Exists(target)) continue;
                File.Move(f, target, true);
            }
        }

        public static void TryDeleteDir(string dir)
        {
            for (int i = 0; i < 3; i++)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
                catch
                {
                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                            File.SetAttributes(f, FileAttributes.Normal);
                    }
                    catch { }
                    Thread.Sleep(300);
                }
            }
        }
    }
}
