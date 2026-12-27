using System;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>
    /// The VAWE panel (Ctrl+Shift+V): running job with pause/cancel, held preview with confirm/drop, speed slider,
    /// queue (click to show a job's box or take it out), undo history, and buttons for preview mode and settings.
    /// </summary>
    public class PanelDialog : GuiDialog
    {
        readonly CuiSystem sys;
        string layout = "";
        double lastSlideMs = -1e9;
        int pendingSpeed;
        long speedCallback;
        const int W = 460, RowH = 26;

        public PanelDialog(ICoreClientAPI capi, CuiSystem sys) : base(capi)
        {
            this.sys = sys;
            sys.StateChanged += () => { if (IsOpened()) Refresh(); };
        }

        public override string ToggleKeyCombinationCode => null; // opened by the vawecui-panel hotkey
        public override bool PrefersUngrabbedMouse => true;

        public override void OnGuiOpened() { layout = ""; Refresh(); }

        string Layout()
        {
            var st = sys.State;
            if (st == null) return "none";
            return $"{st.Running?.Id}|{st.Paused}|{string.Join(",", st.Queue.Select(j => $"{j.Id}{(j.Held ? "h" : "")}{(sys.ShownJobs.Contains(j.Id) ? "s" : "")}"))}|{string.Join(";", st.UndoSteps)}|{st.MaxSpeedMs}|{st.PreviewMode}";
        }

        void Refresh()
        {
            string lay = Layout();
            if (lay != layout || SingleComposer == null) { layout = lay; Compose(); }
            var st = sys.State;
            if (st == null) return;
            SingleComposer.GetDynamicText("running")?.SetNewText(st.Running != null ? sys.JobLine(st.Running) : "Nothing running.");
            SingleComposer.GetDynamicText("speedlabel")?.SetNewText($"Speed: {st.SpeedMs} ms/tick ({CuiSystem.SpeedName(st.SpeedMs)})" + (st.LoadFactor < 0.99f ? $", server busy: {(int)(st.LoadFactor * 100)}%" : ""));
            SingleComposer.GetDynamicText("waiting")?.SetNewText(WaitingText(st));
            if (capi.World.ElapsedMilliseconds - lastSlideMs > 2000)
                SingleComposer.GetSlider("speed")?.SetValues(Math.Clamp(st.SpeedMs, 1, Math.Max(1, st.MaxSpeedMs)), 1, Math.Max(1, st.MaxSpeedMs), 1, " ms");
        }

        static string WaitingText(CuiState st)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (st.HeldBlocks > 0) parts.Add($"{st.HeldBlocks:N0} sand/gravel/liquid blocks go in last");
            if (st.RelightColumns > 0) parts.Add($"lighting {st.RelightColumns:N0} chunk columns");
            return parts.Count > 0 ? string.Join(", ", parts) + "." : "";
        }

        void Compose()
        {
            var st = sys.State;
            var font = CairoFont.WhiteSmallText();
            var dim = CairoFont.WhiteDetailText();
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var c = capi.Gui.CreateCompo("vawecui-panel", dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar("VAWE", () => TryClose())
                .BeginChildElements(bg);
            double y = GuiStyle.TitleBarHeight;
            ElementBounds Row(double x, double w, double h = RowH - 4) => ElementBounds.Fixed(x, y, w, h);

            if (st == null)
            {
                c.AddStaticText("This server does not run VAWE 1.7.0 or newer (or you lack the worldedit privilege).", font, Row(0, W, 40));
                SingleComposer = c.EndChildElements().Compose();
                return;
            }

            // Running job
            c.AddDynamicText("", font, Row(0, W), "running"); y += RowH;
            if (st.Running != null)
            {
                c.AddSmallButton(st.Paused ? "Resume" : "Pause", () => { sys.Command(st.Paused ? "resume" : "pause"); return true; }, Row(0, 90));
                c.AddSmallButton("Cancel job", () => { sys.Command("cancel " + st.Running.Id); return true; }, Row(100, 100));
                y += RowH;
            }
            else if (st.Paused) { c.AddSmallButton("Resume", () => { sys.Command("resume"); return true; }, Row(0, 90)); y += RowH; }

            // Held preview
            var held = st.Queue.FirstOrDefault(j => j.Held && j.Mine);
            if (held != null)
            {
                c.AddStaticText($"Preview #{held.Id}: {held.Label}" + (held.Box != null ? $" ({held.Box.Width} x {held.Box.Height} x {held.Box.Length})" : ""), font, Row(0, W)); y += RowH;
                c.AddSmallButton("Build it", () => { sys.Command("confirm"); return true; }, Row(0, 90)).AsMain();
                c.AddSmallButton("Drop it", () => { sys.Command("cancel " + held.Id); return true; }, Row(100, 90));
                y += RowH;
            }

            // Speed
            c.AddDynamicText("", font, Row(0, W), "speedlabel"); y += RowH;
            c.AddSlider(OnSlide, Row(0, W, 20), "speed"); y += RowH;

            // Queue
            var queued = st.Queue.Where(j => !(j.Held && j.Mine)).ToList();
            c.AddStaticText(queued.Count == 0 ? "Queue: empty" : $"Queue ({queued.Count}):", font, Row(0, W)); y += RowH;
            foreach (var j in queued)
            {
                int id = j.Id;
                bool shown = sys.ShownJobs.Contains(id);
                c.AddStaticText($"#{j.Id} {j.Label}" + (j.Ready ? "" : " (reading)") + (j.Held ? " (held)" : ""), dim, Row(0, W - 150));
                if (j.Box != null) c.AddSmallButton(shown ? "Hide" : "Show", () => { if (!sys.ShownJobs.Remove(id)) sys.ShownJobs.Add(id); sys.RaiseChanged(); return true; }, Row(W - 140, 60));
                c.AddSmallButton("Drop", () => { sys.Command("cancel " + id); return true; }, Row(W - 70, 60));
                y += RowH;
            }
            c.AddDynamicText("", dim, Row(0, W), "waiting"); y += RowH;

            // Undo history
            c.AddStaticText(st.UndoSteps.Count == 0 ? "Undo: nothing kept" : "Undo history (newest first):", font, Row(0, W)); y += RowH;
            foreach (var u in st.UndoSteps.Take(6)) { c.AddStaticText("  " + u, dim, Row(0, W)); y += RowH - 6; }
            y += 6;
            if (st.UndoSteps.Count > 0) { c.AddSmallButton("Undo newest", () => { sys.Command("undo"); return true; }, Row(0, 120)); y += RowH; }

            // Bottom buttons
            c.AddSmallButton(st.PreviewMode ? "Preview: on" : "Preview: off", () => { sys.Command("preview " + (st.PreviewMode ? "off" : "on")); return true; }, Row(0, 120));
            c.AddSmallButton("Status in chat", () => { sys.Command("status"); return true; }, Row(130, 130));
            c.AddSmallButton("Settings", () => { sys.OpenSettings(); return true; }, Row(270, 90));
            if (!sys.Cfg.ClassicMode) c.AddSmallButton("Wizard", () => { sys.OpenWizard(); return true; }, Row(370, 90));
            y += RowH;

            SingleComposer = c.EndChildElements().Compose();
        }

        bool OnSlide(int ms)
        {
            lastSlideMs = capi.World.ElapsedMilliseconds;
            pendingSpeed = ms;
            // Send once the slider rests, not on every pixel of the drag
            if (speedCallback != 0) capi.Event.UnregisterCallback(speedCallback);
            speedCallback = capi.Event.RegisterCallback(_ => { speedCallback = 0; sys.SetSpeed(pendingSpeed); }, 400);
            return true;
        }
    }
}
