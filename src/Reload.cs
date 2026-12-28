using System;
using Vintagestory.API.Common;

namespace Vawe
{
    public partial class VaweSystem
    {
        /// <summary>/vawe reload: read the config file again. Settings are read where they are used, so they apply from the next tick.</summary>
        TextCommandResult OnReload()
        {
            VaweConfig fresh;
            try { fresh = sapi.LoadModConfig<VaweConfig>(ConfigFile); }
            catch (Exception e) { return TextCommandResult.Error("VAWE: ModConfig/vawe.json has an error, nothing changed: " + e.Message); }
            if (fresh == null) return TextCommandResult.Error("VAWE: ModConfig/vawe.json is missing, nothing changed.");
            cfg = fresh;
            Look.Use(cfg.LookAttributes);
            Mirrors.KeepUpright = cfg.KeepUpright;
            PruneUndo();
            return TextCommandResult.Success($"VAWE: settings read again. Speed {SpeedName(cfg.MillisecondsPerTick)} ({cfg.MillisecondsPerTick} ms/tick), {cfg.UndoJobsKept} undo steps kept.");
        }
    }
}
