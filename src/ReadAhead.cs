using System.Linq;

namespace Vawe
{
    public partial class VaweSystem
    {
        /// <summary>Start reading the files of the next few queued pastes (ReadAheadPastes), not all of them at once.</summary>
        void PumpPrepare()
        {
            int ahead = 0;
            if (current != null && current.Kind == JobKind.Paste) ahead++;
            foreach (var j in queue)
            {
                if (j.Kind != JobKind.Paste) continue;
                if (ahead >= System.Math.Max(1, cfg.ReadAheadPastes)) break;
                ahead++;
                if (j.PrepareStart != null) { var go = j.PrepareStart; j.PrepareStart = null; go(); }
            }
        }
    }
}
