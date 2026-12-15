using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Vawe.Mc
{
    /// <summary>User-editable settings for Minecraft import (ModConfig/vawe-minecraft.json).</summary>
    public class McMapConfig
    {
        public string _readme = "VAWE Minecraft import list. 'Blocks' wins over everything: key = Minecraft block (minecraft:red_wool, or with * like minecraft:*_carpet, or a full state like minecraft:oak_log[axis=x]); value = Vintage Story block code or 'air'. Values may use {facing} {half} {slab} {axis} {conn} {open} {wood} {rock}. 'Woods' and 'Rocks' say which VS wood/rock a Minecraft material becomes. Every import writes a log in VaweImport/ showing what each block became and why, so you can copy lines here to fix them.";

        public Dictionary<string, string> Woods = new Dictionary<string, string>
        {
            ["oak"] = "oak", ["spruce"] = "pine", ["birch"] = "birch", ["jungle"] = "kapok", ["acacia"] = "acacia",
            ["dark_oak"] = "walnut", ["mangrove"] = "redwood", ["cherry"] = "purpleheart", ["pale_oak"] = "birch",
            ["bamboo"] = "maple", ["crimson"] = "purpleheart", ["warped"] = "ebony",
        };

        public Dictionary<string, string> Rocks = new Dictionary<string, string>
        {
            ["stone"] = "andesite", ["cobblestone"] = "andesite", ["smooth_stone"] = "andesite", ["stone_brick"] = "andesite",
            ["granite"] = "granite", ["diorite"] = "chalk", ["andesite"] = "andesite", ["calcite"] = "chalk",
            ["deepslate"] = "slate", ["cobbled_deepslate"] = "slate", ["deepslate_brick"] = "slate", ["deepslate_tile"] = "slate",
            ["blackstone"] = "basalt", ["basalt"] = "basalt", ["tuff"] = "conglomerate", ["tuff_brick"] = "conglomerate",
            ["dripstone"] = "claystone", ["sandstone"] = "sandstone", ["red_sandstone"] = "sandstone", ["end_stone"] = "limestone",
            ["end_stone_brick"] = "limestone", ["quartz"] = "chalk", ["prismarine"] = "peridotite", ["dark_prismarine"] = "peridotite",
            ["prismarine_brick"] = "peridotite", ["purpur"] = "suevite", ["mud_brick"] = "claystone", ["nether_brick"] = "basalt",
            ["red_nether_brick"] = "basalt", ["obsidian"] = "obsidian", ["bedrock"] = "basalt", ["netherrack"] = "chert",
        };

        public Dictionary<string, string> Blocks = new Dictionary<string, string>
        {
            ["minecraft:air"] = "air", ["minecraft:cave_air"] = "air", ["minecraft:void_air"] = "air", ["minecraft:structure_void"] = "air",
            ["minecraft:barrier"] = "air", ["minecraft:light"] = "air",
            ["minecraft:water"] = "water-still-7", ["minecraft:bubble_column"] = "water-still-7", ["minecraft:lava"] = "lava-still-7",
            ["minecraft:grass_block"] = "soil-medium-normal", ["minecraft:dirt"] = "soil-medium-none", ["minecraft:coarse_dirt"] = "soil-verylow-none",
            ["minecraft:rooted_dirt"] = "soil-low-none", ["minecraft:podzol"] = "soil-medium-normal", ["minecraft:mycelium"] = "soil-medium-normal",
            ["minecraft:dirt_path"] = "packeddirt", ["minecraft:farmland"] = "farmland-dry-medium",
            ["minecraft:sand"] = "sand-sandstone", ["minecraft:red_sand"] = "sand-bauxite", ["minecraft:gravel"] = "gravel-andesite",
            ["minecraft:clay"] = "rawclay-blue-none", ["minecraft:snow_block"] = "snowblock", ["minecraft:ice"] = "lakeice", ["minecraft:packed_ice"] = "glacierice",
            ["minecraft:blue_ice"] = "glacierice", ["minecraft:snow"] = "snowlayer-1",
            ["minecraft:glass"] = "glass-plain", ["minecraft:tinted_glass"] = "glass-smoky",
            ["minecraft:iron_block"] = "metalblock-new-plain-iron", ["minecraft:gold_block"] = "metalblock-new-plain-gold",
            ["minecraft:copper_block"] = "metalblock-new-plain-copper", ["minecraft:iron_bars"] = "ironfence-base-{conn}",
            ["minecraft:bookshelf"] = "clutteredbookshelf", ["minecraft:chiseled_bookshelf"] = "clutteredbookshelf",
            ["minecraft:barrel"] = "barrel", ["minecraft:chest"] = "chest-{facing}", ["minecraft:trapped_chest"] = "chest-{facing}",
            ["minecraft:anvil"] = "anvil-iron", ["minecraft:chipped_anvil"] = "anvil-iron", ["minecraft:damaged_anvil"] = "anvil-iron",
            ["minecraft:torch"] = "torch-basic-lit-up", ["minecraft:wall_torch"] = "torch-basic-lit-up", ["minecraft:soul_torch"] = "torch-basic-lit-up",
            ["minecraft:redstone_torch"] = "torch-basic-extinct-up", ["minecraft:ladder"] = "ladder-wood-{facing}",
            ["minecraft:hay_block"] = "hay-normal-{axis}", ["minecraft:cobweb"] = "spiderweb",
            ["minecraft:campfire"] = "firepit-extinct", ["minecraft:soul_campfire"] = "firepit-extinct",
            ["minecraft:flower_pot"] = "flowerpot-red-fired", ["minecraft:bricks"] = "claybricks-fire", ["minecraft:mossy_cobblestone"] = "mossycobblestone-andesite",
            ["minecraft:moss_block"] = "daub-moss-normal", ["minecraft:crafting_table"] = "planks-oak-ud",
            ["minecraft:short_grass"] = "tallgrass-medium-free", ["minecraft:grass"] = "tallgrass-medium-free", ["minecraft:tall_grass"] = "tallgrass-verytall-free",
            ["minecraft:fern"] = "tallgrass-medium-free", ["minecraft:large_fern"] = "tallgrass-tall-free",
        };
    }

    public class MapResult
    {
        public string Code;      // null = air
        public string Source;    // list, rule, guess, color, fallback, dropped
        public string Note;
    }

    /// <summary>
    /// Turns a Minecraft block state into a Vintage Story block code: first the editable list, then
    /// shape + material rules, then a best-match search over every block in the game (so modded blocks
    /// count too), then the closest color, then a safe stand-in. Every answer says how it was found.
    /// </summary>
    public class McMapper
    {
        readonly Func<string, bool> exists;
        readonly Func<string, bool> isCube;
        readonly McMapConfig cfg;
        readonly List<(string code, string[] tokens)> registry;
        readonly Dictionary<string, MapResult> cache = new Dictionary<string, MapResult>();
        readonly List<(Regex re, string value)> wildcardBlocks = new List<(Regex, string)>();

        static readonly string[] ColorNames = { "light_blue", "light_gray", "white", "orange", "magenta", "yellow", "lime", "pink", "gray", "cyan", "purple", "blue", "brown", "green", "red", "black" };
        static readonly Dictionary<string, string[]> ColorWords = new Dictionary<string, string[]>
        {
            ["white"] = new[] { "white", "plain", "chalk" }, ["orange"] = new[] { "orange" }, ["magenta"] = new[] { "magenta", "pink", "violet", "purple" },
            ["light_blue"] = new[] { "lightblue", "skyblue", "blue", "turquoise" }, ["yellow"] = new[] { "yellow", "ochre" }, ["lime"] = new[] { "lime", "lightgreen", "green" },
            ["pink"] = new[] { "pink", "salmon", "rose" }, ["gray"] = new[] { "gray", "grey", "ashen", "charcoal" }, ["light_gray"] = new[] { "lightgray", "ashen", "gray", "grey" },
            ["cyan"] = new[] { "cyan", "turquoise", "turqoise", "teal" }, ["purple"] = new[] { "purple", "violet" }, ["blue"] = new[] { "blue", "darkblue" },
            ["brown"] = new[] { "brown", "umber" }, ["green"] = new[] { "green", "darkgreen", "olive" }, ["red"] = new[] { "red", "crimson" }, ["black"] = new[] { "black", "charcoal" },
        };
        static readonly string[] DropWords = { "redstone", "rail", "button", "lever", "pressure_plate", "tripwire", "piston", "observer", "comparator", "repeater", "sapling", "flower", "tulip", "poppy", "dandelion", "orchid", "allium", "bluet", "daisy", "cornflower", "lily", "rose", "peony", "lilac", "sunflower", "mushroom", "fungus", "roots", "vine", "kelp", "seagrass", "coral", "crop", "wheat", "carrots", "potatoes", "beetroots", "stem", "cocoa", "sugar_cane", "bamboo_sapling", "sweet_berry", "cactus", "head", "skull", "banner", "sign", "item_frame", "fire", "portal", "spawner", "command", "structure", "jigsaw", "frogspawn", "egg", "candle", "torchflower", "pitcher", "glow_lichen", "sculk", "spore", "dripleaf", "azalea", "moss_carpet", "hanging", "pointed_dripstone", "amethyst_cluster", "bud", "lantern", "chain", "bell", "end_rod", "scaffolding", "cobweb_", "door" };

        public McMapper(Func<string, bool> exists, Func<string, bool> isCube, IEnumerable<string> allCodes, McMapConfig cfg)
        {
            this.exists = c => c != null && exists(c);
            this.isCube = isCube;
            this.cfg = cfg ?? new McMapConfig();
            registry = allCodes.Select(c => (c, Tokens(c))).ToList();
            foreach (var kv in this.cfg.Blocks)
                if (kv.Key.Contains('*')) wildcardBlocks.Add((new Regex("^" + Regex.Escape(kv.Key).Replace("\\*", ".*") + "$"), kv.Value));
        }

        static string[] Tokens(string code)
        {
            int c = code.IndexOf(':');
            return (c >= 0 ? code[(c + 1)..] : code).Split('-', StringSplitOptions.RemoveEmptyEntries);
        }

        public MapResult Map(string state)
        {
            if (cache.TryGetValue(state, out var r)) return r;
            r = MapUncached(state);
            cache[state] = r;
            return r;
        }

        // -------------------------------------------------------------------------------------------- parsing

        class Parsed
        {
            public string Full, Id, Name; // Id = minecraft:oak_stairs, Name = oak_stairs
            public Dictionary<string, string> P = new Dictionary<string, string>();
            public string Get(string k, string d = null) => P.TryGetValue(k, out var v) ? v : d;
        }

        static Parsed Parse(string state)
        {
            var p = new Parsed { Full = state };
            int b = state.IndexOf('[');
            p.Id = b >= 0 ? state[..b] : state;
            if (!p.Id.Contains(':')) p.Id = "minecraft:" + p.Id;
            p.Name = p.Id[(p.Id.IndexOf(':') + 1)..];
            if (b >= 0)
                foreach (var kv in state[(b + 1)..].TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    int e = kv.IndexOf('=');
                    if (e > 0) p.P[kv[..e].Trim()] = kv[(e + 1)..].Trim();
                }
            return p;
        }

        // Placeholder values
        static string Facing(Parsed p) => p.Get("facing") is string f && f is "north" or "east" or "south" or "west" ? f : "north";
        static string StairHalf(Parsed p) => p.Get("half") == "top" ? "down" : "up";
        static string SlabHalf(Parsed p) => p.Get("type") == "top" ? "up" : "down";
        static string Axis(Parsed p) => p.Get("axis") switch { "x" => "we", "z" => "ns", _ => "ud" };
        static string Conn(Parsed p)
        {
            string s = "";
            foreach (var (k, c) in new[] { ("north", 'n'), ("east", 'e'), ("south", 's'), ("west", 'w') })
            {
                var v = p.Get(k);
                if (v != null && v != "false" && v != "none") s += c;
            }
            return s.Length == 0 ? "empty" : s;
        }

        string Fill(string template, Parsed p, string wood, string rock) => template
            .Replace("{facing}", Facing(p)).Replace("{half}", StairHalf(p)).Replace("{slab}", SlabHalf(p))
            .Replace("{axis}", Axis(p)).Replace("{conn}", Conn(p)).Replace("{open}", p.Get("open") == "true" ? "opened" : "closed")
            .Replace("{wood}", wood ?? "oak").Replace("{rock}", rock ?? "andesite");

        string Valid(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            if (code == "air") return "air";
            string full = code.Contains(':') ? code : "game:" + code;
            return exists(full) ? full : null;
        }

        string FirstValid(params string[] codes)
        {
            foreach (var c in codes) { var v = Valid(c); if (v != null) return v; }
            return null;
        }

        static MapResult R(string code, string source, string note = null) => new MapResult { Code = code == "air" ? null : code, Source = source, Note = note };

        // -------------------------------------------------------------------------------------------- the steps

        MapResult MapUncached(string state)
        {
            var p = Parse(state);
            if (p.Id.StartsWith("legacy:")) return Fallback(p, "old block id not known");

            // 1. The editable list: full state, then id, then wildcards
            foreach (var key in new[] { p.Full, p.Id })
                if (cfg.Blocks.TryGetValue(key, out var t))
                {
                    var v = Valid(Fill(t, p, null, null));
                    if (v != null) return R(v, "list");
                }
            foreach (var (re, t) in wildcardBlocks)
                if (re.IsMatch(p.Id)) { var v = Valid(Fill(t, p, null, null)); if (v != null) return R(v, "list"); }

            // 2. Shape + material rules
            var rule = Rules(p);
            if (rule != null) return rule;

            // 3. Things that are decoration/mechanics with no good VS block: leave empty, say so
            if (DropWords.Any(w => p.Name.Contains(w)))
            {
                var guessed = Guess(p, minScore: 6);
                if (guessed != null) return guessed;
                return R("air", "dropped", "small decoration or mechanism, left empty");
            }

            // 4. Best match over every block in the game
            var g = Guess(p, minScore: 4);
            if (g != null) return g;

            // 5. Closest color
            var col = ColorMatch(p);
            if (col != null) return col;

            return Fallback(p, "no close match");
        }

        // Material helpers ---------------------------------------------------------------------------

        string WoodOf(string material)
        {
            if (material == null) return null;
            foreach (var kv in cfg.Woods.OrderByDescending(k => k.Key.Length))
                if (material == kv.Key || material.StartsWith(kv.Key + "_") || material.EndsWith("_" + kv.Key))
                    return Valid($"planks-{kv.Value}-ud") != null ? kv.Value : "oak";
            return null;
        }

        string RockOf(string material, out string style)
        {
            style = null;
            if (material == null) return null;
            string m = material;
            if (m.StartsWith("mossy_")) { style = "mossy"; m = m[6..]; }
            if (m.StartsWith("polished_")) { style ??= "polished"; m = m[9..]; }
            else if (m.StartsWith("smooth_")) { style ??= "polished"; m = m[7..]; }
            else if (m.StartsWith("cut_") || m.StartsWith("chiseled_") || m.StartsWith("cracked_")) { style ??= "bricks"; m = m[(m.IndexOf('_') + 1)..]; }
            if (m.EndsWith("_bricks")) { style ??= "bricks"; m = m[..^7]; }
            else if (m.EndsWith("_brick")) { style ??= "bricks"; m = m[..^6]; }
            else if (m.EndsWith("_tiles") || m.EndsWith("_tile")) { style ??= "bricks"; m = m[..m.LastIndexOf('_')]; }
            if (m == "cobblestone" || m == "cobbled_deepslate") style ??= "cobble";
            if (m == "stone" && style == "bricks") m = "stone_brick";

            string rock = null;
            if (cfg.Rocks.TryGetValue(m, out var r1)) rock = r1;
            else if (cfg.Rocks.TryGetValue(m + "_brick", out var r2)) rock = r2;
            else if (cfg.Rocks.TryGetValue(material, out var r3)) rock = r3;
            if (rock == null) return null;
            style ??= "raw";
            return rock;
        }

        static readonly (string suffix, string shape)[] Shapes =
        {
            ("_wall_hanging_sign", "drop"), ("_hanging_sign", "drop"), ("_wall_sign", "drop"), ("_sign", "drop"),
            ("_stairs", "stairs"), ("_slab", "slab"), ("_wall", "wall"), ("_fence_gate", "gate"), ("_fence", "fence"),
            ("_trapdoor", "trapdoor"), ("_door", "door"), ("_pressure_plate", "drop"), ("_button", "drop"),
            ("_stained_glass_pane", "pane"), ("_glass_pane", "pane"), ("_pane", "pane"), ("_stained_glass", "glass"),
            ("_carpet", "carpet"), ("_wool", "color"), ("_concrete_powder", "color"), ("_concrete", "color"), ("_glazed_terracotta", "color"),
            ("_terracotta", "color"), ("_leaves", "leaves"), ("_log", "log"), ("_wood", "log"), ("_stem", "log"), ("_hyphae", "log"),
            ("_planks", "planks"), ("_bed", "drop"), ("_banner", "drop"), ("_candle", "drop"), ("_sapling", "drop"), ("_shulker_box", "color"),
        };

        MapResult Rules(Parsed p)
        {
            string name = p.Name, shape = "block", material = name;

            // Light blocks: DJK Compat glow blocks when that mod is there, else paper lanterns
            string glow = name switch
            {
                "glowstone" => "djkcompat:glowblock-crystal-amber",
                "shroomlight" => "djkcompat:glowblock-glowshroom",
                "sea_lantern" => "djkcompat:glowblock-crystal-blue",
                "ochre_froglight" or "pearlescent_froglight" or "verdant_froglight" => "djkcompat:glowblock-lanternglass",
                "jack_o_lantern" or "magma_block" => "djkcompat:glowblock-emberrock",
                "end_rod" or "beacon" => "djkcompat:glowblock-crystal-white",
                _ => null,
            };
            if (glow != null) return Pick(p, "rule", glow, "paperlantern-on");

            // Redstone does nothing in Vintage Story: keep only its red look
            if (name.Contains("redstone") || name is "repeater" or "comparator" or "observer" or "target")
            {
                if (name == "redstone_wire") return Pick(p, "rule", "smallcarpet-red") ?? R("air", "dropped", "redstone dust");
                if (name is "repeater" or "comparator")
                {
                    var slab = GuessTokens(new[] { "slab", "red", "down" }, new[] { "slab", "red" }, 6);
                    return slab != null ? R(slab, "rule", "redstone part, now a red slab") : R("air", "dropped", "redstone part");
                }
                if (name is "redstone_torch" or "redstone_wall_torch") return Pick(p, "rule", "torch-basic-extinct-up") ?? R("air", "dropped", "redstone torch");
                if (name is "redstone_block" or "redstone_lamp" or "redstone_ore" or "deepslate_redstone_ore" or "target" or "observer")
                    return Pick(p, "rule", "claybricks-red", "claybricks-fire") ?? ColorMatch(p, "red");
            }
            bool stripped = false;
            if (name.StartsWith("stripped_")) { stripped = true; name = name[9..]; material = name; }
            foreach (var (suffix, sh) in Shapes)
                if (name.EndsWith(suffix)) { shape = sh; material = name[..^suffix.Length]; break; }
            if (name == "glass_pane") { shape = "pane"; material = ""; }
            if (name == "terracotta") { shape = "color"; material = "orange"; }

            string wood = WoodOf(material);
            string style;
            string rock = RockOf(material ?? "", out style);
            if (wood != null) rock = null;
            string color = ColorNames.FirstOrDefault(c => material == c || (material ?? "").StartsWith(c + "_"));

            switch (shape)
            {
                case "drop": return R("air", "dropped", "signs, beds, banners, buttons and the like are left empty");
                case "door": return R("air", "dropped", "doors are left empty for now (VS doors need setup that schematics cannot carry)");

                case "planks":
                    if (wood != null) return Pick(p, "rule", $"planks-{wood}-ud");
                    break;
                case "log":
                    if (wood != null) return Pick(p, "rule", stripped ? $"debarkedlog-{wood}-{Axis(p)}" : $"log-placed-{wood}-{Axis(p)}", $"log-placed-{wood}-ud");
                    break;
                case "leaves":
                    if (wood != null) return Pick(p, "rule", $"leaves-placed-{wood}", "leaves-placed-oak");
                    break;
                case "stairs":
                    if (wood != null) return Pick(p, "rule", $"plankstairs-{wood}-{StairHalf(p)}-{Facing(p)}-free");
                    if (rock != null)
                        return Pick(p, "rule",
                            style == "cobble" || style == "mossy" ? $"cobblestonestairs-{rock}-{StairHalf(p)}-{Facing(p)}-free" : null,
                            style == "polished" ? $"polishedrockstairs-{rock}-{StairHalf(p)}-{Facing(p)}-free" : null,
                            $"stonebrickstairs-{rock}-{StairHalf(p)}-{Facing(p)}-free",
                            $"cobblestonestairs-{rock}-{StairHalf(p)}-{Facing(p)}-free",
                            $"stonebrickstairs-andesite-{StairHalf(p)}-{Facing(p)}-free");
                    break;
                case "slab":
                    bool dbl = p.Get("type") == "double";
                    if (wood != null) return Pick(p, "rule", dbl ? $"planks-{wood}-ud" : $"plankslab-{wood}-{SlabHalf(p)}-free");
                    if (rock != null)
                    {
                        if (dbl) return Pick(p, "rule", FullStone(rock, style));
                        return Pick(p, "rule",
                            style == "cobble" || style == "mossy" ? $"cobblestoneslab-{rock}-{SlabHalf(p)}-free" : null,
                            style == "polished" ? $"polishedrockslab-{rock}-{SlabHalf(p)}-free" : null,
                            $"stonebrickslab-{rock}-{SlabHalf(p)}-free",
                            $"cobblestoneslab-{rock}-{SlabHalf(p)}-free",
                            $"stonebrickslab-andesite-{SlabHalf(p)}-free");
                    }
                    break;
                case "wall":
                    if (rock != null || wood == null) return Pick(p, "rule", $"drystonefence-{rock ?? "andesite"}-{Conn(p)}-free", $"drystonefence-andesite-{Conn(p)}-free");
                    break;
                case "fence":
                    if (wood != null) return Pick(p, "rule", $"woodenfence-{wood}-{Conn(p)}-free", $"woodenfence-oak-{Conn(p)}-free");
                    if (rock != null) return Pick(p, "rule", $"drystonefence-{rock}-{Conn(p)}-free");
                    break;
                case "gate":
                    {
                        string dir = Facing(p) is "east" or "west" ? "w" : "n";
                        string open = p.Get("open") == "true" ? "opened" : "closed";
                        return Pick(p, "rule", $"woodenfencegate-{wood ?? "oak"}-{dir}-{open}-left-free", $"woodenfencegate-oak-{dir}-closed-left-free");
                    }
                case "trapdoor":
                    if (material == "iron") return Pick(p, "rule", "trapdoor-bars-iron-1");
                    return Pick(p, "rule", $"trapdoor-window-{wood ?? "oak"}-1", "trapdoor-window-oak-1");
                case "pane":
                    {
                        bool ns = Conn(p).Contains('n') || Conn(p).Contains('s');
                        string o = ns ? "ns" : "ew";
                        var g = GuessTokens(new[] { "glasspane", o }, new[] { "glasspane" }, 4);
                        if (g != null) return R(g, "rule");
                        break;
                    }
                case "glass":
                    if (color != null) return Pick(p, "rule", ColorWords[color].Select(w => $"glass-{w}").Append("glass-plain").ToArray());
                    break;
                case "carpet":
                    if (color != null) return Pick(p, "rule", ColorWords[color].Select(w => $"smallcarpet-{w}").ToArray()) ?? R("air", "dropped", "no carpet in that color");
                    return R("air", "dropped", "carpet");
                case "color":
                    if (color != null) return ColorMatch(p, color);
                    break;
                case "block":
                    if (wood != null && (material.EndsWith("_planks") || material == wood)) break;
                    if (rock != null) return Pick(p, "rule", FullStone(rock, style).Append($"rock-{rock}").Append("stonebricks-andesite").ToArray());
                    if (material.EndsWith("_ore"))
                    {
                        string host = material.StartsWith("deepslate_") ? "slate" : "andesite";
                        return Pick(p, "rule", $"rock-{host}");
                    }
                    break;
            }
            return null;
        }

        string[] FullStone(string rock, string style) => style switch
        {
            "cobble" => new[] { $"cobblestone-{rock}", $"stonebricks-{rock}" },
            "mossy" => new[] { $"mossycobblestone-{rock}", $"cobblestone-{rock}" },
            "bricks" => new[] { $"stonebricks-{rock}", $"cobblestone-{rock}" },
            "polished" => new[] { $"polishedrock-{rock}", $"rockpolished-{rock}", $"stonebricks-{rock}" },
            _ => new[] { $"rock-{rock}", $"stonebricks-{rock}" },
        };

        MapResult Pick(Parsed p, string source, params string[] codes)
        {
            var v = FirstValid(codes.Where(c => c != null).ToArray());
            return v == null ? null : R(v, source);
        }


        // The search ---------------------------------------------------------------------------------

        static readonly Dictionary<string, string> TokenSynonyms = new Dictionary<string, string>
        {
            ["stairs"] = "stairs", ["slab"] = "slab", ["fence"] = "fence", ["wall"] = "fence", ["planks"] = "planks", ["log"] = "log", ["wood"] = "log",
            ["leaves"] = "leaves", ["glass"] = "glass", ["pane"] = "glasspane", ["bricks"] = "bricks", ["brick"] = "bricks", ["trapdoor"] = "trapdoor",
            ["lantern"] = "lantern", ["torch"] = "torch", ["table"] = "table", ["barrel"] = "barrel", ["chest"] = "chest", ["bookshelf"] = "bookshelf",
            ["pot"] = "flowerpot", ["carpet"] = "carpet", ["ladder"] = "ladder", ["anvil"] = "anvil", ["hay"] = "hay", ["ore"] = "ore", ["block"] = null,
        };

        MapResult Guess(Parsed p, int minScore)
        {
            var words = p.Name.Split('_', StringSplitOptions.RemoveEmptyEntries).ToList();
            var tokens = new List<string>();
            var must = new List<string>();
            foreach (var w in words)
            {
                if (TokenSynonyms.TryGetValue(w, out var syn)) { if (syn != null) { tokens.Add(syn); must.Add(syn); } continue; }
                tokens.Add(w);
            }
            string wood = WoodOf(p.Name);
            if (wood != null) tokens.Add(wood);
            if (RockOf(p.Name, out _) is string rock) tokens.Add(rock);
            if (p.Get("facing") is string f) tokens.Add(f);
            var g = GuessTokens(tokens.ToArray(), must.ToArray(), minScore);
            return g == null ? null : R(g, "guess", "closest name match");
        }

        string GuessTokens(string[] wanted, string[] must, int minScore)
        {
            string best = null; double bestScore = 0;
            foreach (var (code, toks) in registry)
            {
                bool ok = true;
                foreach (var m in must) if (!toks.Any(t => t.Contains(m))) { ok = false; break; }
                if (!ok) continue;
                double s = 0;
                foreach (var w in wanted)
                {
                    if (toks.Contains(w)) s += 3;
                    else if (w.Length >= 4 && toks.Any(t => t.Contains(w))) s += 1.5;
                }
                if (s <= 0) continue;
                s -= 0.25 * toks.Length;                         // prefer plain variants
                if (code.StartsWith("game:")) s += 0.2;          // prefer vanilla on ties
                if (s > bestScore) { bestScore = s; best = code; }
            }
            return bestScore >= minScore ? best : null;
        }

        MapResult ColorMatch(Parsed p, string color = null)
        {
            color ??= ColorNames.FirstOrDefault(c => p.Name.StartsWith(c + "_") || p.Name.Contains("_" + c + "_") || p.Name.EndsWith("_" + c));
            if (color == null) return null;
            string[] words = ColorWords[color];
            // Prefer solid full blocks whose code names the color; plaster/shingle/brick style blocks first
            string[] families = { "plaster", "clayshingleblock", "shingleblock", "claybricks", "brickcourse", "planks", "daub" };
            foreach (var w in words)
                foreach (var fam in families)
                {
                    var hit = registry.FirstOrDefault(r => r.tokens.Length > 1 && r.tokens[0] == fam && r.tokens.Contains(w) && isCube(r.code));
                    if (hit.code != null) return R(hit.code, "color", $"closest {color} block");
                }
            foreach (var w in words)
            {
                var hit = registry.Where(r => r.tokens.Contains(w) && isCube(r.code)).OrderBy(r => r.tokens.Length).FirstOrDefault();
                if (hit.code != null) return R(hit.code, "color", $"closest {color} block");
            }
            return null;
        }

        MapResult Fallback(Parsed p, string why)
        {
            string n = p.Name;
            if (n.Contains("glass")) return R(FirstValid("glass-plain") ?? "air", "fallback", why);
            if (WoodOf(n) != null || n.Contains("wood") || n.Contains("plank") || n.Contains("log")) return R(FirstValid($"planks-{WoodOf(n) ?? "oak"}-ud", "planks-oak-ud"), "fallback", why);
            return R(FirstValid("stonebricks-andesite", "cobblestone-andesite", "rock-andesite", "rock-granite"), "fallback", why);
        }
    }
}
