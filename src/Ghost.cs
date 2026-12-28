using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Config;
using Vintagestory.API.Client;
using Vintagestory.API.Server;
using Vawe.Cui;

namespace Vawe
{
    /// <summary>What a player asked for with /vawe ghost: kept across restarts.</summary>
    public class GhostSpec
    {
        public string Owner, OwnerName, File;
        public int X, Y, Z, Rot;
        public string Mirror;
        /// <summary>-1 = the lowest layer with work left (auto), -2 = all layers, else the layer number from the bottom (0 = lowest).</summary>
        public int Layer = -1;
    }

    /// <summary>
    /// A build-by-hand blueprint: a schematic laid out in the world as a ghost, nothing placed. VAWE compares it
    /// with the world a little every tick and keeps count of what is placed, missing, wrong or turned the wrong way.
    /// </summary>
    class GhostPlan
    {
        public GhostSpec Spec;
        public string Label;
        public bool Ready;
        public string Error;
        public int SizeX, SizeY, SizeZ;
        public uint[] Rel;          // x | z << 10 | y << 20 from the origin, sorted bottom layer first
        public int[] Ids;           // block id wanted there
        public int[] Mat;           // index into Mats
        public byte[] State;        // see Ghosts.Unknown..Turned
        public int[] LayerStart;    // first entry of each layer (SizeY + 1 long)
        public int[] LayerOpen;     // entries per layer that are not done (unknown counts as open)
        public List<GhostMaterial> Mats = new List<GhostMaterial>();
        public int[] Count = new int[5];
        public int LiquidsSkipped, CutOff;
        public int ScanCursor;      // the slow pass over the whole build
        public int LayerCursor;
        public int ShownLayer = -1; // the layer the overlay shows (resolved from Spec.Layer)
        public int Seq;             // bumps when something the overlay shows changed
        public int SentSeq = -1, ShellSentSeq = -1;
        public int ShellPart, ShellParts;
        public Dictionary<uint, byte[]> Looks; // what the shell's blocks look like, where that is stored with them
        public List<int> Shell;     // entry indexes of the outer surface, nearest the owner first (for the CUI ghost)
        public (int x, int y, int z, int id)? Next;
        public double LastHighlightMs;
        public string HighlightKey = "";
        public int LastScanTotalMs;
        public bool FullPassDone;
    }

    class GhostMaterial
    {
        public string Code, Name;
        public int Need, Missing;
        public bool IsBlock;
    }

    public partial class VaweSystem
    {
        internal const byte GUnknown = 0, GDone = 1, GMissing = 2, GWrong = 3, GTurned = 4;
        const int SlotGhostMissing = 9704, SlotGhostWrong = 9705, SlotGhostNext = 9706;

        readonly Dictionary<string, GhostSpec> ghostSpecs = new Dictionary<string, GhostSpec>();
        readonly Dictionary<string, GhostPlan> ghostPlans = new Dictionary<string, GhostPlan>();
        Dictionary<int, (string code, string name, bool isBlock)> ghostItemOf = new Dictionary<int, (string, string, bool)>();

        string GhostFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweGhosts"), Safe(sapi.World.SavegameIdentifier) + ".json");

        void StartGhosts()
        {
            try
            {
                var f = GhostFile();
                if (File.Exists(f))
                    foreach (var s in JsonConvert.DeserializeObject<List<GhostSpec>>(File.ReadAllText(f)) ?? new List<GhostSpec>())
                        if (s?.Owner != null) ghostSpecs[s.Owner] = s;
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] could not read the ghost list: " + e.Message); }
            sapi.Event.PlayerJoin += pl => { if (ghostSpecs.TryGetValue(pl.PlayerUID, out var s) && !ghostPlans.ContainsKey(pl.PlayerUID)) LoadGhost(s); };
            sapi.Event.PlayerDisconnect += pl => { ghostPlans.Remove(pl.PlayerUID); }; // the spec stays; the blocks list is read again on return
            sapi.Event.RegisterGameTickListener(_ => GhostTick(), Math.Max(50, cfg.GhostTickMs));
            foreach (var pl in sapi.World.AllOnlinePlayers) if (ghostSpecs.TryGetValue(pl.PlayerUID, out var s)) LoadGhost(s);
            if (ghostSpecs.TryGetValue("console", out var cs)) LoadGhost(cs);
        }

        void SaveGhosts()
        {
            try
            {
                var f = GhostFile();
                File.WriteAllText(f + ".tmp", JsonConvert.SerializeObject(ghostSpecs.Values.ToList(), Formatting.Indented));
                File.Copy(f + ".tmp", f, true); File.Delete(f + ".tmp");
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] could not save the ghost list: " + e.Message); }
        }

        // ------------------------------------------------------------------ commands

