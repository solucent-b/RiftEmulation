using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace RiftEmulation.Setup
{
    // The catalog (assets/catalog.json) and the config templates (assets/templates/<group>/...) are
    // embedded resources named "RiftEmulation.Setup.assets/<path>" (see READY.txt for the csproj line).
    internal sealed class CatalogData
    {
        public string UserAgent { get; set; } = "RiftEmulation-Setup/1.0";
        public FileSpec SevenZip { get; set; } = new();
        public VcRuntimeSpec VcRuntime { get; set; } = new();
        public List<ComponentSpec> Components { get; set; } = new();

        internal const string ResourcePrefix = "RiftEmulation.Setup.assets/";

        public static CatalogData Load()
        {
            var bytes = ReadResource("catalog.json")
                ?? throw new InvalidOperationException("The setup catalog is missing from this build (assets/catalog.json is not embedded).");
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            var c = JsonSerializer.Deserialize<CatalogData>(bytes, opts) ?? throw new InvalidOperationException("The setup catalog is empty.");
            return c;
        }

        public IReadOnlyList<SetupComponent> ToPublic() => Components.Select(c => new SetupComponent
        {
            Id = c.Id, Name = c.Name, Systems = c.Systems, Description = c.Description, Homepage = c.Homepage,
            License = c.License, Recommended = c.Recommended, ApproxDownloadBytes = c.Downloads.Sum(d => d.Size),
        }).ToList().AsReadOnly();

        public ComponentSpec? Find(string id) =>
            Components.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

        // ---- embedded resources ----
        private static Dictionary<string, string>? _names; // normalised path -> manifest name

        private static Dictionary<string, string> Names()
        {
            if (_names != null) return _names;
            var asm = typeof(CatalogData).Assembly;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in asm.GetManifestResourceNames())
            {
                var norm = n.Replace('\\', '/');
                if (norm.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase))
                    d[norm.Substring(ResourcePrefix.Length)] = n;
            }
            return _names = d;
        }

        public static byte[]? ReadResource(string relPath)
        {
            if (!Names().TryGetValue(relPath.Replace('\\', '/'), out var name)) return null;
            using var s = typeof(CatalogData).Assembly.GetManifestResourceStream(name);
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>Template files of a group, as (path relative to the component folder, resource path).</summary>
        public static List<(string Rel, string Res)> TemplateFiles(string group)
        {
            var list = new List<(string, string)>();
            if (string.IsNullOrEmpty(group)) return list;
            string prefix = "templates/" + group + "/";
            foreach (var key in Names().Keys)
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    list.Add((key.Substring(prefix.Length).Replace('/', Path.DirectorySeparatorChar), key));
            return list;
        }
    }

    internal sealed class FileSpec
    {
        public string File { get; set; } = "";
        public string Url { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }

    internal sealed class VcRuntimeSpec
    {
        public string Url { get; set; } = "";
        public int MinMinor { get; set; } = 40;
    }

    internal sealed class DownloadSpec
    {
        public string File { get; set; } = "";
        public string Format { get; set; } = "zip";     // "zip" or "7z"
        public string Url { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
        public List<string>? Include { get; set; }       // only these archive paths (7z only)
        public string? GithubRepo { get; set; }          // fallback when the pinned release is gone
        public string? GithubAsset { get; set; }
    }

    internal sealed class EntrySpec
    {
        public string Folder { get; set; } = "";
        public string Id { get; set; } = "";
        public string System { get; set; } = "";
        public string EmulatorName { get; set; } = "";
        public string Exe { get; set; } = "";
        public List<string> Args { get; set; } = new();
        public List<string> Extensions { get; set; } = new();
        public bool? AcceptsZip { get; set; }
        public List<string>? FolderNames { get; set; }
        public List<string>? FolderExtensions { get; set; }
    }

    internal sealed class ComponentSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Systems { get; set; } = "";
        public string Description { get; set; } = "";
        public string Homepage { get; set; } = "";
        public string License { get; set; } = "";
        public bool Recommended { get; set; } = true;
        public string Folder { get; set; } = "";
        public bool NeedsVcRuntime { get; set; }
        public List<string> CheckFiles { get; set; } = new();
        public List<DownloadSpec> Downloads { get; set; } = new();
        public List<string>? RemoveFiles { get; set; }
        public string Templates { get; set; } = "";
        public List<EntrySpec> Entries { get; set; } = new();
    }
}
