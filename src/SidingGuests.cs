using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>One VS Siding "guest wall": a siding panel that shares a block with another block (fence, slab, ladder...).
    /// VS Siding keeps these in chunk data (vssiding:guests), not in the block, so no WorldEdit copies them by itself.</summary>
    public class SidingGuest
    {
        public int X, Y, Z;          // relative to the schematic (export file) or world position (undo file)
        public string Code;          // the siding wall block
        public string Data;          // its block entity data, base64
    }

    /// <summary>A WorldEdit schematic plus what VAWE saves on top. The game's own loader skips the extra field,
    /// so /we import and older VAWE versions still read these files (without the extras).</summary>
    public class VaweSchematic : BlockSchematic
    {
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public List<SidingGuest> VaweSidingGuests;

        /// <summary>//schem save: where the player stood and the shape of the area, so //schem load gives the same clipboard back.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public ClipInfo VaweClip;
    }

    public class ClipInfo
    {
        public int[] Offset;      // from the player's block to the lowest corner
        public string Kind;       // Box, Cylinder or Ball
        public double[] Round;    // middle x y z and radii x y z, from the lowest corner

        public static ClipInfo Of(Region r)
        {
            var i = new ClipInfo { Offset = new[] { r.Min.X, r.Min.Y, r.Min.Z }, Kind = r.Kind.ToString() };
            if (r.Kind != RegionKind.Box) i.Round = new[] { r.CX - r.Min.X, r.CY - r.Min.Y, r.CZ - r.Min.Z, r.RX, r.RY, r.RZ };
            return i;
        }

        public Region Region(Region box)
        {
            if (!Enum.TryParse(Kind, out RegionKind k) || k == RegionKind.Box || Round?.Length != 6) return box;
            return new Region { Kind = k, Min = box.Min, Max = box.Max, CX = Round[0], CY = Round[1], CZ = Round[2], RX = Round[3], RY = Round[4], RZ = Round[5] };
        }
    }

    /// <summary>Talks to VS Siding by reflection, so VAWE still runs without it.</summary>
    public static class SidingGuests
    {
        static bool tried;
        static Type guestWalls, recordType;
        static MethodInfo guestsOf, set;
        static FieldInfo fCode, fData;

        public static bool Available(ICoreServerAPI sapi)
        {
            if (!tried)
            {
                tried = true;
                try
                {
                    guestWalls = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VSSiding.GuestWalls", false)).FirstOrDefault(t => t != null);
                    if (guestWalls != null)
                    {
                        recordType = guestWalls.GetNestedType("GuestRecord", BindingFlags.Public | BindingFlags.NonPublic);
                        guestsOf = guestWalls.GetMethod("Guests", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(IWorldChunk) }, null);
                        set = guestWalls.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                            .FirstOrDefault(m => m.Name == "Set" && m.GetParameters().Length == 5 && m.GetParameters()[1].ParameterType == typeof(IWorldChunk));
                        fCode = recordType?.GetField("BlockCode");
                        fData = recordType?.GetField("EntityData");
                    }
                    if (guestWalls != null && (guestsOf == null || set == null || fCode == null || fData == null))
                    {
                        sapi.Logger.Warning("[vawe] VS Siding found but its guest walls look different from what VAWE knows; siding panels sharing a block will not be copied.");
                        guestWalls = null;
                    }
                }
                catch (Exception e) { sapi.Logger.Warning("[vawe] VS Siding lookup failed: " + e.Message); guestWalls = null; }
            }
            return guestWalls != null;
        }

        /// <summary>Every guest wall in the box (min inclusive, max exclusive), with world coordinates.</summary>
        public static List<SidingGuest> In(ICoreServerAPI sapi, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            var list = new List<SidingGuest>();
            if (!Available(sapi)) return list;
            for (int cx = minX >> 5; cx <= (maxX - 1) >> 5; cx++)
                for (int cz = minZ >> 5; cz <= (maxZ - 1) >> 5; cz++)
                    for (int cy = minY >> 5; cy <= (maxY - 1) >> 5; cy++)
                    {
                        var chunk = sapi.WorldManager.GetChunk(cx, cy, cz);
                        if (chunk == null) continue;
                        IDictionary d;
                        try { d = guestsOf.Invoke(null, new object[] { chunk }) as IDictionary; }
                        catch { continue; }
                        if (d == null || d.Count == 0) continue;
                        foreach (DictionaryEntry kv in d)
                        {
                            int idx = (int)kv.Key;
                            int x = cx * 32 + (idx & 31), z = cz * 32 + ((idx >> 5) & 31), y = cy * 32 + (idx >> 10);
                            if (x < minX || x >= maxX || y < minY || y >= maxY || z < minZ || z >= maxZ || kv.Value == null) continue;
                            var data = fData.GetValue(kv.Value) as byte[];
                            list.Add(new SidingGuest { X = x, Y = y, Z = z, Code = fCode.GetValue(kv.Value) as string, Data = Convert.ToBase64String(data ?? Array.Empty<byte>()) });
                        }
                    }
            return list;
        }

        /// <summary>Put a guest wall at a world position (null code = take it away). The host block must be there already.</summary>
        public static bool Put(ICoreServerAPI sapi, BlockPos pos, string code, string data)
        {
            if (!Available(sapi)) return false;
            var chunk = sapi.World.BlockAccessor.GetChunkAtBlockPos(pos);
            if (chunk == null) return false;
            object rec = null;
            if (code != null)
            {
                rec = Activator.CreateInstance(recordType);
                fCode.SetValue(rec, code);
                fData.SetValue(rec, Convert.FromBase64String(data ?? ""));
            }
            try { set.Invoke(null, new object[] { sapi.World, chunk, pos.Copy(), rec, true }); return true; }
            catch (Exception e) { sapi.Logger.Warning($"[vawe] siding panel at {pos} not {(code == null ? "removed" : "placed")}: {(e.InnerException ?? e).Message}"); return false; }
        }

        public static void Clear(ICoreServerAPI sapi, IEnumerable<SidingGuest> guests)
        {
            foreach (var g in guests) Put(sapi, new BlockPos(g.X, g.Y, g.Z), null, null);
        }

        /// <summary>The guest's block code turned and/or mirrored with the build, the way the game turns the block itself.</summary>
        public static string Transform(IWorldAccessor world, string code, EnumAxis? mirror, int angle)
        {
            var b = world.GetBlock(new AssetLocation(code));
            if (b == null) return code;
            if (mirror != null)
            {
                var fc = mirror == EnumAxis.Y ? b.GetVerticallyFlippedBlockCode() : b.GetHorizontallyFlippedBlockCode(mirror.Value);
                b = (fc == null ? null : world.GetBlock(fc)) ?? b;
            }
            if (angle != 0)
            {
                var rc = b.GetRotatedBlockCode(angle);
                b = (rc == null ? null : world.GetBlock(rc)) ?? b;
            }
            return b.Code.ToString();
        }
    }
}