        TextCommandResult OnGhost(TextCommandCallingArgs args)
        {
            var pl = args.Caller.Player as IServerPlayer;
            string uid = pl?.PlayerUID ?? "console"; // the console may keep one ghost too (to check a build against its file)
            var t = args.Parsers[0].IsMissing ? new string[0] : ((string)args[0]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            ghostPlans.TryGetValue(uid, out var plan);
            string w = t.Length > 0 ? t[0].ToLowerInvariant() : "";

            if (w == "list") return TextCommandResult.Success(GhostList());
            if (w == "" || w == "progress") return plan != null ? TextCommandResult.Success(GhostProgress(plan, pl)) : TextCommandResult.Success(GhostUsage());
            if (w == "off" || w == "remove" || w == "clear")
            {
                if (!ghostSpecs.Remove(uid)) return TextCommandResult.Success("You have no ghost.");
                ghostPlans.Remove(uid);
                ClearGhostHighlights(pl);
                SendGhostOff(pl);
                SaveGhosts();
                return TextCommandResult.Success("Ghost removed (nothing in the world changed).");
            }
            if (w == "layer" || w == "next" || w == "prev" || w == "up" || w == "down")
            {
                if (plan == null || !plan.Ready) return TextCommandResult.Error(plan == null ? "You have no ghost. /vawe ghost <file> places one." : "Your ghost is still being read, try again in a moment.");
                int cur = plan.ShownLayer < 0 ? 0 : plan.ShownLayer;
                if (w == "next" || w == "up") plan.Spec.Layer = Math.Min(plan.SizeY - 1, cur + 1);
                else if (w == "prev" || w == "down") plan.Spec.Layer = Math.Max(0, cur - 1);
                else
                {
                    string v = t.Length > 1 ? t[1].ToLowerInvariant() : "";
                    if (v == "all") plan.Spec.Layer = -2;
                    else if (v == "auto" || v == "") plan.Spec.Layer = -1;
                    else if (int.TryParse(v, out int n) && n >= 1 && n <= plan.SizeY) plan.Spec.Layer = n - 1;
                    else return TextCommandResult.Error($"Layer is 1 (bottom) to {plan.SizeY} (top), all, or auto (the lowest one with work left).");
                }
                ResolveLayer(plan); plan.LayerCursor = 0; plan.Seq++; plan.HighlightKey = "";
                SaveGhosts();
                return TextCommandResult.Success(LayerLine(plan));
            }
            if (w == "materials") return OnMaterialsFor(pl, plan);

            // /vawe ghost <file> [x y z] [rotation] [mirror:x|z]
            string file = t[0];
            string path = ResolveSchematic(file, out string err);
            if (path == null) return TextCommandResult.Error(err);
            var rest = t.Skip(1).ToArray();
            string mirror = null;
            var mw = rest.FirstOrDefault(x => x.StartsWith("mirror:", StringComparison.OrdinalIgnoreCase));
            if (mw != null)
            {
                if (!VaweExtras.TryParseAxis(mw[7..], out var ax)) return TextCommandResult.Error("mirror: takes x, y or z, e.g. mirror:x");
                mirror = ax.ToString().ToLowerInvariant();
                rest = rest.Where(x => x != mw).ToArray();
            }
            BlockPos at;
            int ri = 0;
            if (rest.Length >= 3)
            {
                if (!Coords.TryParse(rest, 0, args.Caller.Pos, SpawnOffset(), out at, out string cerr)) return TextCommandResult.Error(cerr + " Usage: " + GhostUsage());
                ri = 3;
            }
            else
            {
                var ws = GetWorldEditMarks(uid);
                if (args.Caller.Pos == null && uid == "console") return TextCommandResult.Error("From the console, give x y z: " + GhostUsage());
                at = ws.start != null ? Dims.Flat(ws.start) : Dims.Flat(args.Caller.Pos.AsBlockPos);
            }
            int rot = 0;
            if (rest.Length > ri && (!int.TryParse(rest[ri], out rot) || rot % 90 != 0)) return TextCommandResult.Error("Rotation must be 0, 90, 180 or 270.");
            rot = ((rot % 360) + 360) % 360;
            if (at.X < 0 || at.Z < 0 || at.X >= Dims.Width(at.Y, sapi.WorldManager.MapSizeX) || at.Z >= Dims.Width(at.Y, sapi.WorldManager.MapSizeZ)) return TextCommandResult.Error($"{Show(at)} is outside the world.");

            var spec = new GhostSpec { Owner = uid, OwnerName = pl?.PlayerName ?? "Console", File = Path.GetRelativePath(WorldEditFolder(), path).Replace('\\', '/'), X = at.X, Y = at.Y, Z = at.Z, Rot = rot, Mirror = mirror };
            ghostSpecs[uid] = spec;
            ClearGhostHighlights(pl);
            SaveGhosts();
            LoadGhost(spec);
            return TextCommandResult.Success($"Ghost of {Path.GetFileNameWithoutExtension(path)} placed at {Show(at)}" + (rot != 0 ? $", turned {rot}" : "") + (mirror != null ? $", mirrored {mirror}" : "")
                + ". Nothing is built: it shows you what goes where. /vawe ghost progress, /vawe materials ghost, /vawe ghost layer <n>, /vawe ghost off.");
        }

        string GhostUsage() => "/vawe ghost <file> [x y z] [rotation] [mirror:x|z] lays a build out as a ghost to build by hand (nothing is placed); then /vawe ghost progress | layer <n>|all|auto | next | prev | off | list, and /vawe materials ghost.";

        string GhostList()
        {
            if (ghostSpecs.Count == 0) return "No ghosts on this server.";
            return $"{ghostSpecs.Count} ghost(s): " + string.Join("; ", ghostSpecs.Values.Select(s =>
            {
                string prog = ghostPlans.TryGetValue(s.Owner, out var p) && p.Ready ? $", {Pct(p.Count[GDone] + p.Count[GTurned], p.Rel.Length)}% placed" : "";
                return $"{s.OwnerName}: {Path.GetFileNameWithoutExtension(s.File)} at {Show(new BlockPos(s.X, s.Y, s.Z))}{prog}";
            }));
        }

        static int Pct(long a, long b) => b <= 0 ? 0 : (int)Math.Floor(100.0 * a / b);

        string GhostProgress(GhostPlan p, IServerPlayer pl)
        {
            if (p.Error != null) return "Your ghost could not be read: " + p.Error;
            if (!p.Ready) return $"Your ghost of {p.Label} is still being read.";
            int total = p.Rel.Length;
            int placed = p.Count[GDone] + p.Count[GTurned];
            var s = $"Ghost {p.Label}: {placed:N0} of {total:N0} blocks placed ({Pct(placed, total)}%)";
            if (p.Count[GTurned] > 0) s += $" ({p.Count[GTurned]:N0} of them a different way round, or joined to neighbours differently: orange)";
            if (p.Count[GWrong] > 0) s += $", {p.Count[GWrong]:N0} wrong block(s) in the way (red)";
            if (p.Count[GUnknown] > 0) s += $", {p.Count[GUnknown]:N0} not checked yet (too far away to load)";
            s += ". " + LayerLine(p);
            if (p.Next != null) { var n = p.Next.Value; s += $" Next: {BlockName(n.id)} at {Show(new BlockPos(n.x, n.y, n.z))}."; }
            if (p.LiquidsSkipped > 0) s += $" ({p.LiquidsSkipped:N0} liquid blocks in the file are left out.)";
            return s;
        }

        string LayerLine(GhostPlan p)
        {
            if (p.ShownLayer < 0) return $"Showing all {p.SizeY} layers.";
            int l = p.ShownLayer;
            int open = p.LayerOpen[l], n = p.LayerStart[l + 1] - p.LayerStart[l];
            return $"Layer {l + 1} of {p.SizeY} (y {p.Spec.Y + l}){(p.Spec.Layer == -1 ? ", picked for you" : "")}: {n - open:N0} of {n:N0} done.";
        }

        string BlockName(int id)
        {
            var b = sapi.World.GetBlock(id);
            if (b == null) return "?";
            var it = ItemFor(b, null);
            return it.name;
        }

        TextCommandResult OnMaterials(TextCommandCallingArgs args)
        {
            var pl = args.Caller.Player as IServerPlayer;
            string what = args.Parsers[0].IsMissing ? "" : ((string)args[0]).Trim();
            ghostPlans.TryGetValue(pl?.PlayerUID ?? "console", out var plan);
            if (what == "" || what.Equals("ghost", StringComparison.OrdinalIgnoreCase))
            {
                if (plan == null) return what == "" ? TextCommandResult.Success("/vawe materials <file> lists the blocks a build needs; /vawe materials ghost lists what your ghost still needs and what you have.") : TextCommandResult.Error("You have no ghost. /vawe ghost <file> places one.");
                return OnMaterialsFor(pl, plan);
            }
            string path = ResolveSchematic(what.Split(' ')[0], out string err);
            if (path == null) return TextCommandResult.Error(err);
            // Read off the main thread; the answer comes as a message
            var caller = args.Caller;
            Task.Run(() =>
            {
                string text;
                try
                {
                    var job = new Job { Origin = new BlockPos(0, 0, 0), Liquids = 0 };
                    PrepareSchematic(job, path, 0, int.MaxValue, int.MaxValue, int.MaxValue);
                    if (job.LoadError != null) text = "Could not read " + Path.GetFileName(path) + ": " + job.LoadError;
                    else
                    {
                        var counts = new Dictionary<int, int>();
                        foreach (var bid in job.Schem.BlockIds)
                            if (job.Map.TryGetValue(bid, out var b) && b != null && b.BlockId != 0 && !IsLiquid(b)) counts[b.BlockId] = counts.GetValueOrDefault(b.BlockId) + 1;
                        text = null;
                        var done = counts;
                        sapi.Event.EnqueueMainThreadTask(() =>
                        {
                            var byItem = new Dictionary<string, (string name, int n)>();
                            foreach (var kv in done)
                            {
                                var it = ItemFor(sapi.World.GetBlock(kv.Key), null);
                                var cur = byItem.GetValueOrDefault(it.code);
                                byItem[it.code] = (it.name, cur.n + kv.Value);
                            }
                            var lines = byItem.OrderByDescending(kv => kv.Value.n).ToList();
                            long sum = lines.Sum(l => (long)l.Value.n);
                            var shown = lines.Take(cfg.MaterialsShown).Select(l => $"{l.Value.n:N0} {l.Value.name}");
                            Reply(caller, $"{Path.GetFileNameWithoutExtension(path)} needs {sum:N0} blocks of {lines.Count} kinds: " + string.Join(", ", shown) + (lines.Count > cfg.MaterialsShown ? $", and {lines.Count - cfg.MaterialsShown} more kinds." : "."), false);
                        }, "vawe-materials");
                    }
                }
                catch (Exception e) { text = "Could not read " + Path.GetFileName(path) + ": " + e.Message; }
                if (text != null) sapi.Event.EnqueueMainThreadTask(() => Reply(caller, text, true), "vawe-materials");
            });
            return TextCommandResult.Success($"Counting the blocks in {Path.GetFileName(path)}...");
        }

        void Reply(Caller caller, string text, bool error)
        {
            if (caller.Player is IServerPlayer sp) sp.SendMessage(GlobalConstants.GeneralChatGroup, Plain(text), error ? EnumChatType.CommandError : EnumChatType.Notification);
            else sapi.Logger.Notification(text);
        }

        TextCommandResult OnMaterialsFor(IServerPlayer pl, GhostPlan plan)
        {
            if (plan == null) return TextCommandResult.Error("You have no ghost. /vawe ghost <file> places one.");
            if (!plan.Ready) return TextCommandResult.Error(plan.Error ?? "Your ghost is still being read, try again in a moment.");
            var have = InventoryCounts(pl);
            var lines = plan.Mats.Where(m => m.Missing > 0).OrderByDescending(m => m.Missing).ToList();
            if (lines.Count == 0) return TextCommandResult.Success(plan.Count[GUnknown] > 0 ? "Nothing missing in the part VAWE could check; some of the build is too far away to check." : "Nothing missing: the ghost is all built!");
            var shown = lines.Take(cfg.MaterialsShown).Select(m =>
            {
                int h = have.GetValueOrDefault(m.Code);
                int get = Math.Max(0, m.Missing - h);
                return $"{m.Name}: {m.Missing:N0} to place, you have {h:N0}" + (get > 0 ? $", get {get:N0} more" : " (enough)");
            });
            return TextCommandResult.Success($"Still to place for {plan.Label} ({lines.Sum(m => (long)m.Missing):N0} blocks): " + string.Join("; ", shown) + (lines.Count > cfg.MaterialsShown ? $"; and {lines.Count - cfg.MaterialsShown} more kinds." : "."));
        }

        static Dictionary<string, int> InventoryCounts(IPlayer pl)
        {
            var d = new Dictionary<string, int>();
            try
            {
                foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                {
                    var inv = pl.InventoryManager.GetOwnInventory(name);
                    if (inv == null) continue;
                    foreach (var slot in inv)
                    {
                        var st = slot?.Itemstack;
                        if (st?.Collectible?.Code == null) continue;
                        string k = st.Collectible.Code.ToString();
                        d[k] = d.GetValueOrDefault(k) + st.StackSize;
                    }
                }
            }
            catch { }
            return d;
        }

        /// <summary>The item a player needs in hand to place this block (what middle-click picks), and its name.</summary>
        (string code, string name, bool isBlock) ItemFor(Block b, BlockPos pos)
        {
            if (b == null) return ("?", "?", true);
            if (ghostItemOf.TryGetValue(b.BlockId, out var hit)) return hit;
            ItemStack st = null;
            try { st = b.OnPickBlock(sapi.World, pos ?? new BlockPos(0, 1, 0)); } catch { }
            st ??= new ItemStack(b);
            string name;
            try { name = st.GetName(); } catch { name = b.Code.ToShortString(); }
            if (string.IsNullOrWhiteSpace(name)) name = b.Code.ToShortString();
            var r = (st.Collectible?.Code?.ToString() ?? b.Code.ToString(), name, st.Class == EnumItemClass.Block);
            ghostItemOf[b.BlockId] = r;
            return r;
        }

        // ------------------------------------------------------------------ reading the file

        void LoadGhost(GhostSpec spec)
        {
            var plan = new GhostPlan { Spec = spec, Label = Path.GetFileNameWithoutExtension(spec.File) };
            ghostPlans[spec.Owner] = plan;
            string path = Path.Combine(WorldEditFolder(), spec.File);
            if (!File.Exists(path)) { plan.Error = $"the file {spec.File} is gone from the WorldEdit folder"; return; }
            int mapX = Dims.Width(spec.Y, sapi.WorldManager.MapSizeX), mapY = sapi.WorldManager.MapSizeY, mapZ = Dims.Width(spec.Y, sapi.WorldManager.MapSizeZ);
            EnumAxis? mirror = spec.Mirror == null ? null : VaweExtras.TryParseAxis(spec.Mirror, out var ax) ? ax : null;
            Task.Run(() =>
            {
                var job = new Job { Origin = new BlockPos(spec.X, spec.Y, spec.Z), Mirror = mirror, Liquids = 0 };
                try { PrepareSchematic(job, path, spec.Rot, mapX, mapY, mapZ); }
                catch (Exception e) { job.LoadError = e.Message; }
                if (job.LoadError != null) { plan.Error = job.LoadError; return; }
                var schem = job.Schem;
                uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
                var list = new List<(uint rel, int id)>(schem.Indices.Count);
                int liquids = 0, cut = 0;
                for (int i = 0; i < schem.Indices.Count; i++)
                {
                    if (!job.Map.TryGetValue(schem.BlockIds[i], out var b) || b == null || b.BlockId == 0) continue;
                    if (IsLiquid(b)) { liquids++; continue; }
                    uint idx = schem.Indices[i];
                    int x = (int)(idx & mask), y = (int)((idx >> 20) & mask), z = (int)((idx >> 10) & mask);
                    if (spec.X + x >= mapX || spec.Y + y >= Dims.Base(spec.Y) + mapY || spec.Z + z >= mapZ || spec.Y + y < Dims.Base(spec.Y)) { cut++; continue; }
                    list.Add(((uint)x | ((uint)z << 10) | ((uint)y << 20), b.BlockId));
                }
                if (list.Count > cfg.GhostMaxBlocks) { plan.Error = $"{list.Count:N0} blocks is more than a ghost may hold (GhostMaxBlocks {cfg.GhostMaxBlocks:N0})"; return; }
                list.Sort((a, b) => a.rel.CompareTo(b.rel)); // y is the top bits: bottom layer first
                int sy = Math.Max(1, schem.SizeY);
                var p = plan;
                p.SizeX = schem.SizeX; p.SizeY = sy; p.SizeZ = schem.SizeZ;
                p.Rel = list.Select(e => e.rel).ToArray();
                p.Ids = list.Select(e => e.id).ToArray();
                p.State = new byte[p.Rel.Length];
                p.Mat = new int[p.Rel.Length];
                p.LayerStart = new int[sy + 1];
                p.LayerOpen = new int[sy];
                int li = 0;
                for (int l = 0; l <= sy; l++)
                {
                    while (li < p.Rel.Length && (int)(p.Rel[li] >> 20) < l) li++;
                    p.LayerStart[l] = li;
                }
                for (int l = 0; l < sy; l++) p.LayerOpen[l] = p.LayerStart[l + 1] - p.LayerStart[l];
                p.Count[GUnknown] = p.Rel.Length;
                p.LiquidsSkipped = liquids; p.CutOff = cut;
                p.Shell = ShellOf(p);
                p.Looks = GhostLooks(schem, p.Shell.Select(i => (p.Rel[i], p.Ids[i])));
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (!ghostPlans.TryGetValue(spec.Owner, out var live) || live != p) return; // replaced meanwhile
                    // materials: by the item you place it with
                    var matIndex = new Dictionary<string, int>();
                    var idToMat = new Dictionary<int, int>();
                    for (int i = 0; i < p.Ids.Length; i++)
                    {
                        if (!idToMat.TryGetValue(p.Ids[i], out int m))
                        {
                            var it = ItemFor(sapi.World.GetBlock(p.Ids[i]), null);
                            if (!matIndex.TryGetValue(it.code, out m)) { m = p.Mats.Count; matIndex[it.code] = m; p.Mats.Add(new GhostMaterial { Code = it.code, Name = it.name, IsBlock = it.isBlock }); }
                            idToMat[p.Ids[i]] = m;
                        }
                        p.Mat[i] = m;
                        p.Mats[m].Need++;
                    }
                    p.Ready = true;
                    ResolveLayer(p);
                    p.Seq++;
                    var owner = sapi.World.PlayerByUid(spec.Owner) as IServerPlayer;
                    if (p.CutOff > 0) owner?.SendMessage(GlobalConstants.GeneralChatGroup, $"Ghost {p.Label}: {p.CutOff:N0} blocks are outside the world and left out.", EnumChatType.Notification);
                    if (owner != null) ExpectAnomalies(spec.Owner, job.Minecraft, schem.BlockCodes?.Values, "ghost " + p.Label); // once: ghosts come back after every restart
                }, "vawe-ghost");
            });
        }

