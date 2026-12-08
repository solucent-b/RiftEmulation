using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiftEmulation.Setup
{
    /// <summary>A failure with a plain-language sentence meant for the user.</summary>
    internal sealed class SetupException : Exception
    {
        public bool Retryable { get; }
        public SetupException(string message, bool retryable = false) : base(message) { Retryable = retryable; }
    }

    internal sealed class NotFoundOnServerException : Exception
    {
        public NotFoundOnServerException(string url) : base("Not found: " + url) { }
    }

    /// <summary>HTTPS-only downloads with timeouts, retries, size and SHA-256 checks.</summary>
    internal static class Net
    {
        private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
        private const int Attempts = 3;

        private static HttpClient? _http;
        private static string _ua = "RiftEmulation-Setup/1.0";

        public static void Configure(string userAgent)
        {
            if (!string.IsNullOrWhiteSpace(userAgent)) _ua = userAgent;
        }

        private static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                var handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(30),
                    AllowAutoRedirect = true,          // .NET never follows an https -> http redirect
                    MaxAutomaticRedirections = 10,
                    AutomaticDecompression = DecompressionMethods.None,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                    UseProxy = true,
                };
                var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
                c.DefaultRequestHeaders.UserAgent.ParseAdd(_ua);
                return _http = c;
            }
        }

        private static void RequireHttps(Uri? uri)
        {
            if (uri == null || uri.Scheme != Uri.UriSchemeHttps)
                throw new SetupException("A download tried to use an insecure connection, so it was stopped.");
        }

        /// <summary>
        /// Downloads url to dest (via dest + ".part"). expectedSize / expectedSha256 are checked when given.
        /// onProgress(bytesDone, bytesTotal) is called as data arrives.
        /// </summary>
        public static async Task DownloadAsync(string url, string dest, long expectedSize, string? expectedSha256,
            Action<long, long>? onProgress, CancellationToken ct)
        {
            RequireHttps(new Uri(url));
            string part = dest + ".part";
            Exception? last = null;
            for (int attempt = 1; attempt <= Attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await DownloadOnceAsync(url, part, expectedSize, expectedSha256, onProgress, ct).ConfigureAwait(false);
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(part, dest);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { TryDelete(part); throw; }
                catch (NotFoundOnServerException) { TryDelete(part); throw; }
                catch (SetupException ex) when (!ex.Retryable) { TryDelete(part); throw; }
                catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is TimeoutException
                                           || ex is SetupException || ex is OperationCanceledException)
                {
                    TryDelete(part);
                    last = ex;
                    if (attempt == Attempts) break;
                    await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
                }
            }
            if (last is SetupException se) throw se;
            throw new SetupException("The download didn't finish. Check the internet connection and try again.", true);
        }

        private static async Task DownloadOnceAsync(string url, string part, long expectedSize, string? expectedSha256,
            Action<long, long>? onProgress, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            headerCts.CancelAfter(HeaderTimeout);
            HttpResponseMessage resp;
            try { resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, headerCts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("No answer from the server."); }

            using (resp)
            {
                RequireHttps(resp.RequestMessage?.RequestUri);
                if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone)
                    throw new NotFoundOnServerException(url);
                resp.EnsureSuccessStatusCode();

                long? len = resp.Content.Headers.ContentLength;
                if (expectedSize > 0 && len.HasValue && len.Value != expectedSize)
                    throw new SetupException("The file on the server isn't the one this version of RiftEmulation expects, so it wasn't installed.");
                long total = expectedSize > 0 ? expectedSize : (len ?? 0);

                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                Directory.CreateDirectory(Path.GetDirectoryName(part)!);
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                var buf = new byte[1 << 17];
                long done = 0;
                onProgress?.Invoke(0, total);
                while (true)
                {
                    int n;
                    using (var stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        stall.CancelAfter(StallTimeout);
                        try { n = await src.ReadAsync(buf.AsMemory(0, buf.Length), stall.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("The download stalled."); }
                    }
                    if (n == 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    sha.AppendData(buf, 0, n);
                    done += n;
                    if (expectedSize > 0 && done > expectedSize)
                        throw new SetupException("The download was bigger than expected, so it wasn't installed.");
                    onProgress?.Invoke(done, total);
                }
                if (expectedSize > 0 && done != expectedSize)
                    throw new SetupException("The download was cut short.", true);
                if (!string.IsNullOrEmpty(expectedSha256))
                {
                    string got = Convert.ToHexString(sha.GetHashAndReset());
                    if (!string.Equals(got, expectedSha256, StringComparison.OrdinalIgnoreCase))
                        throw new SetupException("The download didn't match the expected file, so it wasn't installed.", true);
                }
            }
        }

        public static string FileSha256(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            return Convert.ToHexString(SHA256.HashData(fs));
        }

        public static bool FileMatches(string path, long size, string? sha256)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return false;
                if (size > 0 && fi.Length != size) return false;
                if (!string.IsNullOrEmpty(sha256) && !string.Equals(FileSha256(path), sha256, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Finds the newest published (non-draft, non-prerelease) GitHub release of repo that has an
        /// asset named assetName. Returns url, size and the SHA-256 GitHub publishes for it (may be empty).
        /// </summary>
        public static async Task<(string Url, long Size, string Sha256, string Tag)> ResolveGithubAssetAsync(
            string repo, string assetName, CancellationToken ct)
        {
            string api = $"https://api.github.com/repos/{repo}/releases?per_page=30";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(HeaderTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, api);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            RequireHttps(resp.RequestMessage?.RequestUri);
            resp.EnsureSuccessStatusCode();
            var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(bytes);
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True) continue;
                if (rel.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True) continue;
                if (!rel.TryGetProperty("assets", out var assets)) continue;
                foreach (var a in assets.EnumerateArray())
                {
                    if (a.GetProperty("name").GetString() != assetName) continue;
                    string url = a.GetProperty("browser_download_url").GetString() ?? "";
                    long size = a.GetProperty("size").GetInt64();
                    string sha = "";
                    if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
                    {
                        var s = dg.GetString() ?? "";
                        if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = s.Substring(7);
                    }
                    string tag = rel.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
                    RequireHttps(new Uri(url));
                    return (url, size, sha, tag);
                }
            }
            throw new NotFoundOnServerException(api);
        }

        public static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
