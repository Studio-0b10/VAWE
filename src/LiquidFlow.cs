using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Liquids that flow later (-flowlater, -flowmanual, or the LiquidFlow setting). A paste's water and lava are kept
    /// back here instead of going in with the late pass: the whole queue builds and lights first, with no lava falls
    /// or waterfalls running over the work. Then they are placed and woken up so they flow: by themselves once the
    /// queue, the late pass and the lighting are all done ("afterlighting"), or only on /vawe flow ("manual").
    /// /vawe flow cancel drops them. They are saved to disk and survive a restart; undoing their paste drops them.
    /// </summary>
    public partial class VaweSystem
    {
        public const int FlowNow = 0, FlowAfterLighting = 1, FlowManual = 2;

        struct FlowBlock { public int Fluid; public int JobId; public int Mode; }

        // chunk column -> LocalKey -> liquid waiting to flow
        readonly Dictionary<long, Dictionary<int, FlowBlock>> flowBlocks = new Dictionary<long, Dictionary<int, FlowBlock>>();
        long flowCount, flowAuto; // flowAuto: the ones that go by themselves after lighting
        bool flowDirty, flowReleased; // flowReleased: /vawe flow asked for the manual ones too
        readonly ColumnSaveCache flowSave = new ColumnSaveCache();

        int DefaultFlow()
        {
            switch ((cfg.LiquidFlow ?? "now").Trim().ToLowerInvariant())
            {
                case "afterlighting": case "later": return FlowAfterLighting;
                case "manual": return FlowManual;
                default: return FlowNow;
            }
        }

        /// <summary>Takes -flowlater, -flowmanual and -flownow out of the word list.</summary>
        static bool TakeFlowFlags(ref string[] t, ref int mode)
        {
            bool any = false;
            var rest = t.ToList();
            foreach (var w in t)
            {
                string f = w.ToLowerInvariant();
                if (f == "-flowlater") { mode = FlowAfterLighting; any = true; rest.Remove(w); }
                else if (f == "-flowmanual") { mode = FlowManual; any = true; rest.Remove(w); }
                else if (f == "-flownow") { mode = FlowNow; any = true; rest.Remove(w); }
            }
            t = rest.ToArray();
            return any;
        }

        static string FlowFlag(int mode) => mode == FlowAfterLighting ? " -flowlater" : mode == FlowManual ? " -flowmanual" : " -flownow";

        static string FlowText(Job job)
        {
            if (job.WaterInFile + job.LavaInFile - job.LiquidsSkipped <= 0) return "";
            return job.Flow == FlowAfterLighting ? " The liquids are held back and start to flow once all building and lighting is done."
                 : job.Flow == FlowManual ? " The liquids are held back until /vawe flow (/vawe flow cancel drops them)."
                 : "";
        }

        void HoldFlow(BlockPos pos, int fluid, int jobId, int mode)
        {
            long col = ColKey(pos);
            if (!flowBlocks.TryGetValue(col, out var d)) flowBlocks[col] = d = new Dictionary<int, FlowBlock>();
            int k = LocalKey(pos);
            if (d.TryGetValue(k, out var old)) { if (old.Mode == FlowAfterLighting) flowAuto--; } else flowCount++;
            if (mode == FlowAfterLighting) flowAuto++;
            d[k] = new FlowBlock { Fluid = fluid, JobId = jobId, Mode = mode };
            flowDirty = true; flowSave.Touch(col);
        }

        void ForgetFlow(BlockPos pos)
        {
            long col = ColKey(pos);
            if (!flowBlocks.TryGetValue(col, out var d)) return;
            if (d.Remove(LocalKey(pos), out var old)) { flowCount--; if (old.Mode == FlowAfterLighting) flowAuto--; flowDirty = true; flowSave.Touch(col); if (d.Count == 0) flowBlocks.Remove(col); }
        }

        void ForgetFlowOfJob(int jobId)
        {
            foreach (var col in flowBlocks.Keys.ToList())
            {
                var d = flowBlocks[col];
                foreach (var k in d.Where(kv => kv.Value.JobId == jobId).Select(kv => kv.Key).ToList()) { if (d[k].Mode == FlowAfterLighting) flowAuto--; d.Remove(k); flowCount--; }
                if (d.Count == 0) flowBlocks.Remove(col);
            }
            flowDirty = true; flowSave.TouchAll();
        }

        long FlowWaiting(bool manualToo) => manualToo ? flowCount : flowAuto;

        /// <summary>Queue the liquids that are due to flow (the after-lighting ones, or all after /vawe flow) as one job.</summary>
        Job QueueFlow(bool manualToo)
        {
            var job = new Job { Id = nextJobId++, Kind = JobKind.Liquids, Label = "liquids starting to flow", OwnerUid = relightOwner, Ready = true, Flow = manualToo ? FlowManual : FlowAfterLighting };
            var cells = new List<Cell>();
            foreach (var kv in flowBlocks)
            {
                var (cx, cz, dim) = Dims.FromColKey(kv.Key);
                int lo = dim * Dims.Boundary;
                int minY = int.MaxValue, maxY = 0, n = 0;
                foreach (var e in kv.Value)
                {
                    if (!manualToo && e.Value.Mode != FlowAfterLighting) continue;
                    int y = lo + (e.Key >> 10); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y + 1); n++;
                }
                if (n == 0) continue;
                job.Total += n;
                // Slice 2 = liquids that flow
                cells.Add(new Cell { CX = cx, CZ = cz, Slice = 2, MinX = cx * CS, MaxX = cx * CS + CS, MinY = minY, MaxY = maxY, MinZ = cz * CS, MaxZ = cz * CS + CS });
            }
            if (cells.Count == 0) { nextJobId--; return null; }
            job.Cells = OrderCells(cells, true);
            job.Origin = new BlockPos(job.Cells[0].MinX, job.Cells[0].MinY, job.Cells[0].MinZ);
            queue.Enqueue(job);
            return job;
        }

        void PlaceFlowing(Job job, Cell cell)
        {
            if (!flowBlocks.TryGetValue(cell.ColumnKey, out var d)) return;
            bool manualToo = job.Flow == FlowManual;
            // synchronize=true: the game pokes every changed block on its next tick, which wakes the liquid up so it
            // flows. relight=true: the game's own lighting thread lights the lava glow.
            var ba = sapi.World.GetBlockAccessorBulkUpdate(true, true);
            int baseX = cell.CX * CS, baseZ = cell.CZ * CS, baseY = Dims.Base(cell.MinY), n = 0;
            // per paste: where its liquids were let go, so its undo can clear what spreads (SpreadCleanup.cs)
            var touched = new Dictionary<int, (HashSet<long> cols, HashSet<string> kinds, int maxY)>();
            foreach (var kv in d.OrderBy(kv => kv.Key >> 10).ToList())
            {
                if (!manualToo && kv.Value.Mode != FlowAfterLighting) continue;
                var pos = new BlockPos(baseX + (kv.Key & 31), baseY + (kv.Key >> 10), baseZ + ((kv.Key >> 5) & 31));
                ba.SetBlock(kv.Value.Fluid, pos, BlockLayersAccess.Fluid);
                if (!touched.TryGetValue(kv.Value.JobId, out var t)) t = (new HashSet<long>(), new HashSet<string>(), 0);
                t.cols.Add(cell.ColumnKey);
                var lb = sapi.World.GetBlock(kv.Value.Fluid);
                if (lb?.LiquidCode != null) t.kinds.Add(lb.LiquidCode);
                touched[kv.Value.JobId] = (t.cols, t.kinds, Math.Max(t.maxY, pos.InternalY));
                if (kv.Value.Mode == FlowAfterLighting) flowAuto--;
                d.Remove(kv.Key); flowCount--; n++;
            }
            ba.Commit();
            if (d.Count == 0) flowBlocks.Remove(cell.ColumnKey);
            NoteFlowFor(touched);
            blocksWritten += n;
            job.Done += n;
            flowDirty = true; flowSave.Touch(cell.ColumnKey);
        }

        TextCommandResult OnFlow(TextCommandCallingArgs args)
        {
            string word = args.Parsers[0].IsMissing ? null : (string)args[0];
            if (word != null && word.Equals("cancel", StringComparison.OrdinalIgnoreCase))
            {
                long n = flowCount;
                flowBlocks.Clear(); flowCount = 0; flowAuto = 0; flowDirty = true; flowSave.Reset(); flowReleased = false;
                return TextCommandResult.Success(n > 0 ? $"VAWE: dropped {n:N0} liquid blocks that were waiting to flow. They will not be placed." : "No liquids are waiting to flow.");
            }
            if (flowCount == 0) return TextCommandResult.Success("No liquids are waiting to flow.");
            bool busy = current != null || queue.Count > 0 || heldCount > 0 || pendingRelight.Count > 0;
            flowReleased = true;
            return TextCommandResult.Success(busy
                ? $"VAWE: {flowCount:N0} liquid blocks will start to flow once the building and lighting now queued are done."
                : $"VAWE: placing {flowCount:N0} liquid blocks now; they start to flow as they go in.");
        }


        string FlowStatus() => flowCount == 0 ? "" : flowAuto == flowCount && !flowReleased
            ? $" {flowCount:N0} liquid blocks wait to flow once building and lighting are done (/vawe flow cancel drops them)."
            : $" {flowCount:N0} liquid blocks wait for /vawe flow" + (flowAuto > 0 ? $" ({flowAuto:N0} of them go by themselves after the lighting)" : "") + (flowReleased ? ", released: they go after the lighting" : "") + ". /vawe flow cancel drops them.";

        /// <summary>From OnTick when VAWE is idle: start the liquids that are due.</summary>
        void MaybeStartFlow()
        {
            if (flowCount == 0) return;
            if (flowReleased) { flowReleased = false; QueueFlow(true); return; }
            if (FlowWaiting(false) > 0) QueueFlow(false);
        }

        // ------------------------------------------------------------------ kept across restarts

        string FlowFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweQueue"), Safe(sapi.World.SavegameIdentifier) + "-flow.bin");

        void SaveFlow()
        {
            if (!flowDirty) return;
            flowDirty = false;
            string file = FlowFile();
            if (flowCount == 0) { try { if (File.Exists(file)) File.Delete(file); } catch { } flowSave.Reset(); return; }
            // only changed columns are rebuilt (SaveCache.cs)
            bool released = flowReleased;
            flowSave.Save(file, flowBlocks, w => { w.Write(1); w.Write(released); }, (w, key, fb) =>
            {
                w.Write(key); w.Write(flowSave.Code(sapi, fb.Fluid)); w.Write(fb.JobId); w.Write(fb.Mode);
            }, msg => sapi.Logger.Warning("[vawe] could not save the liquids waiting to flow: " + msg));
        }

        void LoadFlow()
        {
            string file = FlowFile();
            if (!File.Exists(file)) return;
            try
            {
                using var r = new BinaryReader(File.OpenRead(file));
                if (r.ReadInt32() != 1) return;
                flowReleased = r.ReadBoolean();
                int cols = r.ReadInt32();
                var raw = new List<(long col, int key, int code, int job, int mode)>();
                for (int i = 0; i < cols; i++)
                {
                    long col = r.ReadInt64();
                    int n = r.ReadInt32();
                    for (int j = 0; j < n; j++) raw.Add((col, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                }
                int nc = r.ReadInt32();
                var ids = new int[nc];
                for (int i = 0; i < nc; i++) ids[i] = sapi.World.GetBlock(new AssetLocation(r.ReadString()))?.BlockId ?? 0;
                foreach (var e in raw)
                {
                    if (e.code < 0 || e.code >= nc || ids[e.code] <= 0) continue;
                    if (!flowBlocks.TryGetValue(e.col, out var d)) flowBlocks[e.col] = d = new Dictionary<int, FlowBlock>();
                    if (!d.ContainsKey(e.key)) { flowCount++; if (e.mode == FlowAfterLighting) flowAuto++; }
                    d[e.key] = new FlowBlock { Fluid = ids[e.code], JobId = e.job, Mode = e.mode };
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] saved liquids waiting to flow unreadable, ignored: " + e.Message); }
            flowSave.TouchAll();
        }
    }
}
