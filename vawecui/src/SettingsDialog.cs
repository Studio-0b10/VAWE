using System;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>VAWE CUI settings (Ctrl+Shift+O, or Settings in the panel): every feature on or off. Saved to ModConfig/vawecui.json.</summary>
    public class SettingsDialog : GuiDialog
    {
        readonly CuiSystem sys;
        const int W = 380, RowH = 28;

        public SettingsDialog(ICoreClientAPI capi, CuiSystem sys) : base(capi) { this.sys = sys; }

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;
        public override void OnGuiOpened() => Compose();

        void Compose()
        {
            var cfg = sys.Cfg;
            var font = CairoFont.WhiteSmallText();
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var c = capi.Gui.CreateCompo("vawecui-settings", dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar("VAWE CUI settings", () => TryClose())
                .BeginChildElements(bg);
            double y = GuiStyle.TitleBarHeight;
            int n = 0;
            var getters = new System.Collections.Generic.List<Func<bool>>();

            void Toggle(string label, Func<bool> get, Action<bool> set)
            {
                string key = "sw" + n++;
                getters.Add(get);
                c.AddSwitch(v => { set(v); Changed(); }, ElementBounds.Fixed(0, y, 24, 24), key, 24, 3);
                c.AddStaticText(label, font, ElementBounds.Fixed(34, y + 3, W - 34, 24));
                y += RowH;
            }
            void Button(string label, Action onClick)
            {
                c.AddSmallButton(label, () => { onClick(); Changed(); Compose(); return true; }, ElementBounds.Fixed(0, y, W, 24));
                y += RowH;
            }

            Toggle("Classic mode: no wizard or manual (Ctrl+Shift+M)", () => cfg.ClassicMode, v => cfg.ClassicMode = v);
            Toggle("HUD on screen (Ctrl+Shift+H)", () => cfg.ShowHud, v => cfg.ShowHud = v);
            Toggle("HUD: job bar, blocks/s, time left", () => cfg.HudJob, v => cfg.HudJob = v);
            Toggle("HUD: queue, preview, blocks still to come", () => cfg.HudQueue, v => cfg.HudQueue = v);
            Toggle("HUD: selection size and corners", () => cfg.HudSelection, v => cfg.HudSelection = v);
            Toggle("HUD: speed and server load", () => cfg.HudSpeed, v => cfg.HudSpeed = v);
            Toggle("HUD: how to select, when holding the wand", () => cfg.HudWandHint, v => cfg.HudWandHint = v);
            Toggle("HUD: lighting in progress warning", () => cfg.HudLightingWarning, v => cfg.HudLightingWarning = v);
            Toggle("Creative: show each block's number", () => cfg.BlockNumbers, v => cfg.BlockNumbers = v);
            Toggle("Selection edges", () => cfg.SelectionBox, v => cfg.SelectionBox = v);
            Toggle("Selection grid", () => cfg.SelectionGrid, v => cfg.SelectionGrid = v);
            Button($"Grid every {cfg.GridSpacing} block(s) (click to change)", () => cfg.GridSpacing = cfg.GridSpacing == 1 ? 4 : cfg.GridSpacing == 4 ? 16 : 1);
            Toggle("Chunk borders on the selection", () => cfg.ChunkBorders, v => cfg.ChunkBorders = v);
            Toggle("Running job box and printed piece", () => cfg.JobBox, v => cfg.JobBox = v);
            Toggle("Printer trail", () => cfg.PrinterTrail, v => cfg.PrinterTrail = v);
            Toggle("True shape outlines for held shapes", () => cfg.ShapeOutlines, v => cfg.ShapeOutlines = v);
            Toggle("See-through ghost of held pastes", () => cfg.PasteGhost, v => cfg.PasteGhost = v);
            Toggle("Ghosts as real blocks (off: coloured boxes)", () => !string.Equals(cfg.GhostStyle, "tint", StringComparison.OrdinalIgnoreCase), v => cfg.GhostStyle = v ? "blocks" : "tint");
            Toggle("Build-by-hand ghost: show the whole build faintly", () => cfg.PlanShowWhole, v => cfg.PlanShowWhole = v);
            Toggle("Build-by-hand ghost on the HUD", () => cfg.HudPlan, v => cfg.HudPlan = v);
            Button($"Ghost opacity {cfg.GhostAlpha} (click to change)", () => cfg.GhostAlpha = cfg.GhostAlpha >= 180 ? 30 : cfg.GhostAlpha + 30);
            Toggle("Boxes as highlighted blocks, not lines", () => cfg.BoxesInsteadOfLines, v => cfg.BoxesInsteadOfLines = v);
            Button($"Wand look: {cfg.WandLook} (click: server, staff, axe, vanilla)", () => { cfg.WandLook = WandLook.Next(cfg.WandLook); sys.Wand?.Refresh(); });

            SingleComposer = c.EndChildElements().Compose();

            // Set the switches after composing
            for (int i = 0; i < getters.Count; i++) SingleComposer.GetSwitch("sw" + i)?.SetValue(getters[i]());
        }

        void Changed()
        {
            sys.SaveConfig();
            sys.RaiseChanged();
        }
    }
}
