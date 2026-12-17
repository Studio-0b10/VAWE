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
                        if (job.Undo != null) (job.Undo.FillersBack ??= new List<string>()).Add($"{s.X},{s.Y},{s.Z},{f.Code}");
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
                    var p = new BlockPos(int.Parse(t[0]), int.Parse(t[1]), int.Parse(t[2]));
                    if (b != null && acc.GetBlock(p).BlockId == 0) { ba.SetBlock(b.BlockId, p); back++; }
                }
                CommitStill(ba);
                if (cfg.DebugLog) sapi.Logger.Notification($"[vawe] undo #{r.JobId}: cleared {cleared} multiblock filler(s), put back {back}.");
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] multiblock fillers not tidied on undo: " + e.Message); }
        }
    }
}
