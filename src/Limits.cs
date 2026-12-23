using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>Admin limits for players: blocks per job (and per batch or script) and jobs waiting per player.
    /// The console and players with LimitsBypassPrivilege (admins) have none.</summary>
    public partial class VaweSystem
    {
        readonly Dictionary<int, long> unitBlocks = new Dictionary<int, long>(); // batch/script number: blocks so far
        int limitFree; // > 0 while a batch or script queues its own jobs (it was checked once, as one job)

        bool Unlimited(string uid)
        {
            if (uid == null) return true;
            var pl = sapi.World.PlayerByUid(uid) as IServerPlayer;
            return pl == null || pl.HasPrivilege(cfg.LimitsBypassPrivilege);
        }

        bool Unlimited(Caller c) => c.Player == null || c.HasPrivilege(cfg.LimitsBypassPrivilege);

        const string RaiseHint = "An admin can change this in ModConfig/vawe.json";

        /// <summary>Null, or why this player may not queue another job now. A batch or script counts as one job.</summary>
        string QueueLimitError(TextCommandCallingArgs args)
        {
            if (limitFree > 0 || cfg.MaxQueuedJobsPerPlayer <= 0 || Unlimited(args.Caller)) return null;
            string uid = args.Caller.Player.PlayerUID;
            var jobs = new List<Job>(queue);
            if (current != null) jobs.Add(current);
            int mine = jobs.Where(j => j.OwnerUid == uid && (j.Kind == JobKind.Paste || j.Kind == JobKind.Fill || j.Kind == JobKind.Undo))
                           .Select(j => j.Group != 0 ? "b" + j.Group : j.Script != 0 ? "s" + j.Script : "j" + j.Id).Distinct().Count();
            if (mine < cfg.MaxQueuedJobsPerPlayer) return null;
            return $"You already have {mine} VAWE job(s) waiting or running; players may have {cfg.MaxQueuedJobsPerPlayer} at a time. Wait for one to finish, or /vawe cancel one. {RaiseHint} (MaxQueuedJobsPerPlayer, 0 = no limit).";
        }

        /// <summary>Null, or why a job of this many blocks is too big for this player.</summary>
        string BlockLimitError(bool unlimited, long blocks, string what)
        {
            if (unlimited || cfg.MaxJobBlocks <= 0 || blocks <= cfg.MaxJobBlocks) return null;
            return $"{what} is {blocks:N0} blocks; players may do at most {cfg.MaxJobBlocks:N0} blocks per job (a whole batch counts as one job). Make it smaller or split it. {RaiseHint} (MaxJobBlocks, 0 = no limit).";
        }

        /// <summary>A paste has been read: refuse it if it is too big (alone, or with the rest of its batch or script so far).</summary>
        bool PasteTooBig(Job job)
        {
            if (cfg.MaxJobBlocks <= 0 || Unlimited(job.OwnerUid)) return false;
            int unit = job.Group != 0 ? job.Group : job.Script != 0 ? -job.Script : 0;
            long sum = job.Total + (unit != 0 && unitBlocks.TryGetValue(unit, out long had) ? had : 0);
            string err = BlockLimitError(false, sum, $"Job #{job.Id} {job.Label}" + (unit != 0 ? $" with the rest of its {(job.Group != 0 ? "batch" : "script")} so far" : ""));
            if (err == null) { if (unit != 0) unitBlocks[unit] = sum; return false; }
            Tell(job, err + " It was not built.");
            RemoveFromQueue(job);
            if (unit != 0)
            {
                var rest = queue.Where(j => j != job && (job.Group != 0 ? j.Group == job.Group : j.Script == job.Script)).ToList();
                foreach (var j in rest) RemoveFromQueue(j);
                if (rest.Count > 0) Tell(job, $"The rest of it ({rest.Count} job(s)) is cancelled too. /vawe undo takes back what was built.");
            }
            return true;
        }

        /// <summary>Blocks a shape really covers (its box can be far bigger, e.g. a hollow sphere). Stops counting past the limit.</summary>
        long ShapeBlocks(Shape shape, List<Cell> cells, long upTo = 0)
        {
            long n = 0, stop = upTo > 0 ? upTo : cfg.MaxJobBlocks + 1;
            foreach (var c in cells)
                for (int x = c.MinX; x < c.MaxX; x++)
                    for (int y = c.MinY; y < c.MaxY; y++)
                        for (int z = c.MinZ; z < c.MaxZ; z++)
                        {
                            bool inside = shape.Kind == ShapeKind.Custom ? shape.Classify != null && shape.Classify(x - shape.CX, y - shape.CY, z - shape.CZ) > 0 : shape.Contains(x, y, z);
                            if (inside && ++n >= stop) return n;
                        }
            return n;
        }

        /// <summary>The limits, for /vawe help and the CUI.</summary>
        string LimitsText() =>
            $"Limits for players (admins with '{cfg.LimitsBypassPrivilege}' and the console have none): " +
            (cfg.MaxJobBlocks > 0 ? $"{cfg.MaxJobBlocks:N0} blocks per job" : "no block limit") + ", " +
            (cfg.MaxQueuedJobsPerPlayer > 0 ? $"{cfg.MaxQueuedJobsPerPlayer} jobs at a time" : "no job limit") + $". Minecraft imports: at most {cfg.MaxImportSize} blocks each way.";
    }
}
