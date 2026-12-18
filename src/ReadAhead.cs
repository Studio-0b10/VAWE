using System.Linq;

namespace Vawe
{
    public partial class VaweSystem
    {
        /// <summary>Start reading the files of the next few queued pastes (ReadAheadPastes), not all of them at once,
        /// and stop early once the files already in memory reach ReadAheadMaxMB (big files take many times their size
        /// in memory). The next paste in line is always read, so the queue never waits on the budget.</summary>
        void PumpPrepare()
        {
            int ahead = 0;
            long bytes = 0, budget = System.Math.Max(1, cfg.ReadAheadMaxMB) * 1024L * 1024L;
            if (current != null && current.Kind == JobKind.Paste) { ahead++; bytes += current.FileBytes; }
            foreach (var j in queue)
            {
                if (j.Kind != JobKind.Paste) continue;
                if (ahead >= System.Math.Max(1, cfg.ReadAheadPastes)) break;
                if (j.PrepareStart != null && ahead > 0 && bytes + j.FileBytes > budget) break;
                ahead++;
                bytes += j.FileBytes;
                if (j.PrepareStart != null) { var go = j.PrepareStart; j.PrepareStart = null; go(); }
            }
        }
    }
}