        /// <summary>Entries with at least one side not covered by another ghost block: what you see from outside.</summary>
        static List<int> ShellOf(GhostPlan p)
        {
            var at = new Dictionary<uint, int>(p.Rel.Length);
            for (int i = 0; i < p.Rel.Length; i++) at[p.Rel[i]] = i;
            var shell = new List<int>();
            for (int i = 0; i < p.Rel.Length; i++)
            {
                uint r = p.Rel[i];
                int x = (int)(r & 0x3ff), z = (int)((r >> 10) & 0x3ff), y = (int)(r >> 20);
                bool Has(int dx, int dy, int dz)
                {
                    int nx = x + dx, ny = y + dy, nz = z + dz;
                    if (nx < 0 || ny < 0 || nz < 0 || nx > 0x3ff || nz > 0x3ff || ny > 0x3ff) return false;
                    return at.ContainsKey((uint)nx | ((uint)nz << 10) | ((uint)ny << 20));
                }
                if (!Has(1, 0, 0) || !Has(-1, 0, 0) || !Has(0, 1, 0) || !Has(0, -1, 0) || !Has(0, 0, 1) || !Has(0, 0, -1)) shell.Add(i);
            }
            return shell;
        }

        void ResolveLayer(GhostPlan p)
        {
            if (!p.Ready) return;
            if (p.Spec.Layer == -2) { p.ShownLayer = -1; return; }
            if (p.Spec.Layer >= 0) { p.ShownLayer = Math.Min(p.Spec.Layer, p.SizeY - 1); return; }
            int l = 0;
            while (l < p.SizeY - 1 && p.LayerOpen[l] == 0) l++;
            p.ShownLayer = l;
        }

