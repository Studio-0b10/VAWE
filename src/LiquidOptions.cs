using System;
using System.Linq;
using Vintagestory.API.Common;

namespace Vawe
{
    /// <summary>Paste options for the liquids in a file: keep all, skip lava, skip water, or skip both
    /// (-nolava, -nowater, -noliquids; default from the PasteLiquids setting).</summary>
    public partial class VaweSystem
    {
        public const int SkipLava = 1, SkipWater = 2;

        int DefaultLiquids()
        {
            switch ((cfg.PasteLiquids ?? "all").Trim().ToLowerInvariant())
            {
                case "nolava": return SkipLava;
                case "nowater": return SkipWater;
                case "none": case "noliquids": return SkipLava | SkipWater;
                default: return 0;
            }
        }

        /// <summary>Takes -nolava, -nowater, -noliquids (and -liquids to keep all, overriding the setting) out of the word list.</summary>
        static bool TakeLiquidFlags(ref string[] t, ref int mode)
        {
            bool any = false;
            var rest = t.ToList();
            foreach (var w in t)
            {
                string f = w.ToLowerInvariant();
                if (f == "-nolava") { mode |= SkipLava; any = true; rest.Remove(w); }
                else if (f == "-nowater") { mode |= SkipWater; any = true; rest.Remove(w); }
                else if (f == "-noliquids" || f == "-noliquid") { mode = SkipLava | SkipWater; any = true; rest.Remove(w); }
                else if (f == "-liquids") { mode = 0; any = true; rest.Remove(w); }
            }
            t = rest.ToArray();
            return any;
        }

        static string LiquidFlag(int mode) => mode == (SkipLava | SkipWater) ? " -noliquids" : mode == SkipLava ? " -nolava" : mode == SkipWater ? " -nowater" : " -liquids";

        static bool IsLiquid(Block b) => b != null && (b.ForFluidsLayer || b.IsLiquid());

        static bool IsLava(Block b) => b.LiquidCode == "lava" || (b.Code?.Path?.StartsWith("lava") ?? false);

        static bool SkipsLiquid(int mode, Block b) => mode != 0 && IsLiquid(b) && (IsLava(b) ? (mode & SkipLava) != 0 : (mode & SkipWater) != 0);

        /// <summary>" Liquids: water N, lava N (skipped: ...)." for the paste and preview messages; empty when the file has none.</summary>
        static string LiquidText(Job job)
        {
            if (job.WaterInFile == 0 && job.LavaInFile == 0) return "";
            string s = $" Liquids in the file: water {job.WaterInFile:N0}, lava {job.LavaInFile:N0}.";
            if (job.Liquids == (SkipLava | SkipWater)) s += " Skipping all liquids.";
            else if (job.Liquids == SkipLava) s += job.LavaInFile > 0 ? " Skipping the lava." : "";
            else if (job.Liquids == SkipWater) s += job.WaterInFile > 0 ? " Skipping the water." : "";
            else if (job.Flow == FlowNow) s += " All go in last, after the building, and stay still; add -nolava, -nowater or -noliquids to leave them out, or -flowlater to let them flow once everything is built and lit.";
            return s;
        }
    }
}
