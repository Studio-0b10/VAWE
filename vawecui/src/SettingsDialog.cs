using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>VAWE CUI settings (Ctrl+Shift+O, or Settings in the panel): every feature on or off. Saved to ModConfig/vawecui.json.</summary>
    internal class SettingsDialog : LookSettings
    {
        public SettingsDialog(ICoreClientAPI capi, CuiSystem sys) : base(capi, "VAWE settings", () => Pages(sys), () => { sys.SaveConfig(); sys.RaiseChanged(); }) { }

        static List<LookPage> Pages(CuiSystem sys)
        {
            var cfg = sys.Cfg;
            var grids = new[] { "1", "4", "16" }.Append(cfg.GridSpacing.ToString()).Distinct().ToArray();
            var looks = WandLook.Looks.Append(cfg.WandLook).Distinct().ToArray();
            return new List<LookPage> { new LookPage { Name = "VAWE", Lines = new List<LookSetting>
            {
                LookSetting.Head("On screen while you build"),
                LookSetting.Switch("Show the panel (Ctrl+Shift+H)", () => cfg.ShowHud, v => cfg.ShowHud = v),
                LookSetting.Switch("Running job: bar, speed, time left", () => cfg.HudJob, v => cfg.HudJob = v),
                LookSetting.Switch("Queue and preview", () => cfg.HudQueue, v => cfg.HudQueue = v),
                LookSetting.Switch("Selection: size and corners", () => cfg.HudSelection, v => cfg.HudSelection = v),
                LookSetting.Switch("Speed and server load", () => cfg.HudSpeed, v => cfg.HudSpeed = v),
                LookSetting.Switch("How to select, while you hold the wand", () => cfg.HudWandHint, v => cfg.HudWandHint = v),
                LookSetting.Switch("Warning while lighting is worked out", () => cfg.HudLightingWarning, v => cfg.HudLightingWarning = v),
                LookSetting.Switch("Progress of a ghost you build by hand", () => cfg.HudPlan, v => cfg.HudPlan = v),
                LookSetting.Switch("Menu folds away when a preview shows", () => cfg.FoldForPreview, v => cfg.FoldForPreview = v),
                LookSetting.Head("Creative"),
                LookSetting.Switch("My Creative Mode: flight and reach", () => cfg.MyCreativeMode, v => cfg.MyCreativeMode = v),
                LookSetting.Switch("My Creative Mode: stop at once when you let go of a key", () => cfg.StopAtOnce, v => cfg.StopAtOnce = v),
                LookSetting.Head("Other"),
                LookSetting.Switch("Commands only: no wizard or manual", () => cfg.ClassicMode, v => cfg.ClassicMode = v),
                LookSetting.Switch("Show each block's number in creative", () => cfg.BlockNumbers, v => cfg.BlockNumbers = v),
                LookSetting.List("Wand looks like", looks, looks.Select(Big).ToArray(), () => cfg.WandLook, v => { cfg.WandLook = v; sys.Wand?.Refresh(); }),
                LookSetting.Head("Lines in the world"),
                LookSetting.Switch("Edges of the selection", () => cfg.SelectionBox, v => cfg.SelectionBox = v),
                LookSetting.Switch("Grid on the selection", () => cfg.SelectionGrid, v => cfg.SelectionGrid = v),
                LookSetting.List("Grid line every", grids, grids.Select(g => g == "1" ? "1 block" : g + " blocks").ToArray(), () => cfg.GridSpacing.ToString(), v => cfg.GridSpacing = int.Parse(v)),
                LookSetting.Switch("Chunk borders on the selection", () => cfg.ChunkBorders, v => cfg.ChunkBorders = v),
                LookSetting.Switch("Box around the running job", () => cfg.JobBox, v => cfg.JobBox = v),
                LookSetting.Switch("Trail of the printer", () => cfg.PrinterTrail, v => cfg.PrinterTrail = v),
                LookSetting.Switch("Colored blocks instead of lines", () => cfg.BoxesInsteadOfLines, v => cfg.BoxesInsteadOfLines = v),
                LookSetting.Head("Previews and ghosts"),
                LookSetting.Switch("True outline of a shape first", () => cfg.ShapeOutlines, v => cfg.ShapeOutlines = v),
                LookSetting.Switch("See-through ghost of a held paste", () => cfg.PasteGhost, v => cfg.PasteGhost = v),
                LookSetting.Switch("Ghosts show the real blocks", () => !string.Equals(cfg.GhostStyle, "tint", StringComparison.OrdinalIgnoreCase), v => cfg.GhostStyle = v ? "blocks" : "tint"),
                LookSetting.Switch("By hand: show the whole build faintly", () => cfg.PlanShowWhole, v => cfg.PlanShowWhole = v),
                LookSetting.Slide("How solid a ghost looks", 30, 200, "", () => cfg.GhostAlpha, v => cfg.GhostAlpha = v),
            } } };
        }

        static string Big(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1);
    }
}
