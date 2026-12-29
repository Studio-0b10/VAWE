using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Buildport.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace Vawe.Mc
{
    /// <summary>What reading a Minecraft build said, besides the build itself.</summary>
    public class McFacts
    {
        public int SizeX, SizeY, SizeZ;
        public long Blocks;
        public string Summary;                              // one line for chat
        public List<string> Warnings = new List<string>();  // lava beside wood, gold and so on
    }

    /// <summary>
    /// Turns a Minecraft build file into a Vintage Story schematic, checked against every block this server knows, and writes
    /// a report of what each block became. The converter itself (src/Mc/Core) is the one from our app MC2VS.
    /// </summary>
    public static class McImport
    {
        public const string ConfigFile = "vawe-minecraft.json";
        const string OldConfigFile = "vawe-minecraft-before-1.23.json", BuiltInFile = "built-in-list.json";

        public static string[] Extensions => McReader.Extensions;
        public static bool IsMinecraftFile(string path) => McReader.IsMinecraftFile(path);

        // ------------------------------------------------------------------ the owner's list

        /// <summary>
        /// The built-in list with the owner's own lines over it. The file holds only the owner's lines, so a newer VAWE brings a
        /// newer list. Files from before 1.23 hold the whole old list: the lines that are still as they came are taken out once.
        /// </summary>
        public static McMapConfig LoadConfig(ICoreServerAPI sapi)
        {
            var all = new McMapConfig();
            try
            {
                string dir = sapi.GetOrCreateDataPath("ModConfig"), path = Path.Combine(dir, ConfigFile);
                var own = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
                if (own == null || own["OwnLinesOnly"]?.Value<bool>() != true)
                {
                    if (own != null) { File.Copy(path, Path.Combine(dir, OldConfigFile), true); TakeOutOldLines(own); }
                    own = new JObject
                    {
                        ["_readme"] = "Your own lines for Minecraft builds, over VAWE's built-in list (see VaweImport/" + BuiltInFile + "). \"Blocks\" wins over everything: Minecraft block (minecraft:red_wool, with a * as in minecraft:*_carpet, or a full state such as minecraft:oak_log[axis=x]) = Vintage Story block code, or air to leave it out. \"Woods\" and \"Rocks\" say which wood or rock a Minecraft material becomes. Paste again to see a change.",
                        ["OwnLinesOnly"] = true,
                        ["Woods"] = own?["Woods"] ?? new JObject(), ["Rocks"] = own?["Rocks"] ?? new JObject(), ["Blocks"] = own?["Blocks"] ?? new JObject(),
                    };
                    File.WriteAllText(path, own.ToString());
                }
                WriteBuiltIn(sapi, all);
                Over(all.Woods, own["Woods"]); Over(all.Rocks, own["Rocks"]);
                // The owner's lines come first, so that one of theirs with a * wins over ours
                var blocks = new Dictionary<string, string>();
                Over(blocks, own["Blocks"]);
                var wide = blocks.Keys.Where(k => k.Contains('*')).ToList();
                bool Covered(string key) => wide.Any(w => Vintagestory.API.Util.WildcardUtil.Match(w, key));
                foreach (var kv in all.Blocks) if (!Covered(kv.Key)) blocks.TryAdd(kv.Key, kv.Value);
                all.Blocks = blocks;
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] " + ConfigFile + " could not be read, using the built-in list: " + e.Message); }
            return all;
        }

        static void Over(Dictionary<string, string> to, JToken from)
        {
            if (from is JObject o) foreach (var p in o.Properties()) if (p.Value.Type == JTokenType.String) to[p.Name] = (string)p.Value;
        }

        static void TakeOutOldLines(JObject own)
        {
            var old = JObject.Parse(Resource("mc-old-list.json"));
            foreach (string part in new[] { "Woods", "Rocks", "Blocks" })
                if (own[part] is JObject lines)
                    foreach (var p in lines.Properties().ToList())
                        if (old[part]?[p.Name] is JArray was && was.Any(v => (string)v == (string)p.Value)) p.Remove();
        }

        static void WriteBuiltIn(ICoreServerAPI sapi, McMapConfig all)
        {
            string text = new JObject
            {
                ["_readme"] = "VAWE's built-in list, to look things up. Changes here do nothing: put your own lines in ModConfig/" + ConfigFile + ".",
                ["Woods"] = JObject.FromObject(all.Woods), ["Rocks"] = JObject.FromObject(all.Rocks), ["Blocks"] = JObject.FromObject(all.Blocks),
            }.ToString();
            string path = Path.Combine(sapi.GetOrCreateDataPath("VaweImport"), BuiltInFile);
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
        }

        static string Resource(string name)
        {
            using var r = new StreamReader(typeof(McImport).Assembly.GetManifestResourceStream(name));
            return r.ReadToEnd();
        }

        // ------------------------------------------------------------------ the blocks of this server

        static VsRegistry live;
        static ICoreServerAPI liveOf;
        static readonly object liveLock = new object();

        /// <summary>Every block this server knows, mods included, in the converter's own form.</summary>
        public static VsRegistry LiveBlocks(ICoreServerAPI sapi)
        {
            lock (liveLock)
            {
                if (live != null && liveOf == sapi) return live;
                var r = new VsRegistry { Name = "this server's own blocks", GameVersion = Vintagestory.API.Config.GameVersion.ShortGameVersion };
                foreach (var b in sapi.World.Blocks)
                {
                    if (b?.Code == null || b.Id == 0 || b.IsMissing) continue;
                    bool fluid = b.ForFluidsLayer || b.IsLiquid();
                    r.Add(new VsBlockInfo
                    {
                        Code = b.Code.ToString(), Fluid = fluid, Cube = !fluid && b.SideSolid.All && b.SideOpaque.All, HasEntity = b.EntityClass != null,
                        Hidden = b.CreativeInventoryTabs == null || b.CreativeInventoryTabs.Length == 0, SeeThrough = !b.SideOpaque.All,
                        Material = b.BlockMaterial.ToString().ToLowerInvariant(), DrawType = b.DrawType.ToString().ToLowerInvariant(),
                    });
                }
                liveOf = sapi;
                return live = r;
            }
        }

        /// <summary>This world closes: the list belongs to it, and would keep it in memory.</summary>
        public static void Forget(ICoreServerAPI sapi) { lock (liveLock) if (liveOf == sapi) { live = null; liveOf = null; } }

        // ------------------------------------------------------------------ converting

        /// <summary>For files that are already on the server.</summary>
        public static ReadLimits FileLimits(int maxSize) => new ReadLimits { Side = Math.Min(1024, maxSize), Hint = " (MaxImportSize in ModConfig/vawe.json)" };

        public static BlockSchematic Convert(ICoreServerAPI sapi, string path, out string summary, int maxSize = 1024)
        {
            var schem = Convert(sapi, path, FileLimits(maxSize), out var facts);
            summary = facts.Summary + (facts.Warnings.Count > 0 ? "\n" + string.Join("\n", facts.Warnings) : "");
            return schem;
        }

        public static BlockSchematic Convert(ICoreServerAPI sapi, string path, ReadLimits limits, out McFacts facts)
        {
            var res = Run(sapi, path, limits, out var opt, out facts);
            var g = res.Grid;
            var schem = new BlockSchematic
            {
                SizeX = g.SizeX, SizeY = g.SizeY, SizeZ = g.SizeZ,
                BlockCodes = new Dictionary<int, AssetLocation>(),
                ItemCodes = new Dictionary<int, AssetLocation>(),
                Indices = new List<uint>(), BlockIds = new List<int>(),
                DecorIndices = new List<uint>(), DecorIds = new List<long>(),
                BlockEntities = new Dictionary<uint, string>(), Entities = new List<string>(),
            };
            int IdOf(string code)
            {
                var b = sapi.World.GetBlock(new AssetLocation(VsRegistry.Full(code)));
                if (b == null) return 0;
                schem.BlockCodes[b.BlockId] = b.Code;
                return b.BlockId;
            }
            var used = new bool[g.Codes.Count];
            foreach (int c in g.Cells) used[c] = true;
            var ids = new int[g.Codes.Count];
            for (int i = 1; i < ids.Length; i++) if (used[i]) ids[i] = IdOf(g.Codes[i]);

            int w = g.SizeX, l = g.SizeZ;
            uint Key(int i) => (uint)(i % w | i / w % l << 10 | i / (w * l) << 20);
            for (int i = 0; i < g.Cells.Length; i++)
            {
                int id = ids[g.Cells[i]];
                if (id == 0) continue;
                schem.Indices.Add(Key(i));
                schem.BlockIds.Add(id);
            }
            foreach (var kv in g.Chisels)
                if (g.Codes[g.Cells[kv.Key]] is string c && VsReader.IsChisel(c)) schem.BlockEntities[Key(kv.Key)] = VsTree.Encode(kv.Value.ToVsTree(IdOf));
            foreach (var kv in g.Data)
                if (VsBlockData.Fits(g.Codes[g.Cells[kv.Key]], kv.Value)) schem.BlockEntities[Key(kv.Key)] = VsTree.Encode(kv.Value);
            return schem;
        }

        /// <summary>Reads, converts and reports, without keeping the result: for a file that was just sent.</summary>
        public static McFacts Check(ICoreServerAPI sapi, string path, ReadLimits limits) { Run(sapi, path, limits, out _, out var facts); return facts; }

        /// <summary>Size and number of blocks of a Minecraft file.</summary>
        public static (int x, int y, int z, long blocks) Measure(string path, int maxSize)
        {
            var b = Read(path, FileLimits(maxSize));
            var air = b.Palette.Select(McImportHelpers.IsAir).ToArray();
            return (b.Width, b.Height, b.Length, b.Blocks.LongCount(v => v < air.Length && !air[v]));
        }

        static McBuild Read(string path, ReadLimits limits)
        {
            try { return McReader.Read(path, limits); }
            catch (EndOfStreamException) { throw new InvalidDataException("This file is damaged or was cut off."); }
            catch (Exception e) when (e is NullReferenceException or InvalidCastException or IndexOutOfRangeException or ArgumentException or OverflowException or KeyNotFoundException)
            { throw new InvalidDataException("This file is damaged, or it is not a Minecraft build."); }
        }

        /// <summary>Reads and converts, and writes the report. Throws a plain sentence when the file is no good.</summary>
        static ConvertResult Run(ICoreServerAPI sapi, string path, ReadLimits limits, out ConvertOptions opt, out McFacts facts)
        {
            var build = Read(path, limits);
            var reg = LiveBlocks(sapi);
            opt = new ConvertOptions { Style = BuildStyle.Plain, TrimAir = false, Mapping = LoadConfig(sapi), Program = "VAWE", MappingName = "ModConfig/" + ConfigFile };
            var res = Converter.Convert(build, reg, opt);
            build.Blocks = null;
            if (res.Blocks == 0) throw new InvalidDataException("There is nothing in this file to build: every block in it is air or was left out.");

            string name = Path.GetFileNameWithoutExtension(path), report = name + "-report.txt";
            try { File.WriteAllText(Path.Combine(sapi.GetOrCreateDataPath("VaweImport"), report), Converter.Report(res, opt, reg, name, new List<WrittenPiece>())); }
            catch (Exception e) { sapi.Logger.Warning("[vawe] could not write " + report + ": " + e.Message); }

            facts = new McFacts { SizeX = res.Grid.SizeX, SizeY = res.Grid.SizeY, SizeZ = res.Grid.SizeZ, Blocks = res.Blocks, Warnings = res.Notes };
            facts.Summary = $"Minecraft build ({res.Format}): {res.Mapping.Count} block types" + (res.Guessed > 0 ? $", {res.Guessed} matched by best guess" : "") + (res.Dropped > 0 ? $", {res.Dropped} left out" : "") + $". What became what: VaweImport/{report}";
            return res;
        }
    }
}
