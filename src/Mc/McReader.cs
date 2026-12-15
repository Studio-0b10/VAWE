using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Vawe.Mc
{
    /// <summary>A Minecraft build read from a file: block states on a grid. Index = x + z*Width + y*Width*Length.</summary>
    public class McBuild
    {
        public int Width, Height, Length;
        public List<string> Palette = new List<string>();
        public int[] Blocks;
        public string Format;

        public int PaletteIndex(string state, Dictionary<string, int> lookup)
        {
            if (!lookup.TryGetValue(state, out int i)) { i = Palette.Count; Palette.Add(state); lookup[state] = i; }
            return i;
        }
    }

    public static class McReader
    {
        public static readonly string[] Extensions = { ".schem", ".schematic", ".litematic" };
        const long MaxVolume = 400_000_000;

        public static bool IsMinecraftFile(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        public static McBuild Read(string path)
        {
            var root = NbtTag.ReadFile(path);
            if (root["Regions"] != null) return ReadLitematic(root);
            if (root["Schematic"] != null) return ReadSponge(root["Schematic"], 3);           // Sponge v3 (wrapped)
            if (root["Palette"] != null || root["BlockData"] != null) return ReadSponge(root, 2); // Sponge v1/v2
            if (root["Blocks"]?.Type == NbtType.Compound) return ReadSponge(root, 3);
            if (root["Blocks"]?.Type == NbtType.ByteArray) return ReadLegacy(root);
            throw new InvalidDataException("Unknown schematic format (not Sponge .schem, MCEdit .schematic or Litematica .litematic).");
        }

        static void CheckVolume(long w, long h, long l)
        {
            if (w <= 0 || h <= 0 || l <= 0) throw new InvalidDataException("Schematic has no size.");
            if (w * h * l > MaxVolume) throw new InvalidDataException($"Schematic is {w}x{h}x{l}, too big to read at once. Split it first.");
        }

        // ---------------------------------------------------------------- Sponge .schem (WorldEdit, v1-v3)
        static McBuild ReadSponge(NbtTag s, int version)
        {
            var b = new McBuild { Format = "Sponge schematic v" + (s["Version"]?.Int ?? version) };
            b.Width = s["Width"].Int & 0xffff; b.Height = s["Height"].Int & 0xffff; b.Length = s["Length"].Int & 0xffff;
            CheckVolume(b.Width, b.Height, b.Length);

            NbtTag container = s["Blocks"]?.Type == NbtType.Compound ? s["Blocks"] : s;
            var paletteTag = container["Palette"] ?? throw new InvalidDataException("Schematic has no palette.");
            var data = (byte[])(container["Data"] ?? container["BlockData"])?.Value ?? throw new InvalidDataException("Schematic has no block data.");

            var byId = new Dictionary<int, string>();
            foreach (var kv in paletteTag.Compound) byId[kv.Value.Int] = kv.Key;
            int max = byId.Count == 0 ? 0 : byId.Keys.Max();
            for (int i = 0; i <= max; i++) b.Palette.Add(byId.TryGetValue(i, out var name) ? name : "minecraft:air");

            int n = b.Width * b.Height * b.Length;
            b.Blocks = new int[n];
            int p = 0, idx = 0;
            while (p < data.Length && idx < n)
            {
                int v = 0, shift = 0; byte by;
                do { by = data[p++]; v |= (by & 0x7f) << shift; shift += 7; } while ((by & 0x80) != 0 && p < data.Length);
                b.Blocks[idx++] = v <= max ? v : 0;
            }
            return b;
        }

        // ---------------------------------------------------------------- Litematica .litematic
        static McBuild ReadLitematic(NbtTag root)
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
            int minX = boxes.Min(q => q.x0), minY = boxes.Min(q => q.y0), minZ = boxes.Min(q => q.z0);
            int maxX = boxes.Max(q => q.x0 + q.sx), maxY = boxes.Max(q => q.y0 + q.sy), maxZ = boxes.Max(q => q.z0 + q.sz);

            var b = new McBuild { Format = "Litematica", Width = maxX - minX, Height = maxY - minY, Length = maxZ - minZ };
            CheckVolume(b.Width, b.Height, b.Length);
            b.Blocks = new int[b.Width * b.Height * b.Length];
            var lookup = new Dictionary<string, int>();
            b.PaletteIndex("minecraft:air", lookup);

            foreach (var box in boxes)
            {
                var pal = box.tag["BlockStatePalette"].List.Select(StateString).ToList();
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
            }
            return b;
        }

        static string StateString(NbtTag t)
        {
            string name = t["Name"]?.String ?? "minecraft:air";
            var props = t["Properties"]?.Compound;
            if (props == null || props.Count == 0) return name;
            var sb = new StringBuilder(name).Append('[');
            sb.Append(string.Join(",", props.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value.String)));
            return sb.Append(']').ToString();
        }

        // ---------------------------------------------------------------- MCEdit / Schematica .schematic (pre-1.13 numeric ids)
        static McBuild ReadLegacy(NbtTag s)
        {
            var b = new McBuild { Format = "MCEdit schematic (old block ids)" };
            b.Width = s["Width"].Int & 0xffff; b.Height = s["Height"].Int & 0xffff; b.Length = s["Length"].Int & 0xffff;
            CheckVolume(b.Width, b.Height, b.Length);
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
            return b;
        }
    }
}
