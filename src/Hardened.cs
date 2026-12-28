using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// Lava and water that run out over the edge of a build meet there and turn to rock (obsidian, basalt). An undo puts back the
    /// pieces the build was in, but that rock lies beside them and is no liquid that drains: a frame of it stayed in the air.
    /// The game's own code says when it makes such rock. VAWE remembers where, and an undo takes along what is new around its pieces.
    /// </summary>
    public partial class VaweSystem
    {
        const int HardenedMargin = 16, HardenedMost = 200000;

        class HardSpot { public int Before; public double AtMs; public DateTime At; }

        readonly Dictionary<BlockPos, HardSpot> hardened = new Dictionary<BlockPos, HardSpot>();

        void WatchHardening()
        {
            try
            {
                var type = AccessTools.TypeByName("Vintagestory.GameContent.BlockBehaviorFiniteSpreadingLiquid");
                var m = type == null ? null : AccessTools.Method(type, "ReplaceLiquidBlock", new[] { typeof(Block), typeof(BlockPos), typeof(IWorldAccessor) });
                if (m == null) { sapi.Logger.Notification("[vawe] this game version turns lava to rock differently: an undo can leave such rock beside the build."); return; }
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(VaweSystem), nameof(HardenPrefix)));
            }
            catch (Exception e) { sapi.Logger.Notification("[vawe] rock from lava and water is not watched (" + e.Message + ")."); }
        }

        // Always lets the game go on; it only takes note. The rock itself comes a moment later, so what lies there now is what was there before
        static void HardenPrefix(BlockPos pos, IWorldAccessor world)
        {
            var g = guard;
            if (g == null || world.Side != EnumAppSide.Server) return;
            try { g.NoteHardened(pos); g.NoteHardened(pos.DownCopy()); } // it goes one lower when nothing would hold it
            catch (Exception e) { g.sapi.Logger.Debug("[vawe] " + e.Message); }
        }

        void NoteHardened(BlockPos pos)
        {
            if (undoRecords.Count == 0) return; // nothing to undo: nobody will ask
            if (hardened.Count >= HardenedMost) hardened.Clear();
            int before = sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).BlockId;
            if (!hardened.TryGetValue(pos, out var t)) hardened[pos.Copy()] = t = new HardSpot { Before = before };
            else if (!TurnedToRock(before)) t.Before = before;
            t.AtMs = sapi.World.ElapsedMilliseconds;
            t.At = DateTime.UtcNow;
        }

        HashSet<int> rockFromLiquid;

        /// <summary>The kinds of rock that lava, or another mod's liquid, turns to.</summary>
        bool TurnedToRock(int id)
        {
            if (rockFromLiquid == null)
            {
                rockFromLiquid = new HashSet<int>();
                foreach (var b in sapi.World.Blocks)
                    foreach (var bh in b?.BlockBehaviors ?? Array.Empty<BlockBehavior>())
                    {
                        if (bh.GetType().Name != "BlockBehaviorFiniteSpreadingLiquid" || bh.propertiesAtString == null) continue;
                        var p = Newtonsoft.Json.Linq.JObject.Parse(bh.propertiesAtString);
                        foreach (var key in new[] { "sourceReplacementCode", "flowingReplacementCode" })
                            if ((string)p[key] is string code && sapi.World.GetBlock(AssetLocation.Create(code, b.Code.Domain)) is Block rock) rockFromLiquid.Add(rock.BlockId);
                    }
            }
            return id != 0 && rockFromLiquid.Contains(id);
        }

        /// <summary>After an undo of a build with liquid in it: take the new rock around it along, now and while the last of the liquid runs out.</summary>
        void SweepHardened(Job job, List<Cell> wet)
        {
            if (wet == null || wet.Count == 0) return;
            var since = DateTime.MinValue;
            foreach (var r in job.ReplaysAll ?? (job.Replays == null ? new List<UndoRecord>() : new List<UndoRecord> { job.Replays }))
                if (DateTime.TryParse(r.Created, null, System.Globalization.DateTimeStyles.AssumeLocal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var made) && (since == DateTime.MinValue || made < since)) since = made;
            var boxes = wet.GroupBy(c => c.ColumnKey).Select(g => (g.Min(c => c.MinX), g.Min(c => c.MinZ), g.Max(c => c.MaxX), g.Max(c => c.MaxZ), g.Max(c => c.MaxY), Dims.Of(g.First().MinY))).ToList();
            var pieces = job.Cells.Take(job.Next).GroupBy(c => c.ColumnKey).ToDictionary(g => g.Key, g => g.ToList());
            bool PutBack(BlockPos p, double atMs) => pieces.TryGetValue(Dims.ColKey(p.X / CS, p.Z / CS, p.dimension), out var own) && own.Any(c => (c.Sparse ? InBox(c, p) && atMs == double.MinValue : InPiece(c, p, null)) && atMs < c.PutBackMs);
            void Once()
            {
                var acc = sapi.World.BlockAccessor;
                var ba = sapi.World.GetBlockAccessorBulkUpdate(true, true); // synchronize: neighbours hear of it
                int n = 0;
                foreach (var p in hardened.Keys.ToList())
                {
                    var t = hardened[p];
                    if (t.At < since || !boxes.Any(b => p.dimension == b.Item6 && p.InternalY <= b.Item5 && p.X >= b.Item1 - HardenedMargin && p.X < b.Item3 + HardenedMargin && p.Z >= b.Item2 - HardenedMargin && p.Z < b.Item4 + HardenedMargin)) continue;
                    // Inside a piece the undo has put everything back already; only what turned to rock after that is wrong there
                    if (PutBack(p, t.AtMs)) continue;
                    int now = acc.GetBlock(p, BlockLayersAccess.Solid).BlockId;
                    if (now == t.Before || !TurnedToRock(now)) continue;
                    ba.SetBlock(t.Before, p);
                    hardened.Remove(p);
                    n++;
                }
                var leaked = Leaked(wet, q => PutBack(q, double.MinValue));
                foreach (var p in leaked) { ba.SetBlock(0, p, BlockLayersAccess.Fluid); n++; }
                if (n > 0) ba.Commit();
                // A stream of the land can have been part of it: what is left of it runs on, as if a block beside it was dug away
                var rest = new HashSet<BlockPos>();
                foreach (var p in leaked)
                    foreach (var f in BlockFacing.ALLFACES)
                    {
                        var q = p.AddCopy(f);
                        if (acc.GetBlock(q, BlockLayersAccess.Fluid) is Block b && b.BlockId != 0 && b.LiquidCode != null) rest.Add(q);
                    }
                foreach (var q in rest) acc.GetBlock(q, BlockLayersAccess.Fluid).OnNeighbourBlockChange(sapi.World, q, q);
            }
            Once();
            foreach (int ms in new[] { 3000, 8000, 20000, 45000 }) sapi.Event.RegisterCallback(_ => { try { Once(); } catch (Exception e) { sapi.Logger.Warning("[vawe] rock beside an undone build: " + e.Message); } }, ms);
        }

        static bool InBox(Cell c, BlockPos p) => p.X >= c.MinX && p.X < c.MaxX && p.InternalY >= c.MinY && p.InternalY < c.MaxY && p.Z >= c.MinZ && p.Z < c.MaxZ;

        /// <summary>
        /// Everything that runs on from the edges of these pieces, down to the ground. By itself lava needs a second for each block
        /// it lets go of, so from a high build it hung there for minutes. Springs are left alone.
        /// </summary>
        List<BlockPos> Leaked(List<Cell> wet, System.Func<BlockPos, bool> putBack)
        {
            const int most = 100000;
            var acc = sapi.World.BlockAccessor;
            var found = new List<BlockPos>();
            var seen = new HashSet<BlockPos>();
            void Look(int x, int y, int z)
            {
                if (y < 0 || found.Count >= most) return;
                var pos = new BlockPos(0, 0, 0);
                pos.SetAndCorrectDimension(x, y, z);
                if (!RunsLoose(acc.GetBlock(pos, BlockLayersAccess.Fluid)) || !seen.Add(pos) || putBack(pos)) return;
                found.Add(pos);
            }
            Edges(wet, Look);
            for (int i = 0; i < found.Count; i++)
            {
                int x = found[i].X, y = found[i].InternalY, z = found[i].Z;
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++) Look(x + dx, y + dy, z + dz);
            }
            return found;
        }
    }
}