        // ------------------------------------------------------------------ comparing with the world, a little every tick

        void GhostTick()
        {
            if (ghostPlans.Count == 0) return;
            double now = sapi.World.ElapsedMilliseconds;
            foreach (var p in ghostPlans.Values.ToList())
            {
                if (!p.Ready) continue;
                var owner = sapi.World.PlayerByUid(p.Spec.Owner) as IServerPlayer;
                bool console = p.Spec.Owner == "console";
                if (!console && (owner == null || owner.ConnectionState != EnumClientState.Playing)) continue;
                var ba = sapi.World.BlockAccessor;
                bool changed = false;
                // the layer being built: checked often, so a placed block shows quickly
                if (p.ShownLayer >= 0)
                {
                    int a = p.LayerStart[p.ShownLayer], b = p.LayerStart[p.ShownLayer + 1];
                    int budget = Math.Max(500, cfg.GhostChecksPerTick);
                    if (p.LayerCursor < a || p.LayerCursor >= b) p.LayerCursor = a;
                    int end = Math.Min(b, p.LayerCursor + budget);
                    for (int i = p.LayerCursor; i < end; i++) changed |= Check(p, i, ba);
                    p.LayerCursor = end >= b ? a : end;
                }
                // the rest: one slow pass round the whole build
                {
                    int budget = Math.Max(500, cfg.GhostChecksPerTick);
                    int n = p.Rel.Length;
                    for (int k = 0; k < budget && n > 0; k++)
                    {
                        if (p.ScanCursor >= n) { p.ScanCursor = 0; p.FullPassDone = true; }
                        changed |= Check(p, p.ScanCursor++, ba);
                    }
                }
                if (changed)
                {
                    int before = p.ShownLayer;
                    ResolveLayer(p);
                    if (p.ShownLayer != before) p.LayerCursor = 0;
                    p.Seq++;
                }
                double since = now - p.LastHighlightMs;
                if (owner != null && ((p.SentSeq != p.Seq && since >= Math.Max(250, cfg.CuiUpdateMs)) || since > 3000)) ShowGhostTo(owner, p, now);
            }
        }

