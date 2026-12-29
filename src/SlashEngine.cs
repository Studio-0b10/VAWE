using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// What the // commands need from the job engine on top of plain pastes and fills:
    ///  - plans: an edit that depends on what is there (terrain tools, lines, undo steps) is worked out a little every tick
    ///    when its turn comes, after everything queued before it is done, and only then runs as a normal job
    ///  - exact writes: both layers of every spot at once (clipboard pastes and undo)
    ///  - redo, a longer list of small undo steps, and trying pieces again whose chunk had gone
    /// </summary>
    public partial class VaweSystem
    {
        readonly List<UndoRecord> redoRecords = new List<UndoRecord>();
        long changedNow;     // blocks the piece being written really changes
        bool shuttingDown;

        static int SpotKey(int x, int y, int z) => (x & 31) | ((z & 31) << 5) | ((y & 31) << 10);

        // ------------------------------------------------------------------ plans

        /// <summary>Queues a job whose blocks are worked out by "plan" when it reaches the head of the queue.</summary>
        Job QueuePlan(TextCommandCallingArgs args, string label, System.Func<Job, IEnumerable<bool>> plan, JobKind kind = JobKind.Fill)
        {
            var job = new Job { Id = nextJobId++, Kind = kind, Label = label, OwnerUid = args.Caller.Player?.PlayerUID, Slash = true };
            if (kind == JobKind.Fill) { job.Mask = GlobalMask(args); job.PlanCells = new Dictionary<(int, int, int), Cell>(); }
            job.Plan = plan(job).GetEnumerator();
            queue.Enqueue(job);
            return job;
        }

        void RunPlan(Job job, bool playersOn)
        {
            double budget = Math.Max(1, cfg.MillisecondsPerTick * loadFactor);
            if (cfg.NoFreeze && playersOn) budget = Math.Min(budget, Math.Max(1, cfg.MaxMsPerTickWithPlayers * Math.Max(loadFactor, 0.25)));
            var sw = Stopwatch.StartNew();
            try
            {
                while (sw.ElapsedMilliseconds < budget)
                {
                    if (!job.Plan.MoveNext()) { PlanDone(job); return; }
                    if (job.PlanError != null) { DropPlan(job); return; }
                    if (!job.Plan.Current) return; // waiting for chunks: look again next tick
                }
            }
            catch (Exception e)
            {
                sapi.Logger.Error($"[vawe] {job.Label} failed: {e}");
                job.PlanError = $"{job.Label} failed: {e.Message}";
                DropPlan(job);
            }
        }

        void DropPlan(Job job)
        {
            RemoveFromQueue(job);
            job.Plan = null; job.PlanCells = null; job.Clip = null; job.Schem = null;
            if (job.PlanError.Length > 0) Tell(job, job.PlanError);
        }

        void PlanDone(Job job)
        {
            if (job.PlanError != null) { DropPlan(job); return; }
            if (job.PlanCells != null)
            {
                if (job.PlanCells.Count == 0) { job.PlanError = job.Brush ? "" : $"Nothing to change ({job.Label})."; DropPlan(job); return; }
                job.Total = job.PlanCells.Values.Sum(c => (long)c.Spots.Count);
                string err = SessionLimitError(job.OwnerUid, job.Total) ?? BlockLimitError(Unlimited(job.OwnerUid), job.Total, "That edit");
                if (err != null) { job.PlanError = err; DropPlan(job); return; }
                job.Cells = OrderCells(job.PlanCells.Values.ToList());
                job.Origin = new BlockPos(job.Cells[0].MinX, job.Cells[0].MinY, job.Cells[0].MinZ, 0);
            }
            else if (job.Kind == JobKind.Paste)
            {
                string err = SessionLimitError(job.OwnerUid, job.Total) ?? BlockLimitError(Unlimited(job.OwnerUid), job.Total, "That paste");
                if (err != null) { job.PlanError = err; DropPlan(job); return; }
            }
            job.Plan = null; job.PlanCells = null;
            job.Ready = true;
        }

        /// <summary>A plan's change of one spot: solid and liquid block id, -1 = leave that layer alone. The player's mask counts.</summary>
        void Plan(Job job, int x, int y, int z, int solid, int fluid, Look look = null)
        {
            int lo = Dims.Base(y);
            if (x < 0 || z < 0 || Dims.Local(y) >= sapi.WorldManager.MapSizeY || x >= Dims.Width(y, sapi.WorldManager.MapSizeX) || z >= Dims.Width(y, sapi.WorldManager.MapSizeZ)) return;
            if (job.Mask != null && !job.Mask.Matches(sapi.World.BlockAccessor, new BlockPos(x, y, z))) return;
            var key = (x / CS, z / CS, y / CellHeight);
            if (!job.PlanCells.TryGetValue(key, out var cell))
            {
                cell = NewCell(key.Item1, key.Item2, key.Item3, lo + sapi.WorldManager.MapSizeY);
                cell.Spots = new Dictionary<int, (int, int, Look)>();
                job.PlanCells[key] = cell;
            }
            cell.Spots[SpotKey(x, y, z)] = (solid, fluid, look);
        }

        void Plan(Job job, int x, int y, int z, Block b) => Plan(job, x, y, z, b.ForFluidsLayer ? 0 : b.BlockId, b.ForFluidsLayer ? b.BlockId : 0);

        void Plan(Job job, int x, int y, int z, Placed p)
        {
            if (p.Look == null) Plan(job, x, y, z, p.Block); else Plan(job, x, y, z, p.Block.BlockId, 0, p.Look);
        }

        /// <summary>True once the chunk columns under this box are all there (asks for the ones that are not).</summary>
        bool AreaReady(int x1, int z1, int x2, int z2, int y)
        {
            double now = sapi.World.ElapsedMilliseconds;
            bool all = true;
            for (int cx = Math.Max(0, x1) / CS; cx <= x2 / CS; cx++)
                for (int cz = Math.Max(0, z1) / CS; cz <= z2 / CS; cz++)
                    if (cx * CS < Dims.Width(y, sapi.WorldManager.MapSizeX) && cz * CS < Dims.Width(y, sapi.WorldManager.MapSizeZ) && !ColumnReady(cx, cz, y / CS, now, 3000)) all = false;
            return all;
        }

        readonly BlockPos readPos = new BlockPos(0, 0, 0);
        Block SolidAt(int x, int y, int z) { readPos.SetAndCorrectDimension(x, y, z); return sapi.World.BlockAccessor.GetBlock(readPos, BlockLayersAccess.Solid); }
        Block FluidAt(int x, int y, int z) { readPos.SetAndCorrectDimension(x, y, z); return sapi.World.BlockAccessor.GetBlock(readPos, BlockLayersAccess.Fluid); }

        // ------------------------------------------------------------------ writing

        void PlaceSpots(IBulkBlockAccessor ba, Cell cell)
        {
            var acc = sapi.World.BlockAccessor;
            int bx = cell.CX * CS, bz = cell.CZ * CS, by = cell.MinY / CS * CS;
            foreach (var kv in cell.Spots)
            {
                var pos = new BlockPos(bx + (kv.Key & 31), by + (kv.Key >> 10), bz + ((kv.Key >> 5) & 31));
                if (kv.Value.look != null) PutLook(ba, acc, pos, sapi.World.Blocks[kv.Value.solid], kv.Value.look);
                else Put(ba, acc, pos, kv.Value.solid, kv.Value.fluid);
            }
        }

        /// <summary>
        /// Writes a packed schematic so both layers of each spot end up exactly as in the file: what it does not name becomes
        /// empty (inside "region", or the whole piece when that is null). onlyNamed: leave spots the file does not name alone.
        /// undo: the file is an undo piece (its own small frame, air listed where it matters, whole entry list).
        /// </summary>
        void PlaceExact(IBulkBlockAccessor ba, BlockSchematic schem, Dictionary<int, Block> map, int ox, int oy, int oz, Cell cell, Region region, bool onlyNamed, BlockMask mask, List<(BlockPos, string, BlockSchematic)> bes, bool undo = false)
        {
            var acc = sapi.World.BlockAccessor;
            var spots = new Dictionary<uint, (int solid, int fluid)>();
            void Note(int i)
            {
                if (!map.TryGetValue(schem.BlockIds[i], out var b) || b == null) return;
                uint idx = schem.Indices[i];
                spots.TryGetValue(idx, out var s);
                spots[idx] = b.ForFluidsLayer ? (s.solid, b.BlockId) : (b.BlockId, s.fluid);
            }
            if (undo) for (int i = 0; i < schem.Indices.Count; i++) Note(i);
            else if (cell.Entries != null) foreach (int i in cell.Entries) Note(i);

            void Write(int x, int y, int z, uint idx, (int solid, int fluid) s)
            {
                var pos = new BlockPos(x, y, z);
                if (mask != null && !mask.Matches(acc, pos)) return;
                // empty stays empty: nothing to write (and nothing for the game to look at)
                if (s.solid == 0 && s.fluid == 0 && heldCount == 0 && flowCount == 0 && (acc.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0) == 0 && (acc.GetBlock(pos, BlockLayersAccess.Fluid)?.BlockId ?? 0) == 0) return;
                Put(ba, acc, pos, s.solid, s.fluid);
                if (s.solid != 0 && schem.BlockEntities != null && schem.BlockEntities.TryGetValue(idx, out string data)) bes.Add((pos, data, schem));
            }

            if (onlyNamed)
            {
                foreach (var kv in spots) Write(ox + (int)(kv.Key & 0x3ff), oy + (int)((kv.Key >> 20) & 0x3ff), oz + (int)((kv.Key >> 10) & 0x3ff), kv.Key, kv.Value);
                return;
            }
            for (int x = cell.MinX; x < cell.MaxX; x++)
                for (int y = cell.MinY; y < cell.MaxY; y++)
                    for (int z = cell.MinZ; z < cell.MaxZ; z++)
                    {
                        if (region != null && !region.Contains(x, y, z)) continue;
                        uint idx = (uint)((y - oy) << 20 | (z - oz) << 10 | (x - ox));
                        spots.TryGetValue(idx, out var s);
                        Write(x, y, z, idx, s);
                    }
        }

        /// <summary>Notes one spot of the world in a schematic: both layers, what is in it and what hangs on it. Air is left out.</summary>
        void StoreSpot(BlockSchematic snap, uint idx, BlockPos pos, Block solid, List<(BlockPos, Block)> controllers)
        {
            var acc = sapi.World.BlockAccessor;
            if (solid != null && solid.BlockId != 0)
            {
                snap.Indices.Add(idx);
                snap.BlockIds.Add(solid.BlockId);
                snap.BlockCodes[solid.BlockId] = solid.Code;
                if (controllers != null && Multiblock(solid) != null) controllers.Add((pos.Copy(), solid));
                var be = acc.GetBlockEntity(pos);
                if (be != null)
                {
                    be.OnStoreCollectibleMappings(snap.BlockCodes, snap.ItemCodes);
                    snap.BlockEntities[idx] = snap.EncodeBlockEntityData(be);
                }
                var decors = acc.GetSubDecors(pos);
                if (decors != null)
                    foreach (var dk in decors)
                    {
                        if (dk.Value == null || dk.Value.BlockId == 0) continue;
                        snap.DecorIndices.Add(idx);
                        snap.DecorIds.Add(((long)dk.Key << 24) + dk.Value.BlockId);
                        snap.BlockCodes[dk.Value.BlockId] = dk.Value.Code;
                    }
            }
            Block fluid = acc.GetBlock(pos, BlockLayersAccess.Fluid);
            if (fluid != null && fluid.BlockId != 0)
            {
                snap.Indices.Add(idx);
                snap.BlockIds.Add(fluid.BlockId);
                snap.BlockCodes[fluid.BlockId] = fluid.Code;
            }
        }

        /// <summary>Tells the game and the players about the spots a small // edit wrote quietly, now that all of it is in.</summary>
        void SendQuiet(Job job)
        {
            if (job.Quiet == null) return;
            var acc = sapi.World.BlockAccessor;
            foreach (var p in job.Quiet)
            {
                // a loose rock in the air (a slanted //line of stone): the players see it, the game is not asked to check it, or it would break right away
                if (BreaksFloating(SolidAt(p.X, p.InternalY, p.Z)) && job.QuietWasWet?.Contains(p) != true && Floats(p)) { acc.MarkBlockDirty(p); continue; }
                acc.MarkBlockModified(p);
                acc.GetBlockEntity(p)?.MarkDirty(true);
            }
            foreach (var (snap, at) in job.QuietDecors ?? new List<(BlockSchematic, BlockPos)>())
                try { snap.PlaceDecors(acc, at); } catch (Exception e) { sapi.Logger.Warning("[vawe] Undo decors not put back: " + e.Message); }
            job.Quiet = null; job.QuietDecors = null; job.QuietWasWet = null;
        }

        readonly Dictionary<int, bool> breaksFloating = new Dictionary<int, bool>();
        /// <summary>Rock that the game breaks as soon as it notices that nothing solid touches it.</summary>
        bool BreaksFloating(Block b)
        {
            if (b == null || b.BlockId == 0) return false;
            if (!breaksFloating.TryGetValue(b.BlockId, out bool yes)) breaksFloating[b.BlockId] = yes = b.BlockBehaviors != null && b.BlockBehaviors.Any(x => x.GetType().Name == "BlockBehaviorBreakIfFloating");
            return yes;
        }

        bool Floats(BlockPos p) => BlockFacing.ALLFACES.All(f => !SolidAt(p.X + f.Normali.X, p.InternalY + f.Normali.Y, p.Z + f.Normali.Z).SideSolid[f.Opposite.Index]);

        /// <summary>Notes what a small edit is about to change, for SendQuiet.</summary>
        void NoteQuiet(Job job, IEnumerable<BlockPos> spots)
        {
            job.Quiet ??= new List<BlockPos>();
            foreach (var p in spots)
            {
                job.Quiet.Add(p);
                if (FluidAt(p.X, p.InternalY, p.Z).BlockId != 0) (job.QuietWasWet ??= new HashSet<BlockPos>()).Add(p);
            }
        }

        // ------------------------------------------------------------------ pieces that did not go in

        /// <summary>A piece's chunk was gone (or it failed): do it again, a few times, before giving up on it.</summary>
        void RetryPiece(Job job, Cell cell)
        {
            // what was there before is already on record when it got as far as writing
            var last = job.Undo != null && job.Undo.Cells.Count > 0 ? job.Undo.Cells[^1] : null;
            if (last != null && last.CX == cell.CX && last.CZ == cell.CZ && last.Slice == cell.Slice) cell.NoSnapshot = true;
            columnLoaded.TryRemove(cell.ColumnKey, out _);
            columnRequested.Remove(cell.ColumnKey);
            if (++cell.Tries < 5)
            {
                job.Next--; // the loop steps on by one: stay on this piece
                job.ColumnCellsLeft[cell.ColumnKey] = (job.ColumnCellsLeft.TryGetValue(cell.ColumnKey, out int n) ? n : 0) + 1;
                return;
            }
            (job.Failed ??= new List<string>()).Add(Show(new BlockPos(cell.MinX, cell.MinY, cell.MinZ)));
        }

        /// <summary>Skipped pieces are said out loud, with where they are.</summary>
        void ReportFailed(Job job)
        {
            if (job.Failed == null || job.Failed.Count == 0) return;
            Tell(job, $"WARNING: {job.Failed.Count:N0} piece(s) of job #{job.Id} ({job.Label}) could not be done, even after trying again. They start at {string.Join(", ", job.Failed.Distinct().Take(6))}" + (job.Failed.Count > 6 ? ", ..." : "") + ". Run it again to fill the gaps; the server log says why.");
        }

        // ------------------------------------------------------------------ undo and redo

        /// <summary>The server stops while a // job runs that cannot carry on by itself afterwards: close it, so //undo still knows it.</summary>
        void CloseUnfinished()
        {
            shuttingDown = true;
            if (current == null || current.Replay != null || current.Undo == null) return;
            try { FinishJob(current, cancelled: true); } catch (Exception e) { sapi.Logger.Warning("[vawe] unfinished job not closed: " + e.Message); }
        }

        void DropRedo(string owner)
        {
            foreach (var r in redoRecords.Where(r => r.OwnerUid == owner).ToList()) { redoRecords.Remove(r); TryDeleteDir(r.Dir); }
        }

        void Prune(List<UndoRecord> list)
        {
            int big = 0;
            long bytes = 0, room = cfg.UndoDiskMB > 0 ? cfg.UndoDiskMB * 1024L * 1024L : long.MaxValue;
            var small = new Dictionary<string, int>();
            foreach (var unit in list.GroupBy(UndoUnit).OrderByDescending(g => g.Max(r => r.JobId)).ToList())
            {
                bool keep;
                if (unit.Sum(r => r.Blocks > 0 ? r.Blocks : long.MaxValue / 1000) < cfg.LightWhileBuildingBelow)
                {
                    string who = unit.First().OwnerUid ?? "";
                    small[who] = small.TryGetValue(who, out int n) ? n + 1 : 1;
                    keep = small[who] <= Math.Max(cfg.UndoJobsKept, cfg.SmallUndoJobsKept);
                }
                else
                {
                    bytes += unit.Sum(r => r.Bytes);
                    keep = ++big <= Math.Max(0, cfg.UndoJobsKept) && (bytes <= room || big <= 3); // the newest three stay, however big
                }
                if (keep) continue;
                foreach (var old in unit) { list.Remove(old); TryDeleteDir(old.Dir); }
            }
        }

        /// <summary>//undo and //redo: which step it is gets decided when its turn comes, so it can be typed while the edit still runs.</summary>
        IEnumerable<bool> PlanUndo(Job job, bool redo)
        {
            var from = redo ? redoRecords : undoRecords;
            var rec = from.LastOrDefault(r => r.OwnerUid == job.OwnerUid);
            if (rec == null) { job.PlanError = redo ? "Nothing left to redo." : "Nothing left to undo."; yield break; }
            var recs = redo ? new List<UndoRecord> { rec } : from.Where(r => UndoUnit(r) == UndoUnit(rec)).OrderBy(r => r.JobId).ToList();
            job.Replays = rec;
            job.ReplaysAll = recs;
            job.Redo = redo;
            job.Label = (redo ? "redo of " : "undo of ") + (recs.Count > 1 ? UnitLabel(rec) : rec.Label);
            job.DoneText = (redo ? "Redid: " : "Undid: ") + (recs.Count > 1 ? UnitLabel(rec) : rec.Label);
            if (!redo) job.Replay = "undo #" + rec.JobId;
            UndoCells(job, recs);
            job.Origin = job.Cells.Count > 0 ? new BlockPos(job.Cells[0].MinX, job.Cells[0].MinY, job.Cells[0].MinZ) : new BlockPos(0, 0, 0);
        }

        string SlashDone(Job job)
        {
            string text = job.DoneText ?? Capital(job.Label);
            if (job.CreaturesText != null) return text + (job.CreaturesText == "" ? "." : $" ({job.CreaturesText}).");
            string tail = $" ({job.Changed:N0} block{(job.Changed == 1 ? "" : "s")} changed)";
            if (job.Total >= cfg.LightWhileBuildingBelow) tail += $" in {Duration((sapi.World.ElapsedMilliseconds - job.StartedMs) / 1000)}";
            string lost = job.CutOff > 0 ? $" {job.CutOff:N0} block{(job.CutOff == 1 ? "" : "s")} fell outside the world (too high, too low or past the edge) and were left out." : "";
            return text + tail + "." + lost + (!LightAsPlaced(job) ? " The lighting follows in the background." : "");
        }

        static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

        /// <summary>The /vawe command that makes this shape again (carrying on after a restart), or null.</summary>
        static string ShapeReplay(Shape s, BlockPattern p, BlockMask m)
        {
            if (s == null || s.Caps || s.Kind != ShapeKind.Cylinder && s.Kind != ShapeKind.Sphere) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string r = s.RX <= 0 ? s.Radius.ToString() : s.Kind == ShapeKind.Sphere ? string.Format(inv, "{0},{1},{2}", s.RZ, s.RY, s.RX) : string.Format(inv, "{0},{1}", s.RZ, s.RX);
            return (s.Thickness > 0 ? "h" : "") + (s.Kind == ShapeKind.Sphere ? $"sphere {p.Text} {r}" : $"cyl {p.Text} {r} {s.Height}") + (s.Thickness > 0 ? " " + s.Thickness : "")
                + $" =={s.CX} =={s.CY} =={s.CZ}" + (m != null ? " m:" + m.Text : "");
        }
    }
}
