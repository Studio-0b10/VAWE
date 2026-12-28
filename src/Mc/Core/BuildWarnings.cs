using System;
using System.Collections.Generic;
using System.Linq;

namespace Buildport.Core
{
    /// <summary>
    /// What to know about a build before pasting it into a world people live in: lava that will burn it down, metal worth a fortune,
    /// blocks that keep the server busy. Only counted and told, nothing is changed.
    /// </summary>
    public static class BuildWarnings
    {
        static readonly string[] Precious = { "gold", "silver", "electrum", "platinum" };
        static readonly string[] Useful = { "copper", "iron", "meteoriciron", "steel", "stainlesssteel", "tinbronze", "bismuthbronze", "blackbronze", "brass", "tin", "nickel", "cupronickel", "lead", "zinc", "bismuth", "chromium", "titanium", "uranium", "molybdochalkos" };
        /// <summary>All the gold people ever mined would fill about this many blocks of one cubic meter.</summary>
        const long GoldOnEarth = 11_000;

        public static List<string> Find(VsGrid g, VsRegistry reg, IEnumerable<(string state, long count, MapResult result)> mapping)
        {
            var notes = new List<string>();
            var counts = new long[g.Codes.Count];
            foreach (int c in g.Cells) counts[c]++;
            var kinds = Enumerable.Range(1, Math.Max(0, g.Codes.Count - 1)).Where(i => counts[i] > 0).ToList();
            string Bare(int id) => g.Codes[id][(g.Codes[id].IndexOf(':') + 1)..];
            long Sum(Func<string, bool> which) => kinds.Where(i => which(Bare(i))).Sum(i => counts[i]);

            Lava(g, reg, kinds, Bare, notes);

            long fires = mapping.Where(m => m.state.StartsWith("minecraft:fire") || m.state.StartsWith("minecraft:soul_fire")).Sum(m => m.count);
            long camp = mapping.Where(m => m.state.StartsWith("minecraft:campfire") || m.state.StartsWith("minecraft:soul_campfire")).Sum(m => m.count);
            if (fires + camp > 0) notes.Add("Fire: " + (fires > 0 ? $"{Count(fires, "burning block was", "burning blocks were")} left out" : "") + (fires > 0 && camp > 0 ? " and " : "") + (camp > 0 ? $"{Count(camp, "campfire is", "campfires are")} unlit" : "") + ", so nothing catches fire. Light them by hand where you want them.");
            long torches = Sum(c => c.StartsWith("torch-") && c.Contains("-lit-"));
            if (torches > 0) notes.Add($"Torches: {Count(torches, "standing torch burns", "standing torches burn")} out after two days, like every torch in the game. Torches on walls became torch holders and stay lit.");

            Metal(g, reg, kinds, counts, Bare, notes);

            long farm = Sum(c => c.StartsWith("farmland-")), crops = Sum(c => c.StartsWith("crop-") || c.StartsWith("smallberrybush-") || c.StartsWith("bigberrybush-") || c.StartsWith("fruitingbush"));
            long stores = Sum(c => c.StartsWith("chest-") || c.StartsWith("storagevessel-") || c == "barrel" || c.StartsWith("crate") || c.StartsWith("trunk-"));
            long working = Sum(c => c.StartsWith("clayoven-") || c.StartsWith("firepit-") || c.StartsWith("quern-") || c.StartsWith("forge") || c.StartsWith("stove-"));
            var busy = new List<string>();
            if (farm > 0) busy.Add(Count(farm, "farmland block", "farmland blocks"));
            if (crops > 0) busy.Add(Count(crops, "crop or berry bush", "crops and berry bushes"));
            if (stores > 0) busy.Add(Count(stores, "chest, vessel or barrel", "chests, vessels and barrels") + " (empty)");
            if (working > 0) busy.Add(Count(working, "oven, firepit or quern", "ovens, firepits and querns"));
            if (farm + crops + stores + working >= 200) notes.Add("Working blocks: " + string.Join(", ", busy) + ". The server looks after each of these all the time, so a lot of them can slow it down.");
            return notes;
        }

        static string Count(long n, string one, string many) => $"{n:N0} {(n == 1 ? one : many)}";

