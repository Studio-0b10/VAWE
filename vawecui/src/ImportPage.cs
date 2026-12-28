using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>The wizard's Import tab: a Minecraft build from this computer to the server, then on to the Paste tab.</summary>
    public partial class WizardDialog
    {
        string typedPath;

        void ImportPage(Ctx x)
        {
            var s = sys.Sender;
            if (sys.State != null && s.Max <= 0)
            {
                x.Text("You may not send builds from your PC to this server. Its owner decides who may (UploadPrivilege in ModConfig/vawe.json).", 40);
                x.Text("Minecraft builds in the server's own WorldEdit folder are on the Paste tab.", 22, true);
                return;
            }
            if (s.Done != null) { Arrived(x, s.Done); return; }

            x.Text("Pick a Minecraft build from your PC, or drag the file onto the game window.");
            x.Text("Newest first, from your Minecraft folders, Downloads and desktop.", 20, true);
            x.Text("Do read the license terms: your own builds, or ones you may use. Credit the maker.", 20, true);
            SearchBox(x, "Find a file");
            var all = (s.Files ?? new List<BuildSender.Found>()).Where(f => search.Length == 0 || f.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            // a file that was dropped or typed may lie anywhere: show it on top
            if (s.Pick != null && !all.Any(f => f.Path == s.Pick.Path)) all.Insert(0, s.Pick);
            if (s.Files == null || s.Looking) x.Text("Looking...", 22, true);
            else if (all.Count == 0) x.Text(search.Length > 0 ? "No build with that in its name." : "No builds found. Type the folder they are in below.", 22, true);
            int rows = Math.Clamp((int)((FacetsPlace.Room(capi) - 424) / 27), 2, ListRows);
            int pages = Math.Max(1, (all.Count + rows - 1) / rows);
            page = Math.Clamp(page, 0, pages - 1);
            foreach (var f in all.Skip(page * rows).Take(rows))
            {
                var file = f;
                string row = x.Key("row");
                x.c.AddToggleButton(Short(f.Name, 36), x.font, _ => capi.Event.EnqueueMainThreadTask(() => { s.Choose(file); Recompose(); }, "vawe-pick"), ElementBounds.Fixed(0, x.y, 300, 24), row);
                x.after.Add(() => SingleComposer.GetToggleButton(row)?.SetValue(file.Path == s.Pick?.Path));
                x.c.AddStaticText($"{BuildSender.Size(f.Bytes)}, {f.Written:yyyy-MM-dd}, in {Short(f.Folder, 22)}", x.dim, ElementBounds.Fixed(310, x.y + 4, W - 310, 22));
                x.y += 27;
            }
            Pager(x, pages, all.Count, "files");

            typedPath ??= sys.Cfg.ImportFolder;
            string key = x.Key("in");
            x.c.AddStaticText("Another folder or file", x.font, ElementBounds.Fixed(0, x.y + 4, 180, 22));
            x.c.AddTextInput(ElementBounds.Fixed(190, x.y, 300, 26), v => typedPath = v, CairoFont.TextInput(), key);
            x.c.AddSmallButton("Look", () => { s.Type(typedPath); return true; }, ElementBounds.Fixed(500, x.y, 90, 26));
            string typed = typedPath;
            x.after.Add(() => SingleComposer.GetTextInput(key)?.SetValue(typed, false));
            x.y += 36;

            if (s.Sending) x.c.AddSmallButton("Stop", () => { s.Stop(); return true; }, ElementBounds.Fixed(0, x.y, 160, 28));
            else if (s.Pick != null) x.c.AddSmallButton("Send to the server", () => { s.Send(); return true; }, ElementBounds.Fixed(0, x.y, 160, 28)).AsMain();
            x.c.AddDynamicText(s.Sending ? s.Progress() : "", CairoFont.WhiteSmallText().WithColor(FacetsLook.Mint), ElementBounds.Fixed(170, x.y + 5, W - 170, 22), "sending");
            if (!s.Sending) x.c.AddStaticText(s.Pick == null ? "Nothing is sent before you pick a file and press Send." : $"{Short(s.Pick.Name, 40)}. Nothing is built yet: you see it first.", x.dim, ElementBounds.Fixed(170, x.y + 6, W - 170, 22));
            x.y += 36;
            if (s.Error != null)
            {
                double h = 20 * Lines(s.Error, 76) + 4;
                x.c.AddStaticText(s.Error, CairoFont.WhiteSmallText().WithColor(new double[] { 1, 0.55, 0.45, 1 }), ElementBounds.Fixed(0, x.y, W, h));
                x.y += h + 4;
            }
        }

        /// <summary>The build is on the server: what it is, what to know before placing it, and on to the Paste tab.</summary>
        void Arrived(Ctx x, CuiUploadReply d)
        {
            string shown = d.Name.Substring(d.Name.LastIndexOf('/') + 1);
            x.c.AddStaticText($"{shown} is on the server", CairoFont.WhiteSmallText().WithColor(FacetsLook.Gold), ElementBounds.Fixed(0, x.y, W, 22)); x.y += 26;
            x.Text($"{d.SizeX} x {d.SizeY} x {d.SizeZ}, {d.Blocks:N0} blocks.");
            foreach (string line in new[] { d.Summary }.Concat(d.Warnings ?? new List<string>()).Where(l => !string.IsNullOrEmpty(l)))
            {
                bool warn = line != d.Summary;
                double h = 17 * Lines(line, 88) + 6;
                x.c.AddStaticText(line, warn ? CairoFont.WhiteDetailText().WithColor(new double[] { 1, 0.8, 0.45, 1 }) : x.dim, ElementBounds.Fixed(0, x.y, W, h));
                x.y += h;
            }
            x.y += 8;
            x.c.AddSmallButton("See its ghost", () => { ToPaste(d); SendPreview(PasteCommands(false), PastePlace(false)); return true; }, ElementBounds.Fixed(0, x.y, 160, 28)).AsMain();
            x.c.AddSmallButton("More choices", () => { ToPaste(d); return true; }, ElementBounds.Fixed(170, x.y, 140, 28));
            x.c.AddSmallButton("Send another", () => { sys.Sender.Choose(null); Recompose(); return true; }, ElementBounds.Fixed(320, x.y, 140, 28));
            x.y += 36;
            x.Text("The ghost shows where you stand, and no block is placed until you build it. More choices opens the Paste tab with this build picked: another spot, turn it, water and lava, speed.", 40, true);
        }

        /// <summary>The Paste tab with this build picked, where the player stands, preview on.</summary>
        void ToPaste(CuiUploadReply d)
        {
            pickPaste = d.Name; preview = true; spot = 2; rot = 0; search = ""; page = 0; Tab = TPaste;
            StandHere();
            Recompose();
        }
    }
}
