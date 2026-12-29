using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>The words after a // command: flags like -a or -bn (any order), a -m mask, and the rest.</summary>
    class SlashArgs
    {
        public readonly List<string> Words = new List<string>();
        public readonly HashSet<char> Flags = new HashSet<char>();
        public string MaskText;
        public string Error;

        /// <summary>flags: the letters this command knows. A letter in "values" takes the next word (only m, a mask).</summary>
        public SlashArgs(string text, string flags)
        {
            var t = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool open = true;
            for (int i = 0; i < t.Length; i++)
            {
                string w = t[i];
                if (open && w == "--") { open = false; continue; }
                if (!open || w.Length < 2 || w[0] != '-' || !char.IsLetter(w[1])) { Words.Add(w); continue; } // -5 is a number
                foreach (char c in w[1..])
                {
                    if (!flags.Contains(c)) { Error = $"-{c} is not an option here."; return; }
                    if (c != 'm') { Flags.Add(c); continue; }
                    if (++i >= t.Length) { Error = "-m needs a mask after it, e.g. -m stone."; return; }
                    MaskText = t[i];
                }
            }
        }

        public bool Has(char c) => Flags.Contains(c);
        public string this[int i] => i < Words.Count ? Words[i] : null;
        public int Count => Words.Count;
    }

    /// <summary>
    /// The // commands: WorldEdit's names, argument order and flags, on VAWE's engine. The game takes the slashes off a typed
    /// command, so they are registered under their name with one slash in front and WeGuard.cs hands "//name" to them.
    /// </summary>
    public partial class VaweSystem
    {
        class SlashCommand { public string Name, Usage, Text, Flags; public string[] Aliases; public bool Player, Tying; public System.Func<TextCommandCallingArgs, SlashArgs, TextCommandResult> Run; }
        readonly List<SlashCommand> slashCommands = new List<SlashCommand>();
        readonly Dictionary<string, long> sessionLimits = new Dictionary<string, long>();

        static string Uid(TextCommandCallingArgs a) => a.Caller.Player?.PlayerUID ?? "console";
        static TextCommandResult Ok(string s = "") => TextCommandResult.Success(s);
        static TextCommandResult No(string s) => TextCommandResult.Error(s);
        const string MarkFirst = "Mark an area first: //wand, then left click one corner and right click the other (or stand there and type //pos1 and //pos2).";

        void StartSlashCommands()
        {
            if (!cfg.SlashCommands) return;
            AddSlashCommands();
            bool hooked = StartWeGuard();
            foreach (var c in slashCommands)
                foreach (var name in new[] { c.Name }.Concat(c.Aliases ?? new string[0]))
                {
                    Register("/" + name, c);
                    // the hook is what tells //set from /set. Without it, take the plain name when nobody else has it
                    if ((!hooked || name is "brush" or "br") && sapi.ChatCommands.Get(name) == null) Register(name, c);
                }
            // plain /butcher too, but only once every mod has had its turn: one of them may bring its own
            sapi.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, () =>
            {
                if (sapi.ChatCommands.Get("butcher") == null) Register("butcher", slashCommands.First(c => c.Name == "butcher"));
            });
            StartBrushes();
        }

        void Register(string name, SlashCommand c)
        {
            try
            {
                var cmd = sapi.ChatCommands.Create(name).WithDescription(Plain($"VAWE: {c.Text} //{c.Name} {c.Usage}".Trim())).RequiresPrivilege(c.Tying ? cfg.GhostPrivilege : cfg.RequiredPrivilege)
                    .WithArgs(sapi.ChatCommands.Parsers.OptionalAll("options"));
                if (c.Player) cmd.RequiresPlayer();
                cmd.HandleWith(Said(a => RunSlash(c, a)));
            }
            catch (Exception e) { sapi.Logger.Warning($"[vawe] /{name} not registered: {e.Message}"); }
        }

        TextCommandResult RunSlash(SlashCommand c, TextCommandCallingArgs a)
        {
            if (c.Tying && a.Caller.Player is IServerPlayer pl && !MayTie(pl)) return No("You don't know how to do that.");
            var w = new SlashArgs(a.Parsers[0].IsMissing ? "" : (string)a[0], c.Flags ?? "");
            if (w.Error != null) return No($"{w.Error} Usage: //{c.Name} {c.Usage}");
            try { return c.Run(a, w) ?? No($"Usage: //{c.Name} {c.Usage}"); }
            catch (Exception e) { sapi.Logger.Error($"[vawe] //{c.Name}: {e}"); return No($"//{c.Name} failed: {e.Message}"); }
        }

        void Add(string names, string usage, string text, string flags, System.Func<TextCommandCallingArgs, SlashArgs, TextCommandResult> run, bool player = false, bool tying = false)
        {
            var n = names.Split(' ');
            slashCommands.Add(new SlashCommand { Name = n[0], Aliases = n[1..], Usage = usage, Text = text, Flags = flags, Run = run, Player = player, Tying = tying });
        }

        // ------------------------------------------------------------------ helpers

        static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

        /// <summary>The block the player stands in (internal y).</summary>
        static BlockPos Feet(TextCommandCallingArgs a) => a.Caller.Player?.Entity == null ? null : new BlockPos((int)Math.Floor(a.Caller.Player.Entity.Pos.X), (int)Math.Floor(a.Caller.Player.Entity.Pos.InternalY), (int)Math.Floor(a.Caller.Player.Entity.Pos.Z), 0);

        /// <summary>Where the player is, or for the console the middle of the bottom of its selection.</summary>
        BlockPos FeetOrSelection(TextCommandCallingArgs a)
        {
            var f = Feet(a);
            if (f != null) return f;
            var r = SelectedRegion(Uid(a));
            return r == null ? null : new BlockPos((r.Min.X + r.Max.X) / 2, r.Min.Y, (r.Min.Z + r.Max.Z) / 2, 0);
        }

        long SessionLimit(string uid) => sessionLimits.TryGetValue(uid ?? "console", out long n) ? n : -1;
        long SessionLimit(TextCommandCallingArgs a) => SessionLimit(Uid(a));
        bool HasSessionLimit(TextCommandCallingArgs a) => limitFree == 0 && SessionLimit(a) >= 0;
        string SessionLimitError(string uid, long blocks) => limitFree > 0 || SessionLimit(uid) < 0 || blocks <= SessionLimit(uid) ? null : $"That is {blocks:N0} blocks, more than the limit you set with //limit ({SessionLimit(uid):N0}). //limit -1 takes it off.";
        string SessionLimitError(TextCommandCallingArgs a, long blocks) => SessionLimitError(Uid(a), blocks);

        /// <summary>Runs something that queues jobs, and makes those jobs answer the short // way. "done" is said when they finish.</summary>
        TextCommandResult Edit(TextCommandCallingArgs a, string done, System.Func<TextCommandResult> run)
        {
            int first = nextJobId;
            var r = run();
            if (r.Status != EnumCommandStatus.Success) return r;
            foreach (var j in queue.Where(j => j.Id >= first)) { j.Slash = true; if (done != null) j.DoneText = done; }
            return Queued(first);
        }

        /// <summary>Nothing when it starts right away and is small (the "done" line follows at once), else one line that it is on its way.</summary>
        TextCommandResult Queued(int firstJob)
        {
            var mine = queue.Where(j => j.Id >= firstJob).ToList();
            if (mine.Count == 0) return Ok();
            int ahead = JobsAhead(firstJob);
            long total = mine.Max(j => j.Total);
            if (ahead > 0) return Ok($"Waiting for {WaitsFor(ahead)}. //cancel drops yours.");
            return total >= cfg.LightWhileBuildingBelow * 5 ? Ok($"Working on {total:N0} blocks. //cancel stops it.") : Ok();
        }

        string Pattern(TextCommandCallingArgs a, string text, out TextCommandResult error, bool replacing = false)
        {
            var p = ResolvePattern(a.Caller.Player, text, out string e, replacing);
            error = p == null ? No(e) : null;
            return p;
        }

        /// <summary>//set, //replace, //walls, //faces on the selection.</summary>
        TextCommandResult FillSelection(TextCommandCallingArgs a, string patternText, string maskText, int mode, string done, double? share = null, bool replacing = false)
        {
            if (SelectedRegion(Uid(a)) == null) return No(MarkFirst);
            var p = Pattern(a, patternText, out var err, replacing);
            if (p == null) return err;
            string m = null;
            if (maskText != null && (m = ResolveMask(a.Caller.Player, maskText, out string me)) == null) return No(me);
            // other spots each time, or a second //replace 003 036 20% would find nothing left to swap
            if (share is double sh && sh < 100) m += "&%" + sh.ToString(CultureInfo.InvariantCulture) + ":" + sapi.World.Rand.Next(1, int.MaxValue);
            return Edit(a, done + " " + Short(p), () => FillCore(a, p, m, null, mode));
        }

        static string Short(string pattern) => (pattern = pattern.Replace("~", "")).Length <= 60 ? pattern : pattern[..57] + "...";

        /// <summary>Direction words for one command: exactly one direction.</summary>
        Vec3i Direction(TextCommandCallingArgs a, string text, out string error)
        {
            var d = Directions(text, a.Caller.Player as IServerPlayer, out error);
            if (d == null) return null;
            if (d.Count == 1) return d[0];
            error = "One direction only here.";
            return null;
        }

        static string Name(Vec3i d) => d.Y > 0 ? "up" : d.Y < 0 ? "down" : d.X > 0 ? "east" : d.X < 0 ? "west" : d.Z > 0 ? "south" : "north";

        // ------------------------------------------------------------------ the list

        void AddSlashCommands()
        {
            // ---- select
            Add("wand", "", "Get the wand: left click marks the first corner, right click the second.", "", (a, w) => GiveWand(a), true, true);
            Add("pos1 1", "[x,y,z]", "First corner = where you stand.", "", (a, w) => Pos(a, w, true), false, true);
            Add("pos2 2", "[x,y,z]", "Second corner = where you stand.", "", (a, w) => Pos(a, w, false), false, true);
            Add("hpos1", "", "First corner = the block you look at.", "", (a, w) => HPos(a, true), true, true);
            Add("hpos2", "", "Second corner = the block you look at.", "", (a, w) => HPos(a, false), true, true);
            Add("sel desel deselect ;", "[cuboid|extend|cyl|sphere|ellipsoid|poly]", "Take the selection away, or pick its shape.", "", OnSel);
            Add("chunk", "", "Select the chunk you stand in, floor to sky.", "", OnChunk);
            Add("expand", "<amount|vert> [reverse] [direction]", "Make the selection bigger the way you look.", "", OnExpand);
            Add("contract", "<amount> [reverse] [direction]", "Make the selection smaller.", "", OnContract);
            Add("shift", "<amount> [direction]", "Move the selection (not the blocks).", "", OnShift);
            Add("outset", "[-hv] <amount>", "Make the selection bigger on every side.", "hv", (a, w) => OnInset(a, w, 1));
            Add("inset", "[-hv] <amount>", "Make the selection smaller on every side.", "hv", (a, w) => OnInset(a, w, -1));
            Add("size", "", "Size of the selection.", "", (a, w) => SizeOf(a));
            Add("count", "<mask>", "Count blocks in the selection.", "", (a, w) =>
            {
                if (w.Count == 0) return null;
                if (SelectedRegion(Uid(a)) == null) return No(MarkFirst);
                var m = ResolveMask(a.Caller.Player, string.Join(" ", w.Words), out string e);
                return m == null ? No(e) : Edit(a, null, () => FillCore(a, null, m, null));
            });
            Add("distr", "[page]", "What the selection is made of. Each block gets a short number to type instead of its name: //replace 003 036, or 003:2 for one variant.", "", OnDistr);
            Add("blocklist blocknumbers", "[words|number]", "Save the numbers of all blocks to a file, or find a block's number.", "", OnBlockList);

            // ---- levers
            Add("tie", "[-q] [seconds]", "Tie the selection to the lever you look at: pull it and the blocks vanish, pull it again and they are back. With seconds they come back by themselves. -q: no sparkle, no sound.", "q", OnTie, true, true);
            Add("untie", "", "Take the blocks off the lever you look at. They come back first.", "", OnUntie, true, true);
            Add("ties", "[show|hide <number>]", "List what is tied to levers.", "", OnTies, false, true);

            // ---- clipboard
            Add("copy", "[-e] [-m <mask>]", "Copy the selection, seen from where you stand.", "ebm", (a, w) => OnCopy(a, w, false));
            Add("cut", "[-e] [-m <mask>] [leave pattern]", "Copy the selection and clear it.", "ebm", (a, w) => OnCopy(a, w, true));
            Add("paste", "[-aeons] [-m <mask>]", "Paste where you stand. -a leaves out air, -o where it was copied, -s selects it, -n only selects, -e creatures too.", "aebonsm", OnSlashPaste);
            Add("rotate", "<degrees>", "Turn the clipboard: 90, 180 or 270 clockwise.", "", OnRotate);
            Add("flip", "[direction]", "Mirror the clipboard the way you look. \"up\" turns it upside down.", "", OnFlip);
            Add("clearclipboard", "", "Empty the clipboard.", "", (a, w) => { clipboards.Remove(Uid(a)); return Ok("Clipboard cleared."); });
            Add("schem schematic", "save [-f] <name> | load <name> | list [filter]", "Clipboard to a file and back.", "f", OnSchem);

            // ---- change blocks
            Add("set", "<pattern>", "Fill the selection.", "", (a, w) => w.Count != 1 ? null : FillSelection(a, w[0], null, 0, "Set to"));
            Add("replace re rep", "[mask] <pattern> [share%]", "Swap blocks in the selection (without a mask: everything but air). //replace 003 036 20% swaps a random fifth of them.", "", OnReplace);
            AddRestoneCommand();
            Add("walls", "<pattern>", "The four sides of the selection.", "", (a, w) => w.Count != 1 ? null : FillSelection(a, w[0], null, 1, "Walls of"));
            Add("outline faces", "<pattern>", "All six sides of the selection.", "", (a, w) => w.Count != 1 ? null : FillSelection(a, w[0], null, 2, "Outline of"));
            Add("overlay", "<pattern>", "One layer on top of the ground in the selection.", "", OnOverlay);
            Add("hollow", "[thickness] [pattern]", "Hollow out what is in the selection.", "", OnHollow);
            Add("center middle", "<pattern>", "Put a block in the middle of the selection.", "", OnCenter);

            // ---- move
            Add("move", "[-abes] [-m <mask>] [amount] [direction] [leave pattern]", "Move what is in the selection.", "aebsm", OnMove);
            Add("stack", "[-aers] [-m <mask>] [count] [direction]", "Repeat the selection the way you look.", "aebrsm", OnStack);

            // ---- shapes
            Add("cyl", "[-h] <pattern> <radius|n/s,e/w> [height]", "A cylinder where you stand.", "h", (a, w) => OnCyl(a, w, w.Has('h')));
            Add("hcyl", "<pattern> <radius|n/s,e/w> [height] [thickness]", "A hollow cylinder.", "", (a, w) => OnCyl(a, w, true));
            Add("sphere", "[-hr] <pattern> <radius|n/s,u/d,e/w>", "A sphere around you. -r stands it on your feet.", "hr", (a, w) => OnBall(a, w, w.Has('h')));
            Add("hsphere", "[-r] <pattern> <radius|n/s,u/d,e/w>", "A hollow sphere.", "r", (a, w) => OnBall(a, w, true));
            Add("pyramid", "[-h] <pattern> <size>", "A pyramid.", "h", (a, w) => OnPyramid(a, w, w.Has('h')));
            Add("hpyramid", "<pattern> <size>", "A hollow pyramid.", "", (a, w) => OnPyramid(a, w, true));
            Add("line", "[-h] <pattern> [thickness]", "A straight line between the two corners.", "h", (a, w) => OnLine(a, w, false));
            Add("curve spline", "[-h] <pattern> [thickness]", "A smooth curve through all marked points (//sel poly).", "h", (a, w) => OnLine(a, w, true));

            AddTerrainCommands();

            // ---- creatures
            AddButcherCommand();

            // ---- safety
            Add("undo", "[times]", "Take back your last edit.", "", (a, w) => OnSlashUndo(a, w, false));
            Add("redo", "[times]", "Do it again after //undo.", "", (a, w) => OnSlashUndo(a, w, true));
            Add("cancel", "", "Stop your running and waiting edits.", "", (a, w) => OnSlashCancel(a));
            Add("limit", "[blocks|-1]", "Refuse any edit of yours bigger than this.", "", (a, w) =>
            {
                if (w.Count == 0) return Ok(SessionLimit(a) >= 0 ? $"Your limit is {SessionLimit(a):N0} blocks per edit. //limit -1 takes it off." : "You have no limit set. Example: //limit 50000");
                if (!long.TryParse(w[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n)) return null;
                if (n < 0) { sessionLimits.Remove(Uid(a)); return Ok("Limit taken off."); }
                sessionLimits[Uid(a)] = n;
                return Ok($"Edits of yours over {n:N0} blocks are refused from now on.");
            });
            Add("mask gmask", "[mask]", "Only touch matching blocks in every edit. No mask = off.", "", (a, w) =>
            {
                if (w.Count == 0 || w[0].ToLowerInvariant() is "off" or "none") { globalMasks.Remove(Uid(a)); return Ok("Mask off."); }
                var m = MaskOf(a.Caller.Player, string.Join(" ", w.Words), out string e);
                if (m == null) return No(e);
                globalMasks[Uid(a)] = m;
                return Ok($"All your edits now only touch: {m.Text}. //mask turns it off.");
            });
            AddBrushCommands();
            // answered by the menus on the player's own PC (LevelFlight), so this one only runs without them
            Add("mcmode", "", "My Creative Mode on or off, for you alone: in creative, WASD keeps your height, Space and Shift go up and down, both together hang still and crouch, Tab flies twice as fast, Shift down to the ground to walk, double tap Space to fly, and you reach 6 blocks. Hold the button and glide: one stone for each block you pass. With a number, as in //mcmode 1.3, it sets your normal flying speed. Needs VAWE in your own Mods folder.", "",
                (a, w) => No("My Creative Mode runs on your own PC: put the VAWE zip in your own Mods folder too, then type //mcmode again."));
            // the same: BuilderLight answers it on the player's own PC
            Add("light", "[blocks|area|off]", "Let there be //light. A strong light around you that comes along, in creative and spectator, for building at night and in dark halls. It reaches 100 blocks; //light 200 sets another distance. //light area puts full daylight on the marked area and everything that stands on it, and stays there. //light again, or //light off, puts it out. Only you see it, no block changes. Needs VAWE in your own Mods folder.", "",
                (a, w) => No("The light runs on your own PC: put the VAWE zip in your own Mods folder too, then type //light again."));
            Add("help ?", "[command]", "This list, or one command in detail.", "", (a, w) =>
            {
                if (w.Count == 0) return Ok("VAWE's // commands work as in WorldEdit: " + string.Join(", ", slashCommands.Select(c => "//" + c.Name)) + ".\n//help <command> explains one.");
                string want = w[0].TrimStart('/').ToLowerInvariant();
                var c = slashCommands.FirstOrDefault(c => c.Name == want || c.Aliases.Contains(want));
                return c == null ? No($"No command called //{want}. //help lists them all.") : Ok($"//{c.Name} {c.Usage}\n{c.Text}" + (c.Aliases.Length > 0 ? "\nAlso: " + string.Join(", ", c.Aliases.Select(x => "//" + x)) : ""));
            });
        }

        // ------------------------------------------------------------------ select

        TextCommandResult GiveWand(TextCommandCallingArgs a)
        {
            var item = WandItem();
            if (item == null) return No("No magic wand item found in this game.");
            var stack = new ItemStack(item);
            if (!a.Caller.Player.InventoryManager.TryGiveItemstack(stack, true)) sapi.World.SpawnItemEntity(stack, a.Caller.Player.Entity.Pos.XYZ);
            return Ok("Left click: first corner. Right click: second corner.");
        }

        TextCommandResult Pos(TextCommandCallingArgs a, SlashArgs w, bool first)
        {
            var at = Feet(a);
            if (w.Count > 0)
            {
                var t = string.Join(",", w.Words).Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length != 3) return null;
                if (!Coords.TryParse(t, 0, a.Caller.Pos, SpawnOffset(), out at, out string e)) return No(e);
            }
            return at == null ? No("From the console, give the coordinates: x,y,z.") : Ok(Mark(Uid(a), at, first));
        }

        TextCommandResult HPos(TextCommandCallingArgs a, bool first)
        {
            var at = LookedAt(a.Caller.Player as IServerPlayer, 300);
            return at == null ? No("No block in sight.") : Ok(Mark(Uid(a), at, first));
        }

        TextCommandResult OnSel(TextCommandCallingArgs a, SlashArgs w)
        {
            string uid = Uid(a);
            var sel = SelectionOf(uid);
            if (w.Count == 0) { selections[uid] = sel = new Selection { Kind = sel.Kind }; SelectionChanged(uid, sel); return Ok("Selection cleared."); }
            SelKind? k = w[0].ToLowerInvariant() switch
            {
                "cuboid" or "box" or "cube" => SelKind.Cuboid,
                "extend" => SelKind.Extend,
                "cyl" or "cylinder" => SelKind.Cylinder,
                "sphere" => SelKind.Sphere,
                "ellipsoid" => SelKind.Ellipsoid,
                "poly" or "convex" or "hull" or "polyhedron" or "points" => SelKind.Points,
                _ => null,
            };
            if (k == null) return null;
            var now = new Selection { Kind = k.Value };
            var r = sel.Region();
            if (r != null && k != SelKind.Points)
            {
                // keep roughly the same area, as WorldEdit does
                now.P1 = r.Min.Copy(); now.P2 = r.Max.Copy();
                if (k is not (SelKind.Cuboid or SelKind.Extend))
                {
                    now.P1 = new BlockPos((r.Min.X + r.Max.X) / 2, k == SelKind.Cylinder ? r.Min.Y : (r.Min.Y + r.Max.Y) / 2, (r.Min.Z + r.Max.Z) / 2, 0); now.P2 = null;
                    now.RX = r.W / 2; now.RY = r.H / 2; now.RZ = r.L / 2;
                    if (k is SelKind.Cylinder) now.RX = now.RZ = Math.Max(now.RX, now.RZ);
                    if (k is SelKind.Sphere) now.RX = now.RY = now.RZ = Math.Max(now.RX, Math.Max(now.RY, now.RZ));
                    now.Y1 = r.Min.Y; now.Y2 = r.Max.Y; now.Sized = true;
                }
            }
            selections[uid] = now;
            SelectionChanged(uid, now);
            return Ok(k switch
            {
                SelKind.Cylinder => "Cylinder: left click the middle, right click for the radius and the height. //expand makes it wider or taller.",
                SelKind.Sphere => "Sphere: left click the middle, right click for the radius.",
                SelKind.Ellipsoid => "Ellipsoid: left click the middle, right click to stretch it.",
                SelKind.Extend => "Extending cuboid: left click starts, right click stretches it to there.",
                SelKind.Points => "Points: left click the first, right click each next one, then //curve.",
                _ => "Cuboid: left click one corner, right click the other.",
            });
        }

        TextCommandResult OnChunk(TextCommandCallingArgs a, SlashArgs w)
        {
            var f = Feet(a);
            if (f == null) return No("For players in the game.");
            int x = f.X / CS * CS, z = f.Z / CS * CS, lo = Dims.Base(f.Y);
            SelectRegion(Uid(a), Region.Box(new BlockPos(x, lo, z, 0), new BlockPos(x + CS - 1, lo + sapi.WorldManager.MapSizeY - 1, z + CS - 1, 0)));
            return SizeOf(a);
        }

        TextCommandResult Changed(TextCommandCallingArgs a, Selection sel, string error)
        {
            if (error != null) return No(error);
            SelectionChanged(Uid(a), sel);
            return SizeOf(a);
        }

        TextCommandResult SizeOf(TextCommandCallingArgs a)
        {
            var sel = Selected(Uid(a));
            var r = sel?.Region();
            if (r == null) return No(MarkFirst);
            string what = sel.Kind == SelKind.Points ? $"{sel.Points.Count} points inside " : sel.Kind is SelKind.Cuboid or SelKind.Extend ? "" : $"{Capital(sel.Name)}, radius {(sel.RX == sel.RZ && sel.Kind != SelKind.Ellipsoid ? sel.RX.ToString() : $"{sel.RX},{sel.RY},{sel.RZ}")}: ";
            return Ok($"{what}{r.W} x {r.H} x {r.L} = {r.Volume():N0} blocks, {Show(r.Min)} to {Show(r.Max)}.");
        }

        TextCommandResult OnExpand(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count == 0) return null;
            var sel = Selected(Uid(a));
            if (sel?.Region() == null) return No(MarkFirst);
            if (w[0].ToLowerInvariant() is "vert" or "vertical")
            {
                int all = sapi.WorldManager.MapSizeY;
                return sel.Kind is SelKind.Sphere or SelKind.Ellipsoid ? No("Not for a sphere.") : Changed(a, sel, Stretch(sel, new Vec3i(0, 1, 0), all, all));
            }
            return Sides(a, w, sel, (d, plus, minus) => Stretch(sel, d, plus, minus));
        }

        /// <summary>//contract 5 north takes 5 off the side away from north (as WorldEdit does), //contract 5 3 north also 3 off the north side.</summary>
        TextCommandResult OnContract(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count == 0) return null;
            var sel = Selected(Uid(a));
            if (sel?.Region() == null) return No(MarkFirst);
            return Sides(a, w, sel, (d, plus, minus) => Stretch(sel, d, -minus, -plus));
        }

        TextCommandResult Sides(TextCommandCallingArgs a, SlashArgs w, Selection sel, System.Func<Vec3i, int, int, string> change)
        {
            if (!Int(w[0], out int amount)) return null;
            int back = 0, at = 1;
            if (w.Count > 1 && Int(w[1], out back)) at = 2;
            var dirs = Directions(w[at], a.Caller.Player as IServerPlayer, out string e);
            if (dirs == null) return No(e);
            foreach (var d in dirs) if ((e = change(d, amount, back)) != null) break;
            return Changed(a, sel, e);
        }

        TextCommandResult OnShift(TextCommandCallingArgs a, SlashArgs w)
        {
            if (!Int(w[0], out int n)) return null;
            var sel = Selected(Uid(a));
            if (sel?.Region() == null) return No(MarkFirst);
            var dirs = Directions(w[1], a.Caller.Player as IServerPlayer, out string e);
            if (dirs == null) return No(e);
            foreach (var d in dirs) Shift(sel, d.X * n, d.Y * n, d.Z * n);
            return Changed(a, sel, null);
        }

        TextCommandResult OnInset(TextCommandCallingArgs a, SlashArgs w, int sign)
        {
            if (!Int(w[0], out int n)) return null;
            var sel = Selected(Uid(a));
            if (sel?.Region() == null) return No(MarkFirst);
            n *= sign;
            string e = null;
            bool sides = !w.Has('v'), upDown = !w.Has('h');
            if (sides)
            {
                e = Stretch(sel, new Vec3i(1, 0, 0), n, n);
                if (sel.Kind is not (SelKind.Cylinder or SelKind.Sphere)) e ??= Stretch(sel, new Vec3i(0, 0, 1), n, n);
            }
            if (upDown && !(sides && sel.Kind == SelKind.Sphere)) e ??= Stretch(sel, new Vec3i(0, 1, 0), n, n);
            return Changed(a, sel, e);
        }

        // ------------------------------------------------------------------ clipboard

        /// <summary>Null when the area may be copied.</summary>
        string CopyError(TextCommandCallingArgs a, Region r)
        {
            if (r.W > 1024 || r.H > 1024 || r.L > 1024) return "At most 1024 blocks each way.";
            return QueueLimitError(a) ?? BlockLimitError(Unlimited(a.Caller), r.BoxVolume, "That area");
        }

        TextCommandResult OnCopy(TextCommandCallingArgs a, SlashArgs w, bool cut)
        {
            var r = SelectedRegion(Uid(a));
            if (r == null) return No(MarkFirst);
            string err = CopyError(a, r) ?? (cut ? SessionLimitError(a, r.Volume()) : null);
            if (err != null) return No(err);
            BlockMask mask = null;
            if (w.MaskText != null && (mask = MaskOf(a.Caller.Player, w.MaskText, out err)) == null) return No(err);
            string leave = "air";
            if (cut && w.Count > 0 && (leave = Pattern(a, w[0], out var pe)) == null) return pe;
            var at = Feet(a) ?? r.Min;
            if (Dims.Of(at.Y) != Dims.Of(r.Min.Y)) return No("Your selection is in another world.");
            int first = nextJobId;
            QueueCopy(a, r, at, mask, w.Has('e'), out var clip);
            clipboards[Uid(a)] = clip;
            if (cut)
            {
                QueueRegionFill(a, r, BlockPattern.Parse(sapi.World, leave, out _), mask, "cut").DoneText = "Cut";
                GroupJobsFrom(first, "the cut");
            }
            return Queued(first);
        }

        Clip ClipOf(TextCommandCallingArgs a) => clipboards.TryGetValue(Uid(a), out var c) ? c : null;
        const string CopyFirst = "Your clipboard is empty. Mark an area and //copy it first (or //schem load a file).";

        TextCommandResult OnSlashPaste(TextCommandCallingArgs a, SlashArgs w)
        {
            var clip = ClipOf(a);
            if (clip == null) return No(CopyFirst);
            var at = w.Has('o') ? clip.Player : Feet(a) ?? SelectedRegion(Uid(a))?.Min;
            if (at == null) return No(w.Has('o') ? "This clipboard came from a file, so it has no original place." : "Stand where you want it.");
            string err = QueueLimitError(a);
            if (err != null) return No(err);
            var o = new PasteOptions { SkipAir = w.Has('a'), Entities = w.Has('e'), Select = w.Has('s'), OnlySelect = w.Has('n') };
            if (w.MaskText != null && (o.Source = MaskOf(a.Caller.Player, w.MaskText, out err)) == null) return No(err);
            int first = nextJobId;
            QueueClipPaste(a, clip.View(), at, o, "paste", $"Pasted at {Show(at)}");
            return Queued(first);
        }

        TextCommandResult OnRotate(TextCommandCallingArgs a, SlashArgs w)
        {
            var clip = ClipOf(a);
            if (clip == null) return No(CopyFirst);
            if (!double.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return null;
            if (w.Words.Skip(1).Any(x => !double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double o) || o != 0)) return No("Vintage Story blocks can only be turned around the upright axis: //rotate 90, 180 or 270.");
            if (d % 90 != 0) return No("Only quarter turns: 90, 180, 270 (or -90).");
            clip.Turn((int)(d % 360));
            return Ok($"The clipboard is turned by {d}. //paste puts it down that way.");
        }

        TextCommandResult OnFlip(TextCommandCallingArgs a, SlashArgs w)
        {
            var clip = ClipOf(a);
            if (clip == null) return No(CopyFirst);
            var d = Direction(a, w[0], out string e);
            if (d == null) return No(e);
            clip.Flip(d.X != 0 ? EnumAxis.X : d.Y != 0 ? EnumAxis.Y : EnumAxis.Z);
            string note = "";
            if (d.Y != 0 && clip.FlipY)
            {
                var stay = Mirrors.NotTurnedOver(sapi.World, clip.S);
                if (stay.Count > 0)
                    note = $" {stay.Sum(k => k.count):N0} of its blocks have no upside down piece and stay the right way up: {string.Join(", ", stay.Take(5).Select(k => $"{k.count:N0} {k.name}"))}{(stay.Count > 5 ? $" and {stay.Count - 5} more kinds" : "")}. //flip {w[0] ?? "up"} again takes the turn back.";
            }
            if (d.Y != 0 && Feet(a) is BlockPos feet)
            {
                // Turned over around your feet, like every WorldEdit does it: what stood on the ground now hangs below you.
                int below = -clip.View().Area().Min.Y;
                if (below > 0)
                {
                    int top = feet.Y % BlockPos.DimensionBoundary + clip.View().Area().Max.Y + below, room = sapi.WorldManager.MapSizeY - 1;
                    note += $" It now reaches {below:N0} blocks below your feet: fly up {below:N0} before you //paste, or it goes into the ground.";
                    if (top > room) note += $" On this ground it would stick out {top - room:N0} blocks above the top of the world.";
                }
            }
            return Ok($"The clipboard is mirrored {(d.Y != 0 ? "upside down" : d.X != 0 ? "east to west" : "north to south")}." + note);
        }

        TextCommandResult OnSchem(TextCommandCallingArgs a, SlashArgs w)
        {
            string sub = w[0]?.ToLowerInvariant();
            string name = string.Join(" ", w.Words.Skip(1));
            var pl = a.Caller.Player as IServerPlayer;
            switch (sub)
            {
                case "list": case "ls": case "all":
                    {
                        var files = Directory.EnumerateFiles(WorldEditFolder(), "*.*", SearchOption.AllDirectories)
                            .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Mc.McImport.IsMinecraftFile(f)).Select(f => Path.GetRelativePath(WorldEditFolder(), f).Replace('\\', '/'))
                            .Where(f => name.Length == 0 || f.Contains(name, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                        if (files.Count == 0) return Ok(name.Length == 0 ? "No schematics saved yet." : $"No schematic with '{name}' in its name.");
                        return Ok($"{files.Count} schematic(s):\n" + string.Join("\n", files.Take(40)) + (files.Count > 40 ? $"\n... and {files.Count - 40} more. //schem list <part of the name> narrows it down." : ""));
                    }
                case "load":
                    {
                        if (name.Length == 0) return null;
                        string path = ResolveSchematic(name, out string err);
                        if (path == null) return No(err);
                        var clip = new Clip { Name = name, Region = Region.Box(new BlockPos(0, 0, 0, 0), new BlockPos(0, 0, 0, 0)) };
                        clipboards[Uid(a)] = clip;
                        string uid = a.Caller.Player?.PlayerUID;
                        LoadClip(clip, path, uid, msg => Tell(new Job { OwnerUid = uid }, msg));
                        return Ok($"Reading {Path.GetFileName(path)}...");
                    }
                case "save":
                    {
                        if (name.Length == 0) return null;
                        var clip = ClipOf(a);
                        if (clip == null) return No(CopyFirst);
                        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
                        if (name.Contains("..") || Path.IsPathRooted(name) || name.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|', '\\' }) >= 0 || name.EndsWith("/")) return No("Use a plain file name.");
                        string path = Path.Combine(WorldEditFolder(), name + ".json");
                        if (File.Exists(path) && !w.Has('f')) return No($"{name} already exists. //schem save -f {name} writes over it.");
                        QueuePlan(a, "save " + name, j => PlanSave(j, clip.View(), path), JobKind.Copy);
                        return Ok();
                    }
            }
            return null;
        }

        // ------------------------------------------------------------------ move and stack

        TextCommandResult OnMove(TextCommandCallingArgs a, SlashArgs w)
        {
            var r = SelectedRegion(Uid(a));
            if (r == null) return No(MarkFirst);
            int n = 1, at = 0;
            if (w.Count > 0 && Int(w[0], out n)) at = 1; else n = 1;
            string dir = null;
            if (w.Count > at && Directions(w[at], a.Caller.Player as IServerPlayer, out _) != null) dir = w[at++];
            var d = Direction(a, dir, out string e);
            if (d == null) return No(e);
            string leave = "air";
            if (w.Count > at && (leave = Pattern(a, w[at], out var pe)) == null) return pe;
            if (w.Count > at + 1) return null;
            BlockMask mask = null;
            if (w.MaskText != null && (mask = MaskOf(a.Caller.Player, w.MaskText, out e)) == null) return No(e);
            if ((e = CopyError(a, r) ?? SessionLimitError(a, r.Volume())) != null) return No(e);

            int first = nextJobId;
            var copy = QueueCopy(a, r, r.Min, mask, w.Has('e'), out var clip);
            copy.Silent = true;
            QueueRegionFill(a, r, BlockPattern.Parse(sapi.World, leave, out _), mask, "move").Silent = true;
            var to = new BlockPos(r.Min.X + d.X * n, r.Min.Y + d.Y * n, r.Min.Z + d.Z * n, 0);
            QueueClipPaste(a, clip.View(), to, new PasteOptions { SkipAir = w.Has('a'), Entities = w.Has('e') }, "move", $"Moved {n} {Name(d)}");
            GroupJobsFrom(first, "the move");
            if (w.Has('s')) { var sel = Selected(Uid(a)); Shift(sel, d.X * n, d.Y * n, d.Z * n); SelectionChanged(Uid(a), sel); }
            return Queued(first);
        }

        TextCommandResult OnStack(TextCommandCallingArgs a, SlashArgs w)
        {
            var r = SelectedRegion(Uid(a));
            if (r == null) return No(MarkFirst);
            int n = 1, at = 0;
            if (w.Count > 0 && Int(w[0], out n)) at = 1; else n = 1;
            if (n < 1 || n > 10000) return No("Give a count of 1 or more.");
            if (w.Count > at + 1) return null;
            var d = Direction(a, w[at], out string e);
            if (d == null) return No(e);
            BlockMask mask = null;
            if (w.MaskText != null && (mask = MaskOf(a.Caller.Player, w.MaskText, out e)) == null) return No(e);
            long blocks = r.Volume() * n;
            if ((e = CopyError(a, r) ?? SessionLimitError(a, blocks) ?? BlockLimitError(Unlimited(a.Caller), blocks, "That stack")) != null) return No(e);
            var step = w.Has('r') ? new Vec3i(d.X, d.Y, d.Z) : new Vec3i(d.X * r.W, d.Y * r.H, d.Z * r.L);

            int first = nextJobId;
            QueueCopy(a, r, r.Min, mask, w.Has('e'), out var clip).Silent = true;
            // as many copies in one job as a schematic can hold: 1024 blocks each way and a few million in all
            int length = Math.Abs(d.X) * r.W + Math.Abs(d.Y) * r.H + Math.Abs(d.Z) * r.L, stride = Math.Abs(step.X + step.Y + step.Z);
            int per = (int)Math.Max(1, Math.Min((1024 - length) / stride + 1, 4000000 / Math.Max(1, r.BoxVolume)));
            for (int i = 0; i < n; i += per)
            {
                int copies = Math.Min(per, n - i);
                var from = new BlockPos(r.Min.X + step.X * i, r.Min.Y + step.Y * i, r.Min.Z + step.Z * i, 0);
                var job = QueueClipPaste(a, clip.View(), from, new PasteOptions { SkipAir = w.Has('a'), Entities = w.Has('e'), Step = step, Copies = copies }, "stack", $"Stacked {n} {Name(d)}");
                if (i + copies < n) job.Silent = true;
            }
            GroupJobsFrom(first, "the stack");
            if (w.Has('s')) { var sel = Selected(Uid(a)); Shift(sel, step.X * n, step.Y * n, step.Z * n); SelectionChanged(Uid(a), sel); }
            return Queued(first);
        }

        // ------------------------------------------------------------------ shapes

        TextCommandResult Shaped(TextCommandCallingArgs a, SlashArgs w, ShapeKind kind, bool hollow, string cmd, string usage, List<string> numbers, int up)
        {
            var p = Pattern(a, w[0], out var err);
            if (p == null) return err;
            if (a.Caller.Player == null)
            {
                var c = FeetOrSelection(a);
                if (c == null) return No(MarkFirst);
                numbers.AddRange(new[] { "==" + c.X, "==" + (c.Y + up), "==" + c.Z });
            }
            else numbers.AddRange(new[] { "~", "~" + up, "~" });
            return Edit(a, $"{Capital(kind == ShapeKind.Cylinder ? "cylinder" : kind == ShapeKind.Sphere ? "sphere" : "pyramid")} of {Short(p)}", () => ShapeCore(a, kind, hollow, cmd, usage, p, numbers.ToArray()));
        }

        TextCommandResult OnCyl(TextCommandCallingArgs a, SlashArgs w, bool hollow)
        {
            if (w.Count is < 2 or > 4) return null;
            int h = 1;
            if (w.Count > 2 && (!Int(w[2], out h) || h == 0)) return null;
            var n = new List<string> { w[1], Math.Abs(h).ToString() };
            if (hollow && w.Count > 3) n.Add(w[3]);
            return Shaped(a, w, ShapeKind.Cylinder, hollow, hollow ? "hcyl" : "cyl", hollow ? "//hcyl <pattern> <radius> [height] [thickness]" : "//cyl [-h] <pattern> <radius> [height]", n, h < 0 ? h + 1 : 0);
        }

        TextCommandResult OnBall(TextCommandCallingArgs a, SlashArgs w, bool hollow)
        {
            if (w.Count != 2) return null;
            int up = 0;
            if (w.Has('r'))
            {
                var t = w[1].Split(',');
                if (!double.TryParse(t[t.Length == 3 ? 1 : 0], NumberStyles.Float, CultureInfo.InvariantCulture, out double ry)) return null;
                up = (int)Math.Ceiling(ry);
            }
            return Shaped(a, w, ShapeKind.Sphere, hollow, hollow ? "hsphere" : "sphere", $"//{(hollow ? "hsphere" : "sphere")} <pattern> <radius>", new List<string> { w[1] }, up);
        }

        TextCommandResult OnPyramid(TextCommandCallingArgs a, SlashArgs w, bool hollow)
            => w.Count != 2 ? null : Shaped(a, w, ShapeKind.Pyramid, hollow, hollow ? "hpyramid" : "pyramid", $"//{(hollow ? "hpyramid" : "pyramid")} <pattern> <size>", new List<string> { w[1] }, 0);

        // ------------------------------------------------------------------ safety

        TextCommandResult OnSlashUndo(TextCommandCallingArgs a, SlashArgs w, bool redo)
        {
            int n = 1;
            if (w.Count > 0 && (!Int(w[0], out n) || n < 1)) return null;
            if (redo && !cfg.RedoEnabled) return No("Redo is turned off on this server (RedoEnabled in vawe.json).");
            string uid = a.Caller.Player?.PlayerUID;
            if (!redo && UndoWaits(uid) is string wait) return Ok(wait);
            string also = !redo && DropPreview(uid) is Job p ? $"Dropped preview #{p.Id} too." : null;
            var units = (redo ? redoRecords : undoRecords).Where(r => r.OwnerUid == uid).Select(UndoUnit).Distinct().Count();
            // an edit that still runs or waits counts too: its undo takes its turn after it
            units += (current != null && Undoable(current, uid, redo) ? 1 : 0) + queue.Where(j => Undoable(j, uid, redo)).Select(j => j.Group != 0 ? j.Group : j.Id).Distinct().Count();
            n = Math.Min(n, Math.Max(1, units));
            int first = nextJobId;
            for (int i = 0; i < n; i++) QueuePlan(a, redo ? "redo" : "undo", j => PlanUndo(j, redo), JobKind.Undo).AskedMs = sapi.World.ElapsedMilliseconds;
            var r = Queued(first);
            return also == null ? r : Ok((also + " " + r.StatusMessage).Trim());
        }

        static bool Undoable(Job j, string uid, bool redo) => j.OwnerUid == uid && (redo ? j.Kind == JobKind.Undo && !j.Redo : j.Kind is JobKind.Paste or JobKind.Fill || j.Kind == JobKind.Undo && j.Redo);

        TextCommandResult OnSlashCancel(TextCommandCallingArgs a)
        {
            string uid = a.Caller.Player?.PlayerUID;
            var held = DropPreview(uid);
            var mine = queue.Where(j => j.OwnerUid == uid && !(j.Kind is JobKind.Relight or JobKind.Liquids)).ToList();
            foreach (var j in mine) RemoveFromQueue(j);
            bool running = current != null && current.OwnerUid == uid && !(current.Kind is JobKind.Relight or JobKind.Liquids);
            string label = current?.Label; bool undo = running && current.Undo != null;
            if (running) FinishJob(current, cancelled: true);
            if (!running && mine.Count == 0) return Ok(held != null ? $"Dropped preview #{held.Id} ({held.Label})." : "You have nothing running.");
            return Ok((running ? $"Stopped {label}." + (undo ? " //undo puts back what it changed." : "") : "") + (mine.Count > 0 ? $" {mine.Count} waiting edit(s) dropped." : ""));
        }
    }
}