        /// <summary>
        /// Lava in Vintage Story lights the air up to 3 blocks to each side and 3 up when something that burns is next to it: 4 blocks in all.
        /// </summary>
        static void Lava(VsGrid g, VsRegistry reg, List<int> kinds, Func<int, string> bare, List<string> notes)
        {
            var lava = new bool[g.Codes.Count]; var burns = new bool[g.Codes.Count];
            foreach (int i in kinds) { lava[i] = bare(i).StartsWith("lava-"); burns[i] = !lava[i] && Burns(reg, g.Codes[i], bare(i)); }
            if (!lava.Any(l => l)) return;
            long all = 0, risky = 0; (int x, int y, int z) first = default;
            for (int i = 0; i < g.Cells.Length; i++)
            {
                if (!lava[g.Cells[i]]) continue;
                all++;
                int x = i % g.SizeX, z = i / g.SizeX % g.SizeZ, y = i / (g.SizeX * g.SizeZ);
                if (!Reaches(g, burns, x, y, z)) continue;
                if (risky++ == 0) first = (x, y, z);
            }
            notes.Add(risky > 0
                ? $"FIRE RISK: {Count(risky, "lava block lies", "lava blocks lie")} close enough to wood, leaves or cloth to set the build on fire (the first at {first.x} {first.y} {first.z} from the build's corner). Take the lava out, or keep things that burn at least 5 blocks away."
                : $"Lava: {Count(all, "block", "blocks")}. Nothing in this build that burns is within its reach; check what stands around it where you paste.");
        }

        static bool Reaches(VsGrid g, bool[] burns, int x, int y, int z)
        {
            for (int dy = 0; dy <= 3; dy++)
                for (int dz = -3; dz <= 3; dz++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int ax = x + dx, ay = y + dy, az = z + dz;
                        if (!g.In(ax, ay, az) || g.Cells[g.Index(ax, ay, az)] != 0) continue;   // it lights the air next to the thing
                        if (Hot(ax + 1, ay, az) || Hot(ax - 1, ay, az) || Hot(ax, ay + 1, az) || Hot(ax, ay - 1, az) || Hot(ax, ay, az + 1) || Hot(ax, ay, az - 1)) return true;
                    }
            return false;
            bool Hot(int a, int b, int c) => g.In(a, b, c) && burns[g.Cells[g.Index(a, b, c)]];
        }

        static readonly string[] BurningMaterials = { "wood", "leaves", "cloth" };
        static bool Burns(VsRegistry reg, string code, string bare) =>
            (reg.Get(code)?.Material is string m && BurningMaterials.Contains(m.ToLowerInvariant())) || bare.StartsWith("hay-") || bare.StartsWith("slantedroofing-thatch") || bare.StartsWith("bamboo") || bare.StartsWith("stackedbamboo");

        static void Metal(VsGrid g, VsRegistry reg, List<int> kinds, long[] counts, Func<int, string> bare, List<string> notes)
        {
            string MetalOf(int id)
            {
                var parts = bare(id).Split('-');
                return parts[0] == "metalblock" && parts[1] == "new" ? parts[^1] : null;
            }
            var metals = kinds.Select(i => (id: i, metal: MetalOf(i))).Where(k => k.metal != null).ToList();
            if (metals.Count == 0) return;
            var tracked = new bool[g.Codes.Count];
            foreach (var k in metals) tracked[k.id] = true;
            var solid = new bool[g.Codes.Count];
            foreach (int i in kinds) solid[i] = reg.IsCube(g.Codes[i]);
            var hidden = new long[g.Codes.Count];
            for (int i = 0; i < g.Cells.Length; i++)
            {
                int c = g.Cells[i];
                if (!tracked[c]) continue;
                int x = i % g.SizeX, z = i / g.SizeX % g.SizeZ, y = i / (g.SizeX * g.SizeZ);
                if (Solid(x + 1, y, z) && Solid(x - 1, y, z) && Solid(x, y + 1, z) && Solid(x, y - 1, z) && Solid(x, y, z + 1) && Solid(x, y, z - 1)) hidden[c]++;
            }
            bool Solid(int x, int y, int z) => g.In(x, y, z) && solid[g.Cells[g.Index(x, y, z)]];

            var byMetal = metals.GroupBy(k => k.metal).Select(m => (metal: m.Key, n: m.Sum(k => counts[k.id]), hid: m.Sum(k => hidden[k.id]))).OrderBy(m => Array.IndexOf(Precious, m.metal) is int p && p >= 0 ? p : 99).ThenByDescending(m => m.n).ToList();
            long gold = byMetal.Where(m => m.metal == "gold").Sum(m => m.n);
            if (gold > GoldOnEarth) notes.Add("You're about to beam in more gold than humanity ever mined.");
            if (byMetal.Any(m => Precious.Contains(m.metal) || Useful.Contains(m.metal)))
                notes.Add("Metal: " + string.Join(", ", byMetal.Select(m => $"{Count(m.n, "block", "blocks")} of {m.metal}" + (m.hid > 0 ? $" ({m.hid:N0} hidden inside)" : ""))) + ". Players can take it: on a survival server this can skew the economy. Swap it in your mapping list if you don't want that.");
        }
    }
}
