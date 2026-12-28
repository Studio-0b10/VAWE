using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// The late pass. While pastes and fills go in, two kinds of blocks are held back:
    ///   gravity blocks (sand, gravel and anything else that falls), so they land on finished ground instead of
    ///     dropping through half-built pieces, and
    ///   liquids (water, lava, ...), so they can't run into half-built walls and spill.
    /// After all queued building is done the late pass places every gravity block, then every liquid, and only then
    /// does the lighting run. Order: solids, gravity blocks, liquids, lighting.
    /// The pass writes through the bulk accessor with falling blocks switched off for the moment of the write, so a
    /// sky island's sand stays where the build put it, and liquids are not woken up, so they don't flow.
    /// </summary>
    public partial class VaweSystem
    {
        struct HeldBlock { public int Solid; public int Fluid; public int JobId; } // -1 = nothing held for that layer

        // chunk column -> (local x | local z << 5 | y << 10) -> what waits there
        readonly Dictionary<long, Dictionary<int, HeldBlock>> heldBlocks = new Dictionary<long, Dictionary<int, HeldBlock>>();
        long heldCount;   // positions with something waiting
        bool heldDirty;
        readonly ColumnSaveCache heldSave = new ColumnSaveCache();
        Job placingJob;   // the paste or fill whose late blocks are being held back right now
        bool[] fallsCache;

        static int LocalKey(BlockPos p) => (p.X & 31) | ((p.Z & 31) << 5) | (Dims.Local(p.InternalY) << 10);
        static long ColKey(BlockPos p) => Dims.ColKey(p.X >> 5, p.Z >> 5, Dims.Of(p.InternalY));

        /// <summary>Does this block fall when it has nothing under it (sand, gravel, ...)?</summary>
        bool Falls(int blockId)
        {
            if (fallsCache == null || fallsCache.Length != sapi.World.Blocks.Count)
            {
                fallsCache = new bool[sapi.World.Blocks.Count];
                foreach (var b in sapi.World.Blocks)
                    if (b != null && b.BlockId < fallsCache.Length && b.BlockBehaviors != null)
                        fallsCache[b.BlockId] = b.BlockBehaviors.Any(x => x.GetType().Name == "BlockBehaviorUnstableFalling");
            }
            return blockId > 0 && blockId < fallsCache.Length && fallsCache[blockId];
        }

        void Hold(BlockPos pos, int solid, int fluid, int jobId)
        {
            long col = ColKey(pos);
            if (!heldBlocks.TryGetValue(col, out var d)) heldBlocks[col] = d = new Dictionary<int, HeldBlock>();
            int k = LocalKey(pos);
            if (!d.TryGetValue(k, out var h)) { h = new HeldBlock { Solid = -1, Fluid = -1 }; heldCount++; }
            if (solid >= 0) h.Solid = solid;
            if (fluid >= 0) h.Fluid = fluid;
            h.JobId = jobId;
            d[k] = h;
            heldDirty = true; heldSave.Touch(col);
        }

        /// <summary>A later edit writes this layer here: forget what was still waiting for it at this spot.</summary>
        void Forget(BlockPos pos, bool solid, bool fluid)
        {
            long col = ColKey(pos);
            if (!heldBlocks.TryGetValue(col, out var d)) return;
            int k = LocalKey(pos);
            if (!d.TryGetValue(k, out var h)) return;
            if (solid) h.Solid = -1;
            if (fluid) h.Fluid = -1;
            if (h.Solid < 0 && h.Fluid < 0) { d.Remove(k); heldCount--; if (d.Count == 0) heldBlocks.Remove(col); }
            else d[k] = h;
            heldDirty = true; heldSave.Touch(col);
        }

        /// <summary>An undo puts the old world back: the job's held blocks must not come back afterwards.</summary>
        void ForgetHeldOfJob(int jobId)
        {
            foreach (var col in heldBlocks.Keys.ToList())
            {
                var d = heldBlocks[col];
                foreach (var k in d.Where(kv => kv.Value.JobId == jobId).Select(kv => kv.Key).ToList()) { d.Remove(k); heldCount--; }
                if (d.Count == 0) heldBlocks.Remove(col);
            }
            heldDirty = true; heldSave.TouchAll();
        }

        void ClearHeld()
        {
            heldBlocks.Clear();
            heldCount = 0;
            heldDirty = true; heldSave.Reset();
        }

        /// <summary>Called from Put for pastes and fills. Returns the layers that still go in now (-1 = held back).</summary>
        void HoldLateBlocks(BlockPos pos, ref int solid, ref int fluid)
        {
            if (fluid > 0 && placingJob.Flow != FlowNow)
            {
                // liquids that flow later: kept apart, placed after everything else (LiquidFlow.cs)
                HoldFlow(pos, fluid, placingJob.Id, placingJob.Flow);
                if (heldCount > 0) Forget(pos, false, true);
                fluid = -1;
            }
            else if (fluid >= 0 && flowCount > 0) ForgetFlow(pos);
            bool holdSolid = cfg.GravityBlocksLast && solid > 0 && Falls(solid);
            bool holdFluid = cfg.LiquidsLast && fluid > 0;
            if (holdSolid || holdFluid) Hold(pos, holdSolid ? solid : -1, holdFluid ? fluid : -1, placingJob.Id);
            // a layer written now (not held) replaces anything still waiting for that layer here
            if (heldCount > 0 && ((solid >= 0 && !holdSolid) || (fluid >= 0 && !holdFluid))) Forget(pos, solid >= 0 && !holdSolid, fluid >= 0 && !holdFluid);
            if (holdSolid) solid = -1;
            if (holdFluid) fluid = -1;
        }

        Job QueueLatePass()
        {
            var job = new Job { Id = nextJobId++, Kind = JobKind.Liquids, Label = "sand, gravel and liquids, placed last", OwnerUid = relightOwner, Ready = true };
            var gravity = new List<Cell>();
            var liquid = new List<Cell>();
            foreach (var kv in heldBlocks)
            {
                var (cx, cz, dim) = Dims.FromColKey(kv.Key);
                int lo = dim * Dims.Boundary;
                int minY = int.MaxValue, maxY = 0;
                bool anySolid = false, anyFluid = false;
                foreach (var e in kv.Value)
                {
                    int y = lo + (e.Key >> 10);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y + 1);
                    if (e.Value.Solid >= 0) { anySolid = true; job.Total++; }
                    if (e.Value.Fluid >= 0) { anyFluid = true; job.Total++; }
                }
                // Slice 0 = gravity blocks, 1 = liquids: every gravity block goes in before any liquid
                if (anySolid) gravity.Add(new Cell { CX = cx, CZ = cz, Slice = 0, MinX = cx * CS, MaxX = cx * CS + CS, MinY = minY, MaxY = maxY, MinZ = cz * CS, MaxZ = cz * CS + CS });
                if (anyFluid) liquid.Add(new Cell { CX = cx, CZ = cz, Slice = 1, MinX = cx * CS, MaxX = cx * CS + CS, MinY = minY, MaxY = maxY, MinZ = cz * CS, MaxZ = cz * CS + CS });
            }
            var cells = new List<Cell>();
            if (gravity.Count > 0) cells.AddRange(OrderCells(gravity, true));
            if (liquid.Count > 0) cells.AddRange(OrderCells(liquid, true));
            if (cells.Count == 0) { ClearHeld(); return null; }
            job.Origin = new BlockPos(cells[0].MinX, cells[0].MinY, cells[0].MinZ);
            job.Cells = cells;
            queue.Enqueue(job);
            return job;
        }

        void PlaceHeld(Job job, Cell cell)
        {
            if (!heldBlocks.TryGetValue(cell.ColumnKey, out var d)) return;
            bool gravityPhase = cell.Slice == 0;
            // synchronize=false: the game would otherwise poke every changed block on its next tick, which wakes the
            // liquid (it flows) and makes sand fall. The changed chunks are still marked dirty and sent to players.
            var ba = sapi.World.GetBlockAccessorBulkUpdate(false, cfg.Relight);
            int baseX = cell.CX * CS, baseZ = cell.CZ * CS, baseY = Dims.Base(cell.MinY);
            int n = 0;
            var working = new List<BlockPos>();
            // bottom up, so held sand lands on held sand below it
            foreach (var kv in d.OrderBy(kv => kv.Key >> 10).ToList())
            {
                var h = kv.Value;
                int id = gravityPhase ? h.Solid : h.Fluid;
                if (id < 0) continue;
                var pos = new BlockPos(baseX + (kv.Key & 31), baseY + (kv.Key >> 10), baseZ + ((kv.Key >> 5) & 31));
                if (gravityPhase && sapi.World.Blocks[id].EntityClass != null) working.Add(pos);
                if (gravityPhase) ba.SetBlock(id, pos); else ba.SetBlock(id, pos, BlockLayersAccess.Fluid);
                blocksWritten++;
                n++;
                if (gravityPhase) h.Solid = -1; else h.Fluid = -1;
                if (h.Solid < 0 && h.Fluid < 0) { d.Remove(kv.Key); heldCount--; } else d[kv.Key] = h;
            }
            CommitStill(ba); // no PostCommitCleanup: that would wake liquids up and let them flow
            // Querns, barrels and anvils can fall too, so they are placed here. The game tells the players about their contents at once,
            // but not about the block itself, and a quern without its block gives an error on their side: so tell them of the block first.
            foreach (var p in working) sapi.World.BlockAccessor.MarkBlockDirty(p);
            if (d.Count == 0) heldBlocks.Remove(cell.ColumnKey);
            job.Done += n;
            heldDirty = true; heldSave.Touch(cell.ColumnKey);
        }

        /// <summary>Commit with falling blocks switched off for the moment of the write, so sand and gravel stay where the build puts them.</summary>
        void CommitStill(IBulkBlockAccessor ba)
        {
            if (cfg.GravityBlocksStayPut) SuppressFalling();
            ba.Commit();
        }

        // The game tells the neighbours of changed blocks on a later tick, not during the commit, so falling stays
        // switched off until at least 2 s and 5 server ticks have passed since VAWE's last write. A world save in that
        // window keeps it off (in 1.7.2 the save switched it back on early, and the end-of-job save dropped a few sand
        // and gravel blocks). A small file remembers the world's own setting, so a crash can never leave falling off.
        bool fallingOff, fallingHad, fallingWas;
        long fallingRestoreCb, fallingTickListener;
        int ticksSinceStillCommit;
        double lastStillCommitMs;

        string FallingFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweQueue"), Safe(sapi.World.SavegameIdentifier) + "-falling.txt");

        void SuppressFalling()
        {
            var wc = sapi.World.Config;
            if (wc == null) return;
            if (fallingTickListener == 0) fallingTickListener = sapi.Event.RegisterGameTickListener(_ => ticksSinceStillCommit++, 20);
            ticksSinceStillCommit = 0;
            lastStillCommitMs = sapi.World.ElapsedMilliseconds;
            if (!fallingOff)
            {
                fallingHad = wc.HasAttribute("allowFallingBlocks");
                fallingWas = fallingHad && wc.GetBool("allowFallingBlocks");
                if (fallingHad && !fallingWas) return; // falling is off in this world anyway
                try { File.WriteAllText(FallingFile(), fallingHad ? (fallingWas ? "true" : "false") : "unset"); } catch { }
                wc.SetBool("allowFallingBlocks", false);
                fallingOff = true;
            }
            if (fallingRestoreCb == 0) fallingRestoreCb = sapi.Event.RegisterCallback(_ => MaybeRestoreFalling(), 2000);
        }

        void MaybeRestoreFalling()
        {
            fallingRestoreCb = 0;
            if (!fallingOff) return;
            // An undo that waits for chunks to load is half done: nothing may start to fall into the part that is already back
            bool undoRuns = current != null && current.Kind == JobKind.Undo && current.Started && !paused;
            if (undoRuns || ticksSinceStillCommit < 5 || sapi.World.ElapsedMilliseconds - lastStillCommitMs < 2000)
            {
                fallingRestoreCb = sapi.Event.RegisterCallback(_ => MaybeRestoreFalling(), 500);
                return;
            }
            RestoreFalling();
        }

        /// <summary>
        /// Sand, gravel and other blocks caught in mid-fall. The game turns such a block into a flying one, which stands still while no
        /// player is near. An undo takes the build away under it, so it would hang in the sky, or drop into what was just put back.
        /// Goes by the spot it started from: only blocks this undo puts back anyway are removed.
        /// </summary>
        int RemoveFalling(System.Func<BlockPos, bool> startedHere)
        {
            var gone = sapi.World.LoadedEntities.Values.OfType<EntityBlockFalling>().Where(e => e.Alive && e.initialPos != null && startedHere(e.initialPos)).ToList();
            foreach (var e in gone) e.Die(EnumDespawnReason.Removed);
            return gone.Count;
        }

        /// <summary>True for a spot that a piece of an undo puts back. A piece that holds only some spots says so itself, once it is read.</summary>
        static bool InPiece(Cell c, BlockPos p, BlockSchematic snap)
        {
            int y = p.InternalY;
            if (p.X < c.MinX || p.X >= c.MaxX || y < c.MinY || y >= c.MaxY || p.Z < c.MinZ || p.Z >= c.MaxZ) return false;
            return !c.Sparse || snap != null && snap.Indices.Contains((uint)((y - c.MinY) << 20 | (p.Z - c.MinZ) << 10 | (p.X - c.MinX)));
        }

        /// <summary>Switch falling back to the world's own setting now (shutdown, or the wait is over).</summary>
        void RestoreFalling()
        {
            if (fallingRestoreCb != 0) { sapi.Event.UnregisterCallback(fallingRestoreCb); fallingRestoreCb = 0; }
            if (!fallingOff) return;
            fallingOff = false;
            var wc = sapi.World.Config;
            if (wc != null) { if (fallingHad) wc.SetBool("allowFallingBlocks", fallingWas); else wc.RemoveAttribute("allowFallingBlocks"); }
            try { File.Delete(FallingFile()); } catch { }
        }

        /// <summary>At start-up: if the server stopped while falling was switched off, put the world's own setting back.</summary>
        void RepairFallingAfterCrash()
        {
            try
            {
                string f = FallingFile();
                if (!File.Exists(f)) return;
                string was = File.ReadAllText(f).Trim();
                var wc = sapi.World.Config;
                if (wc != null)
                {
                    if (was == "unset") wc.RemoveAttribute("allowFallingBlocks"); else wc.SetBool("allowFallingBlocks", was == "true");
                    sapi.Logger.Notification("[vawe] put the world's falling-blocks setting back after an unclean stop.");
                }
                File.Delete(f);
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] could not check the falling-blocks setting: " + e.Message); }
        }

        // ------------------------------------------------------------------ kept across restarts

        string HeldFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweQueue"), Safe(sapi.World.SavegameIdentifier) + "-liquids.bin");

        void SaveHeld()
        {
            if (!heldDirty) return;
            heldDirty = false;
            string file = HeldFile();
            if (heldCount == 0) { if (File.Exists(file)) File.Delete(file); heldSave.Reset(); return; }
            // Block codes, not ids, so the file survives mod changes. Only changed columns are rebuilt (SaveCache.cs).
            heldSave.Save(file, heldBlocks, w => w.Write(2), (w, key, h) =>
            {
                w.Write(key);
                w.Write(heldSave.Code(sapi, h.Solid));
                w.Write(heldSave.Code(sapi, h.Fluid));
                w.Write(h.JobId);
            }, msg => sapi.Logger.Warning("[vawe] could not save the blocks waiting for the late pass: " + msg));
        }

        void LoadHeld()
        {
            string file = HeldFile();
            if (!File.Exists(file)) return;
            try
            {
                using var r = new BinaryReader(File.OpenRead(file));
                int format = r.ReadInt32();
                if (format != 1 && format != 2) return;
                int cols = r.ReadInt32();
                var raw = new List<(long col, int key, int solid, int fluid, int job)>();
                for (int i = 0; i < cols; i++)
                {
                    long col = r.ReadInt64();
                    int n = r.ReadInt32();
                    for (int j = 0; j < n; j++)
                    {
                        int key = r.ReadInt32();
                        int s = format == 2 ? r.ReadInt32() : -1;
                        int f = r.ReadInt32();
                        raw.Add((col, key, s, f, r.ReadInt32()));
                    }
                }
                int nc = r.ReadInt32();
                var ids = new int[nc];
                for (int i = 0; i < nc; i++) ids[i] = sapi.World.GetBlock(new AssetLocation(r.ReadString()))?.BlockId ?? 0;
                foreach (var e in raw)
                {
                    int s = e.solid >= 0 && ids[e.solid] > 0 ? ids[e.solid] : -1;
                    int f = e.fluid >= 0 && ids[e.fluid] > 0 ? ids[e.fluid] : -1;
                    if (s < 0 && f < 0) continue;
                    if (!heldBlocks.TryGetValue(e.col, out var d)) heldBlocks[e.col] = d = new Dictionary<int, HeldBlock>();
                    if (!d.ContainsKey(e.key)) heldCount++;
                    d[e.key] = new HeldBlock { Solid = s, Fluid = f, JobId = e.job };
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] saved late-pass blocks unreadable, ignored: " + e.Message); }
            heldSave.TouchAll();
        }
    }
}
