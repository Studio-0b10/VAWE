using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>The on-screen HUD (top right): job bar, queue, selection and speed. It never takes the mouse.</summary>
    public class HudJob : HudElement
    {
        readonly CuiSystem sys;
        string layout = "";          // which lines exist; recompose only when this changes
        int width = 420;             // as wide as the longest line, in steps, so it doesn't twitch with every number

        public HudJob(ICoreClientAPI capi, CuiSystem sys) : base(capi)
        {
            this.sys = sys;
            sys.StateChanged += Refresh;
            sys.PlanChanged += Refresh;
            capi.Event.RegisterGameTickListener(_ =>
            {
                if (!sys.Active) return;
                bool wand = HoldingWand();
                if (sys.State.Running != null || wand != lastWand) { lastWand = wand; Refresh(); }
            }, 500);
        }

        bool lastWand;

        /// <summary>The game's WorldEdit magic wand (any item of class ItemMagicWand) is in the active hotbar slot.</summary>
        bool HoldingWand()
        {
            try { return capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Item?.Class == "ItemMagicWand"; }
            catch { return false; }
        }

        public override string ToggleKeyCombinationCode => null;
        public override bool Focusable => false;
        public override double DrawOrder => 0.2;

        List<(string key, string text)> Lines(out bool bar, out float percent)
        {
            var c = sys.Cfg; var st = sys.State;
            var l = new List<(string, string)>();
            bar = false; percent = 0;
            if (st == null) return l;
            // with the menu folded away these keys are the way on, so they show even with the panel turned off
            if (sys.Preview is { } preview && (c.HudQueue && c.ShowHud || preview.Up))
            {
                l.AddRange(preview.Lines());
                var held = st.Queue.FirstOrDefault(j => j.Held && j.Mine);
                if (held != null && held.ClipTop > 0) l.Add(("heldclip", $"  Red box: clips the world ceiling by {held.ClipTop} layers (the top gets cut off). Paste lower to keep it."));
            }
            if (!c.ShowHud) return l;
            var run = st.Running;
            bool lightingRuns = run != null && run.Kind == "Relight";
            if (c.HudJob && run != null)
            {
                if (lightingRuns)
                {
                    // Lighting is its own stage, with its own (amber) bar
                    string left = run.SecondsLeft >= 0 ? $" - about {CuiSystem.Duration(run.SecondsLeft)} left" : "";
                    string state = run.Paused ? " - paused" : run.WaitingForChunks ? " - waiting for chunks" : "";
                    l.Add(("light", $"VAWE lighting #{run.Id}: {run.Percent:0}% - tile {Math.Min(run.PieceIndex + 1, run.Pieces)} of {run.Pieces}{left}{state}"));
                    if (run.LightWait != null) l.Add(("lightwait", "  " + char.ToUpper(run.LightWait[0]) + run.LightWait.Substring(1)));
                }
                else
                {
                    l.Add(("job", "VAWE " + sys.JobLine(run)));
                    if (run.ClipTop > 0) l.Add(("jobclip", $"  Clips the world ceiling: the top {run.ClipTop} layers are cut off"));
                }
                bar = true; percent = run.Percent;
            }
            if (c.HudLightingWarning && st.Lighting)
                l.Add(("lightwarn", lightingRuns
                    ? "Lighting in progress: more VAWE commands now are not recommended"
                    : $"Lighting waits for the building ({st.RelightColumns:N0} columns): let it finish before more commands"));
            if (c.HudQueue)
            {
                int waiting = st.Queue.Count(j => !j.Held);
                var extra = new List<string>();
                if (waiting > 0) extra.Add($"{waiting} queued");
                if (st.HeldBlocks > 0) extra.Add($"{st.HeldBlocks:N0} sand/liquid blocks to go in last");
                if (st.RelightColumns > 0 && !lightingRuns) extra.Add($"lighting {st.RelightColumns:N0} chunk columns");
                if (st.Paused && st.Running == null) extra.Add("paused");
                if (extra.Count > 0) l.Add(("queue", "Queue: " + string.Join(", ", extra)));
            }
            var gp = sys.Plan;
            if (c.HudPlan && gp != null && gp.Total > 0)
            {
                int pct = (int)Math.Floor(100.0 * gp.Placed / gp.Total);
                string lay = gp.Layer >= 0 ? $" - layer {gp.Layer + 1}/{gp.SizeY}: {gp.LayerLeft:N0} to go" : " - all layers";
                string bad = gp.Wrong > 0 ? $" - {gp.Wrong:N0} wrong" : "";
                l.Add(("plan", $"Ghost {gp.Label}: {pct}% placed{lay}{bad} (Ctrl+Shift+G)"));
                if (gp.HasNext) l.Add(("plannext", $"  Next: {gp.NextName} at {sys.Show(gp.NextX, gp.NextY, gp.NextZ)} (yellow)"));
            }
            if (c.HudSelection && st.Selection != null)
            {
                var s = st.Selection;
                l.Add(("sel", $"Selection {s.Width} x {s.Height} x {s.Length} = {s.Volume:N0} blocks, {sys.Show(s.X1, s.Y1, s.Z1)} to {sys.Show(s.X2, s.Y2, s.Z2)}"));
            }
            if (c.HudWandHint && st.Selection == null && HoldingWand())
                l.Add(("wand", "No selection yet: type .we (or press your WorldEdit key), pick Select, then left and right click two corners"));
            if (c.HudSpeed && (st.Running != null || st.Queue.Count > 0 || st.Selection != null))
            {
                string load = st.LoadFactor < 0.99f ? $", server busy: {(int)(st.LoadFactor * 100)}%" : "";
                l.Add(("speed", $"Speed {st.SpeedMs} ms/tick ({CuiSystem.SpeedName(st.SpeedMs)}, max {st.MaxSpeedMs}){load}" + (st.PreviewMode ? " - preview on" : "")));
            }
            return l;
        }

        public void Refresh()
        {
            var lines = Lines(out bool bar, out float percent);
            if (lines.Count == 0) { if (IsOpened()) TryClose(); layout = ""; return; }
            string lay = string.Join(",", lines.Select(x => x.key)) + (bar ? "+bar" : "") + $"@{Wide(lines)},{sys.Cfg.HudPosition}{sys.Cfg.HudOffsetX},{sys.Cfg.HudOffsetY}";
            if (lay != layout || SingleComposer == null) { layout = lay; width = Wide(lines); Compose(lines, bar); }
            foreach (var (key, text) in lines) SingleComposer.GetDynamicText(key)?.SetNewText(text);
            if (bar) SingleComposer.GetStatbar("bar")?.SetValues(percent, 0, 100);
            if (bar) SingleComposer.GetStatbar("lightbar")?.SetValues(percent, 0, 100);
            if (!IsOpened()) TryOpen();
        }

        static int Wide(List<(string key, string text)> lines)
        {
            var font = CairoFont.WhiteSmallText();
            double w = lines.Max(l => font.GetTextExtents(l.text).XAdvance) / Vintagestory.API.Config.RuntimeEnv.GUIScale;
            return Math.Clamp((int)Math.Ceiling((w + 6) / 40) * 40, 280, 640);
        }

        void Compose(List<(string key, string text)> lines, bool bar)
        {
            var font = CairoFont.WhiteSmallText();
            const int lineH = 20;
            // corner: top-left by default, so it does not cover the minimap (top right)
            string corner = (sys.Cfg.HudPosition ?? "topleft").Trim().ToLowerInvariant();
            var area = corner == "topright" ? EnumDialogArea.RightTop : corner == "bottomleft" ? EnumDialogArea.LeftBottom : corner == "bottomright" ? EnumDialogArea.RightBottom : EnumDialogArea.LeftTop;
            double ox = corner.EndsWith("right") ? -10 : 10, oy = corner == "topright" ? 60 : corner.StartsWith("bottom") ? -90 : 10;
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(area)
                .WithFixedAlignmentOffset(ox + sys.Cfg.HudOffsetX, oy + sys.Cfg.HudOffsetY);
            var bg = ElementBounds.Fill.WithFixedPadding(8);
            bg.BothSizing = ElementSizing.FitToChildren;
            var compo = capi.Gui.CreateCompo("vawecui-hud", dialog).AddGameOverlay(bg).BeginChildElements(bg);
            int y = 0;
            foreach (var (key, text) in lines)
            {
                compo.AddDynamicText(text, font, ElementBounds.Fixed(0, y, width, lineH), key);
                y += lineH;
                if (key == "job" && bar)
                {
                    compo.AddStatbar(ElementBounds.Fixed(0, y + 2, width, 8), new double[] { 0.35, 0.65, 1.0, 1 }, "bar");
                    y += 14;
                }
                if (key == "light" && bar)
                {
                    compo.AddStatbar(ElementBounds.Fixed(0, y + 2, width, 8), new double[] { 1.0, 0.75, 0.25, 1 }, "lightbar");
                    y += 14;
                }
            }
            SingleComposer = compo.EndChildElements().Compose();
            foreach (var k in new[] { "bar", "lightbar" })
            {
                var sb = SingleComposer.GetStatbar(k);
                if (sb != null) sb.ShowValueOnHover = false;
            }
        }
    }
}
