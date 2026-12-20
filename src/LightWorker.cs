using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Runs VAWE's lighting pass on a background thread of its own, so the server's main thread never stalls on it.
    ///
    /// The game's own lighting also runs off the main thread (its "Relight" thread); this does the same work the same
    /// way, with a light calculator (ChunkIlluminator) of its own. LightGuard pauses the game's Relight thread while a
    /// tile is lit, so the two never write light at once, and VAWE writes no blocks until the tile is done.
    /// Built by reflection on game internals: if a game update renames them, Available is false and VAWE falls back to
    /// lighting on the main thread (slower, laggier, still safe).
    /// </summary>
    public class LightWorker : IAsyncServerSystem
    {
        readonly ICoreServerAPI sapi;
        readonly object illuminator;
        readonly object illuminatorOther; // other worlds run past the main map's width, so their calculator is sized wider
        readonly MethodInfo fullRelight;
        volatile int state;                 // 0 idle, 1 work handed over, 2 working, 3 done
        BlockPos workMin, workMax;
        string error;
        double workMs;

        public bool Available { get; }
        public string Problem { get; private set; }
        public bool Busy => state == 1 || state == 2;

        public LightWorker(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                object server = sapi.World;
                object worldMap = server.GetType().GetField("WorldMap", all)?.GetValue(server);
                var type = server.GetType().Assembly.GetType("Vintagestory.Common.ChunkIlluminator");
                if (worldMap == null || type == null) { Problem = "game internals not found"; return; }
                var ctor = type.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 3);
                var init = type.GetMethod("InitForWorld");
                fullRelight = type.GetMethod("FullRelight", new[] { typeof(BlockPos), typeof(BlockPos) });
                if (ctor == null || init == null || fullRelight == null) { Problem = "game lighting methods not found"; return; }
                illuminator = ctor.Invoke(new object[] { worldMap, sapi.World.GetBlockAccessor(false, false, false), 32 });
                illuminatorOther = ctor.Invoke(new object[] { worldMap, sapi.World.GetBlockAccessor(false, false, false), 32 });
                int sun = server.GetType().GetField("sunBrightness", all)?.GetValue(server) is int sb ? sb : sapi.World.SunBrightness;
                init.Invoke(illuminator, new object[] { sapi.World.Blocks, (ushort)sun, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeY, sapi.WorldManager.MapSizeZ });
                init.Invoke(illuminatorOther, new object[] { sapi.World.Blocks, (ushort)sun, Dims.OtherWorldWidth, sapi.WorldManager.MapSizeY, Dims.OtherWorldWidth });
                sapi.Server.AddServerThread("VaweLight", this);
                Available = true;
            }
            catch (Exception e) { Problem = (e.InnerException ?? e).Message; Available = false; }
        }

        /// <summary>Hand one lighting box to the background thread. False if it is still busy.</summary>
        public bool Start(BlockPos min, BlockPos max)
        {
            if (state != 0) return false;
            workMin = min; workMax = max; error = null;
            state = 1;
            return true;
        }

        /// <summary>True once, when the box handed over is done (error is null when it went fine).</summary>
        public bool TakeResult(out string err, out double ms)
        {
            err = null; ms = 0;
            if (state != 3) return false;
            err = error; ms = workMs;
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
            try { fullRelight.Invoke(workMin.InternalY >= Dims.Boundary ? illuminatorOther : illuminator, new object[] { workMin, workMax }); }
            catch (Exception e) { error = (e.InnerException ?? e).Message; }
            workMs = sw.Elapsed.TotalMilliseconds;
            state = 3;
        }

        public void ThreadDispose() { }
    }
}
