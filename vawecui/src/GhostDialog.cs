using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Vawe.Cui
{
    /// <summary>
    /// The ghost panel (Ctrl+Shift+G): build a VAWE file by hand. Progress, the layer you are on (slider and
    /// Ctrl+Shift+Up/Down), the next block to place, and the materials: still to place, in your bags, still to get.
    /// Like every VAWE CUI button, these just type /vawe ghost commands.
    /// </summary>
    public class GhostDialog : GuiDialog
    {
        readonly CuiSystem sys;
        string layout = "";
        string pickName = "";
        bool foldForGhost;
        double lastSlideMs = -1e9;
        int pendingLayer;
        long slideCallback;
        const int W = 480, RowH = 26, MatRows = 12;

        public GhostDialog(ICoreClientAPI capi, CuiSystem sys) : base(capi)
        {
            this.sys = sys;
            sys.PlanChanged += () => { if (foldForGhost && sys.Plan != null) { foldForGhost = false; if (sys.Cfg.FoldForPreview) { TryClose(); return; } } if (IsOpened()) Refresh(); };
            sys.StateChanged += () => { if (IsOpened()) Refresh(); };
            capi.Event.RegisterGameTickListener(_ => { if (IsOpened()) Refresh(); }, 1000); // what is in your bags changes
        }

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;
        public override void OnGuiOpened() { layout = ""; Refresh(); }

        string Layout()
        {
            var p = sys.Plan;
            if (sys.State == null) return "none";
            if (p == null) return "noplan";
            return $"plan|{p.Label}|{p.SizeY}|{p.Error != null}|{Math.Min(MatRows, p.Materials.Count)}|{p.HasNext}|{sys.Cfg.PlanShowWhole}|{sys.Cfg.GhostStyle}";
        }

        void Refresh()
        {
            string lay = Layout();
            if (lay != layout || SingleComposer == null) { layout = lay; Compose(); }
            var p = sys.Plan;
            if (p == null || SingleComposer == null) return;
            int pct = p.Total > 0 ? (int)Math.Floor(100.0 * p.Placed / p.Total) : 0;
            SingleComposer.GetDynamicText("progress")?.SetNewText($"{p.Placed:N0} of {p.Total:N0} blocks placed ({pct}%)");
            SingleComposer.GetStatbar("bar")?.SetValues(pct, 0, 100);
            var extra = new List<string>();
            if (p.Wrong > 0) extra.Add($"{p.Wrong:N0} wrong block(s) in the way (red)");
            if (p.Turned > 0) extra.Add($"{p.Turned:N0} placed another way round or joined differently (orange)");
            if (p.Unknown > 0) extra.Add($"{p.Unknown:N0} not checked yet (too far away)");
            SingleComposer.GetDynamicText("extra")?.SetNewText(extra.Count > 0 ? string.Join(", ", extra) : p.Placed >= p.Total && p.Total > 0 ? "All built!" : "Nothing in the way.");
            SingleComposer.GetDynamicText("layer")?.SetNewText(LayerText(p));
            SingleComposer.GetDynamicText("next")?.SetNewText(p.HasNext ? $"Next: {p.NextName} at {sys.Show(p.NextX, p.NextY, p.NextZ)} ({Dist(p)} away, yellow box)" : p.Layer >= 0 ? "Next: nothing left on this layer." : "");
            if (capi.World.ElapsedMilliseconds - lastSlideMs > 2000)
                SingleComposer.GetSlider("layerslider")?.SetValues(Math.Max(1, p.Layer + 1), 1, Math.Max(1, p.SizeY), 1, "");
            var have = Bags();
            for (int i = 0; i < MatRows; i++)
            {
                string t = "";
                if (i < p.Materials.Count)
                {
                    var m = p.Materials[i];
                    int h = have.TryGetValue(m.Code ?? "", out int hv) ? hv : m.Have;
                    int get = Math.Max(0, m.Missing - h);
                    t = $"{Short(m.Name, 30)}: {m.Missing:N0} to place, {h:N0} in bags" + (get > 0 ? $", get {get:N0}" : " (enough)");
                }
                SingleComposer.GetDynamicText("mat" + i)?.SetNewText(t);
            }
            var r = SingleComposer.GetDynamicText("budget");
            if (r != null)
            {
                var g = sys.Ghosts;
                r.SetNewText(g.OverBudget ? "Ghost memory is full: the part near you shows, walk on for more (GhostMemoryMB in settings)." : g.SectionsWaiting > 0 ? $"Drawing the ghost: {g.SectionsWaiting} parts to go" : "");
            }
        }

        static string LayerText(CuiPlan p)
        {
            if (p.Layer < 0) return $"Showing all {p.SizeY} layers. Pick one to build it layer by layer.";
            return $"Layer {p.Layer + 1} of {p.SizeY} (y {p.OriginY + p.Layer}): {p.LayerTotal - p.LayerLeft:N0} of {p.LayerTotal:N0} done" + (p.LayerAuto ? " - picked for you (lowest with work left)" : "");
        }

        string Dist(CuiPlan p)
        {
            var me = capi.World.Player?.Entity?.Pos;
            if (me == null) return "?";
            double dx = p.NextX + 0.5 - me.X, dy = p.NextY - me.Y, dz = p.NextZ + 0.5 - me.Z;
            return $"{Math.Sqrt(dx * dx + dy * dy + dz * dz):0} m";
        }

        static string Short(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n - 1) + "…";

        Dictionary<string, int> Bags()
        {
            var d = new Dictionary<string, int>();
            try
            {
                var im = capi.World.Player.InventoryManager;
                foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                {
                    var inv = im.GetOwnInventory(name);
                    if (inv == null) continue;
                    foreach (var slot in inv)
                    {
                        var st = slot?.Itemstack;
                        if (st?.Collectible?.Code == null) continue;
                        string k = st.Collectible.Code.ToString();
                        d[k] = (d.TryGetValue(k, out int n) ? n : 0) + st.StackSize;
                    }
                }
            }
            catch { }
            return d;
        }

        void Compose()
        {
            var p = sys.Plan;
            var font = CairoFont.WhiteSmallText();
            var dim = CairoFont.WhiteDetailText();
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var c = capi.Gui.CreateCompo("vawecui-ghost", dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar("VAWE ghost: build by hand", () => TryClose())
                .BeginChildElements(bg);
            double y = GuiStyle.TitleBarHeight;
            ElementBounds Row(double x, double w, double h = RowH - 4) => ElementBounds.Fixed(x, y, w, h);

            if (sys.State == null || (sys.State.Features & CuiProtocol.FeatureGhostPlan) == 0)
            {
                c.AddStaticText("Ghosts need VAWE 1.9 or newer on the server.", font, Row(0, W, 40));
                SingleComposer = c.EndChildElements().Compose();
                return;
            }
            if (p == null)
            {
                c.AddStaticText("No ghost yet. A ghost lays a build out where it goes, block by block, without placing anything, so you can build it by hand.", font, Row(0, W, 44)); y += 48;
                c.AddStaticText("Build name (from the server's WorldEdit folder; /vawe list shows them):", dim, Row(0, W)); y += RowH - 4;
                c.AddTextInput(Row(0, 300, 26), v => pickName = v.Trim(), font, "name");
                c.AddSmallButton("Place it here", () => { if (pickName.Length > 0) { foldForGhost = true; sys.Command("ghost " + pickName); } return true; }, Row(310, 140, 26)).AsMain();
                y += RowH + 6;
                c.AddStaticText("It goes with its low north-west corner at your WorldEdit start mark, or where you stand. Or type /vawe ghost <name> x y z [rotation].", dim, Row(0, W, 40)); y += 44;
                SingleComposer = c.EndChildElements().Compose();
                SingleComposer.GetTextInput("name")?.SetValue(pickName);
                return;
            }

            c.AddStaticText($"{p.Label} ({p.SizeX} x {p.SizeY} x {p.SizeZ}) at {sys.Show(p.OriginX, p.OriginY, p.OriginZ)}", font, Row(0, W)); y += RowH;
            if (p.Error != null) { c.AddStaticText("Could not read it: " + p.Error, font, Row(0, W, 40)); y += 44; }
            c.AddDynamicText("", font, Row(0, W), "progress"); y += RowH - 4;
            c.AddStatbar(Row(0, W, 8), new double[] { 0.45, 0.75, 1.0, 1 }, "bar"); y += 14;
            c.AddDynamicText("", dim, Row(0, W), "extra"); y += RowH;

            // layers
            c.AddDynamicText("", font, Row(0, W, 40), "layer"); y += 42;
            c.AddSlider(OnSlide, Row(0, W, 20), "layerslider"); y += RowH;
            c.AddSmallButton("Down", () => { sys.Command("ghost prev"); return true; }, Row(0, 70));
            c.AddSmallButton("Up", () => { sys.Command("ghost next"); return true; }, Row(80, 70));
            c.AddSmallButton("Auto", () => { sys.Command("ghost layer auto"); return true; }, Row(160, 70));
            c.AddSmallButton("All layers", () => { sys.Command("ghost layer all"); return true; }, Row(240, 100));
            c.AddSmallButton(sys.Cfg.PlanShowWhole ? "Whole build: on" : "Whole build: off", () => { sys.Cfg.PlanShowWhole = !sys.Cfg.PlanShowWhole; sys.SaveConfig(); sys.RaiseChanged(); return true; }, Row(350, 130));
            y += RowH + 2;
            c.AddStaticText("Ctrl+Shift+Up / Down change layer too.", dim, Row(0, W)); y += RowH - 6;
            c.AddDynamicText("", font, Row(0, W, 40), "next"); y += 42;

            // materials
            c.AddStaticText(p.Materials.Count == 0 ? "Materials: nothing missing in the part that could be checked." : "Materials still to place (bags = hotbar and backpack):", font, Row(0, W)); y += RowH - 2;
            for (int i = 0; i < Math.Min(MatRows, p.Materials.Count); i++) { c.AddDynamicText("", dim, Row(0, W), "mat" + i); y += RowH - 8; }
            y += 8;
            c.AddDynamicText("", dim, Row(0, W), "budget"); y += RowH - 4;

            c.AddSmallButton("Progress in chat", () => { sys.Command("ghost progress"); return true; }, Row(0, 140));
            c.AddSmallButton("All materials in chat", () => { sys.Command("materials ghost"); return true; }, Row(150, 170));
            c.AddSmallButton("Remove ghost", () => { sys.Command("ghost off"); return true; }, Row(330, 130));
            y += RowH;
            SingleComposer = c.EndChildElements().Compose();
            var sb = SingleComposer.GetStatbar("bar");
            if (sb != null) sb.ShowValueOnHover = false;
        }

        bool OnSlide(int layer)
        {
            lastSlideMs = capi.World.ElapsedMilliseconds;
            pendingLayer = layer;
            if (slideCallback != 0) capi.Event.UnregisterCallback(slideCallback);
            slideCallback = capi.Event.RegisterCallback(_ => { slideCallback = 0; sys.Command("ghost layer " + pendingLayer); }, 400);
            return true;
        }
    }
}
