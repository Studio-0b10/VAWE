using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Buildport.Core
{
    public static class McImportHelpers
    {
        public static bool IsAir(string s) => s.StartsWith("minecraft:air") || s.StartsWith("minecraft:cave_air") || s.StartsWith("minecraft:void_air") || s.StartsWith("minecraft:structure_void");

        static string Bare(string s) { int k = s.IndexOf('['); return k >= 0 ? s[..k] : s; }

        /// <summary>Old files do not store which way fences, walls, panes and bars connect: work it out from the neighbours.</summary>
        public static void AddConnections(McBuild b)
        {
            bool Connects(string s) { string n = Bare(s); return n.EndsWith("_fence") || n.EndsWith("_wall") || n.EndsWith("glass_pane") || n == "minecraft:iron_bars" || n.EndsWith("_fence_gate"); }
            var needs = new bool[b.Palette.Count];
            bool any = false;
            for (int i = 0; i < b.Palette.Count; i++)
                if (Connects(b.Palette[i]) && !b.Palette[i].Contains('[')) { needs[i] = any = true; }
            if (!any) return;

            var solidish = b.Palette.Select(s => !IsAir(s) && !Bare(s).Contains("torch") && !Bare(s).Contains("flower") && !Bare(s).Contains("grass") && !Bare(s).Contains("carpet")).ToArray();
            var lookup = new Dictionary<string, int>();
            for (int i = 0; i < b.Palette.Count; i++) lookup[b.Palette[i]] = i;
            int w = b.Width, l = b.Length, h = b.Height;
            int Get(int x, int y, int z) => x < 0 || z < 0 || x >= w || z >= l ? 0 : b.Blocks[x + z * w + y * w * l];
            for (int y = 0; y < h; y++)
                for (int z = 0; z < l; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = x + z * w + y * w * l, v = b.Blocks[i];
                        if (v >= needs.Length || !needs[v]) continue;
                        bool Solid(int q) => q >= solidish.Length || solidish[q];
                        bool n = Solid(Get(x, y, z - 1)), s = Solid(Get(x, y, z + 1)), e = Solid(Get(x + 1, y, z)), wst = Solid(Get(x - 1, y, z));
                        string st = $"{b.Palette[v]}[east={(e ? "true" : "false")},north={(n ? "true" : "false")},south={(s ? "true" : "false")},west={(wst ? "true" : "false")}]";
                        b.Blocks[i] = b.PaletteIndex(st, lookup);
                    }
        }
    }

    /// <summary>Block states as Minecraft files store them: a name and its properties.</summary>
    public static class McState
    {
        /// <summary>
        /// "minecraft:oak_log[axis=y]" from a palette entry. Minecraft up to 1.21 writes Name and Properties, 26 and newer id and properties.
        /// An entry with neither is an error: reading it as air would quietly lose the whole build.
        /// </summary>
        public static string FromTag(NbtTag t)
        {
            string name = t.String ?? t["Name"]?.String ?? t["id"]?.String;
            if (name == null) throw new InvalidDataException("This file names its blocks in a way MC2VS doesn't know. It may come from a newer Minecraft than this version of MC2VS can read.");
            var props = (t["Properties"] ?? t["properties"])?.Compound;
            if (props == null || props.Count == 0) return name;
            return name + "[" + string.Join(",", props.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + Text(k.Value))) + "]";
        }

        static string Text(NbtTag v) => v.Type switch
        {
            NbtType.String => v.String,
            NbtType.Byte => v.Long != 0 ? "true" : "false",
            _ => v.Value.ToString(),
        };
    }

    /// <summary>Minecraft's own structure files (.nbt, from structure blocks and data packs).</summary>
    public static class McStructureReader
    {
        public static McBuild Read(NbtTag root, ReadLimits limits)
        {
            var size = root["size"]?.List ?? throw new InvalidDataException("Not a Minecraft structure file.");
            var b = new McBuild { Format = "Minecraft structure (.nbt)", Width = size[0].Int, Height = size[1].Int, Length = size[2].Int };
            limits.Check(b.Width, b.Height, b.Length);
            var pal = root["palette"]?.List ?? root["palettes"]?.List?[0]?.List ?? throw new InvalidDataException("Structure has no palette.");
            b.Blocks = new int[b.Width * b.Height * b.Length];
            var lookup = new Dictionary<string, int>();
            b.PaletteIndex("minecraft:air", lookup);
            var map = pal.Select(p => b.PaletteIndex(McState.FromTag(p), lookup)).ToArray();
            foreach (var bl in root["blocks"]?.List ?? new List<NbtTag>())
            {
                var pos = bl["pos"].List;
                int x = pos[0].Int, y = pos[1].Int, z = pos[2].Int, st = bl["state"].Int;
                if (x < 0 || y < 0 || z < 0 || x >= b.Width || y >= b.Height || z >= b.Length || st < 0 || st >= map.Length) continue;
                b.Blocks[x + z * b.Width + y * b.Width * b.Length] = map[st];
                b.AddBlockEntity(x, y, z, bl["nbt"]);
            }
            return b;
        }
    }
}
