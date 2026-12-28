using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace Vawe
{
    /// <summary>One line in the chat for builds that may come out odd, and what to do then.</summary>
    public partial class VaweSystem
    {
        const string MinecraftAnomalies = "Minecraft build: expect anomalies. Please report anomalies, with a screenshot and the crash report if there is one.";
        const string ModdedAnomalies = "Modded build: expect anomalies. Please report anomalies so we can test and fix.";

        readonly HashSet<string> anomaliesTold = new HashSet<string>(); // "player|what", until the player leaves

        /// <summary>A Minecraft build: every time (a batch: once). A build with blocks from other mods: once per player and session.</summary>
        void ExpectAnomalies(string uid, bool minecraft, IEnumerable<AssetLocation> codes, string onceFor = null)
        {
            if (uid == null) return;
            if (minecraft) { if (onceFor == null || anomaliesTold.Add(uid + "|" + onceFor)) Tell(new Job { OwnerUid = uid }, MinecraftAnomalies); }
            else if (codes != null && codes.Any(c => c != null && c.Domain != "game") && anomaliesTold.Add(uid + "|modded")) Tell(new Job { OwnerUid = uid }, ModdedAnomalies);
        }

        void ForgetAnomalies(string uid) => anomaliesTold.RemoveWhere(k => k.StartsWith(uid + "|"));
    }
}
