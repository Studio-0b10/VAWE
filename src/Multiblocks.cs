using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// Blocks bigger than one block space (BlockBehaviorMultiblock: a "controller" block plus game-made filler blocks
    /// called multiblock-&lt;type&gt;-x-y-z around it). The game adds the fillers itself, so they are not in the file and
    /// can sit outside the pieces VAWE records for undo. Before 1.7.3 an undo left them standing (and they then
    /// dropped), and a fill over a controller left its fillers behind.
    ///  - paste: the filler spots of every controller it writes go in the undo record; undo clears them
    ///  - any job that overwrites a controller: its fillers outside the piece are cleared and kept in the undo record;
    ///    undo puts them back next to the controller it restores
    /// </summary>
    public partial class VaweSystem
    {
        readonly Dictionary<int, bool> multiblockIds = new Dictionary<int, bool>();

        BlockBehaviorMultiblock Multiblock(Block b)
        {
            if (b == null || b.BlockId == 0) return null;
            if (!multiblockIds.TryGetValue(b.BlockId, out bool has))
            {
                has = b.GetBehavior<BlockBehaviorMultiblock>() != null;
                multiblockIds[b.BlockId] = has;
            }
            return has ? b.GetBehavior<BlockBehaviorMultiblock>() : null;
        }

        List<BlockPos> FillerSpots(Block controller, BlockPos pos)
        {
            var spots = new List<BlockPos>();
            var mb = Multiblock(controller);
            if (mb == null) return spots;
            try { mb.IterateOverEach(pos, p => { if (!p.Equals(pos)) spots.Add(p.Copy()); return true; }); } catch { }
            return spots;
        }

        static bool Inside(Cell c, BlockPos p) => p.X >= c.MinX && p.X < c.MaxX && p.Y >= c.MinY && p.Y < c.MaxY && p.Z >= c.MinZ && p.Z < c.MaxZ;

        /// <summary>After a piece is written: note the fillers of controllers it placed, and clear the fillers of controllers it overwrote.</summary>
        void TidyMultiblocks(Job job, Cell cell, List<(BlockPos pos, Block block)> oldControllers)
        {
            try
            {
                var acc = sapi.World.BlockAccessor;
                // Controllers this paste wrote: their filler spots are cleared again on undo
                if (job.Kind == JobKind.Paste && job.Undo != null && cell.Entries != null && job.Map.Values.Any(b => Multiblock(b) != null))
                {
                    uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
                    foreach (int i in cell.Entries)
                    {
                        if (!job.Map.TryGetValue(job.Schem.BlockIds[i], out Block b) || Multiblock(b) == null) continue;
                        uint idx = job.Schem.Indices[i];
                        var pos = new BlockPos(job.Origin.X + (int)(idx & mask), job.Origin.Y + (int)((idx >> 20) & mask), job.Origin.Z + (int)((idx >> 10) & mask));
                        job.Undo.Fillers ??= new List<int[]>();
                        foreach (var s in FillerSpots(b, pos)) job.Undo.Fillers.Add(new[] { s.X, s.Y, s.Z });
                    }
                }
                // Controllers this piece overwrote: their fillers outside the piece would be left floating
                if (oldControllers == null || oldControllers.Count == 0) return;
                var gone = new List<BlockPos>();
                foreach (var (pos, block) in oldControllers)
                {
                    if (acc.GetBlock(pos).BlockId == block.BlockId) continue; // still there
                    foreach (var s in FillerSpots(block, pos))
                    {
                        if (Inside(cell, s)) continue; // the piece wrote this spot itself
                        var f = acc.GetBlock(s);
                        if (f is not BlockMultiblock) continue;
                        if (job.Undo != null) (job.Undo.FillersBack ??= new List<string>()).Add($"{s.X},{s.InternalY},{s.Z},{f.Code}");
                        gone.Add(s);
                    }
                }
                if (gone.Count == 0) return;
                var ba = sapi.World.GetBlockAccessorBulkUpdate(true, cfg.Relight);
                foreach (var s in gone) ba.SetBlock(0, s);
                CommitStill(ba);
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] multiblock fillers not tidied: " + e.Message); }
        }

        // Big furniture of some mods (an organ, a fireplace) is one block that knows its other parts and takes them away with it.
        // Those parts may stand in the next piece, which has not been recorded yet: its undo snapshot would only find air there.
        const int PartReach = 8;

        /// <summary>The blocks just outside this piece that something in it might take along when it goes.</summary>
        List<(BlockPos, Block)> PartsBeside(Cell c, BlockSchematic snap)
        {
            if (snap?.BlockEntities == null || snap.BlockEntities.Count == 0) return null;
            var acc = sapi.World.BlockAccessor;
            var seen = new HashSet<(int, int, int)>();
            var found = new List<(BlockPos, Block)>();
            foreach (uint idx in snap.BlockEntities.Keys)
            {
                int bx = c.MinX + (int)(idx & 0x3ff), by = c.MinY + (int)((idx >> 20) & 0x3ff), bz = c.MinZ + (int)((idx >> 10) & 0x3ff);
                if (bx - c.MinX >= PartReach && c.MaxX - bx > PartReach && by - c.MinY >= PartReach && c.MaxY - by > PartReach && bz - c.MinZ >= PartReach && c.MaxZ - bz > PartReach) continue;
                for (int x = bx - PartReach; x <= bx + PartReach; x++)
                    for (int z = bz - PartReach; z <= bz + PartReach; z++)
                    {
                        bool across = x < c.MinX || x >= c.MaxX || z < c.MinZ || z >= c.MaxZ;
                        for (int y = by - PartReach; y <= by + PartReach; y++)
                        {
                            if (!across && y >= c.MinY && y < c.MaxY) { y = c.MaxY - 1; continue; } // inside the piece: recorded already
                            if (!seen.Add((x, y, z))) continue;
                            var p = new BlockPos(0, 0, 0);
                            p.SetAndCorrectDimension(x, y, z);
                            var b = acc.GetBlock(p, BlockLayersAccess.Solid);
                            if (b != null && b.BlockId != 0) found.Add((p, b));
                        }
                    }
            }
            return found;
        }

        /// <summary>After a piece went in: what disappeared beside it goes on the undo list.</summary>
        void NoteTakenAlong(Job job, List<(BlockPos pos, Block block)> beside)
        {
            if (beside == null || job.Undo == null) return;
            foreach (var (p, b) in beside)
                if (sapi.World.BlockAccessor.GetBlock(p, BlockLayersAccess.Solid)?.BlockId == 0) (job.Undo.FillersBack ??= new List<string>()).Add($"{p.X},{p.InternalY},{p.Z},{b.Code}");
        }

        /// <summary>At the end of an undo: clear the fillers its paste caused, put back the ones its job cleared.</summary>
        void UndoMultiblocks(UndoRecord r)
        {
            if ((r.Fillers == null || r.Fillers.Count == 0) && (r.FillersBack == null || r.FillersBack.Count == 0)) return;
            try
            {
                var acc = sapi.World.BlockAccessor;
                var ba = sapi.World.GetBlockAccessorBulkUpdate(true, cfg.Relight);
                int cleared = 0, back = 0;
                foreach (var f in r.Fillers ?? new List<int[]>())
                {
                    var p = new BlockPos(f[0], f[1], f[2]);
                    if (acc.GetBlock(p) is BlockMultiblock) { ba.SetBlock(0, p); cleared++; }
                }
                foreach (var line in r.FillersBack ?? new List<string>())
                {
                    var t = line.Split(',', 4);
                    if (t.Length < 4) continue;
                    var b = sapi.World.GetBlock(new AssetLocation(t[3]));
                    var p = new BlockPos(0, 0, 0);
                    p.SetAndCorrectDimension(int.Parse(t[0]), int.Parse(t[1]), int.Parse(t[2]));
                    if (b != null && acc.GetBlock(p).BlockId == 0) { ba.SetBlock(b.BlockId, p); back++; }
                }
                CommitStill(ba);
                if (cfg.DebugLog) sapi.Logger.Notification($"[vawe] undo #{r.JobId}: cleared {cleared} multiblock filler(s), put back {back}.");
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] multiblock fillers not tidied on undo: " + e.Message); }
        }
    }
}
