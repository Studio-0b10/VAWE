using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// Liquids last: water (and other liquids) from pastes and fills are held back while the building goes in,
    /// then placed in one pass after all queued building is finished and before the lighting pass.
    /// Placed early, water runs into half-built walls and floors and spills. The pass writes the liquid layer
    /// through the bulk accessor, which does not wake the liquid up, so it stays where the build put it.
    /// </summary>
    public partial class VaweSystem
    {
        struct HeldLiquid { public int Fluid; public int JobId; }

        // chunk column -> (local x | local z << 5 | y << 10) -> liquid waiting there
        readonly Dictionary<long, Dictionary<int, HeldLiquid>> heldLiquids = new Dictionary<long, Dictionary<int, HeldLiquid>>();
        long heldCount;
        bool heldDirty;
        Job placingJob; // the paste or fill whose liquids are being held back right now

        static int LocalKey(BlockPos p) => (p.X & 31) | ((p.Z & 31) << 5) | (p.Y << 10);

        void HoldLiquid(BlockPos pos, int fluid, int jobId)
        {
            long col = ((long)(pos.X / CS) << 32) | (uint)(pos.Z / CS);
            if (!heldLiquids.TryGetValue(col, out var d)) heldLiquids[col] = d = new Dictionary<int, HeldLiquid>();
            int k = LocalKey(pos);
            if (!d.ContainsKey(k)) heldCount++;
            d[k] = new HeldLiquid { Fluid = fluid, JobId = jobId };
            heldDirty = true;
        }

        /// <summary>A later edit empties the liquid layer here: forget a liquid still waiting at this spot.</summary>
        void ForgetLiquid(BlockPos pos)
        {
            long col = ((long)(pos.X / CS) << 32) | (uint)(pos.Z / CS);
            if (heldLiquids.TryGetValue(col, out var d) && d.Remove(LocalKey(pos)))
            {
                heldCount--;
                heldDirty = true;
                if (d.Count == 0) heldLiquids.Remove(col);
            }
        }

        /// <summary>An undo puts the old world back: the job's liquids must not come back afterwards.</summary>
        void ForgetLiquidsOfJob(int jobId)
        {
            foreach (var col in heldLiquids.Keys.ToList())
            {
                var d = heldLiquids[col];
                foreach (var k in d.Where(kv => kv.Value.JobId == jobId).Select(kv => kv.Key).ToList()) { d.Remove(k); heldCount--; }
                if (d.Count == 0) heldLiquids.Remove(col);
            }
            heldDirty = true;
        }

        Job QueueLiquidPass()
        {
            var job = new Job { Id = nextJobId++, Kind = JobKind.Liquids, Label = "water and other liquids, placed last", OwnerUid = relightOwner, Ready = true };
            var cells = new List<Cell>();
            foreach (var kv in heldLiquids)
            {
                int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key;
                int minY = int.MaxValue, maxY = 0;
                foreach (int k in kv.Value.Keys) { int y = k >> 10; minY = Math.Min(minY, y); maxY = Math.Max(maxY, y + 1); }
                var c = new Cell { CX = cx, CZ = cz, MinX = cx * CS, MaxX = cx * CS + CS, MinY = minY, MaxY = maxY, MinZ = cz * CS, MaxZ = cz * CS + CS };
                cells.Add(c);
                job.Total += kv.Value.Count;
            }
            job.Origin = new BlockPos(cells[0].MinX, cells[0].MinY, cells[0].MinZ);
            job.Cells = OrderCells(cells, true);
            queue.Enqueue(job);
            return job;
        }

        void PlaceHeldLiquids(Job job, Cell cell)
        {
            if (!heldLiquids.TryGetValue(cell.ColumnKey, out var d)) return;
            var ba = sapi.World.GetBlockAccessorBulkUpdate(true, cfg.Relight);
            var pos = new BlockPos(0, 0, 0);
            int baseX = cell.CX * CS, baseZ = cell.CZ * CS;
            foreach (var kv in d)
            {
                pos.Set(baseX + (kv.Key & 31), kv.Key >> 10, baseZ + ((kv.Key >> 5) & 31));
                ba.SetBlock(kv.Value.Fluid, pos, BlockLayersAccess.Fluid);
                blocksWritten++;
            }
            ba.Commit(); // no PostCommitCleanup: that would wake the liquid up and let it flow
            job.Done += d.Count;
            heldCount -= d.Count;
            heldLiquids.Remove(cell.ColumnKey);
            heldDirty = true;
        }

        // ------------------------------------------------------------------ kept across restarts

        string LiquidsFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweQueue"), Safe(sapi.World.SavegameIdentifier) + "-liquids.bin");

        void SaveHeldLiquids()
        {
            if (!heldDirty) return;
            heldDirty = false;
            string file = LiquidsFile();
            if (heldCount == 0) { if (File.Exists(file)) File.Delete(file); return; }
            // Block codes, not ids, so the file survives mod changes
            var codes = new List<string>();
            var codeIndex = new Dictionary<int, int>();
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write(1); // format
                w.Write(heldLiquids.Count);
                foreach (var col in heldLiquids)
                {
                    w.Write(col.Key);
                    w.Write(col.Value.Count);
                    foreach (var kv in col.Value)
                    {
                        if (!codeIndex.TryGetValue(kv.Value.Fluid, out int ci)) { ci = codes.Count; codeIndex[kv.Value.Fluid] = ci; codes.Add(sapi.World.GetBlock(kv.Value.Fluid)?.Code?.ToString() ?? "air"); }
                        w.Write(kv.Key);
                        w.Write(ci);
                        w.Write(kv.Value.JobId);
                    }
                }
                w.Write(codes.Count);
                foreach (var c in codes) w.Write(c);
            }
            byte[] bytes = ms.ToArray();
            Task.Run(() =>
            {
                try { File.WriteAllBytes(file + ".tmp", bytes); File.Copy(file + ".tmp", file, true); File.Delete(file + ".tmp"); }
                catch (Exception e) { sapi.Logger.Warning("[vawe] could not save the waiting liquids: " + e.Message); }
            });
        }

        void LoadHeldLiquids()
        {
            string file = LiquidsFile();
            if (!File.Exists(file)) return;
            try
            {
                using var r = new BinaryReader(File.OpenRead(file));
                if (r.ReadInt32() != 1) return;
                int cols = r.ReadInt32();
                var raw = new List<(long col, int key, int ci, int job)>();
                for (int i = 0; i < cols; i++)
                {
                    long col = r.ReadInt64();
                    int n = r.ReadInt32();
                    for (int j = 0; j < n; j++) raw.Add((col, r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                }
                int nc = r.ReadInt32();
                var ids = new int[nc];
                for (int i = 0; i < nc; i++) ids[i] = sapi.World.GetBlock(new AssetLocation(r.ReadString()))?.BlockId ?? 0;
                foreach (var e in raw)
                {
                    if (ids[e.ci] <= 0) continue;
                    if (!heldLiquids.TryGetValue(e.col, out var d)) heldLiquids[e.col] = d = new Dictionary<int, HeldLiquid>();
                    if (!d.ContainsKey(e.key)) heldCount++;
                    d[e.key] = new HeldLiquid { Fluid = ids[e.ci], JobId = e.job };
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] saved waiting liquids unreadable, ignored: " + e.Message); }
        }
    }
}
