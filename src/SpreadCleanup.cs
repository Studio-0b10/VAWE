using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>What a spread-liquid cleanup after an undo may remove.</summary>
    public class SpreadCleanup
    {
        public HashSet<string> Kinds = new HashSet<string>();
        public List<(int minX, int minZ, int maxX, int maxZ)> Boxes = new List<(int, int, int, int)>(); // footprint + margin, per undone paste
        public Dictionary<long, List<(int minY, int maxY)>> Pasted = new Dictionary<long, List<(int, int)>>(); // what the undo itself put back
    }

    /// <summary>
    /// Liquids let loose by /vawe flow run out of the build: off its edges and down to the ground. Undo puts back the
    /// pieces the paste wrote, but not the spots the liquid ran into. So /vawe flow notes where it let liquids go, and
    /// after the undo a cleanup pass removes those liquid kinds within FlowUndoMargin blocks of the build (outside
    /// its pieces any of that liquid, inside them only flowing liquid, since the undo already put back the old blocks).
    /// </summary>
    public partial class VaweSystem
    {
        void NoteFlowFor(Dictionary<int, (HashSet<long> cols, HashSet<string> kinds, int maxY)> touched)
        {
            foreach (var kv in touched)
            {
                var rec = undoRecords.FirstOrDefault(r => r.JobId == kv.Key);
                if (rec == null || rec.Dir == null) continue;
                rec.FlowColumns ??= new List<long>();
                rec.FlowKinds ??= new List<string>();
                foreach (var c in kv.Value.cols) if (!rec.FlowColumns.Contains(c)) rec.FlowColumns.Add(c);
                foreach (var k in kv.Value.kinds) if (!rec.FlowKinds.Contains(k)) rec.FlowKinds.Add(k);
                rec.FlowMaxY = Math.Max(rec.FlowMaxY, kv.Value.maxY);
                WriteManifest(rec);
            }
        }

        /// <summary>After an undo: queue the cleanup of liquid that spread from the undone pastes (if any had /vawe flow).</summary>
        void QueueSpreadCleanup(IEnumerable<UndoRecord> recs)
        {
            int margin = Math.Max(0, cfg.FlowUndoMargin);
            var withFlow = recs.Where(r => r.FlowColumns?.Count > 0 && r.Cells.Count > 0).ToList();
            if (withFlow.Count == 0 || margin == 0) return;
            var sc = new SpreadCleanup();
            var cols = new Dictionary<long, int>(); // column -> top y to scan
            foreach (var r in withFlow)
            {
                foreach (var k in r.FlowKinds ?? new List<string>()) sc.Kinds.Add(k);
                int minX = r.Cells.Min(c => c.MinX) - margin, maxX = r.Cells.Max(c => c.MaxX) + margin;
                int minZ = r.Cells.Min(c => c.MinZ) - margin, maxZ = r.Cells.Max(c => c.MaxZ) + margin;
                sc.Boxes.Add((minX, minZ, maxX, maxZ));
                foreach (var c in r.Cells)
                {
                    long key = Dims.ColKey(c.CX, c.CZ, Dims.Of(c.MinY));
                    if (!sc.Pasted.TryGetValue(key, out var l)) sc.Pasted[key] = l = new List<(int, int)>();
                    l.Add((c.MinY, c.MaxY));
                }
                foreach (long col in r.FlowColumns)
                {
                    var (cx, cz, cdim) = Dims.FromColKey(col);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int x = cx + dx, z = cz + dz;
                            if (x * CS >= maxX || x * CS + CS <= minX || z * CS >= maxZ || z * CS + CS <= minZ) continue;
                            long k = Dims.ColKey(x, z, cdim);
                            cols[k] = Math.Max(cols.TryGetValue(k, out int t) ? t : 0, r.FlowMaxY + 1);
                        }
                }
            }
            var cells = new List<Cell>();
            int mapY = sapi.WorldManager.MapSizeY;
            foreach (var kv in cols)
            {
                var (cx, cz, dim) = Dims.FromColKey(kv.Key);
                int lo = dim * Dims.Boundary, top = lo + mapY;
                for (int y = lo; y < Math.Min(top, kv.Value); y += CS)
                    cells.Add(new Cell { CX = cx, CZ = cz, Slice = 3, MinX = cx * CS, MaxX = cx * CS + CS, MinZ = cz * CS, MaxZ = cz * CS + CS, MinY = y, MaxY = Math.Min(top, Math.Min(kv.Value, y + CS)) });
            }
            if (cells.Count == 0) return;
            var job = new Job { Id = nextJobId++, Kind = JobKind.Liquids, Label = "clearing liquid that spread from the undone build", OwnerUid = relightOwner, Ready = true, Spread = sc, Flow = FlowManual };
            job.Cells = OrderCells(cells, true);
            job.Total = cells.Sum(c => (long)c.Volume);
            job.Origin = new BlockPos(job.Cells[0].MinX, job.Cells[0].MinY, job.Cells[0].MinZ);
            queue.Enqueue(job);
        }

        /// <summary>
        /// Water that got loose by itself (a sand wall that held it fell, somebody broke a block) runs out of the build. A big undo
        /// doesn't tell the game about its changes, so what ran past the edge of the build would hang there without a source.
        /// Remember the pieces that had liquid in them; when the whole undo is in, the game looks at what still runs along
        /// their edges and lets it drain.
        /// </summary>
        void NoteWet(Job job, Cell c)
        {
            var acc = sapi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            for (int y = c.MinY; y < c.MaxY; y++)
                for (int z = c.MinZ; z < c.MaxZ; z++)
                    for (int x = c.MinX; x < c.MaxX; x++)
                    {
                        pos.SetAndCorrectDimension(x, y, z);
                        if (acc.GetBlock(pos, BlockLayersAccess.Fluid).BlockId == 0) continue;
                        (job.Wet ??= new List<Cell>()).Add(c);
                        return;
                    }
        }

        void DrainLeaks(Job job)
        {
            if (job.Wet == null) return;
            var acc = sapi.World.BlockAccessor;
            var loose = new HashSet<BlockPos>();
            void Look(int x, int y, int z)
            {
                if (y < 0) return;
                var pos = new BlockPos(0, 0, 0);
                pos.SetAndCorrectDimension(x, y, z);
                if (RunsLoose(acc.GetBlock(pos, BlockLayersAccess.Fluid))) loose.Add(pos);
            }
            Edges(job.Wet, Look);
            foreach (var p in loose) acc.GetBlock(p, BlockLayersAccess.Fluid).OnNeighbourBlockChange(sapi.World, p, p); // the same call the game makes for a changed block
            job.Wet = null;
        }

        /// <summary>The blocks right below and beside these pieces.</summary>
        static void Edges(List<Cell> pieces, Action<int, int, int> look)
        {
            foreach (var c in pieces)
            {
                for (int x = c.MinX; x < c.MaxX; x++) for (int z = c.MinZ; z < c.MaxZ; z++) look(x, c.MinY - 1, z);
                for (int y = c.MinY; y < c.MaxY; y++)
                {
                    for (int x = c.MinX; x < c.MaxX; x++) { look(x, y, c.MinZ - 1); look(x, y, c.MaxZ); }
                    for (int z = c.MinZ; z < c.MaxZ; z++) { look(c.MinX - 1, y, z); look(c.MaxX, y, z); }
                }
            }
        }

        /// <summary>Liquid that comes from somewhere else. Level 7 is a spring, whichever way it flows.</summary>
        static bool RunsLoose(Block f) => f != null && f.BlockId != 0 && f.LiquidCode != null && f.LiquidLevel < 7;

        void RemoveSpread(Job job, Cell cell)
        {
            var sc = job.Spread;
            if (sc == null) return;
            var acc = sapi.World.BlockAccessor;
            var ba = sapi.World.GetBlockAccessorBulkUpdate(true, true); // synchronize: neighbours hear of it, so leftover flow drains
            sc.Pasted.TryGetValue(cell.ColumnKey, out var pasted);
            var pos = new BlockPos(0, 0, 0);
            int n = 0;
            for (int y = cell.MinY; y < cell.MaxY; y++)
            {
                bool inPasted = pasted != null && pasted.Any(p => y >= p.minY && y < p.maxY);
                for (int x = cell.MinX; x < cell.MaxX; x++)
                    for (int z = cell.MinZ; z < cell.MaxZ; z++)
                    {
                        if (!sc.Boxes.Any(b => x >= b.minX && x < b.maxX && z >= b.minZ && z < b.maxZ)) continue;
                        pos.SetAndCorrectDimension(x, y, z);
                        var f = acc.GetBlock(pos, BlockLayersAccess.Fluid);
                        if (f == null || f.BlockId == 0 || f.LiquidCode == null || !sc.Kinds.Contains(f.LiquidCode)) continue;
                        if (inPasted && f.Variant != null && f.Variant.TryGetValue("flow", out string flow) && flow == "still") continue; // put back by the undo
                        ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                        n++;
                    }
            }
            if (n > 0) ba.Commit();
            blocksWritten += n;
            job.Done += cell.Volume;
        }
    }
}
