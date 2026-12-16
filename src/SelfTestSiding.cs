using System;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>Self-test part for VS Siding: a siding panel sharing a block with a fence (a "guest wall").</summary>
    public partial class VaweSystem
    {
        partial void SelfTestExtraSource(BlockPos at)
        {
            if (!SidingGuests.Available(sapi)) { TLog("VS Siding not loaded: siding panels not tested"); return; }
            var ba = sapi.World.BlockAccessor;
            var sms = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VSSiding.SidingModSystem", false)).FirstOrDefault(t => t != null);
            var hostable = sms?.GetMethod("IsHostable", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            bool Hostable(Block b) { try { return hostable == null || (bool)hostable.Invoke(null, new object[] { b }); } catch { return false; } }

            var host = sapi.World.Blocks.FirstOrDefault(b => b?.Code != null && b.Code.Path.StartsWith("woodenfence") && Hostable(b))
                    ?? sapi.World.Blocks.First(b => b?.Code != null && b.Code.Path.Contains("fence") && Hostable(b));
            var walls = sapi.World.Blocks.Where(b => b?.Code != null && b.GetType().Name == "SidingWallBlock").ToList();
            if (walls.Count == 0) { TLog("VS Siding has no wall blocks: siding panels not tested"); return; }
            // a wall that faces one way, so turning it shows in its code
            var wall = walls.FirstOrDefault(b => b.GetRotatedBlockCode(90) is AssetLocation r && !r.Equals(b.Code)) ?? walls[0];

            // its block entity data, made the way VS Siding makes it: place the wall alone for a moment
            var tmp = at.AddCopy(13, 1, -2);
            ba.SetBlock(wall.BlockId, tmp);
            var tree = new TreeAttribute();
            ba.GetBlockEntity(tmp)?.ToTreeAttributes(tree);
            ba.SetBlock(0, tmp);

            var hostPos = at.AddCopy(1, 1, 5);
            ba.SetBlock(host.BlockId, hostPos);
            bool ok = SidingGuests.Put(sapi, hostPos, wall.Code.ToString(), Convert.ToBase64String(tree.ToBytes()));
            TLog($"siding panel {wall.Code} sharing {host.Code}: {(ok ? "placed" : "NOT placed")}");
        }

        partial void SelfTestCountGuestsImpl(BlockPos p, ref int n)
        {
            if (!SidingGuests.Available(sapi)) return;
            var g = SidingGuests.In(sapi, p.X, p.Y, p.Z, p.X + 1, p.Y + 1, p.Z + 1);
            if (g.Count == 0) return;
            n += g.Count;
            var host = sapi.World.BlockAccessor.GetBlock(p).Code?.Path;
            guestDetail += $" [{g[0].Code} in {host}]";
        }

        string guestDetail = "";
    }
}
