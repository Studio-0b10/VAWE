using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Buildport.Core
{
    public enum BuildStyle { Plain, VsIfied, Ruined }

    public class ConvertOptions
    {
        public BuildStyle Style = BuildStyle.VsIfied;
        public int Seed = 1;
        public double RuinAmount = 0.6;          // 0..1
        public double WeatherAmount = 0.5;       // 0..1, VS-ified and ruined
        public bool Roofs = true;                // VS-ified: turn stair/slab rows into sloped roofs
        public int DropBottomLayers = 0;         // cut away ground layers
        public bool TrimAir = true;
        public int MaxPieceSize = 256;           // split when wider/longer than this (0 = never)
        public (int x0, int y0, int z0, int x1, int y1, int z1)? WorldBox; // for world folders; null = find automatically
        public McMapConfig Mapping;              // null = built-in list
        public ModCatalog Mods;                  // null = built-in list of Minecraft mod blocks
        public string Profile;                   // null = plain Vintage Story; "djk" = prefer our pack's mods where present
        public string Title;                     // for credits and file names
        public string Creator, Source, License;  // credits
        public string Program = "MC2VS", MappingName = "your mapping file"; // for the report
    }

    public class ConvertResult
    {
        public VsGrid Grid;
        public string Format;
        public int McWidth, McHeight, McLength;
        public List<(string state, long count, MapResult result)> Mapping = new List<(string, long, MapResult)>();
        public List<(string from, string to, long count)> Swaps = new List<(string, string, long)>();
        public Dictionary<string, int> PassCounts = new Dictionary<string, int>();
        public long Blocks;
        public List<string> Notes = new List<string>();

        public int Guessed => Mapping.Count(m => m.result.Source is "guess" or "color" or "fallback");
        public int Dropped => Mapping.Count(m => m.result.Source == "dropped");
        /// <summary>Block kinds from Minecraft mods (not minecraft:).</summary>
        public int ModKinds => Mapping.Count(m => !IsVanilla(m.state));
        /// <summary>Mod block kinds read by their name (shape + material, or a known block).</summary>
        public int ModRead => Mapping.Count(m => !IsVanilla(m.state) && m.result.Source is "mod" or "list" or "rule");
        static bool IsVanilla(string s) => s.StartsWith("minecraft:") || !s.Contains(':');
    }

    public class WrittenPiece { public string File; public int Dx, Dy, Dz; public int SizeX, SizeY, SizeZ; public long Blocks; }

    /// <summary>The whole job: read a Minecraft build, turn it into Vintage Story blocks, apply the smart rules and a style.</summary>
    public static partial class Converter
    {
        public static ConvertResult Convert(McBuild build, VsRegistry reg, ConvertOptions opt, Action<string> progress = null)
        {
            var res = new ConvertResult { Format = build.Format, McWidth = build.Width, McHeight = build.Height, McLength = build.Length };

            progress?.Invoke("Tidying two-block things (doors, tall plants)...");
            res.PassCounts["top halves removed"] = Passes.CleanTwoBlockThings(build);
            res.PassCounts["carpet patches made into one rug"] = Passes.CarpetsAsRugs(build);
            McImportHelpers.AddConnections(build);

            progress?.Invoke("Choosing a Vintage Story block for each Minecraft block...");
            var mapper = new McMapper(reg.Exists, reg.IsCube, reg.Codes, opt.Mapping ?? new McMapConfig(), opt.Mods, opt.Profile);
            var results = build.Palette.Select(s => mapper.Map(s)).ToArray();
            var counts = new long[build.Palette.Count];
            foreach (int v in build.Blocks) counts[v]++;
            for (int i = 0; i < results.Length; i++)
                if (counts[i] > 0 && !McImportHelpers.IsAir(build.Palette[i])) res.Mapping.Add((build.Palette[i], counts[i], results[i]));
            res.Mapping.Sort((a, b) => b.count.CompareTo(a.count));

            int skip = Math.Clamp(opt.DropBottomLayers, 0, Math.Max(0, build.Height - 1));
            var g = new VsGrid(build.Width, build.Height - skip, build.Length);
            var idOf = results.Select(r => g.IdOf(r.Code)).ToArray();
            int w = build.Width, l = build.Length;
            for (int y = skip; y < build.Height; y++)
                for (int z = 0; z < l; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int v = build.Blocks[x + z * w + y * w * l];
                        if (v < idOf.Length && idOf[v] != 0) g.Cells[g.Index(x, y - skip, z)] = idOf[v];
                    }

            // Doors, chests, signs and the like keep their direction and text in data beside the block
            var dataOf = new Dictionary<string, object>[results.Length];
            for (int i = 0; i < results.Length; i++) if (counts[i] > 0) dataOf[i] = VsBlockData.For(build.Palette[i], results[i].Code);
            if (dataOf.Any(d => d != null))
                for (int i = skip * w * l; i < build.Blocks.Length; i++)
                {
                    int v = build.Blocks[i];
                    if (v >= dataOf.Length || dataOf[v] == null) continue;
                    var data = dataOf[v];
                    if (data.ContainsKey("text") && build.BlockEntities.TryGetValue(i, out var be)) data = VsBlockData.WithSignText(data, be);
                    g.Data[i - skip * w * l] = data;
                }

            if (build.BlockEntities.Count > 0)
            {
                progress?.Invoke("Carving Chisels & Bits blocks...");
                res.PassCounts["Chisels & Bits blocks carved"] = CarveChiselsAndBits(build, g, skip, mapper, reg, res);
            }
            res.PassCounts["copied from neighbours (chiseled/framed)"] = Passes.FillFromNeighbors(g);

            progress?.Invoke("Fixing windows, fences and walls...");
            res.PassCounts["windows turned"] = Passes.FixPanes(g, reg);
            res.PassCounts["fences and walls joined"] = Passes.FixConnections(g, reg);

            if (opt.Style != BuildStyle.Plain)
            {
                progress?.Invoke("Making proper sloped roofs...");
                if (opt.Roofs) res.PassCounts["roof blocks"] = Passes.MakeRoofs(g, reg);
                if (opt.WeatherAmount > 0) res.PassCounts["weathered stones"] = Passes.Weather(g, reg, opt.Seed, opt.WeatherAmount);
            }
            if (opt.Style == BuildStyle.Ruined)
            {
                progress?.Invoke("Letting time do its work (ruins)...");
                res.PassCounts["blocks crumbled away"] = Passes.Ruin(g, reg, opt.Seed, opt.RuinAmount);
                res.PassCounts["fences and walls joined"] += Passes.FixConnections(g, reg);
            }

            progress?.Invoke("Checking every block against the game...");
            res.PassCounts["bookshelves turned"] = Passes.FixBookshelves(g, reg);
            res.Swaps = Passes.Validate(g, reg, mapper);
            res.PassCounts["doors hung"] = Passes.FinishDoors(g, reg);

            if (opt.TrimAir)
            {
                var b = g.Bounds();
                if (b == null) throw new InvalidDataException("Nothing left after conversion: every block was air or left out.");
                var (x0, y0, z0, x1, y1, z1) = b.Value;
                if (x0 > 0 || y0 > 0 || z0 > 0 || x1 < g.SizeX - 1 || y1 < g.SizeY - 1 || z1 < g.SizeZ - 1)
                    g = g.Crop(x0, y0, z0, x1 - x0 + 1, y1 - y0 + 1, z1 - z0 + 1);
            }
            res.Grid = g;
            res.Blocks = g.CountBlocks();
            if (g.SizeY > 256) res.Notes.Add($"The build is {g.SizeY} blocks tall: use a world with a taller World Height, or it gets cut off.");
            progress?.Invoke("Looking for lava, treasure and busy blocks...");
            res.Notes.AddRange(BuildWarnings.Find(g, reg, res.Mapping));
            return res;
        }

        /// <summary>Chisels & Bits blocks become Vintage Story chiseled blocks, bit for bit, with each material mapped like a normal block.</summary>
        static int CarveChiselsAndBits(McBuild build, VsGrid g, int skip, McMapper mapper, VsRegistry reg, ConvertResult res)
        {
            int done = 0, w = build.Width, l = build.Length;
            var matCache = new Dictionary<string, string>();
            string Material(string mc)
            {
                if (matCache.TryGetValue(mc, out var v)) return v;
                var r = mapper.Map(mc);
                v = r.Code;
                if (v != null && (v.StartsWith(McMapper.NeighborPrefix) || !reg.IsCube(v))) v = null;   // a chisel material has to be a full block
                if (v == null && r.Code != null) v = "game:rock-andesite";
                return matCache[mc] = v;
            }
            foreach (var kv in build.BlockEntities)
            {
                Voxels bits;
                try { bits = ChiselsAndBits.Read(kv.Value, (id, meta) => McLegacy.ToModern(id, meta, build.LegacyNames)); }
                catch (Exception) { res.PassCounts["Chisels & Bits blocks not readable"] = res.PassCounts.GetValueOrDefault("Chisels & Bits blocks not readable") + 1; continue; }
                if (bits == null) continue;
                int i = kv.Key, x = i % w, z = i / w % l, y = i / (w * l) - skip;
                if (y < 0 || !g.In(x, y, z)) continue;
                for (int m = 0; m < bits.Materials.Count; m++) bits.Materials[m] = Material(bits.Materials[m]) ?? "air";
                for (int b = 0; b < Voxels.Count; b++) if (bits.Bits[b] != 0 && bits.Materials[bits.Bits[b] - 1] == "air") bits.Bits[b] = 0;
                bits.MergeSame();
                int cell = g.Index(x, y, z);
                if (bits.Filled == 0) { g.Cells[cell] = 0; done++; continue; }
                if (bits.Filled == Voxels.Count && bits.Materials.Count == 1) { g.Cells[cell] = g.IdOf(bits.Materials[0]); done++; continue; }
                g.Cells[cell] = g.IdOf(VsGrid.ChiselCode);
                g.Chisels[cell] = bits;
                done++;
            }
            return done;
        }

        public static string SafeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            var r = sb.ToString().Trim('_');
            while (r.Contains("__")) r = r.Replace("__", "_");
            return r.Length == 0 ? "build" : r;
        }

        public static string Report(ConvertResult res, ConvertOptions opt, VsRegistry reg, string name, List<WrittenPiece> pieces)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{opt.Program} conversion of {name} ({res.Format}), {DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine($"Minecraft size {res.McWidth}x{res.McHeight}x{res.McLength}  ->  Vintage Story {res.Grid.SizeX}x{res.Grid.SizeY}x{res.Grid.SizeZ}, {res.Blocks:N0} blocks, style {opt.Style}");
            sb.AppendLine($"Checked against: {reg.Name} ({reg.Count:N0} blocks" + (reg.ModDomains.Any() ? ", mods: " + string.Join(", ", reg.ModDomains) : "") + ")");
            if (res.Notes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("== Good to know before you paste it");
                foreach (var n in res.Notes) sb.AppendLine("- " + n);
            }
            sb.AppendLine();
            sb.AppendLine("Smart rules: " + string.Join(", ", res.PassCounts.Where(k => k.Value > 0).Select(k => $"{k.Key} {k.Value:N0}")));
            sb.AppendLine();
            if (res.Swaps.Count > 0)
            {
                sb.AppendLine($"== Not in your game, swapped for the closest block ({res.Swaps.Count})");
                foreach (var (from, to, count) in res.Swaps.OrderByDescending(s => s.count))
                    sb.AppendLine($"{count,10:N0}  {from}  ->  {(to ?? "(left empty)")}");
                sb.AppendLine();
            }
            sb.AppendLine("How each Minecraft block was chosen: list = the mapping list, rule = shape + material rules, guess = closest name in the game,");
            sb.AppendLine($"color = closest color, fallback = safe stand-in, dropped = left empty, mod = a Minecraft mod's block read by its name. To change one, add it to \"Blocks\" in {opt.MappingName}.");
            sb.AppendLine();
            foreach (var src in new[] { "guess", "color", "fallback", "dropped", "mod", "rule", "list" })
            {
                var part = res.Mapping.Where(m => m.result.Source == src).ToList();
                if (part.Count == 0) continue;
                sb.AppendLine($"== {src} ({part.Count})");
                foreach (var (state, count, r) in part)
                    sb.AppendLine($"{count,10:N0}  {state}  ->  {(r.Code ?? "(empty)").Replace("game:", "")}" + (r.Note != null ? "   # " + r.Note : ""));
                sb.AppendLine();
            }
            if (pieces.Count > 1)
            {
                sb.AppendLine($"== Pieces ({pieces.Count}), offsets from the build's corner");
                foreach (var p in pieces) sb.AppendLine($"{p.File}  at {p.Dx} {p.Dy} {p.Dz}  size {p.SizeX}x{p.SizeY}x{p.SizeZ}  {p.Blocks:N0} blocks");
            }
            return sb.ToString();
        }

    }
}
