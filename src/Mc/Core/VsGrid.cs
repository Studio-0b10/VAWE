using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Buildport.Core
{
    /// <summary>A Vintage Story build on a grid. Cell value 0 = air, otherwise an index into Codes.</summary>
    public class VsGrid
    {
        public int SizeX, SizeY, SizeZ;
        public int[] Cells;
        public readonly List<string> Codes = new List<string> { null };
        readonly Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Chiseled blocks, by cell index. The cell itself holds "chiseledblock".</summary>
        public readonly Dictionary<int, Voxels> Chisels = new Dictionary<int, Voxels>();
        /// <summary>
        /// What Vintage Story keeps next to a block instead of in its name (block entity data), by cell index: which way a door, chest or
        /// trapdoor looks, whether it is open, the text on a sign. Only written while the cell still holds the block it was made for.
        /// </summary>
        public readonly Dictionary<int, Dictionary<string, object>> Data = new Dictionary<int, Dictionary<string, object>>();
        public const string ChiselCode = "game:chiseledblock";

        public VsGrid(int sx, int sy, int sz)
        {
            SizeX = sx; SizeY = sy; SizeZ = sz;
            Cells = new int[checked(sx * sy * sz)];
        }

        public int Index(int x, int y, int z) => (y * SizeZ + z) * SizeX + x;
        public bool In(int x, int y, int z) => x >= 0 && y >= 0 && z >= 0 && x < SizeX && y < SizeY && z < SizeZ;
        public string Get(int x, int y, int z) => In(x, y, z) ? Codes[Cells[Index(x, y, z)]] : null;
        public void Set(int x, int y, int z, string code) => Cells[Index(x, y, z)] = IdOf(code);

        public int IdOf(string code)
        {
            if (code == null || code == "air" || code == "game:air") return 0;
            if (!ids.TryGetValue(code, out int id)) { id = Codes.Count; Codes.Add(code); ids[code] = id; }
            return id;
        }

        public long CountBlocks() { long n = 0; foreach (var c in Cells) if (c != 0) n++; return n; }

        public Dictionary<string, long> Histogram()
        {
            var counts = new long[Codes.Count];
            foreach (var c in Cells) counts[c]++;
            var h = new Dictionary<string, long>();
            for (int i = 1; i < counts.Length; i++) if (counts[i] > 0) h[Codes[i]] = counts[i];
            return h;
        }

        /// <summary>Copies a box out of this grid.</summary>
        public VsGrid Crop(int x0, int y0, int z0, int sx, int sy, int sz)
        {
            var g = new VsGrid(sx, sy, sz) { BlendEdges = BlendEdges };
            for (int y = 0; y < sy; y++)
                for (int z = 0; z < sz; z++)
                    for (int x = 0; x < sx; x++)
                    {
                        int c = Cells[Index(x0 + x, y0 + y, z0 + z)];
                        if (c != 0) g.Cells[g.Index(x, y, z)] = g.IdOf(Codes[c]);
                        if (c != 0 && Chisels.TryGetValue(Index(x0 + x, y0 + y, z0 + z), out var ch)) g.Chisels[g.Index(x, y, z)] = ch;
                        if (c != 0 && Data.TryGetValue(Index(x0 + x, y0 + y, z0 + z), out var data)) g.Data[g.Index(x, y, z)] = data;
                    }
            return g;
        }

        /// <summary>Smallest box holding every block: (x0,y0,z0,x1,y1,z1) inclusive, or null when empty.</summary>
        public (int x0, int y0, int z0, int x1, int y1, int z1)? Bounds()
        {
            int mx = int.MaxValue, my = int.MaxValue, mz = int.MaxValue, Mx = -1, My = -1, Mz = -1;
            for (int y = 0; y < SizeY; y++)
                for (int z = 0; z < SizeZ; z++)
                {
                    int row = Index(0, y, z);
                    for (int x = 0; x < SizeX; x++)
                        if (Cells[row + x] != 0)
                        {
                            if (x < mx) mx = x; if (x > Mx) Mx = x;
                            if (y < my) my = y; if (y > My) My = y;
                            if (z < mz) mz = z; if (z > Mz) Mz = z;
                        }
                }
            return Mx < 0 ? null : (mx, my, mz, Mx, My, Mz);
        }

        /// <summary>Writes the build as a Vintage Story WorldEdit schematic (.json), readable by /we imp and VAWE.</summary>
        /// <summary>True when the bottom layer is mostly natural ground (soil, rock, sand...): the build was cut out of a landscape.</summary>
        public bool LooksLikeTerrain()
        {
            long ground = 0, area = (long)SizeX * SizeZ;
            if (area == 0) return false;
            for (int z = 0; z < SizeZ; z++)
                for (int x = 0; x < SizeX; x++)
                {
                    string c = Codes[Cells[Index(x, 0, z)]];
                    if (c == null) continue;
                    int colon = c.IndexOf(':'); if (colon >= 0) c = c[(colon + 1)..];
                    foreach (var p in GroundWords) if (c.StartsWith(p, StringComparison.Ordinal)) { ground++; break; }
                }
            return ground >= area * 0.4;
        }
        static readonly string[] GroundWords = { "soil-", "rock-", "gravel-", "sand-", "clay-", "rawclay-", "muddy", "peat-", "forestfloor", "ice", "packedglacierice", "crackedrock-", "mantle", "dirt" };

        /// <summary>Written into the file for VAWE and MC2VS (Vintage Story and plain /we imp ignore it).</summary>
        public int BlendEdges;

        public void WriteJson(string path, string gameVersion = "1.22.7")
        {
            if (SizeX > 1024 || SizeY > 1024 || SizeZ > 1024)
                throw new InvalidOperationException("A Vintage Story schematic can be at most 1024 blocks in each direction: split it into pieces.");
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            using var w = new StreamWriter(fs, new UTF8Encoding(false));
            // Chisel materials need ids in the block list too
            var chiselTrees = new List<(uint key, Dictionary<string, object> tree)>();
            uint Key(int i) => (uint)(i % SizeX | i / SizeX % SizeZ << 10 | i / (SizeX * SizeZ) << 20);
            foreach (var kv in Chisels.OrderBy(k => k.Key))
            {
                if (Codes[Cells[kv.Key]] == null || !VsReader.IsChisel(Codes[Cells[kv.Key]])) continue;
                chiselTrees.Add((Key(kv.Key), kv.Value.ToVsTree(code => IdOf(VsRegistry.Full(code)))));
            }
            var used = new bool[Codes.Count];
            foreach (var c in Cells) used[c] = true;
            foreach (var (_, tree) in chiselTrees) foreach (int id in (int[])tree["materials"]) used[id] = true;
            w.Write("{\"GameVersion\":\""); w.Write(gameVersion); w.Write("\",");
            if (BlendEdges > 0) w.Write($"\"Mc2vs\":{{\"Terrain\":true,\"BlendEdges\":{BlendEdges}}},");
            w.Write($"\"SizeX\":{SizeX},\"SizeY\":{SizeY},\"SizeZ\":{SizeZ},\"BlockCodes\":{{");
            bool first = true;
            for (int i = 1; i < Codes.Count; i++)
            {
                if (!used[i]) continue;
                if (!first) w.Write(',');
                first = false;
                w.Write('"'); w.Write(i.ToString(CultureInfo.InvariantCulture)); w.Write("\":\""); w.Write(Escape(VsRegistry.Full(Codes[i]))); w.Write('"');
            }
            w.Write("},\"ItemCodes\":{},\"Indices\":[");
            first = true;
            for (int y = 0; y < SizeY; y++)
                for (int z = 0; z < SizeZ; z++)
                    for (int x = 0; x < SizeX; x++)
                    {
                        if (Cells[Index(x, y, z)] == 0) continue;
                        if (!first) w.Write(',');
                        first = false;
                        w.Write(((uint)(x | z << 10 | y << 20)).ToString(CultureInfo.InvariantCulture));
                    }
            w.Write("],\"BlockIds\":[");
            first = true;
            for (int y = 0; y < SizeY; y++)
                for (int z = 0; z < SizeZ; z++)
                    for (int x = 0; x < SizeX; x++)
                    {
                        int c = Cells[Index(x, y, z)];
                        if (c == 0) continue;
                        if (!first) w.Write(',');
                        first = false;
                        w.Write(c.ToString(CultureInfo.InvariantCulture));
                    }
            w.Write("],\"DecorIndices\":[],\"DecorIds\":[],\"BlockEntities\":{");
            first = true;
            var dataTrees = Data.Where(kv => VsBlockData.Fits(Codes[Cells[kv.Key]], kv.Value)).OrderBy(kv => kv.Key).Select(kv => (key: Key(kv.Key), tree: kv.Value));
            foreach (var (key, tree) in chiselTrees.Concat(dataTrees))
            {
                if (!first) w.Write(",");
                first = false;
                w.Write("\""); w.Write(key.ToString(CultureInfo.InvariantCulture)); w.Write("\":\""); w.Write(Escape(VsTree.Encode(tree))); w.Write("\"");
            }
            w.Write("},\"Entities\":[],\"OriginalPos\":{\"X\":0,\"InternalY\":0,\"Z\":0}}");
        }

        static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
