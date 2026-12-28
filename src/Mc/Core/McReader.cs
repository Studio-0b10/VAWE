using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Buildport.Core
{
    /// <summary>A Minecraft build read from a file: block states on a grid. Index = x + z*Width + y*Width*Length.</summary>
    public class McBuild
    {
        public int Width, Height, Length;
        public List<string> Palette = new List<string>();
        public int[] Blocks;
        public string Format;
        /// <summary>Block entity data by cell index (for Chisels &amp; Bits).</summary>
        public Dictionary<int, NbtTag> BlockEntities = new Dictionary<int, NbtTag>();
        /// <summary>Old files: the file's own id -> name table, when it has one.</summary>
        public Dictionary<int, string> LegacyNames;

        public void AddBlockEntity(int x, int y, int z, NbtTag data)
        {
            if (data?.Compound == null || x < 0 || y < 0 || z < 0 || x >= Width || y >= Height || z >= Length) return;
            BlockEntities[x + z * Width + y * Width * Length] = data;
        }

        public int PaletteIndex(string state, Dictionary<string, int> lookup)
        {
            if (!lookup.TryGetValue(state, out int i)) { i = Palette.Count; Palette.Add(state); lookup[state] = i; }
            return i;
        }
    }

    public static class McReader
    {
        public static readonly string[] Extensions = { ".schem", ".schematic", ".litematic", ".nbt" };

        public static bool IsMinecraftFile(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        public static McBuild Read(string path, ReadLimits limits = null)
        {
            limits ??= new ReadLimits();
            var root = NbtTag.ReadFile(path, limits);
            if (Path.GetExtension(path).Equals(".nbt", StringComparison.OrdinalIgnoreCase) || root["size"] != null && root["blocks"] != null) return McStructureReader.Read(root, limits);
            if (root["Regions"] != null) return ReadLitematic(root, limits);
            if (root["Schematic"] != null) return ReadSponge(root["Schematic"], 3, limits);           // Sponge v3 (wrapped)
            if (root["Palette"] != null || root["BlockData"] != null) return ReadSponge(root, 2, limits); // Sponge v1/v2
            if (root["Blocks"]?.Type == NbtType.Compound) return ReadSponge(root, 3, limits);
            if (root["Blocks"]?.Type == NbtType.ByteArray) return ReadLegacy(root, limits);
            throw new InvalidDataException("Unknown schematic format (not Sponge .schem, MCEdit .schematic or Litematica .litematic).");
        }

        // ---------------------------------------------------------------- Sponge .schem (WorldEdit, v1-v3)
        static McBuild ReadSponge(NbtTag s, int version, ReadLimits limits)
        {
            var b = new McBuild { Format = "Sponge schematic v" + (s["Version"]?.Int ?? version) };
            b.Width = s["Width"].Int & 0xffff; b.Height = s["Height"].Int & 0xffff; b.Length = s["Length"].Int & 0xffff;
            limits.Check(b.Width, b.Height, b.Length);

            NbtTag container = s["Blocks"]?.Type == NbtType.Compound ? s["Blocks"] : s;
            var paletteTag = container["Palette"] ?? throw new InvalidDataException("Schematic has no palette.");
            var data = (byte[])(container["Data"] ?? container["BlockData"])?.Value ?? throw new InvalidDataException("Schematic has no block data.");

            var byId = new Dictionary<int, string>();
            foreach (var kv in paletteTag.Compound) byId[kv.Value.Int] = kv.Key;
            int max = byId.Count == 0 ? 0 : Math.Max(0, byId.Keys.Max());
            if (max > 1_000_000) throw new InvalidDataException("This file is damaged: its list of blocks makes no sense.");
            for (int i = 0; i <= max; i++) b.Palette.Add(byId.TryGetValue(i, out var name) ? name : "minecraft:air");

            int n = b.Width * b.Height * b.Length;
            b.Blocks = new int[n];
            int p = 0, idx = 0;
            while (p < data.Length && idx < n)
            {
                int v = 0, shift = 0; byte by;
                do { by = data[p++]; v |= (by & 0x7f) << shift; shift += 7; } while ((by & 0x80) != 0 && p < data.Length);
                b.Blocks[idx++] = (uint)v <= max ? v : 0;
            }

            // Block entities: v3 keeps the data in "Data", v1/v2 inline; Pos is relative to the schematic
            foreach (var be in (container["BlockEntities"] ?? s["BlockEntities"] ?? s["TileEntities"])?.List ?? new List<NbtTag>())
            {
                if (be["Pos"]?.Value is not int[] pos || pos.Length < 3) continue;
                b.AddBlockEntity(pos[0], pos[1], pos[2], be["Data"] ?? be);
            }
            return b;
        }

        // ---------------------------------------------------------------- Litematica .litematic
        static McBuild ReadLitematic(NbtTag root, ReadLimits limits)
        {
            var regions = root["Regions"].Compound;
            if (regions.Count == 0) throw new InvalidDataException("Litematic has no regions.");

            // Each region: Position + Size (size may be negative = extends the other way)
            var boxes = new List<(NbtTag tag, int x0, int y0, int z0, int sx, int sy, int sz)>();
            foreach (var r in regions.Values)
            {
                int px = r["Position"]["x"].Int, py = r["Position"]["y"].Int, pz = r["Position"]["z"].Int;
                int sx = r["Size"]["x"].Int, sy = r["Size"]["y"].Int, sz = r["Size"]["z"].Int;
                int x0 = sx < 0 ? px + sx + 1 : px, y0 = sy < 0 ? py + sy + 1 : py, z0 = sz < 0 ? pz + sz + 1 : pz;
                boxes.Add((r, x0, y0, z0, Math.Abs(sx), Math.Abs(sy), Math.Abs(sz)));
            }
            foreach (var q in boxes) limits.Check(q.sx, q.sy, q.sz);
            int minX = boxes.Min(q => q.x0), minY = boxes.Min(q => q.y0), minZ = boxes.Min(q => q.z0);
            int maxX = boxes.Max(q => q.x0 + q.sx), maxY = boxes.Max(q => q.y0 + q.sy), maxZ = boxes.Max(q => q.z0 + q.sz);

            var b = new McBuild { Format = "Litematica", Width = maxX - minX, Height = maxY - minY, Length = maxZ - minZ };
            limits.Check((long)maxX - minX, (long)maxY - minY, (long)maxZ - minZ);
            b.Blocks = new int[b.Width * b.Height * b.Length];
            var lookup = new Dictionary<string, int>();
            b.PaletteIndex("minecraft:air", lookup);

            foreach (var box in boxes)
            {
                var pal = box.tag["BlockStatePalette"].List.Select(McState.FromTag).ToList();
                var map = pal.Select(st => b.PaletteIndex(st, lookup)).ToArray();
                var longs = (long[])box.tag["BlockStates"].Value;
                int bits = Math.Max(2, (int)Math.Ceiling(Math.Log2(Math.Max(1, pal.Count))));
                long mask = (1L << bits) - 1;
                long vol = (long)box.sx * box.sy * box.sz;
                for (long i = 0; i < vol; i++)
                {
                    long startBit = i * bits;
                    int startLong = (int)(startBit >> 6), off = (int)(startBit & 63);
                    int endLong = (int)((startBit + bits - 1) >> 6);
                    if (endLong >= longs.Length) break;
                    long v = (long)((ulong)longs[startLong] >> off) & mask;
                    if (endLong != startLong) v |= (longs[endLong] << (64 - off)) & mask;
                    if (v == 0 || v >= map.Length) continue;
                    int lx = (int)(i % box.sx), lz = (int)(i / box.sx % box.sz), ly = (int)(i / ((long)box.sx * box.sz));
                    int x = box.x0 - minX + lx, y = box.y0 - minY + ly, z = box.z0 - minZ + lz;
                    b.Blocks[x + z * b.Width + y * b.Width * b.Length] = map[v];
                }
                foreach (var be in box.tag["TileEntities"]?.List ?? new List<NbtTag>())
                {
                    if (be["x"] == null || be["y"] == null || be["z"] == null) continue;
                    b.AddBlockEntity(box.x0 - minX + be["x"].Int, box.y0 - minY + be["y"].Int, box.z0 - minZ + be["z"].Int, be);
                }
            }
            return b;
        }


        // ---------------------------------------------------------------- MCEdit / Schematica .schematic (pre-1.13 numeric ids)
        static McBuild ReadLegacy(NbtTag s, ReadLimits limits)
        {
            var b = new McBuild { Format = "MCEdit schematic (old block ids)" };
            b.Width = s["Width"].Int & 0xffff; b.Height = s["Height"].Int & 0xffff; b.Length = s["Length"].Int & 0xffff;
            limits.Check(b.Width, b.Height, b.Length);
            var ids = (byte[])s["Blocks"].Value;
            var data = (byte[])s["Data"]?.Value ?? new byte[ids.Length];
            var add = s["AddBlocks"]?.Value as byte[];

            // Some tools store their own id -> name table; use it when present
            Dictionary<int, string> names = null;
            var mapping = s["SchematicaMapping"] ?? s["BlockIDs"];
            if (mapping?.Compound != null)
            {
                names = new Dictionary<int, string>();
                foreach (var kv in mapping.Compound)
                {
                    if (kv.Value.Type == NbtType.String && int.TryParse(kv.Key, out int k)) names[k] = kv.Value.String; // BlockIDs: "id" -> "name"
                    else if (kv.Value.Type != NbtType.String) names[kv.Value.Int] = kv.Key;                          // SchematicaMapping: "name" -> id
                }
            }

            int n = b.Width * b.Height * b.Length;
            b.Blocks = new int[n];
            var lookup = new Dictionary<string, int>();
            b.PaletteIndex("minecraft:air", lookup);
            var cache = new Dictionary<int, int>();
            for (int i = 0; i < n && i < ids.Length; i++)
            {
                int id = ids[i];
                if (add != null && (i >> 1) < add.Length) id |= ((i & 1) == 0 ? add[i >> 1] & 0x0f : (add[i >> 1] >> 4) & 0x0f) << 8;
                if (id == 0) continue;
                int meta = i < data.Length ? data[i] & 0x0f : 0;
                int key = id << 4 | meta;
                if (!cache.TryGetValue(key, out int pi))
                {
                    string state = McLegacy.ToModern(id, meta, names);
                    pi = b.PaletteIndex(state, lookup);
                    cache[key] = pi;
                }
                b.Blocks[i] = pi; // legacy order is (y*Length + z)*Width + x: same as ours
            }
            b.LegacyNames = names;
            foreach (var be in s["TileEntities"]?.List ?? new List<NbtTag>())
                if (be["x"] != null && be["y"] != null && be["z"] != null) b.AddBlockEntity(be["x"].Int, be["y"].Int, be["z"].Int, be);
            return b;
        }
    }
}

