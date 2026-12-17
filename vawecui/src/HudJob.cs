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
        const int Width = 420;

        public HudJob(ICoreClientAPI capi, CuiSystem sys) : base(capi)
        {
            this.sys = sys;
            sys.StateChanged += Refresh;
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
            if (st == null || !c.ShowHud) return l;
            if (c.HudJob && st.Running != null)
            {
                l.Add(("job", "VAWE " + sys.JobLine(st.Running)));
                bar = true; percent = st.Running.Percent;
            }
            if (c.HudQueue)
            {
                var held = st.Queue.FirstOrDefault(j => j.Held && j.Mine);
                if (held != null) l.Add(("held", $"Preview #{held.Id} {held.Label} - Ctrl+Shift+Enter builds it, Ctrl+Shift+Backspace drops it"));
                int waiting = st.Queue.Count(j => !j.Held);
                var extra = new List<string>();
                if (waiting > 0) extra.Add($"{waiting} queued");
                if (st.HeldBlocks > 0) extra.Add($"{st.HeldBlocks:N0} sand/liquid blocks to go in last");
                if (st.RelightColumns > 0) extra.Add($"lighting {st.RelightColumns:N0} chunk columns");
                if (st.Paused && st.Running == null) extra.Add("paused");
                if (extra.Count > 0) l.Add(("queue", "Queue: " + string.Join(", ", extra)));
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
            string lay = string.Join(",", lines.Select(x => x.key)) + (bar ? "+bar" : "") + $"@{sys.Cfg.HudOffsetX},{sys.Cfg.HudOffsetY}";
            if (lay != layout || SingleComposer == null) { layout = lay; Compose(lines, bar); }
            foreach (var (key, text) in lines) SingleComposer.GetDynamicText(key)?.SetNewText(text);
            if (bar) SingleComposer.GetStatbar("bar")?.SetValues(percent, 0, 100);
            if (!IsOpened()) TryOpen();
        }

        void Compose(List<(string key, string text)> lines, bool bar)
        {
            var font = CairoFont.WhiteSmallText();
            const int lineH = 20;
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightTop)
                .WithFixedAlignmentOffset(-10 + sys.Cfg.HudOffsetX, 60 + sys.Cfg.HudOffsetY);
            var bg = ElementBounds.Fill.WithFixedPadding(8);
            bg.BothSizing = ElementSizing.FitToChildren;
            var compo = capi.Gui.CreateCompo("vawecui-hud", dialog).AddGameOverlay(bg).BeginChildElements(bg);
            int y = 0;
            foreach (var (key, text) in lines)
            {
                compo.AddDynamicText(text, font, ElementBounds.Fixed(0, y, Width, lineH), key);
                y += lineH;
                if (key == "job" && bar)
                {
                    compo.AddStatbar(ElementBounds.Fixed(0, y + 2, Width, 8), new double[] { 0.35, 0.65, 1.0, 1 }, "bar");
                    y += 14;
                }
            }
            SingleComposer = compo.EndChildElements().Compose();
            var sb = SingleComposer.GetStatbar("bar");
            if (sb != null) sb.ShowValueOnHover = false;
        }
    }
}
