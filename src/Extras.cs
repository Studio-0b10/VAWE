using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// The parts of a build that are not plain blocks: support beams (kept in the anchor block's data, plus a
    /// per-chunk "support map" the game uses for cave-ins), creatures/armor stands, and mirroring.
    /// </summary>
    public static class VaweExtras
    {
        // ------------------------------------------------------------------ support beams

        static ModSystemSupportBeamPlacer sbp;
        static ICoreServerAPI sbpOf; // the world it was asked for: single player can open another one in the same run

        /// <summary>This world closes: nothing may hold on to it, or it stays in memory.</summary>
        internal static void Forget(ICoreServerAPI sapi) { if (sbpOf == sapi) { sbp = null; sbpOf = null; } }

        static ModSystemSupportBeamPlacer Placer(ICoreServerAPI sapi)
        {
            if (sbpOf != sapi) { sbpOf = sapi; try { sbp = sapi.ModLoader.GetModSystem<ModSystemSupportBeamPlacer>(); } catch { sbp = null; } }
            return sbp;
        }

        /// <summary>Every block entity in the box (min inclusive, max exclusive) that holds support beams.</summary>
        static IEnumerable<(BlockPos pos, PlacedBeam[] beams)> BeamsIn(ICoreServerAPI sapi, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            var list = new List<(BlockPos, PlacedBeam[])>();
            for (int cx = minX >> 5; cx <= (maxX - 1) >> 5; cx++)
                for (int cz = minZ >> 5; cz <= (maxZ - 1) >> 5; cz++)
                    for (int cy = minY >> 5; cy <= (maxY - 1) >> 5; cy++)
                    {
                        var chunk = sapi.WorldManager.GetChunk(cx, cy, cz);
                        if (chunk?.BlockEntities == null) continue;
                        foreach (var be in chunk.BlockEntities.Values)
                        {
                            var p = be?.Pos;
                            if (p == null || p.X < minX || p.X >= maxX || p.InternalY < minY || p.InternalY >= maxY || p.Z < minZ || p.Z >= maxZ) continue;
                            var beams = be.GetBehavior<BEBehaviorSupportBeam>()?.Beams;
                            if (beams != null && beams.Length > 0) list.Add((p.Copy(), beams));
                        }
                    }
            return list;
        }

        /// <summary>Take the beams in this box off the support map (before VAWE overwrites the box).</summary>
        public static void UnregisterBeams(ICoreServerAPI sapi, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            var placer = Placer(sapi);
            if (placer == null) return;
            try
            {
                foreach (var (pos, beams) in BeamsIn(sapi, minX, minY, minZ, maxX, maxY, maxZ))
                    foreach (var b in beams) placer.OnBeamRemoved(b.Start.ToVec3d().Add(pos), b.End.ToVec3d().Add(pos));
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] support map update failed: " + e.Message); }
        }

        /// <summary>Put every beam in this box on the support map (after a paste, an undo, a chunk load). Safe to repeat.</summary>
        public static int RegisterBeams(ICoreServerAPI sapi, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            var placer = Placer(sapi);
            if (placer == null) return 0;
            int n = 0;
            try
            {
                foreach (var (pos, beams) in BeamsIn(sapi, minX, minY, minZ, maxX, maxY, maxZ))
                    foreach (var b in beams) { placer.OnBeamAdded(b.Start.ToVec3d().Add(pos), b.End.ToVec3d().Add(pos)); n++; }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] support map update failed: " + e.Message); }
            return n;
        }

        /// <summary>The support beams stored in a (turned/mirrored) schematic: block entity index, start and end relative to that block.</summary>
        public static List<(uint idx, Vec3d start, Vec3d end)> BeamsInSchematic(BlockSchematic s)
        {
            var list = new List<(uint, Vec3d, Vec3d)>();
            if (s?.BlockEntities == null) return list;
            foreach (var kv in s.BlockEntities)
            {
                // only decode block entities that can hold beams (the attribute name is in the encoded data)
                if (kv.Value == null || kv.Value.Length < 8) continue;
                try
                {
                    var bytes = s.DecodeBlockEntityData(kv.Value).GetBytes("beams");
                    if (bytes == null) continue;
                    var beams = SerializerUtil.Deserialize<PlacedBeam[]>(bytes);
                    if (beams == null) continue;
                    foreach (var b in beams) list.Add((kv.Key, b.Start.ToVec3d(), b.End.ToVec3d()));
                }
                catch { /* not readable: the beam itself still comes with the block entity */ }
            }
            return list;
        }

        public static void AddBeams(ICoreServerAPI sapi, List<(Vec3d start, Vec3d end)> beams)
        {
            var placer = Placer(sapi);
            if (placer == null || beams == null) return;
            try { foreach (var (s, e) in beams) placer.OnBeamAdded(s, e); }
            catch (Exception ex) { sapi.Logger.Warning("[vawe] support map update failed: " + ex.Message); }
        }

        public static void RemoveBeams(ICoreServerAPI sapi, List<(Vec3d start, Vec3d end)> beams)
        {
            var placer = Placer(sapi);
            if (placer == null || beams == null) return;
            try { foreach (var (s, e) in beams) placer.OnBeamRemoved(s, e); }
            catch (Exception ex) { sapi.Logger.Warning("[vawe] support map update failed: " + ex.Message); }
        }

        /// <summary>A chunk column was loaded: make sure its beams are on the support map. Fixes beams that came in
        /// with vanilla /we paste or a worldgen structure, which only copy the beam itself.</summary>
        public static void OnColumnLoaded(ICoreServerAPI sapi, Vec2i col, IWorldChunk[] chunks)
        {
            var placer = Placer(sapi);
            if (placer == null || chunks == null) return;
            try
            {
                foreach (var chunk in chunks)
                {
                    if (chunk?.BlockEntities == null || chunk.BlockEntities.Count == 0) continue;
                    foreach (var be in chunk.BlockEntities.Values)
                    {
                        var beams = be?.GetBehavior<BEBehaviorSupportBeam>()?.Beams;
                        if (beams == null || be.Pos == null) continue;
                        foreach (var b in beams) placer.OnBeamAdded(b.Start.ToVec3d().Add(be.Pos), b.End.ToVec3d().Add(be.Pos));
                    }
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] support map check on load failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ creatures, armor stands, boats

        /// <summary>Spawn the schematic's entities (already turned/mirrored with it) at origin. Returns their ids, for undo.</summary>
        public static List<long> PlaceEntities(ICoreServerAPI sapi, BlockSchematic schem, BlockPos origin)
        {
            var ids = new List<long>();
            if (schem?.Entities == null) return ids;
            int seed = sapi.World.Rand.Next();
            foreach (var data in schem.Entities)
            {
                string cls = "?";
                try
                {
                    using var ms = new MemoryStream(Ascii85.Decode(data));
                    var reader = new BinaryReader(ms);
                    cls = reader.ReadString();
                    var e = sapi.World.ClassRegistry.CreateEntity(cls);
                    if (e is EntityItem) continue; // files saved before 1.22.0 can hold things that lay on the ground: every paste would copy them
                    e.FromBytes(reader, false, ((IServerWorldAccessor)sapi.World).RemappedEntities);
                    e.DidImportOrExport(origin);
                    if (sapi.World.GetEntityType(e.Code) == null) { sapi.Logger.Warning($"[vawe] entity {e.Code} is not in this game, skipped"); continue; }
                    sapi.World.SpawnEntity(e);
                    e.OnLoadCollectibleMappings(sapi.World, schem.BlockCodes, schem.ItemCodes, seed, true);
                    ids.Add(e.EntityId);
                }
                catch (Exception ex) { sapi.Logger.Warning($"[vawe] entity ({cls}) not placed: {ex.Message}"); }
            }
            return ids;
        }

        public static int RemoveEntities(ICoreServerAPI sapi, IEnumerable<long> ids)
        {
            int n = 0;
            if (ids == null) return 0;
            foreach (var id in ids)
            {
                var e = sapi.World.GetEntityById(id);
                if (e == null || !e.Alive) continue;
                e.Die(EnumDespawnReason.Removed);
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ mirror

        /// <summary>
        /// Mirror a packed schematic along x, y or z: blocks (with their mirrored variants), liquids, decor (faces
        /// turned), block entities (beams, chiseled blocks and other turnable ones get told) and entities.
        /// The game's own TransformWhilePacked skips mirroring when the turn is 0, and turnable block entities
        /// often ignore the mirror when there is also a turn, so VAWE mirrors first, then turns.
        /// </summary>
        public static void Mirror(IWorldAccessor world, BlockSchematic s, EnumAxis axis)
        {
            uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            int maxX = 0, maxY = 0, maxZ = 0;
            foreach (uint idx in s.Indices) { maxX = Math.Max(maxX, (int)(idx & m)); maxY = Math.Max(maxY, (int)((idx >> 20) & m)); maxZ = Math.Max(maxZ, (int)((idx >> 10) & m)); }
            var uprights = axis == EnumAxis.Y ? Mirrors.Uprights(world, s) : null;
            BlockPos Flip(uint idx)
            {
                if (uprights != null && uprights.TryGetValue(idx, out uint other)) idx = other;
                int x = (int)(idx & m), y = (int)((idx >> 20) & m), z = (int)((idx >> 10) & m);
                if (axis == EnumAxis.X) x = maxX - x; else if (axis == EnumAxis.Y) y = maxY - y; else z = maxZ - z;
                return new BlockPos(x, y, z);
            }
            Block FlipBlock(Block b) => Mirrors.Of(world, b, axis);
            // a door, trunk or other big block: it and its fillers go where they fill the mirrored spaces
            void Settle(uint from, ref BlockPos at, Block now, ITreeAttribute before, ITreeAttribute after)
            {
                int i = s.Indices.IndexOf(from);
                if (i < 0 || !s.BlockCodes.TryGetValue(s.BlockIds[i], out var code)) return;
                List<Vec3i> filled = Mirrors.Spaces(world.GetBlock(code), before), fills = Mirrors.Spaces(now, after);
                if (filled == null || fills?.Count != filled.Count) return;
                var d = Mirrors.Shift(filled, fills, p => new Vec3i(axis == EnumAxis.X ? -p.X : p.X, axis == EnumAxis.Y ? -p.Y : p.Y, axis == EnumAxis.Z ? -p.Z : p.Z));
                var to = at.AddCopy(d.X, d.Y, d.Z);
                if (to.X < 0 || to.Y < 0 || to.Z < 0 || to.X > maxX || to.Y > maxY || to.Z > maxZ) return;
                Block kind = null;
                s.BlocksUnpacked.Remove(at);
                foreach (var f in filled)
                {
                    var p = at.AddCopy(axis == EnumAxis.X ? -f.X : f.X, axis == EnumAxis.Y ? -f.Y : f.Y, axis == EnumAxis.Z ? -f.Z : f.Z);
                    if (s.BlocksUnpacked.TryGetValue(p, out int id) && world.GetBlock(id) is BlockMultiblock b) { kind = b; s.BlocksUnpacked.Remove(p); }
                }
                s.BlocksUnpacked[to] = now.BlockId;
                if (kind != null) foreach (var n in fills.Skip(1)) if (Mirrors.Filler(world, kind.Code, n) is Block filler) s.BlocksUnpacked[to.AddCopy(n.X, n.Y, n.Z)] = filler.BlockId;
                at = to;
            }

            s.BlocksUnpacked.Clear(); s.FluidsLayerUnpacked.Clear(); s.BlockEntitiesUnpacked.Clear(); s.DecorsUnpacked.Clear(); s.EntitiesUnpacked.Clear();
            for (int i = 0; i < s.Indices.Count; i++)
            {
                if (!s.BlockCodes.TryGetValue(s.BlockIds[i], out var code)) continue;
                var b = world.GetBlock(code);
                if (b == null) continue;
                b = FlipBlock(b);
                var p = Flip(s.Indices[i]);
                if (b.ForFluidsLayer) s.FluidsLayerUnpacked[p] = b.BlockId; else s.BlocksUnpacked[p] = b.BlockId;
            }
            for (int j = 0; j < s.DecorIndices.Count; j++)
            {
                long v = s.DecorIds[j];
                int faceAndSub = (int)(v >> 24);
                if (!s.BlockCodes.TryGetValue((int)(v & 0xFFFFFF), out var code)) continue;
                var b = world.GetBlock(code);
                if (b == null) continue;
                b = FlipBlock(b);
                var face = BlockFacing.ALLFACES[faceAndSub % 6];
                if (face.Axis == axis) face = face.Opposite;
                var p = Flip(s.DecorIndices[j]);
                if (!s.DecorsUnpacked.TryGetValue(p, out var d)) s.DecorsUnpacked[p] = d = new Dictionary<int, Block>();
                d[faceAndSub / 6 * 6 + face.Index] = b;
            }
            using (var ms = new FastMemoryStream())
                foreach (var kv in s.BlockEntities)
                {
                    var p = Flip(kv.Key);
                    string data = kv.Value;
                    if (s.BlocksUnpacked.TryGetValue(p, out int bid))
                    {
                        var block = world.GetBlock(bid);
                        if (block?.EntityClass != null)
                        {
                            var tree = s.DecodeBlockEntityData(data);
                            var before = Mirrors.IsBig(block) ? tree.Clone() : null;
                            var be = world.ClassRegistry.CreateBlockEntity(block.EntityClass);
                            if (be is IRotatable rot)
                            {
                                be.Pos = p.Copy();
                                be.CreateBehaviors(block, world);
                                Mirrors.Contents(world, block, rot, tree, s.BlockCodes, s.ItemCodes, axis);
                            }
                            if (before != null) Settle(kv.Key, ref p, block, before, tree);
                            tree.SetString("blockCode", block.Code.ToShortString());
                            data = s.StringEncodeTreeAttribute(tree, ms);
                        }
                    }
                    s.BlockEntitiesUnpacked[p] = data;
                }
            foreach (var data in s.Entities)
            {
                using var ems = new MemoryStream(Ascii85.Decode(data));
                var reader = new BinaryReader(ems);
                var e = world.ClassRegistry.CreateEntity(reader.ReadString());
                e.FromBytes(reader, false);
                var pos = e.Pos;
                if (axis == EnumAxis.X) { pos.X = maxX + 1 - pos.X; e.PositionBeforeFalling.X = maxX + 1 - e.PositionBeforeFalling.X; pos.Yaw = -pos.Yaw; }
                else if (axis == EnumAxis.Z) { pos.Z = maxZ + 1 - pos.Z; e.PositionBeforeFalling.Z = maxZ + 1 - e.PositionBeforeFalling.Z; pos.Yaw = GameMath.PI - pos.Yaw; }
                else { pos.Y = maxY + 1 - pos.Y; e.PositionBeforeFalling.Y = maxY + 1 - e.PositionBeforeFalling.Y; }
                s.EntitiesUnpacked.Add(e);
            }
            s.Pack(world, new BlockPos(0, 0, 0), true);
        }

        /// <summary>
        /// Where a relative position lands after TransformWhilePacked(BottomCenter, angle): the game turns every block
        /// around the middle and then packs the result so the lowest (non-liquid) block corner is 0,0,0. Call before turning.
        /// </summary>
        public static System.Func<int, int, int, (int x, int y, int z)> RotationMap(IWorldAccessor world, BlockSchematic s, int angle)
        {
            uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
            var fluid = new Dictionary<int, bool?>();
            for (int i = 0; i < s.Indices.Count; i++)
            {
                int id = s.BlockIds[i];
                if (!fluid.TryGetValue(id, out var f))
                    fluid[id] = f = s.BlockCodes.TryGetValue(id, out var code) ? world.GetBlock(code)?.ForFluidsLayer : null;
                if (f != false) continue; // unknown blocks are dropped by the game, liquids are not counted
                uint idx = s.Indices[i];
                var p = s.GetRotatedPos(EnumOrigin.BottomCenter, angle, (int)(idx & m), (int)((idx >> 20) & m), (int)((idx >> 10) & m));
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); minZ = Math.Min(minZ, p.Z);
            }
            if (minX == int.MaxValue) { minX = minY = minZ = 0; }
            int sx = minX, sy = minY, sz = minZ;
            return (x, y, z) => { var p = s.GetRotatedPos(EnumOrigin.BottomCenter, angle, x, y, z); return (p.X - sx, p.Y - sy, p.Z - sz); };
        }

        /// <summary>
        /// The places where the file says "air". The game forgets them when it turns or mirrors a schematic, and then
        /// whatever stood there (trees, a hillside) stays inside the build. PutAirBack adds them again afterwards.
        /// </summary>
        public static List<uint> AirCells(IWorldAccessor world, BlockSchematic s)
        {
            var airIds = new HashSet<int>();
            foreach (var kv in s.BlockCodes) if (world.GetBlock(kv.Value)?.BlockId == 0) airIds.Add(kv.Key);
            var cells = new List<uint>();
            if (airIds.Count > 0) for (int i = 0; i < s.Indices.Count; i++) if (airIds.Contains(s.BlockIds[i])) cells.Add(s.Indices[i]);
            return cells;
        }

        /// <summary>The cells, each moved by <paramref name="move"/>.</summary>
        public static List<uint> Moved(List<uint> cells, System.Func<int, int, int, (int x, int y, int z)> move)
        {
            uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            var to = new List<uint>(cells.Count);
            foreach (uint idx in cells)
            {
                var (x, y, z) = move((int)(idx & m), (int)((idx >> 20) & m), (int)((idx >> 10) & m));
                if (x >= 0 && y >= 0 && z >= 0 && x <= m && y <= m && z <= m) to.Add((uint)((y << 20) | (z << 10) | x));
            }
            return to;
        }

        /// <summary>Adds air at these places to a schematic that was just turned or mirrored.</summary>
        public static void PutAirBack(BlockSchematic s, List<uint> cells)
        {
            if (cells.Count == 0) return;
            uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            int id = 0;
            while (s.BlockCodes.TryGetValue(id, out var code) && code.Path != "air") id++;
            s.BlockCodes[id] = new AssetLocation("air");
            foreach (uint idx in cells)
            {
                s.SizeX = Math.Max(s.SizeX, (int)(idx & m) + 1);
                s.SizeY = Math.Max(s.SizeY, (int)((idx >> 20) & m) + 1);
                s.SizeZ = Math.Max(s.SizeZ, (int)((idx >> 10) & m) + 1);
            }
            // in front, so water in the same place is still set after the air
            s.Indices.InsertRange(0, cells);
            s.BlockIds.InsertRange(0, Enumerable.Repeat(id, cells.Count));
        }

        /// <summary>Largest x, y, z in the packed schematic (what Mirror flips around).</summary>
        public static (int x, int y, int z) MaxIndex(BlockSchematic s)
        {
            uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            int maxX = 0, maxY = 0, maxZ = 0;
            foreach (uint idx in s.Indices) { maxX = Math.Max(maxX, (int)(idx & m)); maxY = Math.Max(maxY, (int)((idx >> 20) & m)); maxZ = Math.Max(maxZ, (int)((idx >> 10) & m)); }
            return (maxX, maxY, maxZ);
        }

        public static bool TryParseAxis(string s, out EnumAxis axis)
        {
            axis = EnumAxis.X;
            switch (s?.ToLowerInvariant())
            {
                case "x": axis = EnumAxis.X; return true;
                case "y": axis = EnumAxis.Y; return true;
                case "z": axis = EnumAxis.Z; return true;
            }
            return false;
        }
    }
}
