using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiftEmulation.Setup
{
    /// <summary>
    /// Downloads each emulator from its official source, installs it portably under
    /// &lt;root&gt;\emulators\&lt;folder&gt;, applies the bundled configs and writes the launcher entries.
    /// </summary>
    public static class Installer
    {
        private static string? _root;
        private static CatalogData? _data;
        private static IReadOnlyList<SetupComponent>? _public;
        private static int _running;

        private const string MarkerFile = ".rift-setup.json";
        private const string StagingFolder = ".setup-staging";

        private static CatalogData Data => _data ??= CatalogData.Load();

        /// <summary>Folder that holds emulators\ (the launcher's root). Call before anything else.</summary>
        public static void Init(string rootFolder)
        {
            if (string.IsNullOrWhiteSpace(rootFolder)) throw new ArgumentException("A root folder is required.", nameof(rootFolder));
            _root = Path.GetFullPath(rootFolder);
            Net.Configure(Data.UserAgent);
        }

        public static IReadOnlyList<SetupComponent> Catalog => _public ??= Data.ToPublic();

        /// <summary>True when the component's program files and all its launcher entries are present. Only checks a few files.</summary>
        public static bool IsInstalled(string componentId)
        {
            var c = Data.Find(componentId ?? "");
            if (c == null || _root == null) return false;
            return BinariesPresent(c) && EntriesPresent(c);
        }

        /// <summary>Creates the per-console game folders that some systems need (PlayStation, PSP, Dreamcast, Arcade).</summary>
        public static void EnsureGameFolders(string gamesFolder)
        {
            if (string.IsNullOrWhiteSpace(gamesFolder)) return;
            foreach (var name in new[] { "PlayStation", "PSP", "Dreamcast", "Arcade" })
                Directory.CreateDirectory(Path.Combine(gamesFolder, name));
        }

        /// <summary>
        /// Installs the given components. Never throws for a component failure or for cancellation:
        /// each failed or cancelled component is listed in Result.Failed with one plain sentence.
        /// Components already installed are left untouched and listed in Result.Installed.
        /// </summary>
        public static async Task<SetupResult> InstallAsync(IEnumerable<string> componentIds, string gamesFolder,
            IProgress<SetupProgress> progress, CancellationToken cancel)
        {
            if (_root == null) throw new InvalidOperationException("Call Installer.Init(rootFolder) first.");
            if (Interlocked.Exchange(ref _running, 1) == 1) throw new InvalidOperationException("Setup is already running.");
            try
            {
                var ids = (componentIds ?? Enumerable.Empty<string>()).ToList();
                return await Task.Run(() => RunAsync(ids, gamesFolder ?? "", progress, cancel)).ConfigureAwait(false);
            }
            finally { Interlocked.Exchange(ref _running, 0); }
        }

        // ------------------------------------------------------------------ run

        private sealed class Run
        {
            public string Root = "";
            public string Games = "";
            public IProgress<SetupProgress>? Progress;
            public CancellationToken Cancel;
            public double TotalWeight = 1, DoneWeight, LastOverall;
            public bool? VcOk;
            public long LastTick;

            public string Emulators => Path.Combine(Root, "emulators");
            public string Downloads => Path.Combine(Root, "downloads");
            public string Tools => Path.Combine(Root, "tools");

            public void Report(string id, SetupStage stage, double compFrac, double weight, long done, long total, string msg, bool force)
            {
                if (Progress == null) return;
                long now = Stopwatch.GetTimestamp();
                if (!force && (now - LastTick) < Stopwatch.Frequency / 10) return;
                LastTick = now;
                compFrac = Math.Clamp(compFrac, 0, 1);
                double overall = Math.Clamp((DoneWeight + weight * compFrac) / TotalWeight, 0, 1);
                if (overall < LastOverall) overall = LastOverall;
                LastOverall = overall;
                Progress.Report(new SetupProgress
                {
                    ComponentId = id, Stage = stage, ComponentFraction = compFrac, OverallFraction = overall,
                    BytesDone = done, BytesTotal = total, Message = msg,
                });
            }
        }

        private static async Task<SetupResult> RunAsync(List<string> ids, string games, IProgress<SetupProgress> progress, CancellationToken cancel)
        {
            var result = new SetupResult();
            var run = new Run { Root = _root!, Games = games, Progress = progress, Cancel = cancel };
            Directory.CreateDirectory(run.Emulators);
            Archives.TryDeleteDir(Path.Combine(run.Emulators, StagingFolder)); // leftovers of an interrupted run

            try { EnsureGameFolders(games); } catch { }

            var comps = new List<ComponentSpec>();
            foreach (var id in ids.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var c = Data.Find(id);
                if (c == null) result.Failed[id] = "This version of RiftEmulation doesn't know how to install that.";
                else comps.Add(c);
            }

            var weights = comps.ToDictionary(c => c.Id, c => BinariesPresent(c) ? 1.0 : Math.Max(1.0, c.Downloads.Sum(d => (double)d.Size)));
            run.TotalWeight = Math.Max(1, weights.Values.Sum());

            foreach (var c in comps)
                run.Report(c.Id, SetupStage.Waiting, 0, 0, 0, 0, "Waiting to install " + c.Name, true);

            foreach (var c in comps)
            {
                double w = weights[c.Id];
                if (cancel.IsCancellationRequested)
                {
                    result.Failed[c.Id] = "Setup was cancelled before " + c.Name + " was installed.";
                    run.Report(c.Id, SetupStage.Failed, 0, 0, 0, 0, c.Name + " was not installed", true);
                    continue;
                }
                if (BinariesPresent(c))
                {
                    try
                    {
                        WriteEntries(c, run, onlyMissing: true);
                        result.Installed.Add(c.Id);
                        run.DoneWeight += w;
                        run.Report(c.Id, SetupStage.Skipped, 1, 0, 0, 0, c.Name + " is already installed", true);
                    }
                    catch (Exception ex)
                    {
                        result.Failed[c.Id] = Friendly(ex, c);
                        run.DoneWeight += w;
                        run.Report(c.Id, SetupStage.Failed, 0, 0, 0, 0, c.Name + " could not be set up", true);
                    }
                    continue;
                }
                try
                {
                    await InstallOneAsync(c, run, w).ConfigureAwait(false);
                    result.Installed.Add(c.Id);
                    run.DoneWeight += w;
                    run.Report(c.Id, SetupStage.Done, 1, 0, 0, 0, c.Name + " is ready", true);
                }
                catch (Exception ex)
                {
                    bool cancelled = ex is OperationCanceledException && cancel.IsCancellationRequested;
                    result.Failed[c.Id] = cancelled ? "Setup was cancelled before " + c.Name + " finished installing." : Friendly(ex, c);
                    // A verified download is kept so a retry can reuse it; an empty download folder is not.
                    try
                    {
                        string dl = Path.Combine(run.Downloads, c.Id);
                        if (Directory.Exists(dl) && !Directory.EnumerateFileSystemEntries(dl).Any()) Directory.Delete(dl);
                    }
                    catch { }
                    run.DoneWeight += w;
                    run.Report(c.Id, SetupStage.Failed, 0, 0, 0, 0, c.Name + (cancelled ? " was not installed" : " could not be installed"), true);
                }
            }

            Archives.TryDeleteDir(Path.Combine(run.Emulators, StagingFolder));
            try { if (Directory.Exists(run.Downloads) && !Directory.EnumerateFileSystemEntries(run.Downloads).Any()) Directory.Delete(run.Downloads); } catch { }
            return result;
        }

        private static async Task InstallOneAsync(ComponentSpec c, Run run, double weight)
        {
            var ct = run.Cancel;
            string target = Path.Combine(run.Emulators, c.Folder);
            string dlDir = Path.Combine(run.Downloads, c.Id);
            long totalBytes = c.Downloads.Sum(d => d.Size);
            const double DlShare = 0.75, ExShare = 0.22; // the rest is configuring

            CheckDiskSpace(c, run.Root);

            // 1. Microsoft Visual C++ runtime, once per run, only if missing.
            if (c.NeedsVcRuntime && run.VcOk != true)
            {
                if (VcRuntime.IsPresent(Data.VcRuntime.MinMinor)) run.VcOk = true;
                else if (run.VcOk == null)
                {
                    run.Report(c.Id, SetupStage.Downloading, 0, weight, 0, 0, "Installing the Microsoft Visual C++ runtime", true);
                    run.VcOk = await VcRuntime.InstallAsync(Data.VcRuntime.Url, Path.Combine(run.Downloads, "vcruntime"),
                        Data.VcRuntime.MinMinor, ct).ConfigureAwait(false);
                }
                if (run.VcOk != true)
                    throw new SetupException(c.Name + " needs the Microsoft Visual C++ runtime, which wasn't installed. Run setup again and accept the Windows prompt to add it.");
            }

            // 2. Official 7-Zip extractor, when a .7z is involved.
            string? sevenZr = null;
            if (c.Downloads.Any(d => d.Format == "7z"))
                sevenZr = await EnsureSevenZipAsync(c, run, weight).ConfigureAwait(false);

            // 3. Downloads (a verified file left by an earlier attempt is reused).
            var files = new List<(DownloadSpec Spec, string Path)>();
            long before = 0;
            string version = c.Version;
            foreach (var d in c.Downloads)
            {
                string path = Path.Combine(dlDir, d.File);
                long baseBytes = before;
                Action<long, long> onBytes = (done, total) =>
                    run.Report(c.Id, SetupStage.Downloading, DlShare * (baseBytes + done) / Math.Max(1, totalBytes), weight,
                        baseBytes + done, totalBytes, "Downloading " + c.Name, false);
                run.Report(c.Id, SetupStage.Downloading, DlShare * baseBytes / Math.Max(1, totalBytes), weight, baseBytes, totalBytes, "Downloading " + c.Name, true);
                if (!Net.FileMatches(path, d.Size, d.Sha256))
                {
                    try
                    {
                        await Net.DownloadAsync(d.Url, path, d.Size, d.Sha256, onBytes, ct).ConfigureAwait(false);
                    }
                    catch (NotFoundOnServerException) when (!string.IsNullOrEmpty(d.GithubRepo) && !string.IsNullOrEmpty(d.GithubAsset))
                    {
                        // The pinned build was removed: take the newest official release of the same file,
                        // verified against the SHA-256 GitHub publishes for it.
                        var (url, size, sha, tag) = await Net.ResolveGithubAssetAsync(d.GithubRepo!, d.GithubAsset!, ct).ConfigureAwait(false);
                        await Net.DownloadAsync(url, path, size, sha, onBytes, ct).ConfigureAwait(false);
                        version = tag;
                    }
                }
                before += d.Size;
                files.Add((d, path));
            }
            ct.ThrowIfCancellationRequested();

            // 4. Unpack into a staging folder on the same drive, configure there, then move into place.
            string staging = Path.Combine(run.Emulators, StagingFolder, c.Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string payload = Path.Combine(staging, "payload");
            try
            {
                Directory.CreateDirectory(staging);
                for (int i = 0; i < files.Count; i++)
                {
                    var (d, path) = files[i];
                    string x = Path.Combine(staging, "x" + i);
                    int idx = i;
                    Action<double> onFrac = f => run.Report(c.Id, SetupStage.Extracting,
                        DlShare + ExShare * (idx + f) / files.Count, weight, totalBytes, totalBytes, "Unpacking " + c.Name, false);
                    run.Report(c.Id, SetupStage.Extracting, DlShare + ExShare * idx / files.Count, weight, totalBytes, totalBytes, "Unpacking " + c.Name, true);
                    if (d.Format == "7z")
                        await Archives.Extract7zAsync(sevenZr!, path, x, d.Include, onFrac, ct).ConfigureAwait(false);
                    else
                        Archives.ExtractZip(path, x, onFrac, ct);
                    ct.ThrowIfCancellationRequested();
                    Archives.MoveContents(Archives.SingleRoot(x), payload);
                    Archives.TryDeleteDir(x);
                }

                run.Report(c.Id, SetupStage.Configuring, DlShare + ExShare, weight, totalBytes, totalBytes, "Setting up " + c.Name, true);
                foreach (var rel in c.RemoveFiles ?? new List<string>())
                    Net.TryDelete(Path.Combine(payload, rel));
                foreach (var rel in c.CheckFiles)
                    if (!File.Exists(Path.Combine(payload, rel)))
                        throw new SetupException("The " + c.Name + " download didn't contain the expected files, so it wasn't installed.");

                var templateRel = WriteTemplates(c, payload, run);
                ct.ThrowIfCancellationRequested();

                // Commit. From here on cancellation is not honoured, so the component is never half-moved.
                if (!Directory.Exists(target))
                {
                    Directory.Move(payload, target);
                }
                else
                {
                    // A folder is already there (an earlier, incomplete or hand-made install): program files are
                    // replaced, configs that already exist are kept.
                    Archives.Merge(payload, target, templateRel);
                }
            }
            finally
            {
                Archives.TryDeleteDir(staging);
            }

            WriteMarker(c, target, version);
            WriteEntries(c, run, onlyMissing: false);
            Archives.TryDeleteDir(dlDir);
        }

        private static async Task<string> EnsureSevenZipAsync(ComponentSpec c, Run run, double weight)
        {
            var s = Data.SevenZip;
            string exe = Path.Combine(run.Tools, s.File);
            if (Net.FileMatches(exe, s.Size, s.Sha256)) return exe;
            run.Report(c.Id, SetupStage.Downloading, 0, weight, 0, s.Size, "Getting the 7-Zip unpacker", true);
            Directory.CreateDirectory(run.Tools);
            await Net.DownloadAsync(s.Url, exe, s.Size, s.Sha256, null, run.Cancel).ConfigureAwait(false);
            return exe;
        }

        // ------------------------------------------------------------------ files

        private static HashSet<string> WriteTemplates(ComponentSpec c, string folder, Run run)
        {
            var rels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (rel, res) in CatalogData.TemplateFiles(c.Templates))
            {
                var bytes = CatalogData.ReadResource(res);
                if (bytes == null) continue;
                string dest = Path.Combine(folder, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (IsText(rel))
                {
                    string text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
                    text = ApplyTokens(text, rel, run);
                    File.WriteAllText(dest, text, new UTF8Encoding(false));
                }
                else File.WriteAllBytes(dest, bytes);
                rels.Add(rel);
            }
            return rels;
        }

        private static bool IsText(string rel)
        {
            var ext = Path.GetExtension(rel).ToLowerInvariant();
            return ext is ".ini" or ".xml" or ".cfg" or ".txt" or ".json";
        }

        private static string ApplyTokens(string text, string rel, Run run)
        {
            bool xml = rel.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            string games = run.Games.Length > 0 ? Path.GetFullPath(run.Games) : "";
            var sb = new StringBuilder(text.Length);
            foreach (var line in text.Split('\n'))
            {
                string l = line;
                if (l.Contains("{GAMES}"))
                {
                    if (games.Length == 0) continue;                 // no games folder: drop the line
                    l = l.Replace("{GAMES}", xml ? SecurityElement.Escape(games) ?? "" : games);
                }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(l);
            }
            return sb.ToString();
        }

        private static void WriteMarker(ComponentSpec c, string target, string version)
        {
            try
            {
                var json = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["component"] = c.Id, ["version"] = version, ["installedUtc"] = DateTime.UtcNow.ToString("o"),
                }, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(Path.Combine(target, MarkerFile), json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void WriteEntries(ComponentSpec c, Run run, bool onlyMissing)
        {
            foreach (var e in c.Entries)
            {
                string dir = Path.Combine(run.Emulators, e.Folder);
                string file = Path.Combine(dir, "launcher-entry.json");
                if (onlyMissing && File.Exists(file)) continue;
                Directory.CreateDirectory(dir);
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    w.WriteString("id", e.Id);
                    w.WriteString("system", e.System);
                    w.WriteString("emulatorName", e.EmulatorName);
                    w.WriteString("exe", e.Exe);
                    WriteList(w, "args", e.Args.Select(a => a.Replace("%EMULATORS%", run.Emulators)));
                    WriteList(w, "extensions", e.Extensions);
                    if (e.AcceptsZip.HasValue) w.WriteBoolean("acceptsZip", e.AcceptsZip.Value);
                    if (e.FolderNames != null) WriteList(w, "folderNames", e.FolderNames);
                    if (e.FolderExtensions != null) WriteList(w, "folderExtensions", e.FolderExtensions);
                    w.WriteBoolean("ready", true);
                    w.WriteString("notReadyReason", "");
                    w.WriteEndObject();
                }
                string tmp = file + ".tmp";
                File.WriteAllBytes(tmp, ms.ToArray());
                File.Move(tmp, file, true);
            }
        }

        private static void WriteList(Utf8JsonWriter w, string name, IEnumerable<string> items)
        {
            w.WriteStartArray(name);
            foreach (var s in items) w.WriteStringValue(s);
            w.WriteEndArray();
        }

        // ------------------------------------------------------------------ checks

        private static bool BinariesPresent(ComponentSpec c)
        {
            if (_root == null) return false;
            string dir = Path.Combine(_root, "emulators", c.Folder);
            foreach (var f in c.CheckFiles)
                if (!File.Exists(Path.Combine(dir, f))) return false;
            return c.CheckFiles.Count > 0;
        }

        private static bool EntriesPresent(ComponentSpec c)
        {
            if (_root == null) return false;
            foreach (var e in c.Entries)
                if (!File.Exists(Path.Combine(_root, "emulators", e.Folder, "launcher-entry.json"))) return false;
            return true;
        }

        private static void CheckDiskSpace(ComponentSpec c, string root)
        {
            try
            {
                long need = (long)(c.Downloads.Sum(d => d.Size) * 3.5) + 200L * 1024 * 1024;
                var drive = new DriveInfo(Path.GetPathRoot(root)!);
                if (drive.IsReady && drive.AvailableFreeSpace < need)
                    throw new SetupException($"There isn't enough free disk space for {c.Name} (about {need / (1024.0 * 1024 * 1024):0.0} GB is needed).");
            }
            catch (SetupException) { throw; }
            catch { }
        }

        private static string Friendly(Exception ex, ComponentSpec c)
        {
            switch (ex)
            {
                case SetupException se:
                    return se.Message.StartsWith(c.Name, StringComparison.Ordinal) ? se.Message : c.Name + ": " + se.Message;
                case NotFoundOnServerException:
                    return c.Name + "'s download is no longer available from its official site.";
                case HttpRequestException:
                case TimeoutException:
                    return c.Name + " couldn't be downloaded. Check the internet connection and try again.";
                case UnauthorizedAccessException:
                    return c.Name + " couldn't be installed because RiftEmulation can't write to its folder.";
                case IOException io when (io.HResult & 0xFFFF) == 112 || (io.HResult & 0xFFFF) == 39:
                    return "There isn't enough free disk space to install " + c.Name + ".";
                case IOException:
                    return c.Name + " couldn't be installed because a file was in use or couldn't be written. Close other programs and try again.";
                default:
                    return c.Name + " couldn't be installed because something unexpected went wrong.";
            }
        }
    }
}
