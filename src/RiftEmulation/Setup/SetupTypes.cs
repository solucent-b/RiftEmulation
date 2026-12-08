using System.Collections.Generic;

namespace RiftEmulation.Setup
{
    /// <summary>One installable emulator, as shown in the setup list.</summary>
    public sealed class SetupComponent
    {
        public string Id = "";            // "cemu", "dolphin", "retroarch", "ppsspp", "azahar", "lichii"
        public string Name = "";          // "Dolphin"
        public string Systems = "";       // "GameCube, Wii"  (plain list for display)
        public string Description = "";   // one short sentence
        public string Homepage = "";
        public string License = "";       // e.g. "GPL-2.0-or-later"
        public long ApproxDownloadBytes;  // for the list before installing
        public bool Recommended = true;   // preselected in the UI
    }

    public enum SetupStage { Waiting, Downloading, Extracting, Configuring, Done, Failed, Skipped }

    public sealed class SetupProgress
    {
        public string ComponentId = "";
        public SetupStage Stage;
        public double ComponentFraction;  // 0..1 for this component
        public double OverallFraction;    // 0..1 across the whole run, monotonic
        public long BytesDone, BytesTotal;
        public string Message = "";       // short, plain language, e.g. "Downloading Dolphin"
    }

    public sealed class SetupResult
    {
        public List<string> Installed = new();
        public Dictionary<string, string> Failed = new();  // id -> one plain-language sentence
    }
}
