using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>What //copy, //cut and //schem load keep for one player. The blocks never change once it is complete; turning and flipping only note how to paste them.</summary>
    public class Clip
    {
        public VaweSchematic S = NewSchematic();
        public Region Region;                 // the copied area with its lowest corner at 0,0,0
        public BlockPos Player;               // block the player stood in when copying (null: loaded from a file)
        public int OffX, OffY, OffZ;          // from that block to the lowest corner of the area
        public bool Complete;                 // all of it is read
        public string Error;                  // it never will be
        public string Name = "the clipboard";
        public BlockMask Mask;                // //copy -m: other blocks become air
        // paste order: mirrored along x, mirrored upside down, then turned clockwise, all around the player's block
        public bool FlipX, FlipY;
        public int Rot;

        public static VaweSchematic NewSchematic() => new VaweSchematic
        {
            BlockCodes = new Dictionary<int, AssetLocation>(), ItemCodes = new Dictionary<int, AssetLocation>(),
            Indices = new List<uint>(), BlockIds = new List<int>(), DecorIndices = new List<uint>(), DecorIds = new List<long>(),
            BlockEntities = new Dictionary<uint, string>(), Entities = new List<string>(),
        };

        public void Turn(int degrees) => Rot = ((Rot + degrees) % 360 + 360) % 360;

        public void Flip(EnumAxis axis)
        {
            if (axis == EnumAxis.Y) { FlipY = !FlipY; return; }
            FlipX = !FlipX;
            Rot = axis == EnumAxis.X ? (360 - Rot) % 360 : (540 - Rot) % 360;
        }

        /// <summary>The same blocks, with its own turn and flip (what a paste typed now uses, whatever is turned later).</summary>
        public ClipView View() => new ClipView { Clip = this, FlipX = FlipX, FlipY = FlipY, Rot = Rot };
    }

    public class ClipView
    {
        public Clip Clip;
        public bool FlipX, FlipY;
        public int Rot;

        /// <summary>The area it covers, seen from the player's block.</summary>
        public Region Area() => Clip.Region.Moved(Clip.OffX, Clip.OffY, Clip.OffZ).Turned(FlipX, FlipY, Rot);
    }

    /// <summary>//copy, //cut, //paste, //move, //stack and //schem. Both layers, block contents, decor, VS Siding panels and (with -e) creatures come along.</summary>
    public partial class VaweSystem
    {
        readonly Dictionary<string, Clip> clipboards = new Dictionary<string, Clip>();

        // ------------------------------------------------------------------ reading the world

        /// <summary>Queues the job that reads "r" (world, inclusive) into a new clip.</summary>
        Job QueueCopy(TextCommandCallingArgs args, Region r, BlockPos player, BlockMask mask, bool entities, out Clip clip)
        {
            clip = new Clip { Region = r.Moved(-r.Min.X, -r.Min.Y, -r.Min.Z), Player = player, OffX = r.Min.X - player.X, OffY = r.Min.Y - player.Y, OffZ = r.Min.Z - player.Z, Mask = mask };
            clip.S.SizeX = r.W; clip.S.SizeY = r.H; clip.S.SizeZ = r.L;
            var job = new Job { Id = nextJobId++, Kind = JobKind.Copy, Label = "copy", OwnerUid = args.Caller.Player?.PlayerUID, Slash = true, Clip = clip, Region = r, WantEntities = entities, Origin = r.Min.Copy() };
            job.Cells = OrderCells(CellsOf(r), true);
            job.Total = job.Cells.Sum(c => c.Volume);
            job.Ready = true;
            queue.Enqueue(job);
            return job;
        }

        /// <summary>The work pieces that cover an area (cut to its box, and to the world).</summary>
        List<Cell> CellsOf(Region r)
        {
            var cells = new List<Cell>();
            int lo = Dims.Base(r.Min.Y), hi = lo + sapi.WorldManager.MapSizeY;
            int x1 = Math.Max(0, r.Min.X), z1 = Math.Max(0, r.Min.Z), y1 = Math.Max(lo, r.Min.Y);
            int x2 = Math.Min(Dims.Width(r.Min.Y, sapi.WorldManager.MapSizeX) - 1, r.Max.X), z2 = Math.Min(Dims.Width(r.Min.Y, sapi.WorldManager.MapSizeZ) - 1, r.Max.Z), y2 = Math.Min(hi - 1, r.Max.Y);
            if (x1 > x2 || y1 > y2 || z1 > z2) return cells;
            for (int cx = x1 / CS; cx <= x2 / CS; cx++)
                for (int cz = z1 / CS; cz <= z2 / CS; cz++)
                    for (int s = y1 / CellHeight; s <= y2 / CellHeight; s++)
                    {
                        var c = NewCell(cx, cz, s, hi);
                        c.MinX = Math.Max(c.MinX, x1); c.MinY = Math.Max(c.MinY, y1); c.MinZ = Math.Max(c.MinZ, z1);
                        c.MaxX = Math.Min(c.MaxX, x2 + 1); c.MaxY = Math.Min(c.MaxY, y2 + 1); c.MaxZ = Math.Min(c.MaxZ, z2 + 1);
                        cells.Add(c);
                    }
            return cells;
        }

        void CopyPiece(Job job, Cell cell)
        {
            var acc = sapi.World.BlockAccessor;
            var clip = job.Clip;
            var chunk = sapi.WorldManager.GetChunk(cell.CX, cell.MinY / CS, cell.CZ);
            if (chunk == null || chunk.Empty && Dims.Of(cell.MinY) == 0) return; // open sky
            for (int x = cell.MinX; x < cell.MaxX; x++)
                for (int y = cell.MinY; y < cell.MaxY; y++)
                    for (int z = cell.MinZ; z < cell.MaxZ; z++)
                    {
                        if (!job.Region.Contains(x, y, z)) continue;
                        var pos = new BlockPos(x, y, z);
                        var solid = acc.GetBlock(pos, BlockLayersAccess.Solid);
                        if (clip.Mask != null && !clip.Mask.Matches(acc, pos, solid)) continue;
                        StoreSpot(clip.S, (uint)((y - job.Origin.Y) << 20 | (z - job.Origin.Z) << 10 | (x - job.Origin.X)), pos, solid, null);
                    }
            foreach (var g in SidingGuests.In(sapi, cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ))
            {
                if (!job.Region.Contains(g.X, g.Y, g.Z) || clip.Mask != null && !clip.Mask.Matches(acc, new BlockPos(g.X, g.Y, g.Z))) continue;
                (clip.S.VaweSidingGuests ??= new List<SidingGuest>()).Add(new SidingGuest { X = g.X - job.Origin.X, Y = g.Y - job.Origin.Y, Z = g.Z - job.Origin.Z, Code = g.Code, Data = g.Data });
            }
            if (clip.S.Indices.Count > cfg.MaxClipboardBlocks) { clip.Error = $"That is more than {cfg.MaxClipboardBlocks:N0} blocks, too much to hold in memory (MaxClipboardBlocks in ModConfig/vawe.json). For something this big use /vawe export and /vawe paste, which go through a file."; job.Next = job.Cells.Count - 1; }
        }

        void FinishCopy(Job job, bool cancelled)
        {
            var clip = job.Clip;
            if (clip.Error == null && cancelled) clip.Error = "The copy was cancelled.";
            if (clip.Error == null && job.Failed?.Count > 0) clip.Error = "Some of the area could not be read, so nothing was copied.";
            if (clip.Error != null)
            {
                // never clear or paste after a copy that did not work
                foreach (var j in queue.Where(j => j.Group != 0 && j.Group == job.Group).ToList()) RemoveFromQueue(j);
                foreach (var kv in clipboards.Where(kv => kv.Value == clip).ToList()) clipboards.Remove(kv.Key);
                if (!cancelled) Tell(job, clip.Error);
                clip.S = null;
                return;
            }
            if (job.WantEntities)
            {
                var r = job.Region;
                var at = Dims.Real(r.Min);
                foreach (var e in sapi.World.GetEntitiesInsideCuboid(at, Dims.Real(r.Max).AddCopy(1, 1, 1), e => !(e is EntityPlayer or EntityItem)))
                {
                    if (!r.Contains((int)Math.Floor(e.Pos.X), (int)Math.Floor(e.Pos.InternalY), (int)Math.Floor(e.Pos.Z))) continue;
                    e.OnStoreCollectibleMappings(clip.S.BlockCodes, clip.S.ItemCodes);
                    e.WillExport(at);
                    try { clip.S.Entities.Add(EncodeEntity(e)); } finally { e.DidImportOrExport(at); }
                }
            }
            string left = job.Silent ? null : DropMarker(clip);
            clip.Complete = true;
            if (!job.Silent) Tell(job, $"{clip.S.Indices.Count:N0} blocks copied" + (clip.S.Entities.Count > 0 ? $", with {clip.S.Entities.Count} creature(s)" : "") + "." + (left != null ? $" The marker block in the top corner ({left}) is left out." : ""));
        }

        /// <summary>A single block in a top corner of a box with nothing beside it was only put there to mark the corner: leave it out. Returns its name.</summary>
        string DropMarker(Clip clip)
        {
            var r = clip.Region;
            var s = clip.S;
            if (r.Kind != RegionKind.Box || r.H < 2 || s.Indices.Count < 2) return null;
            var used = new HashSet<uint>(s.Indices);
            string name = null;
            foreach (int x in new[] { 0, r.W - 1 }.Distinct())
                foreach (int z in new[] { 0, r.L - 1 }.Distinct())
                {
                    int y = r.H - 1;
                    uint At(int ax, int ay, int az) => (uint)(ay << 20 | az << 10 | ax);
                    uint idx = At(x, y, z);
                    if (!used.Contains(idx)) continue;
                    if (used.Contains(At(x, y - 1, z)) || x > 0 && used.Contains(At(x - 1, y, z)) || x < r.W - 1 && used.Contains(At(x + 1, y, z)) || z > 0 && used.Contains(At(x, y, z - 1)) || z < r.L - 1 && used.Contains(At(x, y, z + 1))) continue;
                    int i = s.Indices.IndexOf(idx);
                    if (i == s.Indices.LastIndexOf(idx) && s.Indices.Count > 1)
                    {
                        name = s.BlockCodes.TryGetValue(s.BlockIds[i], out var code) ? code.ToShortString() : "?";
                        s.Indices.RemoveAt(i); s.BlockIds.RemoveAt(i); s.BlockEntities.Remove(idx);
                        for (int d = s.DecorIndices.Count - 1; d >= 0; d--) if (s.DecorIndices[d] == idx) { s.DecorIndices.RemoveAt(d); s.DecorIds.RemoveAt(d); }
                    }
                }
            return name;
        }

        string EncodeEntity(Entity e)
        {
            using var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(sapi.World.ClassRegistry.GetEntityClassName(e.GetType()));
            e.ToBytes(w, false);
            w.Flush();
            return Ascii85.Encode(ms.ToArray());
        }

        // ------------------------------------------------------------------ turning

        /// <summary>
        /// The clip's blocks mirrored and turned, in the frame of its (turned) area. The game's own schematic turn is not used:
        /// it drops the air around the build, shifts the result by that, and gets liquids without a block in their spot wrong.
        /// Safe off the main thread.
        /// </summary>
        VaweSchematic Turned(ClipView v, out Region area)
        {
            var clip = v.Clip;
            area = v.Area();
            if (!v.FlipX && !v.FlipY && v.Rot == 0) return clip.S;
            var world = sapi.World;
            var src = clip.S;
            var to = Clip.NewSchematic();
            to.SizeX = area.W; to.SizeY = area.H; to.SizeZ = area.L;
            foreach (var kv in src.ItemCodes) to.ItemCodes[kv.Key] = kv.Value;
            foreach (var kv in src.BlockCodes) to.BlockCodes[kv.Key] = kv.Value; // block contents name blocks by these numbers
            var min = area.Min;
            var uprights = v.FlipY ? Mirrors.Uprights(world, src) : null;
            uint Move(uint idx)
            {
                if (uprights != null && uprights.TryGetValue(idx, out uint other)) idx = other;
                var p = Region.TurnPoint((int)(idx & 0x3ff) + clip.OffX, (int)((idx >> 20) & 0x3ff) + clip.OffY, (int)((idx >> 10) & 0x3ff) + clip.OffZ, v.FlipX, v.FlipY, v.Rot);
                return (uint)((p.y - min.Y) << 20 | (p.z - min.Z) << 10 | (p.x - min.X));
            }

            // new numbers for turned blocks, clear of the old ones (which can be another game's, from a file)
            int next = src.BlockCodes.Count == 0 ? 1 : Math.Max(src.BlockCodes.Keys.Max(), 0) + 1;
            var byCode = new Dictionary<AssetLocation, int>();
            foreach (var kv in src.BlockCodes) byCode[kv.Value] = kv.Key;
            var turnedId = new Dictionary<int, int>();
            var turnedBlock = new Dictionary<int, Block>();
            int IdOf(Block b)
            {
                if (!byCode.TryGetValue(b.Code, out int t)) { t = next++; byCode[b.Code] = t; to.BlockCodes[t] = b.Code; }
                return t;
            }
            int TurnId(int id)
            {
                if (turnedId.TryGetValue(id, out int t)) return t;
                t = id;
                var b = src.BlockCodes.TryGetValue(id, out var code) ? world.GetBlock(code) ?? ReplacementFor(code) : null;
                if (b != null)
                {
                    b = TurnBlock(b, v.FlipX, v.FlipY, v.Rot);
                    t = IdOf(b);
                }
                turnedBlock[t] = b;
                return turnedId[id] = t;
            }

            var blockAt = new Dictionary<uint, Block>();
            var big = new Dictionary<uint, (int i, Block was, Block now)>(); // doors, trunks: one block with the contents ...
            var fillers = new Dictionary<uint, int>();                       // ... and fillers that say where it is
            to.Indices.Capacity = to.BlockIds.Capacity = src.Indices.Count;
            for (int i = 0; i < src.Indices.Count; i++)
            {
                uint at = Move(src.Indices[i]);
                int id = TurnId(src.BlockIds[i]);
                to.Indices.Add(at); to.BlockIds.Add(id);
                if (turnedBlock[id] is not Block tb || tb.ForFluidsLayer) continue;
                if (src.BlockEntities.ContainsKey(src.Indices[i])) blockAt[src.Indices[i]] = tb;
                if (tb is BlockMultiblock) fillers[src.Indices[i]] = i;
                if ((v.FlipX || v.FlipY) && Mirrors.IsBig(tb) && src.BlockCodes.TryGetValue(src.BlockIds[i], out var was) && world.GetBlock(was) is Block wb) big[src.Indices[i]] = (i, wb, tb);
            }
            // moves a big block to where it fills the mirrored spaces; stays put when that is outside the copied area
            uint Settle(uint from, uint at, ITreeAttribute before, ITreeAttribute after)
            {
                if (!big.Remove(from, out var b)) return at;
                List<Vec3i> filled = Mirrors.Spaces(b.was, before), fills = Mirrors.Spaces(b.now, after);
                if (filled == null || fills?.Count != filled.Count) return at;
                var d = Mirrors.Shift(filled, fills, p => { var q = Region.TurnPoint(p.X, p.Y, p.Z, v.FlipX, v.FlipY, v.Rot); return new Vec3i(q.x, q.y, q.z); });
                int x = (int)(at & 0x3ff) + d.X, y = (int)(at >> 20) + d.Y, z = (int)((at >> 10) & 0x3ff) + d.Z;
                if (x < 0 || y < 0 || z < 0 || x >= to.SizeX || y >= to.SizeY || z >= to.SizeZ) return at;
                for (int k = 1; k < filled.Count; k++)
                {
                    var (f, n) = (filled[k], fills[k]);
                    if (!fillers.TryGetValue((uint)(((int)(from >> 20) + f.Y) << 20 | ((int)((from >> 10) & 0x3ff) + f.Z) << 10 | ((int)(from & 0x3ff) + f.X)), out int i) || Mirrors.Filler(world, to.BlockCodes[to.BlockIds[i]], n) is not Block filler) continue;
                    to.Indices[i] = (uint)(y + n.Y << 20 | z + n.Z << 10 | x + n.X); to.BlockIds[i] = IdOf(filler);
                }
                return to.Indices[b.i] = (uint)(y << 20 | z << 10 | x);
            }
            for (int i = 0; i < src.DecorIndices.Count; i++)
            {
                long d = src.DecorIds[i];
                int spot = (int)(d >> 24);
                var face = BlockFacing.ALLFACES[spot % 6];
                if (v.FlipX && face.Axis == EnumAxis.X || v.FlipY && face.Axis == EnumAxis.Y) face = face.Opposite;
                face = face.GetHorizontalRotated(v.Rot);
                to.DecorIndices.Add(Move(src.DecorIndices[i]));
                to.DecorIds.Add(((long)(spot / 6 * 6 + face.Index) << 24) + TurnId((int)(d & 0xFFFFFF)));
            }
            foreach (var kv in src.BlockEntities)
            {
                if (!blockAt.TryGetValue(kv.Key, out var block) || block.EntityClass == null) continue;
                uint at = Move(kv.Key);
                string data = kv.Value;
                try
                {
                    var tree = src.DecodeBlockEntityData(data);
                    var before = big.ContainsKey(kv.Key) ? tree.Clone() : null;
                    var be = world.ClassRegistry.CreateBlockEntity(block.EntityClass);
                    if (be is IRotatable rot)
                    {
                        be.Pos = new BlockPos((int)(at & 0x3ff), (int)(at >> 20), (int)((at >> 10) & 0x3ff), 0);
                        be.CreateBehaviors(block, world);
                        // one step at a time: many blocks forget the mirror when they are also turned
                        if (v.FlipX) Mirrors.Contents(world, block, rot, tree, to.BlockCodes, to.ItemCodes, EnumAxis.X);
                        if (v.FlipY) Mirrors.Contents(world, block, rot, tree, to.BlockCodes, to.ItemCodes, EnumAxis.Y);
                        if (v.Rot != 0) Mirrors.Turn(world, block, rot, tree, to.BlockCodes, to.ItemCodes, v.Rot);
                    }
                    at = Settle(kv.Key, at, before, tree);
                    tree.SetString("blockCode", block.Code.ToShortString());
                    data = to.StringEncodeTreeAttribute(tree);
                }
                catch (Exception e) { sapi.Logger.Warning($"[vawe] contents of {block.Code} not turned: {e.Message}"); }
                to.BlockEntities[at] = data;
            }
            foreach (uint from in big.Keys.ToList()) Settle(from, Move(from), null, null);
            foreach (var g in src.VaweSidingGuests ?? new List<SidingGuest>())
            {
                uint at = Move((uint)(g.Y << 20 | g.Z << 10 | g.X));
                string code = g.Code;
                if (v.FlipX) code = SidingGuests.Transform(world, code, EnumAxis.X, 0);
                if (v.FlipY) code = SidingGuests.Transform(world, code, EnumAxis.Y, 0);
                if (v.Rot != 0) code = SidingGuests.Transform(world, code, null, v.Rot);
                (to.VaweSidingGuests ??= new List<SidingGuest>()).Add(new SidingGuest { X = (int)(at & 0x3ff), Y = (int)(at >> 20), Z = (int)((at >> 10) & 0x3ff), Code = code, Data = g.Data });
            }
            foreach (var data in src.Entities)
                EditEntity(data, to, p =>
                {
                    double x = p.X + clip.OffX, y = p.Y + clip.OffY, z = p.Z + clip.OffZ;
                    // blocks turn by their lowest corner, which then is another corner: + 1 keeps creatures over the same block
                    if (v.FlipX) { x = 1 - x; p.Yaw = -p.Yaw; }
                    if (v.FlipY) y = 1 - y;
                    (x, z) = v.Rot switch { 90 => (1 - z, x), 180 => (1 - x, 1 - z), 270 => (z, 1 - x), _ => (x, z) };
                    p.Yaw -= v.Rot * GameMath.DEG2RAD;
                    p.X = x - min.X; p.Y = y - min.Y; p.Z = z - min.Z;
                });
            return to;
        }

        void EditEntity(string data, VaweSchematic to, Action<EntityPos> edit)
        {
            try
            {
                using var ms = new MemoryStream(Ascii85.Decode(data));
                var reader = new BinaryReader(ms);
                var e = sapi.World.ClassRegistry.CreateEntity(reader.ReadString());
                e.FromBytes(reader, false);
                double x = e.Pos.X, y = e.Pos.Y, z = e.Pos.Z;
                edit(e.Pos);
                e.PositionBeforeFalling.X += e.Pos.X - x; e.PositionBeforeFalling.Y += e.Pos.Y - y; e.PositionBeforeFalling.Z += e.Pos.Z - z;
                to.Entities.Add(EncodeEntity(e));
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] a creature on the clipboard could not be turned: " + e.Message); }
        }

        Block TurnBlock(Block b, bool flipX, bool flipY, int rot)
        {
            if (flipX) b = Mirrors.Of(sapi.World, b, EnumAxis.X);
            if (flipY) b = Mirrors.Of(sapi.World, b, EnumAxis.Y);
            return rot == 0 ? b : Mirrors.Turned(sapi.World, b, rot);
        }

        // ------------------------------------------------------------------ putting it down

        class PasteOptions
        {
            public bool SkipAir, Entities, Select, OnlySelect;
            public BlockMask Source;          // -m: only these blocks of the clipboard
            public Vec3i Step; public int Copies = 1; // //stack: this many copies, each one Step further
        }

        /// <summary>
        /// Queues a paste of a clip with the player's block at "at". It is read, turned and laid out in the background when its
        /// turn comes. Steps: with //stack, copies are put into one job as far as one schematic can hold them.
        /// </summary>
        Job QueueClipPaste(TextCommandCallingArgs args, ClipView view, BlockPos at, PasteOptions o, string label, string done)
        {
            var job = QueuePlan(args, label, j => PlanPaste(j, view, at, o), JobKind.Paste);
            job.DoneText = done;
            job.Exact = true;
            job.WantEntities = o.Entities;
            job.Mask = GlobalMask(args);
            job.SkipAir = o.SkipAir || o.Source != null || view.Clip.Mask != null;
            job.Origin = at.Copy();
            job.Flow = FlowNow;
            return job;
        }

        IEnumerable<bool> PlanPaste(Job job, ClipView view, BlockPos at, PasteOptions o)
        {
            while (!view.Clip.Complete && view.Clip.Error == null) yield return false; // still reading the file
            if (view.Clip.Error != null) { job.PlanError = view.Clip.Error; yield break; }
            Region where = view.Area().Moved(at.X, at.Y, at.Z);
            var parts = Enumerable.Range(0, o.Copies).Select(i => o.Step == null ? where : where.Moved(o.Step.X * (i + 1), o.Step.Y * (i + 1), o.Step.Z * (i + 1))).ToList();
            if (o.Select || o.OnlySelect) SelectRegion(job.OwnerUid ?? "console", parts[^1]);
            if (o.OnlySelect) { job.PlanError = "Selected where the clipboard would go."; yield break; }

            var task = Task.Run(() => LayOut(job, view, parts, o));
            while (!task.IsCompleted) yield return false;
            if (task.IsFaulted) { sapi.Logger.Error("[vawe] " + task.Exception); job.PlanError = "Pasting failed: " + task.Exception.InnerException?.Message; }
            else if (job.Cells.Count == 0) job.PlanError = "Nothing to paste there" + (job.SkipAir ? " (the clipboard holds only air)." : " (it is outside the world).");
        }

        void LayOut(Job job, ClipView view, List<Region> parts, PasteOptions o)
        {
            var schem = Turned(view, out _);
            var all = parts[0];
            if (parts.Count > 1)
            {
                all = Region.Box(new BlockPos(parts.Min(p => p.Min.X), parts.Min(p => p.Min.Y), parts.Min(p => p.Min.Z), 0), new BlockPos(parts.Max(p => p.Max.X), parts.Max(p => p.Max.Y), parts.Max(p => p.Max.Z), 0));
                bool solidBox = all.BoxVolume == parts.Sum(p => p.BoxVolume) && parts.All(p => p.Kind == RegionKind.Box);
                if (!solidBox) all.Parts = parts;
                schem = Repeat(schem, parts, all);
            }
            job.Schem = schem;
            job.Region = job.SkipAir ? null : all;
            job.Origin = all.Min.Copy();
            job.Map = new Dictionary<int, Block>();
            foreach (var kv in schem.BlockCodes)
            {
                var b = sapi.World.GetBlock(kv.Value) ?? ReplacementFor(kv.Value);
                if (b != null && o.Source != null && !o.Source.AsksLook && !o.Source.MatchesAlone(b)) b = null;
                job.Map[kv.Key] = b;
            }

            var cells = new Dictionary<(int, int, int), Cell>();
            if (!job.SkipAir) foreach (var c in CellsOf(all)) { c.Entries = new List<int>(); cells[(c.CX, c.CZ, c.Slice)] = c; }
            int lo = Dims.Base(all.Min.Y), hi = lo + sapi.WorldManager.MapSizeY;
            int wx = Dims.Width(all.Min.Y, sapi.WorldManager.MapSizeX), wz = Dims.Width(all.Min.Y, sapi.WorldManager.MapSizeZ);
            for (int i = 0; i < schem.Indices.Count; i++)
            {
                uint idx = schem.Indices[i];
                int x = all.Min.X + (int)(idx & 0x3ff), y = all.Min.Y + (int)(idx >> 20 & 0x3ff), z = all.Min.Z + (int)(idx >> 10 & 0x3ff);
                if (x < 0 || z < 0 || y < lo || x >= wx || z >= wz || y >= hi) { job.CutOff++; continue; }
                if (o.Source?.AsksLook == true && job.Map.TryGetValue(schem.BlockIds[i], out var asked) && asked != null
                    && !o.Source.MatchesAlone(asked, schem.BlockEntities.TryGetValue(idx, out string saved) ? schem.DecodeBlockEntityData(saved) : null)) continue;
                var key = (x / CS, z / CS, y / CellHeight);
                if (!cells.TryGetValue(key, out var cell))
                {
                    if (!job.Map.TryGetValue(schem.BlockIds[i], out var b) || b == null) continue;
                    cell = NewCell(key.Item1, key.Item2, key.Item3, hi);
                    cell.MinX = Math.Max(cell.MinX, all.Min.X); cell.MinY = Math.Max(cell.MinY, all.Min.Y); cell.MinZ = Math.Max(cell.MinZ, all.Min.Z);
                    cell.MaxX = Math.Min(cell.MaxX, all.Max.X + 1); cell.MaxY = Math.Min(cell.MaxY, all.Max.Y + 1); cell.MaxZ = Math.Min(cell.MaxZ, all.Max.Z + 1);
                    cell.Entries = new List<int>();
                    cells[key] = cell;
                }
                cell.Entries.Add(i);
            }
            foreach (var (bidx, start, end) in VaweExtras.BeamsInSchematic(schem))
            {
                int bx = all.Min.X + (int)(bidx & 0x3ff), by = all.Min.Y + (int)(bidx >> 20 & 0x3ff), bz = all.Min.Z + (int)(bidx >> 10 & 0x3ff);
                if (cells.TryGetValue((bx / CS, bz / CS, by / CellHeight), out var c)) (c.Beams ??= new List<(Vec3d, Vec3d)>()).Add((start.AddCopy(bx, by, bz), end.AddCopy(bx, by, bz)));
            }
            foreach (var g in schem.VaweSidingGuests ?? new List<SidingGuest>())
            {
                int gx = all.Min.X + g.X, gy = all.Min.Y + g.Y, gz = all.Min.Z + g.Z;
                if (cells.TryGetValue((gx / CS, gz / CS, gy / CellHeight), out var c)) (c.Guests ??= new List<SidingGuest>()).Add(new SidingGuest { X = gx, Y = gy, Z = gz, Code = g.Code, Data = g.Data });
            }
            job.Total = cells.Values.Sum(c => job.SkipAir ? c.Entries.Count : c.Volume);
            job.Cells = OrderCells(cells.Values.ToList());
            job.Clip = null;
        }

        /// <summary>One schematic with a copy of "s" in each of these areas (all of the same size, inside "all").</summary>
        VaweSchematic Repeat(VaweSchematic s, List<Region> parts, Region all)
        {
            var to = Clip.NewSchematic();
            to.SizeX = all.W; to.SizeY = all.H; to.SizeZ = all.L;
            to.BlockCodes = s.BlockCodes; to.ItemCodes = s.ItemCodes;
            to.Indices.Capacity = to.BlockIds.Capacity = s.Indices.Count * parts.Count;
            foreach (var p in parts)
            {
                int dx = p.Min.X - all.Min.X, dy = p.Min.Y - all.Min.Y, dz = p.Min.Z - all.Min.Z;
                uint add = (uint)(dy << 20 | dz << 10 | dx); // no carry between the parts: everything stays below 1024
                foreach (uint i in s.Indices) to.Indices.Add(i + add);
                to.BlockIds.AddRange(s.BlockIds);
                foreach (uint i in s.DecorIndices) to.DecorIndices.Add(i + add);
                to.DecorIds.AddRange(s.DecorIds);
                foreach (var kv in s.BlockEntities) to.BlockEntities[kv.Key + add] = kv.Value;
                foreach (var g in s.VaweSidingGuests ?? new List<SidingGuest>())
                    (to.VaweSidingGuests ??= new List<SidingGuest>()).Add(new SidingGuest { X = g.X + dx, Y = g.Y + dy, Z = g.Z + dz, Code = g.Code, Data = g.Data });
                foreach (var e in s.Entities) EditEntity(e, to, q => { q.X += dx; q.Y += dy; q.Z += dz; });
            }
            return to;
        }

        /// <summary>Queues filling an area with one pattern (what //cut and //move leave behind).</summary>
        Job QueueRegionFill(TextCommandCallingArgs args, Region r, BlockPattern pattern, BlockMask mask, string label)
        {
            var job = new Job { Id = nextJobId++, Kind = JobKind.Fill, Label = label, OwnerUid = args.Caller.Player?.PlayerUID, Slash = true, Pattern = pattern, Mask = BlockMask.And(mask, GlobalMask(args)), Origin = r.Min.Copy() };
            var cells = CellsOf(r);
            if (r.Kind != RegionKind.Box) { job.Shape = r.ToShape(0); cells.RemoveAll(c => !job.Shape.BoxMayContain(c.MinX, c.MinY, c.MinZ, c.MaxX, c.MaxY, c.MaxZ)); }
            job.Cells = OrderCells(cells);
            job.Total = job.Cells.Sum(c => c.Volume);
            job.Ready = true;
            queue.Enqueue(job);
            return job;
        }

        // ------------------------------------------------------------------ files

        /// <summary>//schem load: reads the file in the background. A paste typed meanwhile waits for it.</summary>
        void LoadClip(Clip clip, string path, string uid, Action<string> say)
        {
            Task.Run(() =>
            {
                string note = null;
                try
                {
                    BlockSchematic read = Mc.McImport.IsMinecraftFile(path) ? Mc.McImport.Convert(sapi, path, out note, Math.Max(1, cfg.MaxImportSize)) : JsonConvert.DeserializeObject<VaweSchematic>(File.ReadAllText(path));
                    if (read == null) throw new InvalidDataException("the file is empty");
                    var s = read as VaweSchematic ?? new VaweSchematic
                    {
                        BlockCodes = read.BlockCodes, ItemCodes = read.ItemCodes, Indices = read.Indices, BlockIds = read.BlockIds, DecorIndices = read.DecorIndices, DecorIds = read.DecorIds,
                        BlockEntities = read.BlockEntities, Entities = read.Entities, SizeX = read.SizeX, SizeY = read.SizeY, SizeZ = read.SizeZ,
                    };
                    var e = Clip.NewSchematic(); // older files leave lists out
                    s.BlockCodes ??= e.BlockCodes; s.ItemCodes ??= e.ItemCodes; s.Indices ??= e.Indices; s.BlockIds ??= e.BlockIds; s.DecorIndices ??= e.DecorIndices; s.DecorIds ??= e.DecorIds; s.BlockEntities ??= e.BlockEntities; s.Entities ??= e.Entities;
                    if (s.Indices.Count > cfg.MaxClipboardBlocks) throw new InvalidDataException($"it holds {s.Indices.Count:N0} blocks, more than the clipboard may ({cfg.MaxClipboardBlocks:N0}, MaxClipboardBlocks). Use /vawe paste for it");
                    var max = VaweExtras.MaxIndex(s);
                    var box = Region.Box(new BlockPos(0, 0, 0, 0), new BlockPos(Math.Max(s.SizeX - 1, max.x), Math.Max(s.SizeY - 1, max.y), Math.Max(s.SizeZ - 1, max.z), 0));
                    clip.Region = s.VaweClip?.Region(box) ?? box;
                    if (s.VaweClip?.Offset?.Length == 3) { clip.OffX = s.VaweClip.Offset[0]; clip.OffY = s.VaweClip.Offset[1]; clip.OffZ = s.VaweClip.Offset[2]; }
                    clip.S = s;
                    clip.Complete = true;
                }
                catch (Exception e) { clip.Error = $"{Path.GetFileName(path)} could not be read: {e.Message}."; sapi.Logger.Warning("[vawe] //schem load: " + e); }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (clip.Error != null) foreach (var kv in clipboards.Where(kv => kv.Value == clip).ToList()) clipboards.Remove(kv.Key);
                    say(clip.Error ?? $"{Path.GetFileName(path)} loaded: {clip.Region.W}x{clip.Region.H}x{clip.Region.L}, {clip.S.Indices.Count:N0} blocks. Paste it with //paste." + (note != null ? " " + note : ""));
                    if (clip.Error == null) ExpectAnomalies(uid, note != null, clip.S.BlockCodes?.Values);
                }, "vawe-load");
            });
        }

        /// <summary>//schem save, once everything typed before it is done.</summary>
        IEnumerable<bool> PlanSave(Job job, ClipView view, string path)
        {
            while (!view.Clip.Complete && view.Clip.Error == null) yield return false;
            if (view.Clip.Error != null) { job.PlanError = view.Clip.Error; yield break; }
            var task = Task.Run(() =>
            {
                var s = Turned(view, out var area);
                var file = new VaweSchematic
                {
                    BlockCodes = s.BlockCodes, ItemCodes = s.ItemCodes, Indices = s.Indices, BlockIds = s.BlockIds, DecorIndices = s.DecorIndices, DecorIds = s.DecorIds, BlockEntities = s.BlockEntities, Entities = s.Entities,
                    SizeX = area.W, SizeY = area.H, SizeZ = area.L, VaweSidingGuests = s.VaweSidingGuests, GameVersion = Vintagestory.API.Config.GameVersion.ShortGameVersion, VaweClip = ClipInfo.Of(area),
                };
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path + ".tmp", file.ToJson());
                File.Move(path + ".tmp", path, true);
                return $"Saved {Path.GetFileNameWithoutExtension(path)}: {area.W}x{area.H}x{area.L}, {s.Indices.Count:N0} blocks.";
            });
            while (!task.IsCompleted) yield return false;
            job.PlanError = task.IsFaulted ? "Saving failed: " + task.Exception.InnerException?.Message : task.Result;
        }
    }
}
