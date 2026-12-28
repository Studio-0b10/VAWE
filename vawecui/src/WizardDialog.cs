using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>
    /// The VAWE wizard and manual (Ctrl+Shift+M): tabs for Paste, Batch, Import, Shapes, Fill, Undo, Manual and Settings.
    /// Every wizard shows the exact /vawe command it builds, and only ever sends that command, as if typed.
    /// Classic mode (settings) hides it for players who want just the commands.
    /// </summary>
    public partial class WizardDialog : GuiDialog
    {
        readonly CuiSystem sys;
        public int Tab;
        public readonly HeldPreview Preview;
        bool foldForGhost;
        const int W = 600, RowH = 30, ListRows = 9;

        static readonly string[] TabNames = { "Paste", "Batch", "Import", "Shapes", "Fill", "Undo", "Manual", "Settings" };
        internal const int TPaste = 0, TBatch = 1, TImport = 2, TShapes = 3, TFill = 4, TUndo = 5, TManual = 6, TSettings = 7;

        // shared choices
        string search = "";
        int page;
        string pickPaste, pickBatch; // each tab keeps its own pick (a build on Paste, a list on Batch)
        string pick { get => Tab == TBatch ? pickBatch : pickPaste; set { if (Tab == TBatch) pickBatch = value; else pickPaste = value; } }
        bool showPieces;             // Paste tab: also list the pieces that belong to a batch list
        int spot = 2;                // 1 my WorldEdit start mark, 2 the x y z boxes (filled with where you stand)
        string tx = "", ty = "", tz = "";
        bool fromPreview;            // they were moved there with the keys of a preview
        bool ownSpot;                // the x y z boxes were typed: leave them. Otherwise they follow where you stand
        int rot, liquids, speed;
        bool preview = true;
        // shapes
        int shape;
        string block = "glass-plain", radius = "10", height = "10", thick = "1";
        // fill
        int fillAct;
        string fillBlock = "rock-granite", fillMask = "";
        // manual
        int manGroup;

        long searchCallback, outlineCallback;
        string layout = "";

        static readonly string[] SpotNames = { "At the x y z below", "At my WorldEdit start mark" };
        static readonly string[] RotNames = { "0", "90", "180", "270" };
        static readonly string[] LiquidNames = { "Keep (still, placed last)", "Skip all liquids", "Flow after the lighting", "Hold until /vawe flow" };
        static readonly string[] LiquidFlags = { "", "-noliquids", "-flowlater", "-flowmanual" };
        static readonly string[] SpeedNames = { "Leave the speed", "gentle", "slow", "normal", "fast", "turbo" };
        static readonly string[] ShapeCodes = { "sphere", "hsphere", "cyl", "hcyl", "pyramid", "hpyramid" };
        static readonly string[] ShapeNames = { "Sphere", "Hollow sphere", "Cylinder", "Hollow cylinder", "Pyramid", "Hollow pyramid" };
        static readonly string[] FillCodes = { "fill", "replace", "walls", "outline", "clear" };
        static readonly string[] FillNames = { "Fill the selection", "Replace matching blocks", "Four walls", "Hollow box (all six sides)", "Clear to air" };
        static readonly string[] ManGroups = { "All", "Building", "Looking", "Control", "// commands", "Guides", "Settings" };
        // Manual "Try it" only for commands that change nothing in the world
        static readonly string[] SafeToTry = { "/vawe status", "/vawe list", "/vawe size", "/vawe count", "/vawe distr", "/vawe help", "/vawe preview", "/vawe speed", "/vawe pause", "/vawe resume" };

        public WizardDialog(ICoreClientAPI capi, CuiSystem sys) : base(capi)
        {
            this.sys = sys;
            Preview = new HeldPreview(capi, sys, p => { ownSpot = false; fromPreview = true; tx = p.X; ty = p.Y; tz = p.Z; spot = 2; if (p.CanTurn) rot = p.Turn; if (IsOpened()) Recompose(); }) { Fold = () => TryClose() };
            sys.StateChanged += () => { Preview.Update(); if (IsOpened()) Refresh(); };
            sys.PlanChanged += () => { if (!foldForGhost || sys.Plan == null) return; foldForGhost = false; if (sys.Cfg.FoldForPreview) TryClose(); };
        }

        public override string ToggleKeyCombinationCode => null; // the vawecui-wizard hotkey opens it
        public override bool PrefersUngrabbedMouse => true;

        public override void OnGuiOpened()
        {
            if (sys.Builds == null) sys.Ask("builds");
            if (Tab == TSettings) sys.Ask("settings");
            if (Tab == TImport) sys.Sender.Look();
            if (tx == "" || ty == "" || tz == "") ownSpot = false;
            FollowMe();
            Recompose();
        }

        /// <summary>The menu opens, or another build is picked: take the spot you stand on now, unless you typed one or a preview is up.</summary>
        void FollowMe() { if (!ownSpot && HeldMine() == null) StandHere(); }

        /// <summary>Fill the x y z boxes with where the player stands, in the numbers shown on screen (x and z from world spawn).</summary>
        void StandHere()
        {
            ownSpot = fromPreview = false;
            var pos = capi.World?.Player?.Entity?.Pos;
            if (pos == null) { tx = "0"; ty = "3"; tz = "0"; return; }
            var sp = capi.World.DefaultSpawnPosition;
            int dx = sp != null ? (int)sp.X : capi.World.BlockAccessor.MapSizeX / 2;
            int dz = sp != null ? (int)sp.Z : capi.World.BlockAccessor.MapSizeZ / 2;
            tx = ((int)Math.Floor(pos.X) - dx).ToString();
            ty = ((int)Math.Floor(pos.Y)).ToString();
            tz = ((int)Math.Floor(pos.Z) - dz).ToString();
        }

        void Refresh()
        {
            string lay = Layout();
            if (lay != layout) { Recompose(); return; }
            SingleComposer?.GetDynamicText("cmd")?.SetNewText(CommandText());
            SingleComposer?.GetDynamicText("reply")?.SetNewText(ReplyText());
            SingleComposer?.GetDynamicText("sending")?.SetNewText(sys.Sender.Progress());
        }

        // What, if changed, needs the dialog drawn again (the rest are text updates)
        string Layout()
        {
            var st = sys.State;
            string b = sys.Builds == null ? "-" : sys.Builds.Count + (sys.BuildsPartial ? "p" : "") + sys.Builds.Sum(x => x.Blocks);
            return $"{Tab}|{b}|{sys.ServerSettings?.Count}|{st?.Selection?.Volume}|{string.Join(",", st?.UndoJobIds ?? new List<int>())}|{HeldMine()?.Id}|{sys.CanAsk}|{st?.ExtraShapes?.Count}|{sys.LastReplyError}|{(Tab == TImport ? sys.Sender.Layout() : "")}";
        }

        CuiJob HeldMine() => sys.State?.Queue?.FirstOrDefault(j => j.Held && j.Mine);

        public void Recompose()
        {
            layout = Layout();
            var font = CairoFont.WhiteSmallText();
            var dim = CairoFont.WhiteDetailText();
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var c = capi.Gui.CreateCompo("vawecui-wizard", dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar("VAWE wizard and manual", () => TryClose())
                .BeginChildElements(bg);
            double y = GuiStyle.TitleBarHeight + 4;
            var tabs = TabNames.Select((n, i) => new GuiTab { Name = n, DataInt = i }).ToArray();
            c.AddHorizontalTabs(tabs, ElementBounds.Fixed(0, y, W, 26), i => { Tab = i; page = 0; search = ""; if (i == TSettings) sys.Ask("settings"); if (i == TImport) sys.Sender.Look(); if ((i == TPaste || i == TBatch) && sys.Builds == null) sys.Ask("builds"); Recompose(); }, CairoFont.WhiteSmallText(), CairoFont.WhiteSmallText().WithColor(FacetsLook.Gold), "tabs");
            y += 36;

            var ctx = new Ctx { c = c, font = font, dim = dim, y = y };
            if (sys.State == null) ctx.Text("This server does not run VAWE 1.7.0 or newer (or you lack the worldedit privilege). The manual still works.", 40);
            switch (Tab)
            {
                case TPaste: PastePage(ctx, false); break;
                case TBatch: PastePage(ctx, true); break;
                case TImport: ImportPage(ctx); break;
                case TShapes: ShapesPage(ctx); break;
                case TFill: FillPage(ctx); break;
                case TUndo: UndoPage(ctx); break;
                case TManual: ManualPage(ctx); break;
                case TSettings: SettingsPage(ctx); break;
            }

            SingleComposer = c.EndChildElements().Compose();
            SingleComposer.GetHorizontalTabs("tabs").activeElement = Tab;
            foreach (var a in ctx.after) a();
        }

        class Ctx
        {
            public GuiComposer c; public CairoFont font, dim; public double y;
            public List<Action> after = new List<Action>();
            int n;
            public string Key(string p) => p + (n++);
            public void Text(string s, double h = 22, bool small = false) { c.AddStaticText(s, small ? dim : font, ElementBounds.Fixed(0, y, W, h)); y += h + 4; }
        }

        // ---------------------------------------------------------------- Paste and Batch

        void PastePage(Ctx x, bool batch)
        {
            var c = x.c;
            if (!sys.CanAsk)
            {
                x.Text(batch ? "Type a list file name (in the server's WorldEdit folder):" : "Type a build name (in the server's WorldEdit folder):");
                x.Text("This server runs a VAWE older than 1.8, so it can't list its builds here.", 22, true);
                Input(x, "Name", pick ?? "", v => { pick = v.Trim(); Cmd(); }, 300);
            }
            else
            {
                bool match(CuiBuild b) => search.Length == 0 || b.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                                          || (b.PartOf != null && b.PartOf.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
                var builds = sys.Builds ?? new List<CuiBuild>();
                // Paste lists single builds; the pieces of a batch list only when asked (they belong on the Batch tab)
                var all = builds.Where(b => batch ? b.Pieces > 0 : b.Pieces == 0 && (showPieces || b.PartOf == null)).Where(match)
                    .OrderByDescending(b => b.Blocks).ThenBy(b => b.Name).ToList();
                SearchBox(x, batch ? "Find a batch list" : "Find a build");
                if (sys.Builds == null) x.Text("Asking the server for its builds...", 22, true);
                else if (sys.BuildsPartial) x.Text("Counting blocks in the files, the list fills in as it goes...", 22, true);
                if (!batch && sys.Builds != null)
                {
                    int lists = builds.Count(b => b.Pieces > 0 && match(b)), hidden = builds.Count(b => b.Pieces == 0 && b.PartOf != null);
                    if (search.Length > 0 && lists > 0) x.Text($"{lists} batch list(s) match too: see the Batch tab.", 20, true);
                    if (hidden > 0) Switch(x, $"Also show the {hidden} pieces of batch lists", showPieces, v => { showPieces = v; page = 0; Recompose(); });
                }
                int rows = Math.Clamp((int)((FacetsPlace.Room(capi) - (batch ? 554 : 586)) / 27), 2, ListRows); // fewer lines where the screen is low
                int pages = Math.Max(1, (all.Count + rows - 1) / rows);
                page = Math.Clamp(page, 0, pages - 1);
                foreach (var b in all.Skip(page * rows).Take(rows))
                {
                    string name = b.Name;
                    string info = (b.SizeX > 0 ? $"{b.SizeX} x {b.SizeY} x {b.SizeZ}" : BuildSender.Size(b.Bytes)) + (b.Blocks >= 0 ? $", {b.Blocks:N0} blocks" : "") + (b.Pieces > 0 ? $", {b.Pieces} pieces" : "")
                                  + (b.PartOf != null ? $", piece of {Path.GetFileNameWithoutExtension(b.PartOf)}" : "");
                    string row = x.Key("row");
                    c.AddToggleButton(Short(name.StartsWith("uploads/") ? name.Substring(8) : name, 36), x.font, _ => { pick = name; FollowMe(); capi.Event.EnqueueMainThreadTask(Recompose, "vawe-pick"); }, ElementBounds.Fixed(0, x.y, 300, 24), row);
                    x.after.Add(() => SingleComposer.GetToggleButton(row)?.SetValue(name == pick));
                    c.AddStaticText(info, x.dim, ElementBounds.Fixed(310, x.y + 4, W - 310, 22));
                    x.y += 27;
                }
                Pager(x, pages, all.Count, batch ? "lists" : "builds");
            }

            if (spot != 1) spot = 2;
            Dropdown(x, "Put it", SpotNames, spot == 1 ? 1 : 0, i => { spot = i == 1 ? 1 : 2; Recompose(); });
            if (spot == 2)
            {
                Coords(x);
                if (FacetsPlace.Room(capi) > 640) x.Text("The build's low north-west corner goes at x y z (lowest point, smallest x and z).", 20, true);
            }
            if (!batch) Dropdown(x, "Turn it", RotNames, rot, i => { rot = i; Cmd(); });
            Dropdown(x, "Water and lava", LiquidNames, liquids, i => { liquids = i; Cmd(); });
            Dropdown(x, "Speed", SpeedNames, speed, i => { speed = i; Cmd(); });
            Switch(x, "Preview first (green box, then Build it)", preview, v => { preview = v; Cmd(); });
            Footer(x, "Paste it", pick == null ? null : (Func<List<string>>)(() => PasteCommands(batch)), batch || pick == null || (sys.State.Features & CuiProtocol.FeatureGhostPlan) == 0 ? null : (Func<string>)GhostCommand);
        }

        List<string> PasteCommands(bool batch)
        {
            var list = new List<string>();
            if (pick == null) return list;
            string where = spot == 2 ? $" {tx} {ty} {tz}" : "";
            string flags = LiquidFlags[liquids].Length > 0 ? " " + LiquidFlags[liquids] : "";
            if (speed > 0) list.Add("speed " + SpeedNames[speed]);
            list.Add("preview " + (preview ? "on" : "off"));
            if (batch) list.Add($"batch {pick}{where}{flags}");
            else if (spot == 1) list.Add($"paste {pick}{(rot > 0 ? " " + RotNames[rot] : "")}{flags}");
            else list.Add($"pasteat {pick}{where}{(rot > 0 ? " " + RotNames[rot] : "")}{flags}");
            return list;
        }

        /// <summary>The Paste tab's pick laid out as a ghost to build by hand: same spot, same turn, nothing placed.</summary>
        string GhostCommand() => pick == null ? null : $"ghost {pick}" + (spot == 2 ? $" {tx} {ty} {tz}" : "") + (rot > 0 ? " " + RotNames[rot] : "");

        // ---------------------------------------------------------------- Shapes

        /// <summary>Shapes other server mods added (e.g. Masonry &amp; Bits octagons): name, usage, help.</summary>
        List<(string name, string usage, string help)> Extra() =>
            (sys.State?.ExtraShapes ?? new List<string>()).Select(l => l.Split('|')).Where(p => p.Length >= 3).Select(p => (p[0], p[1], p[2])).ToList();

        string extraNums = "10 12";

        void ShapesPage(Ctx x)
        {
            var extra = Extra();
            var names = ShapeNames.Concat(extra.Select(e => e.name)).ToArray();
            if (shape >= names.Length) shape = 0;
            Dropdown(x, "Shape", names, shape, i => { shape = i; Recompose(); LiveOutline(); });
            Input(x, "Block (or mix)", block, v => { block = v.Trim(); Cmd(); LiveOutline(); });
            if (shape >= ShapeCodes.Length)
            {
                var e = extra[shape - ShapeCodes.Length];
                x.Text(e.help, 22, true);
                x.Text(e.usage, 22, true);
                Input(x, "Numbers", extraNums, v => { extraNums = v.Trim(); Cmd(); LiveOutline(); }, 160);
                Switch(x, "Plain blocks only (-stepped)", extraStepped, v => { extraStepped = v; Cmd(); LiveOutline(); });
            }
            else
            {
                bool pyr = ShapeCodes[shape].Contains("pyramid"), cyl = ShapeCodes[shape].Contains("cyl"), hollow = ShapeCodes[shape].StartsWith("h");
                Input(x, pyr ? "Size" : "Radius", radius, v => { radius = v.Trim(); Cmd(); LiveOutline(); }, 80);
                if (cyl) Input(x, "Height", height, v => { height = v.Trim(); Cmd(); LiveOutline(); }, 80);
                if (hollow) Input(x, "Wall thickness", thick, v => { thick = v.Trim(); Cmd(); LiveOutline(); }, 80);
            }
            x.Text("Center:", 20);
            Coords(x, LiveOutline);
            x.Text("Show outline draws the shape's true outline in the world and waits. Change the numbers and it follows. Build it when it looks right.", 40, true);
            var held = HeldMine();
            x.c.AddSmallButton(held != null ? "Outline showing" : "Show outline", () => { SendPreview(ShapeCommands(true), ShapePlace()); return true; }, ElementBounds.Fixed(0, x.y, 140, 26));
            if (held != null)
            {
                x.c.AddSmallButton("Build it", () => { sys.Command("confirm"); return true; }, ElementBounds.Fixed(150, x.y, 100, 26)).AsMain();
                x.c.AddSmallButton("Drop it", () => { sys.Command("cancel " + held.Id); return true; }, ElementBounds.Fixed(260, x.y, 100, 26));
            }
            x.y += 34;
            Footer(x, "Build without preview", () => ShapeCommands(false));
        }

        bool extraStepped;

        List<string> ShapeCommands(bool withPreview)
        {
            if (shape >= ShapeCodes.Length)
            {
                var extra = Extra();
                if (shape - ShapeCodes.Length >= extra.Count) return new List<string>();
                string a = $"{extra[shape - ShapeCodes.Length].name} {block} {extraNums}" + $" {tx} {ty} {tz}" + (extraStepped ? " -stepped" : "");
                return new List<string> { "preview " + (withPreview ? "on" : "off"), a };
            }
            string code = ShapeCodes[shape];
            string args = $"{code} {block} {radius}";
            if (code.Contains("cyl")) args += " " + height;
            if (code.StartsWith("h")) args += " " + thick;
            args += $" {tx} {ty} {tz}";
            return new List<string> { "preview " + (withPreview ? "on" : "off"), args };
        }

        /// <summary>While a shape outline is showing, changes re-send it (after a short pause in typing).</summary>
        void LiveOutline()
        {
            var held = HeldMine();
            if (Tab != TShapes || held == null || held.Kind != "Fill") return;
            if (outlineCallback != 0) capi.Event.UnregisterCallback(outlineCallback);
            outlineCallback = capi.Event.RegisterCallback(_ =>
            {
                outlineCallback = 0;
                var h = HeldMine();
                if (h == null) return;
                sys.Command("cancel " + h.Id);
                Preview.Expect(ShapePlace(), false); // you are typing in the menu, so it stays
                SendAll(ShapeCommands(true));
            }, 700);
        }

        // ---------------------------------------------------------------- Fill

        void FillPage(Ctx x)
        {
            var sel = sys.State?.Selection;
            x.Text(sel == null ? "No selection yet: hold the magic wand (or type .we) and mark two corners." : $"Your selection: {sel.Width} x {sel.Height} x {sel.Length} = {sel.Volume:N0} blocks.");
            Dropdown(x, "Do", FillNames, fillAct, i => { fillAct = i; Recompose(); });
            string act = FillCodes[fillAct];
            if (act != "clear") Input(x, "Block (or mix)", fillBlock, v => { fillBlock = v.Trim(); Cmd(); });
            Input(x, act == "replace" ? "Only blocks matching" : "Only where (mask)", fillMask, v => { fillMask = v.Trim(); Cmd(); });
            x.Text("Mixes: 70%rock-granite,30%cobblestone-granite. Masks: air, solid, rock-*, !air, surface. See the Manual tab for more.", 40, true);
            Switch(x, "Preview first (green box, then Build it)", preview, v => { preview = v; Cmd(); });
            Footer(x, "Do it", sel == null ? null : (Func<List<string>>)FillCommands);
        }

        List<string> FillCommands()
        {
            string act = FillCodes[fillAct];
            string mask = fillMask.Length > 0 ? " m:" + fillMask : "";
            string cmd = act switch
            {
                "replace" => $"replace {(fillMask.Length > 0 ? fillMask : "solid")} {fillBlock}",
                "clear" => "clear" + mask,
                _ => $"{act} {fillBlock}{mask}",
            };
            return new List<string> { "preview " + (preview ? "on" : "off"), cmd };
        }

        // ---------------------------------------------------------------- Undo

        void UndoPage(Ctx x)
        {
            var st = sys.State;
            if (st == null) return;
            if (st.UndoSteps.Count == 0) { x.Text("Nothing to undo."); return; }
            x.Text("Undo steps, newest first. A whole batch or script is one step:");
            for (int i = 0; i < st.UndoSteps.Count; i++) x.Text((i == 0 ? "> " : "   ") + st.UndoSteps[i], 20, i > 0);
            x.Text("Undo takes back the newest step. Do them in order: an older step undone first can leave the newer build's pieces behind.", 40, true);
            bool busy = st.Running != null || st.Queue.Count > 0;
            x.c.AddSmallButton(busy ? "Wait: a job is running" : "Undo newest", () => { if (!busy) sys.Command("undo"); return true; }, ElementBounds.Fixed(0, x.y, 180, 26));
            x.c.AddSmallButton("Stop and take back the running batch", () => { sys.Command("cancel batch"); return true; }, ElementBounds.Fixed(190, x.y, 280, 26));
            x.y += 34;
        }

        // ---------------------------------------------------------------- Manual

        class Entry { public string title, text, example; }

        List<Entry> ManualEntries()
        {
            var m = sys.Manual ?? new ManualData();
            var list = new List<Entry>();
            string g = ManGroups[manGroup];
            if (g == "All" || g == "Building" || g == "Looking" || g == "Control" || g == "// commands")
                list.AddRange(m.commands.Where(c => g == "All" || c.group == g).Select(c => new Entry { title = c.syntax, text = c.text, example = c.example }));
            if (g == "All" || g == "Guides") list.AddRange(m.guides.Select(c => new Entry { title = c.title, text = c.text }));
            if (g == "Settings") list.AddRange(m.settings.Select(c => new Entry { title = $"{c.name} (default {c.@default})", text = c.text }));
            if (search.Length > 0)
                list = list.Where(e => (e.title + " " + e.text).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return list;
        }

        void ManualPage(Ctx x)
        {
            Dropdown(x, "Show", ManGroups, manGroup, i => { manGroup = i; page = 0; Recompose(); });
            SearchBox(x, "Search the manual");
            var all = ManualEntries();
            // As many as there is room for over the bars, five at most
            double room = FacetsPlace.Room(capi) - 256, used = 0;
            var starts = new List<int> { 0 };
            for (int i = 0; i < all.Count; i++)
            {
                double tall = 20 * Lines(all[i].title, 76) + 2 + Lines(all[i].text, 88) * 17 + 4 + (all[i].example != null ? 28 : 0) + 6;
                if (i > starts[^1] && (used + tall > room || i - starts[^1] == 5)) { starts.Add(i); used = 0; }
                used += tall;
            }
            int pages = starts.Count;
            page = Math.Clamp(page, 0, pages - 1);
            foreach (var e in all.Take(page + 1 < pages ? starts[page + 1] : all.Count).Skip(starts[page]))
            {
                x.c.AddStaticText(e.title, CairoFont.WhiteSmallText().WithColor(FacetsLook.Gold), ElementBounds.Fixed(0, x.y, W, 20 * Lines(e.title, 76) + 2));
                x.y += 20 * Lines(e.title, 76) + 2;
                double h = Lines(e.text, 88) * 17 + 4;
                x.c.AddStaticText(e.text, x.dim, ElementBounds.Fixed(10, x.y, W - 10, h));
                x.y += h;
                if (e.example != null)
                {
                    string ex = e.example;
                    x.c.AddStaticText("e.g. " + ex, x.dim, ElementBounds.Fixed(10, x.y + 4, W - 240, 20));
                    x.c.AddSmallButton("Copy", () => { Copy(ex); return true; }, ElementBounds.Fixed(W - 220, x.y, 100, 24));
                    if (SafeToTry.Any(s => ex.StartsWith(s))) x.c.AddSmallButton("Try it", () => { capi.SendChatMessage(ex); return true; }, ElementBounds.Fixed(W - 110, x.y, 100, 24));
                    x.y += 28;
                }
                x.y += 6;
            }
            Pager(x, pages, all.Count, "entries");
            x.Text("Made from VAWE's README, so it always matches. Copy puts the example on the clipboard; paste it into chat with Ctrl+V and change the names and numbers.", 40, true);
        }

        void Copy(string text)
        {
            try { capi.Forms.SetClipboardText(text); capi.ShowChatMessage("Copied: " + text); }
            catch { capi.ShowChatMessage(text); }
        }

        // ---------------------------------------------------------------- Settings (server, read only) and classic mode

        void SettingsPage(Ctx x)
        {
            Switch(x, "Classic mode: hide this wizard and manual (commands only)", sys.Cfg.ClassicMode, v => { sys.Cfg.ClassicMode = v; sys.SaveConfig(); if (v) TryClose(); });
            if (!sys.CanAsk) { x.Text("This server runs a VAWE older than 1.8, so its settings can't be shown here.", 40, true); return; }
            if (sys.ServerSettings == null) { x.Text("Asking the server...", 22, true); return; }
            x.Text("The server's VAWE settings (ModConfig/vawe.json). An admin changes them in the file, then /vawe reload.", 40, true);
            var notes = (sys.Manual?.settings ?? new List<ManualData.Setting>()).ToDictionary(s => s.name, s => s.text, StringComparer.OrdinalIgnoreCase);
            var rows = sys.ServerSettings.Where(l => search.Length == 0 || l.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            SearchBox(x, "Find a setting");
            const int per = 10;
            int pages = Math.Max(1, (rows.Count + per - 1) / per);
            page = Math.Clamp(page, 0, pages - 1);
            foreach (var l in rows.Skip(page * per).Take(per))
            {
                string name = l.Split('=')[0].Trim();
                x.c.AddStaticText(Short(l, 80), x.font, ElementBounds.Fixed(0, x.y, W, 20)); x.y += 20;
                if (notes.TryGetValue(name, out string note)) { double h = Lines(note, 88) * 17; x.c.AddStaticText(note, x.dim, ElementBounds.Fixed(10, x.y, W - 10, h)); x.y += h; }
                x.y += 4;
            }
            Pager(x, pages, rows.Count, "settings");
        }

        // ---------------------------------------------------------------- pieces

        void SearchBox(Ctx x, string label)
        {
            string key = "search";
            x.c.AddStaticText(label, x.font, ElementBounds.Fixed(0, x.y + 4, 160, 22));
            x.c.AddTextInput(ElementBounds.Fixed(170, x.y, 260, 26), v =>
            {
                if (v == search) return;
                search = v;
                page = 0;
                if (searchCallback != 0) capi.Event.UnregisterCallback(searchCallback);
                searchCallback = capi.Event.RegisterCallback(_ =>
                {
                    searchCallback = 0;
                    Recompose();
                    var ti = SingleComposer.GetTextInput("search");
                    if (ti != null) { SingleComposer.FocusElement(ti.TabIndex); ti.SetCaretPos(search.Length); }
                }, 450);
            }, CairoFont.TextInput(), key);
            string s = search;
            x.after.Add(() => SingleComposer.GetTextInput(key)?.SetValue(s, false));
            x.y += 32;
        }

        void Pager(Ctx x, int pages, int count, string what)
        {
            if (pages > 1)
            {
                x.c.AddSmallButton("< Back", () => { page--; Recompose(); return true; }, ElementBounds.Fixed(0, x.y, 90, 24));
                x.c.AddSmallButton("Next >", () => { page++; Recompose(); return true; }, ElementBounds.Fixed(100, x.y, 90, 24));
            }
            x.c.AddStaticText($"Page {page + 1} of {pages} ({count} {what})", x.dim, ElementBounds.Fixed(200, x.y + 4, W - 200, 20));
            x.y += 32;
        }

        void Input(Ctx x, string label, string value, Action<string> changed, double w = 300)
        {
            string key = x.Key("in");
            x.c.AddStaticText(label, x.font, ElementBounds.Fixed(0, x.y + 4, 180, 22));
            x.c.AddTextInput(ElementBounds.Fixed(190, x.y, w, 26), changed, CairoFont.TextInput(), key);
            x.after.Add(() => SingleComposer.GetTextInput(key)?.SetValue(value, false));
            x.y += 32;
        }

        void Dropdown(Ctx x, string label, string[] names, int sel, Action<int> changed)
        {
            string key = x.Key("dd");
            x.c.AddStaticText(label, x.font, ElementBounds.Fixed(0, x.y + 4, 180, 22));
            var values = names.Select((_, i) => i.ToString()).ToArray();
            x.c.AddDropDown(values, names, Math.Clamp(sel, 0, names.Length - 1), (code, on) => { if (on) changed(int.Parse(code)); }, ElementBounds.Fixed(190, x.y, 300, 26), key);
            x.y += 32;
        }

        void Switch(Ctx x, string label, bool value, Action<bool> changed)
        {
            string key = x.Key("sw");
            x.c.AddSwitch(v => changed(v), ElementBounds.Fixed(0, x.y, 24, 24), key, 24, 3);
            x.c.AddStaticText(label, x.font, ElementBounds.Fixed(34, x.y + 3, W - 34, 24));
            x.after.Add(() => SingleComposer.GetSwitch(key)?.SetValue(value));
            x.y += 30;
        }

        void Coords(Ctx x, Action also = null)
        {
            x.c.AddStaticText("x y z (~5 = 5 from you)", x.font, ElementBounds.Fixed(0, x.y + 4, 188, 22));
            string k1 = x.Key("cx"), k2 = x.Key("cy"), k3 = x.Key("cz");
            x.c.AddTextInput(ElementBounds.Fixed(190, x.y, 80, 26), v => { if (v.Trim() != tx) { tx = v.Trim(); Typed(); } also?.Invoke(); }, CairoFont.TextInput(), k1);
            x.c.AddTextInput(ElementBounds.Fixed(280, x.y, 80, 26), v => { if (v.Trim() != ty) { ty = v.Trim(); Typed(); } also?.Invoke(); }, CairoFont.TextInput(), k2);
            x.c.AddTextInput(ElementBounds.Fixed(370, x.y, 80, 26), v => { if (v.Trim() != tz) { tz = v.Trim(); Typed(); } also?.Invoke(); }, CairoFont.TextInput(), k3);
            x.c.AddSmallButton("Use my spot", () => { StandHere(); Recompose(); also?.Invoke(); return true; }, ElementBounds.Fixed(460, x.y, 130, 26));
            string a = tx, b = ty, d = tz;
            x.after.Add(() => { SingleComposer.GetTextInput(k1)?.SetValue(a, false); SingleComposer.GetTextInput(k2)?.SetValue(b, false); SingleComposer.GetTextInput(k3)?.SetValue(d, false); });
            x.y += 30;
            x.c.AddDynamicText(SpotText(), x.dim, ElementBounds.Fixed(190, x.y, W - 190, 20), "spotfrom");
            x.y += 24;
        }

        void Typed() { ownSpot = true; fromPreview = false; SingleComposer?.GetDynamicText("spotfrom")?.SetNewText(SpotText()); Cmd(); }

        string SpotText() => fromPreview ? "Where you moved the preview." : ownSpot ? "Your own numbers. They stay until you press Use my spot." : "Where you stood when you opened this or picked the build.";

        Func<List<string>> footerCommands;

        /// <summary>The command it will send, and the button that sends it.</summary>
        void Footer(Ctx x, string button, Func<List<string>> commands, Func<string> ghost = null)
        {
            footerCommands = commands;
            x.c.AddStaticText("Command:", x.dim, ElementBounds.Fixed(0, x.y, W, 18)); x.y += 18;
            x.c.AddDynamicText(CommandText(), CairoFont.WhiteSmallText().WithColor(FacetsLook.Mint), ElementBounds.Fixed(0, x.y, W, 44), "cmd");
            x.y += 48;
            // with a preview up the main button builds that one; the job set here can take its place, never line up behind it
            var held = Tab != TShapes ? HeldMine() : null;
            if (held != null)
            {
                x.c.AddSmallButton("Build it", () => { if (!Preview.End("confirm")) sys.Command("confirm"); return true; }, ElementBounds.Fixed(0, x.y, 160, 28)).AsMain();
                x.c.AddSmallButton("Drop it", () => { if (!Preview.End("cancel")) sys.Command("cancel " + held.Id); return true; }, ElementBounds.Fixed(commands != null ? 320 : 170, x.y, 100, 28));
                if (commands != null) x.c.AddSmallButton("Preview this instead", () => { Send(commands()); return true; }, ElementBounds.Fixed(430, x.y, 170, 28));
            }
            else if (commands != null) { x.c.AddSmallButton(button, () => { Send(commands()); return true; }, ElementBounds.Fixed(0, x.y, 160, 28)); if (Tab != TShapes) x.c.AsMain(); }
            if (commands != null)
            {
                if (ghost != null) { x.c.AddSmallButton("Place as ghost", () => { var g = ghost(); if (g != null) { foldForGhost = true; sys.Command(g); } return true; }, ElementBounds.Fixed(0, x.y + 32, 160, 28)); x.c.AddStaticText("See-through, to build by hand (its panel: Ctrl+Shift+G)", x.dim, ElementBounds.Fixed(170, x.y + 38, W - 170, 22)); }
                x.c.AddSmallButton("Copy command", () => { Copy(string.Join("\n", commands().Select(s => "/vawe " + s))); return true; }, ElementBounds.Fixed(170, x.y, 140, 28));
            }
            x.y += ghost != null && commands != null ? 68 : 36;
            x.c.AddDynamicText(ReplyText(), CairoFont.WhiteSmallText().WithColor(sys.LastReplyError ? new double[] { 1, 0.55, 0.45, 1 } : FacetsLook.Dim), ElementBounds.Fixed(0, x.y, W, 60), "reply");
            x.y += 64;
        }

        string ReplyText() => sys.LastReply == null ? "Server says: (nothing yet)" : "Server says: " + Short(sys.LastReply.Replace("\n", " "), 260);

        string CommandText()
        {
            if (footerCommands == null) return Tab == TPaste || Tab == TBatch ? "(pick one from the list)" : Tab == TFill ? "(make a selection first)" : "";
            var list = footerCommands();
            return list.Count == 0 ? "" : string.Join("   ", list.Select(s => "/vawe " + s));
        }

        void Cmd() => SingleComposer?.GetDynamicText("cmd")?.SetNewText(CommandText());

        void SendAll(List<string> cmds) => sys.CommandsInOrder(cmds);

        /// <summary>The footer's button: with a preview, or straight away.</summary>
        void Send(List<string> cmds)
        {
            if (cmds.Contains("preview on")) SendPreview(cmds, Tab == TPaste || Tab == TBatch ? PastePlace(Tab == TBatch) : null);
            else SendAll(cmds);
        }

        /// <summary>Send commands that end in a preview: the menu folds away when it shows, and its keys work. where = null when it can't be moved.</summary>
        void SendPreview(List<string> cmds, HeldPreview.Place where)
        {
            Preview.Expect(where, true);
            SendAll(cmds);
        }

        HeldPreview.Place PastePlace(bool batch)
        {
            string flags = LiquidFlags[liquids].Length > 0 ? " " + LiquidFlags[liquids] : "";
            var p = new HeldPreview.Place { Head = (batch ? "batch " : "pasteat ") + pick, Tail = flags, CanTurn = !batch, LowCorner = !batch, Turn = batch ? 0 : rot };
            if (spot == 2) { p.X = tx; p.Y = ty; p.Z = tz; }
            return p;
        }

        HeldPreview.Place ShapePlace()
        {
            string spotText = $" {tx} {ty} {tz}", cmd = ShapeCommands(true).LastOrDefault() ?? "";
            int at = cmd.LastIndexOf(spotText, StringComparison.Ordinal);
            return at < 0 ? null : new HeldPreview.Place { Head = cmd.Substring(0, at), Tail = cmd.Substring(at + spotText.Length), X = tx, Y = ty, Z = tz };
        }

        static string Short(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";
        static int Lines(string s, int perLine) => (s ?? "").Split('\n').Sum(l => Math.Max(1, (l.Length + perLine - 1) / perLine));
    }
}