        bool Check(GhostPlan p, int i, IBlockAccessor ba)
        {
            uint r = p.Rel[i];
            int x = p.Spec.X + (int)(r & 0x3ff), z = p.Spec.Z + (int)((r >> 10) & 0x3ff), y = p.Spec.Y + (int)(r >> 20);
            byte st;
            if (ba.GetChunk(x / CS, y / CS, z / CS) == null) st = GUnknown;
            else
            {
                tmpPos.SetAndCorrectDimension(x, y, z);
                int have = ba.GetBlockId(tmpPos);
                int want = p.Ids[i];
                if (have == want) st = GDone;
                else
                {
                    var hb = sapi.World.Blocks[have];
                    if (have == 0 || hb == null || hb.Replaceable >= 6000 || IsLiquid(hb)) st = GMissing;
                    else
                    {
                        var wb = sapi.World.Blocks[want];
                        st = wb != null && hb.FirstCodePart() == wb.FirstCodePart() && ItemFor(hb, null).code == ItemFor(wb, null).code ? GTurned : GWrong;
                    }
                }
            }
            byte old = p.State[i];
            if (old == st) return false;
            p.State[i] = st;
            p.Count[old]--; p.Count[st]++;
            int layer = (int)(r >> 20);
            // the right block in another variant (turned, or joined to its neighbours differently) counts as done for the layer
            bool wasDone = old == GDone || old == GTurned, isDone = st == GDone || st == GTurned;
            if (wasDone && !isDone) p.LayerOpen[layer]++;
            if (!wasDone && isDone) p.LayerOpen[layer]--;
            var m = p.Mats[p.Mat[i]];
            bool wasOpen = old == GMissing || old == GWrong;  // turned: the right block is there, just turned
            bool isOpen = st == GMissing || st == GWrong;
            if (wasOpen && !isOpen) m.Missing--;
            if (!wasOpen && isOpen) m.Missing++;
            return true;
        }
        readonly BlockPos tmpPos = new BlockPos(0, 0, 0);

