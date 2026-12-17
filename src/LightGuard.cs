using System;
using System.Collections;
using System.Reflection;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Keeps VAWE's lighting pass from running at the same time as the game's own lighting thread.
    ///
    /// Why: blocks written with relight on queue light updates for the game's "Relight" thread. VAWE's lighting pass
    /// (WorldManager.FullRelight) runs on the main thread. If both write light into the same chunk at once, the chunk's
    /// light palette can be grown by one thread while the other writes to it, and the game's Relight thread throws
    /// "Index was outside the bounds of the array" in ChunkDataLayer.Set, which shuts the whole server down.
    ///
    /// What: before each column VAWE waits until the game's light queue is empty, then asks the Relight thread to pause,
    /// relights while it sleeps, and lets it go again. Everything goes through reflection on game internals: if a game
    /// update renames them, VAWE falls back to waiting for an empty light queue only, and says so once in the log.
    /// </summary>
    public class LightGuard
    {
        readonly ICoreServerAPI sapi;
        readonly object worldMap;           // ServerWorldMap
        readonly FieldInfo tasksField, tasksLockField;
        readonly object relightThread;      // ServerThread named "Relight"
        readonly FieldInfo shouldPauseField, pausedField;
        double pauseAskedMs = -1;
        int pauseFailures;

        public bool CanCountQueue => worldMap != null && tasksField != null;
        public bool CanPause => relightThread != null && shouldPauseField != null && pausedField != null;
        public string Problem { get; private set; }

        public LightGuard(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                object server = sapi.World;
                var st = server.GetType();
                worldMap = st.GetField("WorldMap", all)?.GetValue(server);
                if (worldMap != null)
                {
                    tasksField = worldMap.GetType().GetField("LightingTasks", all);
                    tasksLockField = worldMap.GetType().GetField("LightingTasksLock", all);
                }
                if (st.GetField("ServerThreadLoops", all)?.GetValue(server) is IEnumerable loops)
                {
                    foreach (var t in loops)
                    {
                        if (t == null) continue;
                        var tt = t.GetType();
                        var name = tt.GetField("threadName", all)?.GetValue(t) as string;
                        if (name != "Relight") continue;
                        relightThread = t;
                        shouldPauseField = tt.GetField("ShouldPause", all);
                        pausedField = tt.GetField("paused", all);
                        break;
                    }
                }
            }
            catch (Exception e) { Problem = e.Message; }
            if (!CanPause || !CanCountQueue)
                Problem = (Problem != null ? Problem + "; " : "") + (CanCountQueue ? "" : "cannot see the game's light queue; ") + (CanPause ? "" : "cannot pause the game's Relight thread");
        }

        /// <summary>Light updates the game still has to work through (-1 if unknown).</summary>
        public int QueuedLightUpdates()
        {
            if (!CanCountQueue) return -1;
            try
            {
                var q = tasksField.GetValue(worldMap) as ICollection;
                if (q == null) return -1;
                var lk = tasksLockField?.GetValue(worldMap);
                if (lk != null) lock (lk) return q.Count;
                return q.Count;
            }
            catch { return -1; }
        }

        /// <summary>
        /// Call each tick before relighting a column. True means the game's Relight thread is asleep and the caller may
        /// relight now; the caller must call Release() right after (in a finally). False: try again on a later tick.
        /// </summary>
        public bool TryHold(double nowMs, double queueWaitedMs, double maxQueueWaitMs, out string waitingFor)
        {
            waitingFor = null;
            int queued = QueuedLightUpdates();
            // Let the game finish its own light updates first, unless that takes far too long (players building all the time)
            if (queued > 0 && queueWaitedMs < maxQueueWaitMs)
            {
                waitingFor = $"waiting for the game's own lighting to catch up, {queued:N0} updates left";
                Release();
                return false;
            }
            if (!CanPause)
            {
                // Without the pause, only relight while the game's queue is empty: the clash needs both writing at once
                if (queued > 0) { waitingFor = $"waiting for the game's own lighting, {queued:N0} updates left"; return false; }
                return true;
            }
            try
            {
                if (pauseAskedMs < 0) { shouldPauseField.SetValue(relightThread, true); pauseAskedMs = nowMs; }
                if ((bool)pausedField.GetValue(relightThread)) { pauseFailures = 0; return true; }
                if (nowMs - pauseAskedMs > 5000)
                {
                    // It never went to sleep (still busy). Let it go, try again later.
                    Release();
                    if (++pauseFailures == 3) sapi.Logger.Warning("[vawe] the game's Relight thread did not pause in 5 s three times in a row; still waiting before lighting.");
                }
                waitingFor = "waiting for the game's lighting thread to pause";
                return false;
            }
            catch (Exception e)
            {
                Release();
                waitingFor = "lighting guard error: " + e.Message;
                return false;
            }
        }

        /// <summary>Let the game's Relight thread run again. Safe to call any time.</summary>
        public void Release()
        {
            if (pauseAskedMs < 0) return;
            pauseAskedMs = -1;
            try { shouldPauseField?.SetValue(relightThread, false); } catch { }
        }
    }
}
