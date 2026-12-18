using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Vawe.Mc
{
    /// <summary>Turns a Minecraft build file into a Vintage Story schematic, and writes a list of what each block became.</summary>
    public static class McImport
    {
        public const string ConfigFile = "vawe-minecraft.json";

        public static McMapConfig LoadConfig(ICoreServerAPI sapi)
        {
            McMapConfig c = null;
            try { c = sapi.LoadModConfig<McMapConfig>(ConfigFile); } catch (Exception e) { sapi.Logger.Warning("[vawe] " + ConfigFile + " unreadable, using the built-in list: " + e.Message); }
            if (c == null) { c = new McMapConfig(); try { sapi.StoreModConfig(c, ConfigFile); } catch { } }
            return c;
        }

        public static BlockSchematic Convert(ICoreServerAPI sapi, string path, out string summary, int maxSize = 1024)
        {
            var build = McReader.Read(path);
            if (build.Width > maxSize || build.Height > maxSize || build.Length > maxSize)
                throw new InvalidDataException($"The build is {build.Width}x{build.Height}x{build.Length}; this server imports at most {maxSize} in each direction (MaxImportSize in ModConfig/vawe.json). Split it in Minecraft first: copy it in parts with WorldEdit //copy and //schem save, or Litematica areas.");

            AddConnections(build);

            var world = sapi.World;
            var codes = world.Blocks.Where(b => b?.Code != null).Select(b => b.Code.ToString()).ToList();
            var mapper = new McMapper(
                c => world.GetBlock(new AssetLocation(c)) != null,
                c => { var b = world.GetBlock(new AssetLocation(c)); return b != null && b.SideSolid.All && !b.ForFluidsLayer; },
                codes, LoadConfig(sapi));

            // Map every palette entry once
            var results = build.Palette.Select(s => mapper.Map(s)).ToArray();
            var counts = new long[build.Palette.Count];
            foreach (int v in build.Blocks) counts[v]++;

            var schem = new BlockSchematic
            {
                SizeX = build.Width, SizeY = build.Height, SizeZ = build.Length,
                BlockCodes = new Dictionary<int, AssetLocation>(),
                ItemCodes = new Dictionary<int, AssetLocation>(),
                Indices = new List<uint>(), BlockIds = new List<int>(),
                DecorIndices = new List<uint>(), DecorIds = new List<long>(),
                BlockEntities = new Dictionary<uint, string>(), Entities = new List<string>(),
            };
            var idOf = new int[results.Length];
            var codeIds = new Dictionary<string, int>();
            for (int i = 0; i < results.Length; i++)
            {
                idOf[i] = -1;
                string code = results[i].Code;
                if (code == null) continue;
                if (!codeIds.TryGetValue(code, out int id))
                {
                    var b = world.GetBlock(new AssetLocation(code));
                    if (b == null) continue;
                    id = b.BlockId;
                    codeIds[code] = id;
                    schem.BlockCodes[id] = b.Code;
                }
                idOf[i] = id;
            }

            int w = build.Width, l = build.Length;
            for (int y = 0; y < build.Height; y++)
                for (int z = 0; z < l; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int id = idOf[build.Blocks[x + z * w + y * w * l]];
                        if (id < 0) continue;
                        schem.Indices.Add((uint)(x | z << 10 | y << 20));
                        schem.BlockIds.Add(id);
                    }
            build.Blocks = null;

            // The list of guesses, most used first
            string name = Path.GetFileNameWithoutExtension(path);
            string dir = sapi.GetOrCreateDataPath("VaweImport");
            string logPath = Path.Combine(dir, name + "-mapping.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"VAWE Minecraft import of {Path.GetFileName(path)} ({build.Format}), {build.Width}x{build.Height}x{build.Length}, {DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine("How each block was chosen: list = your list (ModConfig/" + ConfigFile + "), rule = shape + material rules, guess = closest name in the game, color = closest color, fallback = safe stand-in, dropped = left empty.");
            sb.AppendLine("To change one, add it to \"Blocks\" in ModConfig/" + ConfigFile + ", e.g. \"minecraft:red_wool\": \"plaster-red-plain\", then paste again.");
            sb.AppendLine();
            var order = Enumerable.Range(0, results.Length).Where(i => counts[i] > 0 && !IsAir(build.Palette[i])).OrderByDescending(i => counts[i]).ToList();
            foreach (var src in new[] { "guess", "color", "fallback", "dropped", "rule", "list" })
            {
                var part = order.Where(i => results[i].Source == src).ToList();
                if (part.Count == 0) continue;
                sb.AppendLine($"== {src} ({part.Count})");
                foreach (int i in part)
                    sb.AppendLine($"{counts[i],10:N0}  {build.Palette[i]}  ->  {(results[i].Code ?? "(empty)").Replace("game:", "")}" + (results[i].Note != null ? "   # " + results[i].Note : ""));
                sb.AppendLine();
            }
            try { File.WriteAllText(logPath, sb.ToString()); } catch (Exception e) { sapi.Logger.Warning("[vawe] could not write " + logPath + ": " + e.Message); }

            int guessed = order.Count(i => results[i].Source is "guess" or "color" or "fallback");
            int dropped = order.Count(i => results[i].Source == "dropped");
            summary = $"Minecraft build ({build.Format}): {order.Count} block types, {guessed} matched by best guess, {dropped} left empty (redstone, signs, plants and such). The list of what became what is in VaweImport/{Path.GetFileName(logPath)}.";
            return schem;
        }

        static bool IsAir(string s) => s.StartsWith("minecraft:air") || s.StartsWith("minecraft:cave_air") || s.StartsWith("minecraft:void_air");

        /// <summary>Old files do not store which way fences, walls, panes and bars connect: work it out from the neighbours.</summary>
        static void AddConnections(McBuild b)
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

        static string Bare(string s) { int k = s.IndexOf('['); return k >= 0 ? s[..k] : s; }
    }
}