        // ------------------------------------------------------------------ showing it

        void ShowGhostTo(IServerPlayer pl, GhostPlan p, double now)
        {
            p.Next = FindNext(p, pl);
            bool cui = cuiClients.TryGetValue(pl.PlayerUID, out var cl) && cl.Version >= 2;
            if (cui) SendPlan(pl, p, cl);
            else if (now - p.LastHighlightMs > 1000 || p.HighlightKey == "") ServerHighlights(pl, p);
            p.LastHighlightMs = now;
            p.SentSeq = p.Seq;
        }

        (int, int, int, int)? FindNext(GhostPlan p, IServerPlayer pl)
        {
            if (p.ShownLayer < 0 && p.Spec.Layer == -2)
            {
                // all layers shown: the lowest layer with work left
                int l = 0; while (l < p.SizeY && p.LayerOpen[l] == 0) l++;
                if (l >= p.SizeY) return null;
                return NearestOpen(p, l, pl);
            }
            return p.ShownLayer >= 0 ? NearestOpen(p, p.ShownLayer, pl) : null;
        }

        (int, int, int, int)? NearestOpen(GhostPlan p, int layer, IServerPlayer pl)
        {
            var pos = pl.Entity?.Pos;
            if (pos == null) return null;
            double best = double.MaxValue; int bi = -1;
            for (int i = p.LayerStart[layer]; i < p.LayerStart[layer + 1]; i++)
            {
                if (p.State[i] != GMissing) continue;
                uint r = p.Rel[i];
                double dx = p.Spec.X + (r & 0x3ff) + 0.5 - pos.X, dz = p.Spec.Z + ((r >> 10) & 0x3ff) + 0.5 - pos.Z, dy = p.Spec.Y + (r >> 20) - pos.Y;
                double d = dx * dx + dy * dy * 4 + dz * dz;
                if (d < best) { best = d; bi = i; }
            }
            if (bi < 0) return null;
            uint rr = p.Rel[bi];
            return (p.Spec.X + (int)(rr & 0x3ff), p.Spec.Y + (int)(rr >> 20), p.Spec.Z + (int)((rr >> 10) & 0x3ff), p.Ids[bi]);
        }

