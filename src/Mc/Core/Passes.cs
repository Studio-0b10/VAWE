using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Buildport.Core
{
    /// <summary>Context rules that look at neighbouring blocks, not one block at a time.</summary>
    public static class Passes
    {
        static readonly (string n, int dx, int dz)[] Dirs = { ("north", 0, -1), ("east", 1, 0), ("south", 0, 1), ("west", -1, 0) };

        static bool Wallish(string c) => c != null && !c.Contains("leaves") && !c.Contains("snowlayer") && !c.Contains("tallgrass") && !c.Contains("flower")
            && !c.Contains("torch") && !c.Contains("lantern") && !c.Contains("carpet") && !c.Contains("ladder");

        // ------------------------------------------------------------------ minecraft side (before mapping)

        /// <summary>
        /// Each connected patch of Minecraft carpet (touching sideways, same floor level) becomes one rug: every carpet in it takes
        /// the patch's main colour, so a patterned floor turns into one even rug instead of a checkerboard of stand-ins.
        /// Returns how many patches were evened out.
        /// </summary>
        public static int CarpetsAsRugs(McBuild b)
        {
            var isCarpet = b.Palette.Select(s => { int k = s.IndexOf('['); string id = k >= 0 ? s[..k] : s; return id.StartsWith("minecraft:") && id.EndsWith("_carpet") && id != "minecraft:moss_carpet" && id != "minecraft:pale_moss_carpet"; }).ToArray();
            if (!isCarpet.Any(c => c)) return 0;
            int w = b.Width, l = b.Length, n = 0;
            var seen = new bool[b.Blocks.Length];
            var queue = new Queue<int>();
            var patch = new List<int>();
            for (int i = 0; i < b.Blocks.Length; i++)
            {
                int v = b.Blocks[i];
                if (seen[i] || v >= isCarpet.Length || !isCarpet[v]) continue;
                patch.Clear(); queue.Enqueue(i); seen[i] = true;
                var votes = new Dictionary<int, int>();
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue(); patch.Add(c);
                    int cv = b.Blocks[c];
                    votes[cv] = votes.GetValueOrDefault(cv) + 1;
                    int x = c % w, z = c / w % l;
                    foreach (var (_, dx, dz) in Dirs)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= w || nz >= l) continue;
                        int ni = c + dx + dz * w;
                        int nv = b.Blocks[ni];
                        if (!seen[ni] && nv < isCarpet.Length && isCarpet[nv]) { seen[ni] = true; queue.Enqueue(ni); }
                    }
                }
                if (votes.Count < 2) continue;
                int main = votes.OrderByDescending(kv => kv.Value).First().Key;
                foreach (int c in patch) b.Blocks[c] = main;
                n++;
            }
            return n;
        }

        /// <summary>Two-block Minecraft things become one Vintage Story block: the top half of doors, tall plants and beds go.</summary>
        public static int CleanTwoBlockThings(McBuild b)
        {
            int n = 0;
            var lookup = new Dictionary<string, int>();
            for (int i = 0; i < b.Palette.Count; i++) lookup[b.Palette[i]] = i;
            int air = b.PaletteIndex("minecraft:air", lookup);
            var drop = new bool[b.Palette.Count];
            for (int i = 0; i < b.Palette.Count; i++)
            {
                string s = b.Palette[i];
                if ((s.Contains("_door[") || s.Contains("tall_grass[") || s.Contains("large_fern[") || s.Contains("sunflower[") || s.Contains("lilac[") || s.Contains("peony[") || s.Contains("rose_bush["))
                    && s.Contains("half=upper")) drop[i] = true;
            }
            if (!drop.Any(d => d)) return 0;
            HingesFromUpperHalves(b, lookup);
            for (int i = 0; i < b.Blocks.Length; i++)
            {
                int v = b.Blocks[i];
                if (v < drop.Length && drop[v]) { b.Blocks[i] = air; n++; }
            }
            return n;
        }

        /// <summary>Minecraft before 1.13 keeps a door's hinge in its upper half only: give it to the lower half, the one that stays.</summary>
        static void HingesFromUpperHalves(McBuild b, Dictionary<string, int> lookup)
        {
            int kinds = b.Palette.Count, layer = b.Width * b.Length;
            var needs = b.Palette.Select(s => s.Contains("_door[") && s.Contains("half=lower") && !s.Contains("hinge=")).ToArray();
            if (!needs.Any(n => n)) return;
            for (int i = 0; i + layer < b.Blocks.Length; i++)
            {
                int v = b.Blocks[i], up = b.Blocks[i + layer];
                if (v < kinds && needs[v] && up < kinds && b.Palette[up].Contains("_door[") && b.Palette[up].Contains("hinge=right"))
                    b.Blocks[i] = b.PaletteIndex(b.Palette[v].Replace("half=lower", "half=lower,hinge=right"), lookup);
            }
        }

        // ------------------------------------------------------------------ vintage story side

        const string DoorTop = "game:multiblock-monolithic-0-p1-0";

        /// <summary>
        /// Vintage Story doors are two blocks high: the door itself and an unseen block above it. Adds that block, takes it away where
        /// the door is gone (ruins), and pairs the two halves of a double door so that one click opens both. Returns the number of doors.
        /// </summary>
        public static int FinishDoors(VsGrid g, VsRegistry reg)
        {
            static bool IsDoor(string c) => c != null && (c.StartsWith("game:door-solid-") || c.StartsWith("game:metaldoor-"));
            bool top = reg.Exists(DoorTop);
            int n = 0;
            foreach (int i in g.Data.Keys.ToList())
            {
                int x = i % g.SizeX, z = i / g.SizeX % g.SizeZ, y = i / (g.SizeX * g.SizeZ);
                string code = g.Codes[g.Cells[i]];
                if (!IsDoor(code)) continue;
                n++;
                if (top && y + 1 < g.SizeY && g.Get(x, y + 1, z) == null) g.Set(x, y + 1, z, DoorTop);
                // The hinge-right door of a pair stands clockwise of the hinge-left one
                var d = g.Data[i];
                if (!d.ContainsKey("rotateYRad") || (bool)d["invertHandles"]) continue;
                int turns = (int)Math.Round((float)d["rotateYRad"] / (Math.PI / 2));
                var (dx, dz) = (turns % 4) switch { 0 => (1, 0), 1 => (0, -1), 2 => (-1, 0), _ => (0, 1) };
                if (g.Get(x + dx, y, z + dz) != code || !g.Data.TryGetValue(g.Index(x + dx, y, z + dz), out var o)) continue;
                if (!(bool)o["invertHandles"] || !o["rotateYRad"].Equals(d["rotateYRad"]) || !o["opened"].Equals(d["opened"])) continue;
                g.Data[i] = new Dictionary<string, object>(d) { ["rightDoorPosX"] = dx, ["rightDoorPosY"] = 0, ["rightDoorPosZ"] = dz };
                g.Data[g.Index(x + dx, y, z + dz)] = new Dictionary<string, object>(o) { ["leftDoorPosX"] = -dx, ["leftDoorPosY"] = 0, ["leftDoorPosZ"] = -dz };
            }
            return n;
        }

        /// <summary>Bookshelves show their books on two opposite sides: turn each so that the books look into the room.</summary>
        public static int FixBookshelves(VsGrid g, VsRegistry reg)
        {
            const string ns = "game:bookshelves-ns", we = "game:bookshelves-we";
            if (!g.Codes.Contains(ns) || !reg.Exists(we)) return 0;
            int n = 0, id = g.IdOf(ns);
            var turn = new List<int>();
            for (int i = 0; i < g.Cells.Length; i++)
            {
                if (g.Cells[i] != id) continue;
                int x = i % g.SizeX, z = i / g.SizeX % g.SizeZ, y = i / (g.SizeX * g.SizeZ);
                // Open air counts for a side, the next shelf in the row most against it
                int Open(int ax, int az) => g.Get(ax, y, az) is string c && c.Contains("bookshelves-") ? -1 : reg.IsCube(g.Get(ax, y, az)) ? 0 : 1;
                if (Open(x + 1, z) + Open(x - 1, z) > Open(x, z + 1) + Open(x, z - 1)) turn.Add(i);
            }
            foreach (int i in turn) { g.Cells[i] = g.IdOf(we); n++; }
            return n;
        }

        /// <summary>Glass panes turn to run along the wall they sit in.</summary>
        public static int FixPanes(VsGrid g, VsRegistry reg)
        {
            int fixedN = 0;
            for (int y = 0; y < g.SizeY; y++)
                for (int z = 0; z < g.SizeZ; z++)
                    for (int x = 0; x < g.SizeX; x++)
                    {
                        var c = g.Get(x, y, z);
                        if (c == null || !c.Contains("glasspane") || !(c.EndsWith("-ns") || c.EndsWith("-ew"))) continue;
                        int ex = (Wallish(g.Get(x + 1, y, z)) ? 1 : 0) + (Wallish(g.Get(x - 1, y, z)) ? 1 : 0);
                        int ez = (Wallish(g.Get(x, y, z + 1)) ? 1 : 0) + (Wallish(g.Get(x, y, z - 1)) ? 1 : 0);
                        // in Vintage Story a "-ns" pane spans along X
                        string want = ex > ez ? "ns" : ez > ex ? "ew" : c[^2..];
                        if (!c.EndsWith("-" + want))
                        {
                            string nc = c[..^2] + want;
                            if (reg.Exists(nc)) { g.Set(x, y, z, nc); fixedN++; }
                        }
                    }
            return fixedN;
        }

        static readonly Regex ConnPart = new Regex("^(empty|n?e?s?w?)$");
        static readonly string[] Fencey = { "fence", "wall", "gate", "bars" };

        /// <summary>Fences, walls and bars connect to what is actually next to them in the converted build.</summary>
        public static int FixConnections(VsGrid g, VsRegistry reg)
        {
            // which codes are connectable, and where their connection part is
            var info = new Dictionary<int, (string[] parts, int idx, string family)>();
            for (int id = 1; id < g.Codes.Count; id++)
            {
                var c = g.Codes[id];
                if (!Fencey.Any(f => c.Contains(f)) || c.Contains("gate")) continue;
                var bare = c[(c.IndexOf(':') + 1)..];
                var parts = bare.Split('-');
                int idx = -1;
                for (int i = 1; i < parts.Length; i++) if (parts[i].Length > 0 && ConnPart.IsMatch(parts[i])) idx = i;
                if (idx < 0) continue;
                info[id] = (parts, idx, parts[0]);
            }
            if (info.Count == 0) return 0;
            string domainOf(string c) => c.Contains(':') ? c[..c.IndexOf(':')] : "game";
            bool Connects(string nb)
            {
                if (nb == null) return false;
                if (Fencey.Any(f => nb.Contains(f))) return true;
                return reg.IsCube(nb);
            }
            int n = 0;
            var todo = new List<(int x, int y, int z, string code)>();
            for (int y = 0; y < g.SizeY; y++)
                for (int z = 0; z < g.SizeZ; z++)
                    for (int x = 0; x < g.SizeX; x++)
                    {
                        int id = g.Cells[g.Index(x, y, z)];
                        if (id == 0 || !info.TryGetValue(id, out var inf)) continue;
                        string conn = "";
                        if (Connects(g.Get(x, y, z - 1))) conn += "n";
                        if (Connects(g.Get(x + 1, y, z))) conn += "e";
                        if (Connects(g.Get(x, y, z + 1))) conn += "s";
                        if (Connects(g.Get(x - 1, y, z))) conn += "w";
                        if (conn == "") conn = "empty";
                        if (inf.parts[inf.idx] == conn) continue;
                        var p = (string[])inf.parts.Clone();
                        p[inf.idx] = conn;
                        string nc = domainOf(g.Codes[id]) + ":" + string.Join("-", p);
                        if (reg.Exists(nc)) todo.Add((x, y, z, nc));
                    }
            foreach (var t in todo) { g.Set(t.x, t.y, t.z, t.code); n++; }
            return n;
        }

        static readonly Regex StairRx = new Regex(@"^game:([a-z]+stairs)-(.+)-(up|down)-(north|east|south|west)(-free|-snow)?$");

        /// <summary>
        /// Stair-step roofs open to the sky become Vintage Story sloped roofing in a matching material.
        /// Returns how many blocks changed.
        /// </summary>
        public static int MakeRoofs(VsGrid g, VsRegistry reg)
        {
            (string kind, string mat, string half, string dir)? St(string c)
            {
                if (c == null) return null;
                var m = StairRx.Match(c);
                return m.Success ? (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value) : null;
            }
            bool Roofish(string c) => St(c) != null || (c != null && (c.StartsWith("game:shingleblock-") || c.StartsWith("game:clayshingleblock-")));
            bool Cover(string c) => c != null && (c.Contains("trapdoor") || c.Contains("smallcarpet") || c.Contains("snowlayer"));
            bool Sky(int x, int y, int z)
            {
                for (int yy = y + 1; yy < g.SizeY; yy++)
                {
                    var c = g.Get(x, yy, z);
                    if (c == null) continue;
                    if (yy == y + 1 && Cover(c)) continue;
                    return false;
                }
                return true;
            }
            string RoofMat(string kind, string mat)
            {
                if (kind == "plankstairs") { var w = mat.Split('-')[0]; return reg.Exists($"slantedroofing-{w}-north-free") ? w : "oak"; }
                if (kind == "clayshinglestairs") { var col = mat.Split('-')[0]; return reg.Exists($"slantedroofing-{col}clay-north-free") ? col + "clay" : "redclay"; }
                if (kind == "brickstairs") return mat.Contains("brown") ? "brownclay" : mat.Contains("fire") ? "fireclay" : "redclay";
                return "slate";
            }
            var todo = new List<(int x, int y, int z, string code)>();
            for (int y = 0; y < g.SizeY; y++)
                for (int z = 0; z < g.SizeZ; z++)
                    for (int x = 0; x < g.SizeX; x++)
                    {
                        var cc = g.Get(x, y, z);
                        if (cc == null) continue;
                        var s = St(cc);
                        string fullMat = null;
                        if (s == null)
                        {
                            var fm = Regex.Match(cc, @"^game:(clayshingleblock|shingleblock)-([a-z]+)");
                            if (!fm.Success) continue;
                            fullMat = fm.Groups[1].Value == "shingleblock" ? (fm.Groups[2].Value is "copper" or "slate" ? fm.Groups[2].Value : "slate") : fm.Groups[2].Value + "clay";
                        }
                        else if (s.Value.half == "down") continue; // upside-down stairs are eaves/trim, not roof
                        if (!Sky(x, y, z)) continue;
                        string best = null; int bestScore = 0;
                        foreach (var (n, dx, dz) in Dirs)
                        {
                            int sc = (Roofish(g.Get(x + dx, y + 1, z + dz)) ? 1 : 0) + (Roofish(g.Get(x - dx, y - 1, z - dz)) ? 1 : 0);
                            if (sc > bestScore || (sc == bestScore && sc > 0 && s != null && n == s.Value.dir)) { best = n; bestScore = sc; }
                        }
                        if (best == null) continue;
                        var d = Dirs.First(q => q.n == best);
                        if (fullMat != null && !Roofish(g.Get(x + d.dx, y + 1, z + d.dz))) continue;
                        string code = $"game:slantedroofing-{fullMat ?? RoofMat(s.Value.kind, s.Value.mat)}-{best}-free";
                        if (!reg.Exists(code)) code = $"game:slantedroofing-slate-{best}-free";
                        if (reg.Exists(code)) todo.Add((x, y, z, code));
                    }
            foreach (var (x, y, z, code) in todo)
            {
                g.Set(x, y, z, code);
                if (Cover(g.Get(x, y + 1, z))) g.Set(x, y + 1, z, null);
            }
            return todo.Count;
        }

        static readonly Regex StoneRx = new Regex(@"^game:(stonebricks|cobblestone|rock|polishedrock|rockpolished)-([a-z]+)$");

        /// <summary>Weathered stone: some bricks become cobble, and mossy low down, like a real old building.</summary>
        public static int Weather(VsGrid g, VsRegistry reg, int seed, double amount)
        {
            var rnd = new Random(seed);
            var alt = new Dictionary<int, (string cobble, string mossy, string bricks)>();
            for (int id = 1; id < g.Codes.Count; id++)
            {
                var m = StoneRx.Match(g.Codes[id]);
                if (!m.Success || m.Groups[1].Value == "rock") continue;
                string rock = m.Groups[2].Value;
                string cob = reg.Exists($"cobblestone-{rock}") ? $"game:cobblestone-{rock}" : null;
                string moss = reg.Exists($"mossycobblestone-{rock}") ? $"game:mossycobblestone-{rock}" : reg.Exists("mossyrockpolished") ? null : null;
                string bricks = reg.Exists($"stonebricks-{rock}") ? $"game:stonebricks-{rock}" : null;
                alt[id] = (cob, moss, bricks);
            }
            if (alt.Count == 0) return 0;
            int n = 0;
            int top = Math.Max(1, g.SizeY - 1);
            for (int y = 0; y < g.SizeY; y++)
            {
                double low = 1.0 - (double)y / top; // 1 at the bottom
                for (int z = 0; z < g.SizeZ; z++)
                    for (int x = 0; x < g.SizeX; x++)
                    {
                        int i = g.Index(x, y, z);
                        if (!alt.TryGetValue(g.Cells[i], out var a)) continue;
                        double r = rnd.NextDouble();
                        if (a.mossy != null && r < amount * 0.6 * low * low) { g.Cells[i] = g.IdOf(a.mossy); n++; }
                        else if (a.cobble != null && r < amount * (0.25 + 0.6 * low * low)) { g.Cells[i] = g.IdOf(a.cobble); n++; }
                    }
            }
            return n;
        }

        /// <summary>
        /// Ruins: the top falls in more than the bottom, glass breaks, roofs get holes, loose bits fall away,
        /// and rubble lies on the floors. Same seed = same ruin.
        /// </summary>
        public static int Ruin(VsGrid g, VsRegistry reg, int seed, double amount)
        {
            var rnd = new Random(seed);
            var b = g.Bounds();
            if (b == null) return 0;
            int y0 = b.Value.y0, y1 = b.Value.y1, h = Math.Max(1, y1 - y0);
            int removed = 0;

            // 1) holes: random balls carved out of the upper part
            long vol = (long)(b.Value.x1 - b.Value.x0 + 1) * (b.Value.z1 - b.Value.z0 + 1) * (h + 1);
            int holes = (int)Math.Clamp(vol / 6000 * amount, 2, 400);
            for (int k = 0; k < holes; k++)
            {
                int cx = rnd.Next(b.Value.x0, b.Value.x1 + 1), cz = rnd.Next(b.Value.z0, b.Value.z1 + 1);
                int cy = y0 + (int)(h * (0.35 + 0.65 * Math.Sqrt(rnd.NextDouble())));
                double r = 1.5 + rnd.NextDouble() * (2 + 4 * amount);
                int ri = (int)Math.Ceiling(r);
                for (int dy = -ri; dy <= ri; dy++)
                    for (int dz = -ri; dz <= ri; dz++)
                        for (int dx = -ri; dx <= ri; dx++)
                        {
                            if (dx * dx + dy * dy * 1.6 + dz * dz > r * r) continue;
                            int x = cx + dx, y = cy + dy, z = cz + dz;
                            if (!g.In(x, y, z)) continue;
                            int i = g.Index(x, y, z);
                            if (g.Cells[i] != 0) { g.Cells[i] = 0; removed++; }
                        }
            }

            // 2) crumbling: exposed blocks go, more often higher up; glass and doors mostly gone
            var del = new List<int>();
            for (int y = 0; y < g.SizeY; y++)
            {
                double hf = Math.Clamp((double)(y - y0) / h, 0, 1);
                for (int z = 0; z < g.SizeZ; z++)
                    for (int x = 0; x < g.SizeX; x++)
                    {
                        int i = g.Index(x, y, z);
                        if (g.Cells[i] == 0) continue;
                        string c = g.Codes[g.Cells[i]];
                        int air = 0;
                        if (g.Get(x + 1, y, z) == null) air++;
                        if (g.Get(x - 1, y, z) == null) air++;
                        if (g.Get(x, y + 1, z) == null) air++;
                        if (g.Get(x, y, z + 1) == null) air++;
                        if (g.Get(x, y, z - 1) == null) air++;
                        double p = air == 0 ? 0 : amount * (0.04 + 0.5 * hf * hf) * (0.5 + air * 0.25);
                        if (c.Contains("glass")) p = Math.Max(p, 0.7 * amount + 0.1);
                        if (c.Contains("door") || c.Contains("lantern") || c.Contains("torch") || c.Contains("carpet") || c.Contains("chest")) p = Math.Max(p, 0.8);
                        if (y - y0 <= 1) p *= 0.2; // keep the footprint
                        if (rnd.NextDouble() < p) del.Add(i);
                    }
            }
            foreach (var i in del) g.Cells[i] = 0;
            removed += del.Count;

            // 3) loose bits with nothing under them and almost nothing beside them fall away
            for (int pass = 0; pass < 3; pass++)
            {
                del.Clear();
                for (int y = y0 + 1; y < g.SizeY; y++)
                    for (int z = 0; z < g.SizeZ; z++)
                        for (int x = 0; x < g.SizeX; x++)
                        {
                            int i = g.Index(x, y, z);
                            if (g.Cells[i] == 0 || g.Get(x, y - 1, z) != null) continue;
                            int side = (g.Get(x + 1, y, z) != null ? 1 : 0) + (g.Get(x - 1, y, z) != null ? 1 : 0) + (g.Get(x, y, z + 1) != null ? 1 : 0) + (g.Get(x, y, z - 1) != null ? 1 : 0);
                            if (side <= 1) del.Add(i);
                        }
                foreach (var i in del) g.Cells[i] = 0;
                removed += del.Count;
            }

            // 4) rubble on floors that are now open to the sky
            string rubble = reg.Exists("gravel-andesite") ? "game:gravel-andesite" : null;
            string rubbleSlab = reg.Exists("cobblestoneslab-andesite-down-free") ? "game:cobblestoneslab-andesite-down-free" : null;
            string moss = reg.Exists("tallgrass-short-free") ? "game:tallgrass-short-free" : reg.Exists("tallgrass-medium-free") ? "game:tallgrass-medium-free" : null;
            for (int z = 0; z < g.SizeZ; z++)
                for (int x = 0; x < g.SizeX; x++)
                {
                    int top = -1;
                    for (int y = g.SizeY - 1; y >= 0; y--) if (g.Cells[g.Index(x, y, z)] != 0) { top = y; break; }
                    if (top < 0 || top + 1 >= g.SizeY || !reg.IsCube(g.Get(x, top, z))) continue;
                    double r = rnd.NextDouble();
                    string put = r < 0.08 * amount ? rubbleSlab : r < 0.12 * amount ? rubble : r < 0.30 * amount && top - y0 < 3 ? moss : null;
                    if (put != null) g.Set(x, top + 1, z, put);
                }
            return removed;
        }

        /// <summary>
        /// Blocks that only take the look of other blocks (Chisels &amp; Bits, FramedBlocks, copycats) become the most
        /// common solid block next to them, growing inward from the edges; any left over get their stand-in.
        /// </summary>
        public static int FillFromNeighbors(VsGrid g)
        {
            var marks = new Dictionary<int, int>(); // neighbour-marker id -> stand-in id
            for (int id = 1; id < g.Codes.Count; id++)
                if (g.Codes[id] != null && g.Codes[id].StartsWith(McMapper.NeighborPrefix))
                    marks[id] = g.IdOf(g.Codes[id][McMapper.NeighborPrefix.Length..]);
            if (marks.Count == 0) return 0;

            var todo = new List<int>();
            for (int i = 0; i < g.Cells.Length; i++) if (marks.ContainsKey(g.Cells[i])) todo.Add(i);
            int done = 0;
            var counts = new Dictionary<int, int>();
            int[] dx = { 1, -1, 0, 0, 0, 0 }, dy = { 0, 0, 1, -1, 0, 0 }, dz = { 0, 0, 0, 0, 1, -1 };
            for (int sweep = 0; sweep < 8 && todo.Count > 0; sweep++)
            {
                var set = new List<(int i, int v)>();
                var left = new List<int>();
                foreach (int i in todo)
                {
                    int x = i % g.SizeX, z = i / g.SizeX % g.SizeZ, y = i / (g.SizeX * g.SizeZ);
                    counts.Clear();
                    for (int k = 0; k < 6; k++)
                    {
                        int nx = x + dx[k], ny = y + dy[k], nz = z + dz[k];
                        if (!g.In(nx, ny, nz)) continue;
                        int v = g.Cells[g.Index(nx, ny, nz)];
                        if (v == 0 || marks.ContainsKey(v) || VsReader.IsChisel(g.Codes[v])) continue;
                        counts[v] = counts.TryGetValue(v, out int c) ? c + 1 : 1;
                    }
                    if (counts.Count == 0) { left.Add(i); continue; }
                    set.Add((i, counts.OrderByDescending(kv => kv.Value).First().Key));
                }
                foreach (var (i, v) in set) g.Cells[i] = v;
                done += set.Count;
                if (set.Count == 0) break;
                todo = left;
            }
            foreach (int i in todo) { g.Cells[i] = marks[g.Cells[i]]; done++; }
            return done;
        }

        /// <summary>
        /// Checks every block against the game's block list. Anything the game does not have is swapped for the
        /// closest block it does have (or left out if nothing fits), and listed. Nothing is skipped silently.
        /// </summary>
        public static List<(string from, string to, long count)> Validate(VsGrid g, VsRegistry reg, McMapper mapper)
        {
            var swaps = new List<(string, string, long)>();
            var counts = new long[g.Codes.Count];
            foreach (var c in g.Cells) counts[c]++;
            var remap = new int[g.Codes.Count];
            bool any = false;
            int n0 = g.Codes.Count;
            for (int id = 1; id < n0; id++)
            {
                remap[id] = id;
                var c = g.Codes[id];
                if (counts[id] == 0 || reg.Exists(c)) continue;
                string to = mapper.ClosestExisting(c);
                remap[id] = to == null ? 0 : g.IdOf(to);
                swaps.Add((c, to, counts[id]));
                any = true;
            }
            if (any)
                for (int i = 0; i < g.Cells.Length; i++) { int v = g.Cells[i]; if (v != 0 && v < n0) g.Cells[i] = remap[v]; }
            return swaps;
        }
    }
}
