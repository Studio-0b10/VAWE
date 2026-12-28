using System;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Runs VAWE's lighting pass (LightPass) on a background thread of its own, so the server's main thread never stalls on it.
    /// LightGuard pauses the game's own Relight thread while a tile is lit, so the two never write light at once, and VAWE writes
    /// no blocks until the tile is done.
    /// </summary>
    public class LightWorker : IAsyncServerSystem
    {
        readonly LightPass pass;
        volatile int state;                 // 0 idle, 1 work handed over, 2 working, 3 done
        (int cx1, int cz1, int cx2, int cz2, int dim) work;
        List<Vec3i> changed;
        string error;
        double workMs;

        public bool Available { get; }
        public string Problem { get; private set; }
        public bool Busy => state == 1 || state == 2;

        public LightWorker(ICoreServerAPI sapi, LightPass pass)
        {
            this.pass = pass;
            try { sapi.Server.AddServerThread("VaweLight", this); Available = true; }
            catch (Exception e) { Problem = (e.InnerException ?? e).Message; }
        }

        /// <summary>Hand the columns of one tile to the background thread. False if it is still busy.</summary>
        public bool Start((int cx1, int cz1, int cx2, int cz2, int dim) tile)
        {
            if (state != 0) return false;
            work = tile; error = null; changed = null;
            state = 1;
            return true;
        }

        /// <summary>True once, when the tile handed over is done (error is null when it went fine). changed: the chunks whose light changed.</summary>
        public bool TakeResult(out string err, out double ms, out List<Vec3i> changed)
        {
            err = null; ms = 0; changed = null;
            if (state != 3) return false;
            err = error; ms = workMs; changed = this.changed;
            state = 0;
            return true;
        }

        public int OffThreadInterval() => 5;

        public void OnSeparateThreadTick()
        {
            if (state != 1) return;
            state = 2;
            var sw = Stopwatch.StartNew();
            // Never let an exception out of here: the game shuts the whole server down for one
            try { changed = pass.Run(work.cx1, work.cz1, work.cx2, work.cz2, work.dim); }
            catch (Exception e) { error = e.Message; }
            workMs = sw.Elapsed.TotalMilliseconds;
            state = 3;
        }

        public void ThreadDispose() { }
    }
}
