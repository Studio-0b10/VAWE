using System;
using System.Collections.Generic;
using System.Linq;

namespace Buildport.Core
{
    /// <summary>
    /// One chiseled block: a 16x16x16 grid of bits, each empty (0) or a material (1-based index into Materials).
    /// The same shape fits Vintage Story chiseling and Chisels &amp; Bits. Index = x | y &lt;&lt; 4 | z &lt;&lt; 8.
    /// </summary>
    public class Voxels
    {
        public const int Size = 16, Count = 4096;
        public readonly List<string> Materials = new List<string>();
        public readonly ushort[] Bits = new ushort[Count];

        public static int I(int x, int y, int z) => x | y << 4 | z << 8;
        public ushort Get(int x, int y, int z) => Bits[I(x, y, z)];

        public int MaterialIndex(string code)
        {
            int i = Materials.IndexOf(code);
            if (i < 0) { Materials.Add(code); i = Materials.Count - 1; }
            return i + 1;
        }

        public int Filled => Bits.Count(b => b != 0);

        /// <summary>How many bits use each material (1-based index).</summary>
        public int[] Counts()
        {
            var c = new int[Materials.Count + 1];
            foreach (var b in Bits) c[b]++;
            return c;
        }

        /// <summary>The material most of the block is made of, or null when empty.</summary>
        public string Main()
        {
            var c = Counts();
            int best = 0;
            for (int i = 1; i < c.Length; i++) if (c[i] > c[best] || best == 0 && c[i] > 0) best = i;
            return best == 0 || c[best] == 0 ? null : Materials[best - 1];
        }

        /// <summary>Filled share of the bottom and top halves (0..1).</summary>
        public (double bottom, double top) Halves()
        {
            int b = 0, t = 0;
            for (int i = 0; i < Count; i++)
                if (Bits[i] != 0) { if (((i >> 4) & 15) < 8) b++; else t++; }
            return (b / 2048.0, t / 2048.0);
        }

        /// <summary>Drops materials no bit uses and renumbers the rest.</summary>
        public void Compact()
        {
            var c = Counts();
            var remap = new ushort[c.Length];
            var keep = new List<string>();
            for (int i = 1; i < c.Length; i++)
                if (c[i] > 0) { keep.Add(Materials[i - 1]); remap[i] = (ushort)keep.Count; }
            for (int i = 0; i < Count; i++) Bits[i] = remap[Bits[i]];
            Materials.Clear(); Materials.AddRange(keep);
        }

        /// <summary>Merges two materials that turned into the same block.</summary>
        public void MergeSame()
        {
            var first = new Dictionary<string, int>();
            var remap = new ushort[Materials.Count + 1];
            for (int i = 0; i < Materials.Count; i++)
            {
                if (!first.TryGetValue(Materials[i], out int f)) first[Materials[i]] = f = i + 1;
                remap[i + 1] = (ushort)f;
            }
            for (int i = 0; i < Count; i++) Bits[i] = remap[Bits[i]];
            Compact();
        }

        // ------------------------------------------------------------------ Vintage Story chiseled blocks

        /// <summary>Reads a Vintage Story chiseled block. codeOf turns the schematic's block ids into codes.</summary>
        public static Voxels FromVsTree(Dictionary<string, object> tree, Func<int, string> codeOf)
        {
            var v = new Voxels();
            int[] mats = tree.TryGetValue("materials", out var m) switch
            {
                true when m is int[] ia => ia,
                _ => null,
            };
            var matCodes = new List<string>();
            if (mats != null) foreach (int id in mats) matCodes.Add(codeOf(id));
            else if (m is string[] sa) matCodes.AddRange(sa.Select(s => s.Contains(':') ? s : "game:" + s));
            if (matCodes.Count == 0) return null;
            foreach (var code in matCodes) v.Materials.Add(code);

            uint[] cuboids = tree.TryGetValue("cuboids", out var cu) switch
            {
                true when cu is int[] ci => ci.Select(x => (uint)x).ToArray(),
                true when cu is long[] cl => cl.Select(x => (uint)x).ToArray(),
                _ => new[] { 0u | 15u << 12 | 15u << 16 | 15u << 20 },
            };
            foreach (uint c in cuboids)
            {
                int x0 = (int)(c & 15), y0 = (int)(c >> 4 & 15), z0 = (int)(c >> 8 & 15);
                int x1 = (int)(c >> 12 & 15) + 1, y1 = (int)(c >> 16 & 15) + 1, z1 = (int)(c >> 20 & 15) + 1;
                int mat = (int)(c >> 24 & 255);
                if (mat >= matCodes.Count || matCodes[mat] == null) continue;
                for (int y = y0; y < y1; y++) for (int z = z0; z < z1; z++) for (int x = x0; x < x1; x++) v.Bits[I(x, y, z)] = (ushort)(mat + 1);
            }
            for (int i = 0; i < v.Materials.Count; i++) if (v.Materials[i] == null) v.Materials[i] = "game:air";
            return v;
        }

        /// <summary>Writes a Vintage Story chiseled block. idOf gives each material's id in the schematic's block list.</summary>
        public Dictionary<string, object> ToVsTree(Func<string, int> idOf, string name = null)
        {
            Compact();
            if (Materials.Count > 255) throw new InvalidOperationException("A chiseled block can hold at most 255 materials.");
            var cuboids = new List<int>();
            var done = new bool[Count];
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                    for (int x = 0; x < 16; x++)
                    {
                        int i = I(x, y, z);
                        ushort m = Bits[i];
                        if (m == 0 || done[i]) continue;
                        bool Free(int a, int b, int c) => !done[I(a, b, c)] && Bits[I(a, b, c)] == m;
                        int x1 = x + 1;
                        while (x1 < 16 && Free(x1, y, z)) x1++;
                        int z1 = z + 1;
                        while (z1 < 16 && Enumerable.Range(x, x1 - x).All(a => Free(a, y, z1))) z1++;
                        int y1 = y + 1;
                        while (y1 < 16 && Enumerable.Range(x, x1 - x).All(a => Enumerable.Range(z, z1 - z).All(c => Free(a, y1, c)))) y1++;
                        for (int b = y; b < y1; b++) for (int c = z; c < z1; c++) for (int a = x; a < x1; a++) done[I(a, b, c)] = true;
                        cuboids.Add((int)((uint)x | (uint)y << 4 | (uint)z << 8 | (uint)(x1 - 1) << 12 | (uint)(y1 - 1) << 16 | (uint)(z1 - 1) << 20 | (uint)(m - 1) << 24));
                    }
            return new Dictionary<string, object>
            {
                ["blockCode"] = "chiseledblock",
                ["materials"] = Materials.Select(idOf).ToArray(),
                ["decorRot"] = 0,
                ["rotation"] = 360 << 10,
                ["cuboids"] = cuboids.ToArray(),
                ["blockName"] = name ?? "",
            };
        }
    }
}
