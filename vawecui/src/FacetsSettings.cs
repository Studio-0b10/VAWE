// The settings window our mods share: switches, lists and sliders in two columns, a page for yourself and one for the server's admins.
// One file, the same in every mod, beside FacetsLook.cs. Only the namespace differs.
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>One line of the window. Made with Head, Switch, List or Slide.</summary>
    internal class LookSetting
    {
        public string Label; public Func<bool> On; public Action<bool> Turn; public string[] Values, Names; public Func<string> At; public Action<string> Pick; public int Low, High; public string Unit; public Func<int> Much; public Action<int> Slid;
        public static LookSetting Head(string label) => new() { Label = label };
        public static LookSetting Switch(string label, Func<bool> on, Action<bool> turn) => new() { Label = label, On = on, Turn = turn };
        public static LookSetting List(string label, string[] values, string[] names, Func<string> at, Action<string> pick) => new() { Label = label, Values = values, Names = names, At = at, Pick = pick };
        public static LookSetting Slide(string label, int low, int high, string unit, Func<int> much, Action<int> slid) => new() { Label = label, Low = low, High = high, Unit = unit, Much = much, Slid = slid };
        public bool IsHead => On == null && At == null && Much == null;
        public double Tall => IsHead ? 30 : 28;
    }

    internal class LookPage { public string Name, Note; public List<LookSetting> Lines; }

    internal class LookSettings : GuiDialog
    {
        const double Wide = 340, Gap = 28; readonly string title; readonly Func<List<LookPage>> pages; readonly Action changed; int page;
        /// <summary>pages is asked again each time the window is drawn; changed runs after every change.</summary>
        public LookSettings(ICoreClientAPI capi, string title, Func<List<LookPage>> pages, Action changed = null) : base(capi) { this.title = title; this.pages = pages; this.changed = changed; }
        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;
        public override void OnGuiOpened() { Compose(); base.OnGuiOpened(); }
        /// <summary>Something changed elsewhere (an admin on another computer): show it.</summary>
        public void Refresh() { if (IsOpened()) Compose(); }

        /// <summary>The letters, a little smaller where a line would not fit.</summary>
        static CairoFont Fit(CairoFont font, string text, double room) { double w = font.GetTextExtents(text).XAdvance / Vintagestory.API.Config.RuntimeEnv.GUIScale; if (w <= room - 2) return font; font = font.Clone(); font.UnscaledFontsize *= Math.Max(.7, (room - 2) / w); return font; }

        /// <summary>Where the columns after the first begin, so that the deepest is as short as it can be.</summary>
        static List<int> Cuts(List<LookSetting> lines, int columns)
        {
            var heads = Enumerable.Range(1, Math.Max(0, lines.Count - 1)).Where(i => lines[i].IsHead).ToList(); var best = new List<int>(); if (columns < 2) return best;
            foreach (int a in heads) { if (columns == 2) Try(a); else foreach (int b in heads) if (b > a) Try(a, b); } return best;
            void Try(params int[] cuts) { if (best.Count == 0 || Deepest(lines, cuts) < Deepest(lines, best)) best = cuts.ToList(); }
        }
        static double Deepest(List<LookSetting> lines, IList<int> cuts) { double deep = 0, run = 0; for (int i = 0; i < lines.Count; i++) { if (cuts.Contains(i)) run = 0; run += lines[i].Tall; deep = Math.Max(deep, run); } return deep; }

        public void Compose()
        {
            var all = pages(); page = Math.Clamp(page, 0, all.Count - 1); var now = all[page]; var font = CairoFont.WhiteSmallText(); var small = CairoFont.WhiteDetailText();
            // Two columns when there is much, three when two would reach the bars at the foot of the screen. A column starts at a heading.
            var cuts = Cuts(now.Lines, now.Lines.Count > 8 ? 2 : 1); double room = FacetsPlace.Room(capi) - 170; if (cuts.Count == 1 && Deepest(now.Lines, cuts) > room && capi.Render.FrameWidth / Vintagestory.API.Config.RuntimeEnv.GUIScale > 3 * Wide + 2 * Gap + 50 && Cuts(now.Lines, 3) is { Count: 2 } three && Deepest(now.Lines, three) < Deepest(now.Lines, cuts)) cuts = three;
            double w = cuts.Count > 0 ? (cuts.Count + 1) * Wide + cuts.Count * Gap : Wide + 60, y = GuiStyle.TitleBarHeight + 8; var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding); bg.BothSizing = ElementSizing.FitToChildren;
            var c = capi.Gui.CreateCompo("looksettings-" + title, ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle)).AddShadedDialogBG(bg).AddDialogTitleBar(title, () => TryClose()).BeginChildElements(bg); var after = new List<Action<GuiComposer>>();
            if (all.Count > 1) { double b = Math.Min(190, (w - 8 * (all.Count - 1)) / all.Count); for (int i = 0; i < all.Count; i++) { int to = i; c.AddToggleButton(all[i].Name, font, _ => capi.Event.EnqueueMainThreadTask(() => { page = to; if (IsOpened()) Compose(); }, "looksettings"), ElementBounds.Fixed(i * (b + 8), y, b, 26), "page" + i); after.Add(k => k.GetToggleButton("page" + to).SetValue(to == page)); } y += 36; }
            if (now.Note != null) { double h = 18 * Math.Ceiling(now.Note.Length * 6.4 / w); c.AddStaticText(now.Note, small, ElementBounds.Fixed(0, y, w, h)); y += h + 6; }
            double top = y, deep = y, x = 0;
            for (int i = 0; i < now.Lines.Count; i++)
            {
                var l = now.Lines[i]; string key = "line" + i; if (cuts.Contains(i)) { x += Wide + Gap; y = top; }
                if (l.IsHead) c.AddStaticText(l.Label, font.Clone().WithWeight(Cairo.FontWeight.Bold).WithColor(FacetsLook.Mint), ElementBounds.Fixed(x, y + 6, Wide, 22));
                else if (l.On != null) { c.AddSwitch(v => { l.Turn(v); changed?.Invoke(); }, ElementBounds.Fixed(x, y + 1, 24, 24), key, 24, 3); c.AddStaticText(l.Label, Fit(font, l.Label, Wide - 32), ElementBounds.Fixed(x + 32, y + 4, Wide - 32, 22)); after.Add(k => k.GetSwitch(key).SetValue(l.On())); }
                else
                {
                    c.AddStaticText(l.Label, Fit(font, l.Label, Wide - 158), ElementBounds.Fixed(x, y + 4, Wide - 158, 22)); var b = ElementBounds.Fixed(x + Wide - 150, y, 150, 25);
                    if (l.At != null) c.AddDropDown(l.Values, l.Names, Math.Max(0, Array.IndexOf(l.Values, l.At())), (v, _) => { l.Pick(v); changed?.Invoke(); }, b, key);
                    else { c.AddSlider(v => { l.Slid(v); changed?.Invoke(); return true; }, b, key); after.Add(k => k.GetSlider(key).SetValues(Math.Clamp(l.Much(), l.Low, l.High), l.Low, l.High, 1, l.Unit)); }
                }
                y += l.Tall; deep = Math.Max(deep, y);
            }
            // Nothing stands at the very end, so the window keeps its height when the pages differ little.
            c.AddStaticText("", small, ElementBounds.Fixed(0, deep, w, 2)); var done = c.EndChildElements().Compose(); foreach (var a in after) a(done); SingleComposer = done;
        }
    }
}
