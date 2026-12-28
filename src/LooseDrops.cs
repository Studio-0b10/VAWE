using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// A candle, torch or loose rock with nothing to hold it breaks as soon as the game looks at it, right after the paste, and drops
    /// itself as an item. Those items are no part of any piece: an undo left them hanging in the air, and big imports made hundreds.
    /// While VAWE writes a place, and a minute after, what breaks there by itself drops nothing. What a player breaks drops as always.
    /// </summary>
    public partial class VaweSystem
    {
        const double FreshMs = 60000;

        class FreshColumn { public int MinY, MaxY; public double AtMs; }

        readonly Dictionary<long, FreshColumn> freshColumns = new Dictionary<long, FreshColumn>();
        double freshUntilMs;
        int freshThread; // the main thread
        [ThreadStatic] static int breakingFresh;

        void WatchLooseDrops()
        {
            try
            {
                var brk = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Common.BlockAccessorBase"), "BreakBlock", new[] { typeof(BlockPos), typeof(IPlayer), typeof(float) });
                var spawn = AccessTools.Method(sapi.World.GetType(), "SpawnItemEntity", new[] { typeof(ItemStack), typeof(Vec3d), typeof(Vec3d) });
                if (brk == null || spawn == null) { sapi.Logger.Notification("[vawe] this game version drops items differently: a paste can leave loose items."); return; }
                harmony.Patch(brk, prefix: new HarmonyMethod(typeof(VaweSystem), nameof(BreakPrefix)), finalizer: new HarmonyMethod(typeof(VaweSystem), nameof(BreakFinalizer)));
                harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(VaweSystem), nameof(SpawnItemPrefix)));
            }
            catch (Exception e) { sapi.Logger.Notification("[vawe] loose items are not held back (" + e.Message + ")."); }
        }

        /// <summary>A piece is about to be written.</summary>
        void NoteFresh(Job job, Cell cell)
        {
            double now = sapi.World.ElapsedMilliseconds;
            if (now > freshUntilMs) freshColumns.Clear();
            freshUntilMs = now + FreshMs; freshThread = Environment.CurrentManagedThreadId;
            // sand and liquid that were held back go in by whole columns
            bool all = job.Kind == JobKind.Liquids;
            int min = all ? Dims.Base(cell.MinY) : cell.MinY, max = all ? Dims.Base(cell.MinY) + sapi.WorldManager.MapSizeY : cell.MaxY;
            if (!freshColumns.TryGetValue(cell.ColumnKey, out var f) || now - f.AtMs > FreshMs) freshColumns[cell.ColumnKey] = f = new FreshColumn { MinY = min, MaxY = max };
            f.MinY = Math.Min(f.MinY, min); f.MaxY = Math.Max(f.MaxY, max); f.AtMs = now;
        }

        /// <summary>Whether VAWE wrote this spot, or the one beside it, just now.</summary>
        bool IsFresh(BlockPos p)
        {
            double now = sapi.World.ElapsedMilliseconds;
            if (now > freshUntilMs) return false;
            bool In(int x, int z) => freshColumns.TryGetValue(Dims.ColKey(x / CS, z / CS, p.dimension), out var f) && now - f.AtMs <= FreshMs && p.InternalY >= f.MinY - 1 && p.InternalY <= f.MaxY;
            return In(p.X, p.Z) || In(p.X - 1, p.Z) || In(p.X + 1, p.Z) || In(p.X, p.Z - 1) || In(p.X, p.Z + 1);
        }

        static void BreakPrefix(BlockPos pos, IPlayer byPlayer, out bool __state)
        {
            __state = false;
            var g = guard;
            if (g == null || byPlayer != null || g.freshColumns.Count == 0 || Environment.CurrentManagedThreadId != g.freshThread) return;
            if (g.IsFresh(pos)) { __state = true; breakingFresh++; }
        }

        static void BreakFinalizer(bool __state) { if (__state) breakingFresh--; }

        static bool SpawnItemPrefix(ref Entity __result)
        {
            if (breakingFresh == 0) return true;
            __result = null; // the same answer the game gives for an empty stack
            return false;
        }
    }
}
