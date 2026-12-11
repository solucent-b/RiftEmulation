using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RiftEmulation.Setup;

namespace RiftEmulation
{
    /// <summary>
    /// Self-update from GitHub releases. Only builds made by the GitHub workflow carry the
    /// "RiftUpdateRepo" metadata, so local and dev builds never replace themselves.
    ///
    /// On start (in the background) the newest release is compared with this exe's version. A newer
    /// RiftEmulation.exe is downloaded beside this one, checked against the size and SHA-256 GitHub
    /// publishes, and swapped in: Windows lets a running exe be renamed, so this exe becomes
    /// RiftEmulation.exe.old and the new one takes its name. The next start runs the new version and
    /// deletes the .old file.
    /// </summary>
    public static class Updater
    {
        private const string AssetName = "RiftEmulation.exe";
        private static int _started;

        public static string? Repo =>
            typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "RiftUpdateRepo")?.Value is { Length: > 0 } r ? r : null;

        public static Version Current =>
            typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

        /// <summary>Never throws. onUpdated is called (on a worker thread) with the new version once it's in place.</summary>
        public static async Task RunAsync(Action<string> onUpdated, Action<string> log)
        {
            if (Interlocked.Exchange(ref _started, 1) == 1) return;
            try
            {
                string? exe = Environment.ProcessPath;
                if (exe == null || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
                Net.TryDelete(exe + ".old"); // left by the previous update
                Net.TryDelete(exe + ".update");

                string? repo = Repo;
                if (repo == null) { log("update: off (not a release build)"); return; }
                if (File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "no-auto-update.txt"))) { log("update: off (no-auto-update.txt)"); return; }

                await Task.Delay(TimeSpan.FromSeconds(8)).ConfigureAwait(false); // let the launcher finish starting first

                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                var (url, size, sha, tag) = await Net.ResolveGithubAssetAsync(repo, AssetName, cts.Token).ConfigureAwait(false);
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) { log("update: unreadable tag " + tag); return; }
                latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
                if (latest <= Current) { log($"update: up to date ({Current})"); return; }

                string staged = exe + ".update";
                log($"update: downloading {latest} from {url}");
                await Net.DownloadAsync(url, staged, size, string.IsNullOrEmpty(sha) ? null : sha, null, cts.Token).ConfigureAwait(false);

                string old = exe + ".old";
                File.Move(exe, old, true);
                try { File.Move(staged, exe); }
                catch
                {
                    File.Move(old, exe, true); // put this version back
                    throw;
                }
                log($"update: installed {latest}, used from the next start");
                onUpdated(latest.ToString());
            }
            catch (Exception ex)
            {
                // No internet, GitHub busy, a read-only folder: try again next start.
                log("update: skipped: " + ex.Message);
                try { if (Environment.ProcessPath is { } p) Net.TryDelete(p + ".update"); } catch { }
            }
        }
    }
}