        /// <summary>Players without VAWE CUI: the layer's missing spots (blue), wrong blocks (red) and the next block (yellow), nearest first.</summary>
        void ServerHighlights(IServerPlayer pl, GhostPlan p)
        {
            var pos = pl.Entity?.Pos;
            if (pos == null) return;
            int a, b;
            if (p.ShownLayer >= 0) { a = p.LayerStart[p.ShownLayer]; b = p.LayerStart[p.ShownLayer + 1]; }
            else { int l = 0; while (l < p.SizeY - 1 && p.LayerOpen[l] == 0) l++; a = p.LayerStart[l]; b = p.LayerStart[l + 1]; }
            var miss = new List<(double d, BlockPos pos)>();
            var wrong = new List<(double d, BlockPos pos, bool turned)>();
            for (int i = a; i < b; i++)
            {
                byte s = p.State[i];
                if (s != GMissing && s != GWrong && s != GTurned) continue;
                uint r = p.Rel[i];
                var bp = new BlockPos(p.Spec.X + (int)(r & 0x3ff), p.Spec.Y + (int)(r >> 20), p.Spec.Z + (int)((r >> 10) & 0x3ff));
                double d = bp.DistanceSqTo(pos.X, pos.Y, pos.Z);
                if (s == GMissing) miss.Add((d, bp)); else wrong.Add((d, bp, s == GTurned));
            }
            int cap = Math.Max(0, cfg.GhostHighlightMax);
            bool here = Dims.Of(p.Spec.Y) == (pl?.Entity?.Pos?.Dimension ?? 0); // only in the ghost's own world
            if (!here) cap = 0;
            var m = miss.OrderBy(t => t.d).Take(cap).Select(t => t.pos).ToList();
            var w = wrong.OrderBy(t => t.d).Take(cap).ToList();
            string key = $"{a}:{m.Count}:{w.Count}:{p.Seq}:{(int)pos.X >> 3},{(int)pos.Z >> 3}:{here}";
            if (key == p.HighlightKey) return;
            p.HighlightKey = key;
            try
            {
                sapi.World.HighlightBlocks(pl, SlotGhostMissing, m, new List<int> { ColorUtil.ColorFromRgba(90, 170, 255, 70) }, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary);
                sapi.World.HighlightBlocks(pl, SlotGhostWrong, w.Select(t => t.pos).ToList(), w.Select(t => t.turned ? ColorUtil.ColorFromRgba(255, 160, 40, 110) : ColorUtil.ColorFromRgba(255, 50, 40, 120)).ToList(), EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary);
                var n = here ? p.Next : null;
                sapi.World.HighlightBlocks(pl, SlotGhostNext, n == null ? new List<BlockPos>() : new List<BlockPos> { new BlockPos(n.Value.x, n.Value.y, n.Value.z) }, new List<int> { ColorUtil.ColorFromRgba(255, 230, 60, 140) }, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary);
            }
            catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning("[vawe] ghost highlight failed: " + e.Message); }
        }

        void ClearGhostHighlights(IServerPlayer pl)
        {
            if (pl == null) return;
            foreach (int s in new[] { SlotGhostMissing, SlotGhostWrong, SlotGhostNext })
                try { sapi.World.HighlightBlocks(pl, s, new List<BlockPos>()); } catch { }
        }

        // ------------------------------------------------------------------ VAWE CUI

        void SendGhostOff(IServerPlayer pl)
        {
            if (pl == null || cuiChannel == null || !cuiClients.TryGetValue(pl.PlayerUID, out var cl) || cl.Version < 2) return;
            try { cuiChannel.SendPacket(new CuiPlan { Active = false }, pl); } catch { }
        }

        void SendPlan(IServerPlayer pl, GhostPlan p, CuiClient cl)
        {
            if (cuiChannel == null) return;
            var have = InventoryCounts(pl);
            var plan = new CuiPlan
            {
                Active = true, Label = p.Label, OriginX = p.Spec.X, OriginY = p.Spec.Y, OriginZ = p.Spec.Z,
                SizeX = p.SizeX, SizeY = p.SizeY, SizeZ = p.SizeZ,
                Total = p.Rel.Length, Placed = p.Count[GDone] + p.Count[GTurned], Missing = p.Count[GMissing], Wrong = p.Count[GWrong], Turned = p.Count[GTurned], Unknown = p.Count[GUnknown],
                Layer = p.ShownLayer, LayerAuto = p.Spec.Layer == -1, LayerAll = p.Spec.Layer == -2, Seq = p.Seq, Error = p.Error,
                LiquidsSkipped = p.LiquidsSkipped,
            };
            if (p.ShownLayer >= 0) { plan.LayerTotal = p.LayerStart[p.ShownLayer + 1] - p.LayerStart[p.ShownLayer]; plan.LayerLeft = p.LayerOpen[p.ShownLayer]; }
            if (p.Next != null) { var n = p.Next.Value; plan.HasNext = true; plan.NextX = n.x; plan.NextY = n.y; plan.NextZ = n.z; plan.NextBlockId = n.id; plan.NextName = BlockName(n.id); }
            foreach (var m in p.Mats.Where(m => m.Missing > 0).OrderByDescending(m => m.Missing).Take(Math.Max(1, cfg.MaterialsShown * 2)))
                plan.Materials.Add(new CuiMaterial { Code = m.Code, Name = m.Name, Need = m.Need, Missing = m.Missing, Have = have.GetValueOrDefault(m.Code) });

            // the layer being built, block by block with its state (the whole thing when 'all' is picked is too much: the shell stands in)
            if (p.ShownLayer >= 0)
            {
                int a = p.LayerStart[p.ShownLayer], b = p.LayerStart[p.ShownLayer + 1];
                for (int i = a; i < b; i++)
                {
                    if (p.State[i] == GDone) continue;
                    uint r = p.Rel[i];
                    plan.LayerPositions.Add((int)(r & 0xfffff)); // x | z << 10
                    plan.LayerBlockIds.Add(p.Ids[i]);
                    plan.LayerStates.Add(p.State[i]);
                }
            }
            try { cuiChannel.SendPacket(plan, pl); } catch (Exception e) { sapi.Logger.Warning("[vawe] CUI plan failed: " + e.Message); }

            // the whole build's outer surface, once, in parts (the client draws it faintly)
            if (p.ShellSentSeq < 0 && p.Shell != null)
            {
                p.ShellSentSeq = 0;
                SendShell(pl, -1, p.Spec.X, p.Spec.Y, p.Spec.Z, p.Shell.Select(i => ((int)p.Rel[i], p.Ids[i])).ToList(), pl.Entity?.Pos, p.Looks);
            }
        }

        /// <summary>
        /// A ghost's surface blocks to a VAWE CUI 1.3+ client, nearest the player first, in parts of CuiGhostPartBlocks
        /// (one part per CUI update), so the part you stand by shows first and a huge build never sends one giant packet.
        /// </summary>
        void SendShell(IServerPlayer pl, int jobId, int ox, int oy, int oz, List<(int rel, int id)> blocks, EntityPos near, Dictionary<uint, byte[]> looks)
        {
            if (near != null)
            {
                double px = near.X - ox, py = near.Y - oy, pz = near.Z - oz;
                blocks.Sort((a, b) => Dist(a.rel).CompareTo(Dist(b.rel)));
                double Dist(int r) { double dx = (r & 0x3ff) - px, dy = ((r >> 20) & 0x3ff) - py, dz = ((r >> 10) & 0x3ff) - pz; return dx * dx + dy * dy + dz * dz; }
            }
            int per = Math.Max(1000, cfg.CuiGhostPartBlocks);
            int parts = Math.Max(1, (blocks.Count + per - 1) / per);
            if (!pendingShells.TryGetValue(pl.PlayerUID, out var q)) pendingShells[pl.PlayerUID] = q = new Queue<CuiGhost>();
            // a newer shell for the same ghost replaces what is still waiting
            var keep = q.Where(g => g.JobId != jobId).ToList(); q.Clear(); foreach (var g in keep) q.Enqueue(g);
            for (int part = 0; part < parts; part++)
            {
                var g = new CuiGhost { JobId = jobId, OriginX = ox, OriginY = oy, OriginZ = oz, SurfaceTotal = blocks.Count, Part = part, Parts = parts };
                var known = new Dictionary<byte[], int>(); // equal looks are one array, see GhostLooks
                for (int i = part * per; i < Math.Min(blocks.Count, (part + 1) * per); i++)
                {
                    if (looks != null && looks.TryGetValue((uint)blocks[i].rel, out var look))
                    {
                        if (!known.TryGetValue(look, out int n)) { known[look] = n = g.Looks.Count; g.Looks.Add(look); }
                        g.LookAt.Add(g.Positions.Count); g.LookOf.Add(n);
                    }
                    g.Positions.Add(blocks[i].rel); g.BlockIds.Add(blocks[i].id);
                }
                q.Enqueue(g);
            }
        }

        readonly Dictionary<string, Queue<CuiGhost>> pendingShells = new Dictionary<string, Queue<CuiGhost>>();

        /// <summary>One waiting ghost part per player per CUI update.</summary>
        void PumpShells(IServerPlayer pl)
        {
            if (!pendingShells.TryGetValue(pl.PlayerUID, out var q) || q.Count == 0) return;
            for (int k = 0; k < Math.Max(1, cfg.CuiGhostPartsPerUpdate) && q.Count > 0; k++)
                try { cuiChannel.SendPacket(q.Dequeue(), pl); } catch (Exception e) { sapi.Logger.Warning("[vawe] CUI ghost part failed: " + e.Message); }
        }
    }
}
