using System;
using System.Collections.Generic;
using System.Linq;

namespace Buildport.Core
{
    /// <summary>
    /// Blocks from Minecraft mods (Conquest Reforged, Macaw's, Chipped, Biomes O' Plenty, Create...): the name is split into
    /// words, the shape and material are read from them, and the block becomes what a vanilla block of that shape and
    /// material would. Everything it needs to know is in Data/mod-blocks.json.
    /// </summary>
    public partial class McMapper
    {
        /// <summary>A block that copies its neighbours (Chisels &amp; Bits, FramedBlocks): resolved after the grid is filled.</summary>
        public const string NeighborPrefix = "@neighbor|";

        class Mat
        {
            public string Wood, Rock, Metal, Color, Style, Family; // Vintage Story names except Color/Family
            public string Primary;                                   // wood, rock, metal, family, color or null
            public string Word;                                      // the material words, for notes
        }

        static readonly HashSet<string> GenericWoods = new HashSet<string> { "wood", "timber", "plank", "planks" };
        static readonly HashSet<string> GenericRocks = new HashSet<string> { "rock", "stone", "cobble", "cobblestone", "rough_stone" };
        static readonly HashSet<string> StrongFamilies = new HashSet<string> { "plaster", "stucco", "whitewash", "thatch", "straw", "daub", "wattle", "timber_frame", "half_timbered", "shingle", "shingles", "slate_shingles", "slate_shingle", "copper_shingles", "copper_shingle", "terracotta", "mud_brick", "clay_brick", "red_brick", "adobe", "quartz", "sod", "reed" };
        static readonly HashSet<string> BrickFamilies = new HashSet<string> { "brick", "bricks", "clay", "glass", "path", "sand", "gravel", "dirt", "soil", "moss" };
        static readonly string[] MachineSolid = { "casing", "frame", "block", "tank", "vault", "controller", "generator", "machine", "furnace", "smelter", "press", "boiler", "reactor", "chamber", "storage", "drive", "cabinet", "crate" };

        MapResult MapModded(Parsed p)
        {
            string ns = p.Id[..p.Id.IndexOf(':')];
            mods.Namespaces.TryGetValue(ns, out var info);
            string label = info?.label ?? ns;
            string kind = info?.kind ?? "unknown";

            var words = p.Name.Split(new[] { '_', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => !w.All(char.IsDigit) && !(info?.strip?.Contains(w) ?? false)).ToList();
            // Chipped-style numbered variants ("oak_planks_12") and words like "chipped" say nothing about the block
            words.RemoveAll(w => w == ns);

            var (shape, shapeWords) = FindShape(words);
            shape ??= info?.shape;
            var m = FindMaterial(words, shapeWords);

            // 1. Named blocks in the built-in list
            foreach (var (re, t) in modBlocks)
                if (re.IsMatch(p.Id))
                {
                    var v = Valid(FillMod(t, p, m));
                    if (v != null) return R(v, "mod", $"{label}: known block");
                }

            if (kind == "marker") return R("air", "mod", $"{label}: structure marker, left empty");

            // 2. Copy-a-neighbour blocks with no material in the name
            if (kind == "neighbor" && m.Primary == null)
                return R(NeighborPrefix + (FirstValid("stonebricks-andesite", "planks-oak-ud") ?? "air"), "mod", $"{label}: takes the look of the blocks around it");

            string sh = shape;
            if (sh == null && kind is "furniture" or "decor")
            {
                var g = GuessWords(p, words, 6);
                if (g != null) return R(g, "mod", $"{label}: closest Vintage Story furniture/decor by name");
                return R("air", "mod", $"{label}: furniture or decoration with no Vintage Story match, left empty");
            }
            if (sh == null && kind == "light") sh = "light";
            if (sh == null && kind == "machine" && m.Primary is null or "metal")
            {
                if (m.Metal != null || words.Any(w => MachineSolid.Contains(w)))
                    return Note(Pick(p, "mod", $"metalblock-new-plain-{m.Metal ?? "iron"}", "metalblock-new-plain-iron"), $"{label}: machine, now a plain metal block");
                return R("air", "mod", $"{label}: machine part, left empty");
            }

            string what = (m.Word ?? "?") + " " + (sh ?? "block");
            var r = ByShape(p, sh, m, words);
            if (r != null) return Note(r, $"{label}: read as {what}");

            // 3. Shape unknown or no block for it: a full block of the material
            if (m.Primary != null)
            {
                var full = ByShape(p, "block", m, words);
                if (full != null) return Note(full, $"{label}: read as {m.Word}, shape '{sh ?? "?"}' has no Vintage Story match, full block");
            }

            // 4. Closest name among the game's blocks
            var gw = GuessWords(p, words, 5);
            if (gw != null) return R(gw, "guess", $"{label}: closest name match");
            return null; // the normal steps (colors, safe stand-in) take over
        }

        static MapResult Note(MapResult r, string note) { if (r != null) r.Note = note; return r; }

        MapResult ByShape(Parsed p, string shape, Mat m, List<string> words)
        {
            ModMaterial fam = m.Family != null && mods.Materials.TryGetValue(m.Family, out var f) ? f : null;
            string Tpl(string s) => fam != null && fam.TryGetValue(s, out var t) ? t : null;
            MapResult FromTpl(params string[] shapes)
            {
                if (fam == null || m.Primary != "family") return null;
                foreach (var s in shapes)
                {
                    var t = s == null ? null : Tpl(s);
                    if (t == null) continue;
                    if (shape == "vslab") t = t.Replace("{slab}", Facing(p));
                    var v = Valid(FillMod(t, p, m));
                    if (v != null) return R(v, "mod");
                }
                return null;
            }
            string mat = m.Family ?? m.Word ?? "";
            string wood = m.Primary == "wood" ? m.Wood : null, rock = m.Primary == "rock" ? m.Rock : null;
            string slab = SlabHalf(p);
            bool stripped = words.Contains("stripped");

            switch (shape)
            {
                case "drop": return R("air", "mod");
                case "light":
                    if (words.Contains("torch") || words.Contains("sconce")) return Pick(p, "mod", "torch-basic-lit-up");
                    if (words.Contains("candle") || words.Contains("candles")) return Pick(p, "mod", "bunchocandles-3", "torch-basic-lit-up");
                    if (words.Contains("chandelier")) return Pick(p, "mod", "chandelier-candle8", "paperlantern-on");
                    if (words.Contains("lantern") && m.Metal != null) return Pick(p, "mod", "lantern-small-up", "paperlantern-on");
                    return Pick(p, "mod", "paperlantern-on", "torch-basic-lit-up");
                case "chain": return Pick(p, "mod", "supportchain-two") ?? R("air", "mod");
                case "bars": return Pick(p, "mod", $"ironfence-base-{Conn(p)}", "ironfence-base-empty");
                case "ladder": return Pick(p, "mod", $"ladder-wood-{m.Wood ?? "oak"}-{Facing(p)}", $"ladder-wood-oak-{Facing(p)}");
                case "arch":
                    return Prefer("arch", p, m) ?? ByShape(p, "block", m, words);
                case "roof":
                    {
                        var pr = Prefer("roof", p, m);
                        if (pr != null) return pr;
                        var t = FromTpl("roof", "stairs");
                        if (t != null) return t;
                        if (m.Color != null && m.Primary is null or "color" or "family")
                            return Pick(p, "mod", $"clayshinglestairs-{Clay(m)}-{StairHalf(p)}-{Facing(p)}-free");
                        if (m.Primary == "metal") return Pick(p, "mod", $"slantedroofing-copper-{Facing(p)}-free");
                        return Shaped(p, "stairs", mat, wood ?? (rock == null ? "oak" : null), rock, m.Style, m.Color, false, slab);
                    }
                case "roofslab":
                    return Prefer("roofslab", p, m) ?? FromTpl("slab", "block") ?? Shaped(p, "slab", mat, wood ?? (rock == null ? "oak" : null), rock, m.Style, m.Color, false, slab);
                case "window":
                    return Prefer("window", p, m) ?? Pick(p, "mod", $"glasspane-leaded-{m.Wood ?? "oak"}-{PaneDir(p)}") ?? Shaped(p, "pane", mat, wood, rock, m.Style, m.Color, false, slab);
                case "trapdoor":
                    return Prefer("trapdoor", p, m) ?? Shaped(p, "trapdoor", m.Metal == "iron" ? "iron" : mat, wood, rock, m.Style, m.Color, false, slab);
                case "vslab":
                    return FromTpl("slab", "block") ?? Shaped(p, "slab", mat, wood, rock, m.Style, m.Color, false, Facing(p));
                case "beam":
                case "pillar":
                    {
                        var t = FromTpl("pillar", "block");
                        if (t != null) return t;
                        if (wood != null) return Shaped(p, "log", mat, wood, null, null, null, stripped, slab);
                        return ByShape(p, "block", m, words);
                    }
                case "log":
                    if (wood != null) return Shaped(p, "log", mat, wood, null, null, null, stripped, slab);
                    return ByShape(p, "block", m, words);
                case "leaves":
                    return Pick(p, "mod", $"leaves-placed-{m.Wood ?? "oak"}", "leaves-placed-oak");
                case "carpet":
                    if (m.Color != null) return Pick(p, "mod", ColorWords[m.Color].Select(w => $"smallcarpet-{w}").ToArray()) ?? R("air", "mod");
                    return R("air", "mod");
                case "glass":
                case "pane":
                    if (m.Color != null && shape == "glass") return Pick(p, "mod", ColorWords[m.Color].Select(w => $"glass-{w}").Append("glass-plain").ToArray());
                    if (shape == "pane") return Pick(p, "mod", $"glasspane-leaded-{m.Wood ?? "oak"}-{PaneDir(p)}") ?? Shaped(p, "pane", mat, wood, rock, m.Style, m.Color, false, slab);
                    return Pick(p, "mod", "glass-plain");
                case null:
                case "planks":
                case "block":
                    {
                        var t = FromTpl("block");
                        if (t != null) return t;
                        if (m.Primary == "metal") return Pick(p, "mod", $"metalblock-new-plain-{m.Metal}", "metalblock-new-plain-iron");
                        if (m.Primary == "color") return ColorMatch(p, m.Color);
                        if (m.Primary == "wood") return Pick(p, "mod", $"planks-{m.Wood}-ud");
                        if (m.Primary == "rock") return Pick(p, "mod", FullStone(m.Rock, m.Style).Append($"rock-{m.Rock}").ToArray());
                        return null;
                    }
                default: // stairs, slab, wall, fence, gate, door
                    {
                        var t = FromTpl(shape, shape == "slab" ? "block" : null);
                        if (t != null) return t;
                        if (m.Primary == "color" && shape is "stairs") return Pick(p, "mod", $"clayshinglestairs-{Clay(m)}-{StairHalf(p)}-{Facing(p)}-free");
                        if (m.Primary == "metal" && shape is "fence" or "wall") return Pick(p, "mod", $"ironfence-base-{Conn(p)}");
                        if (wood == null && rock == null && shape is "stairs" or "slab")
                        {
                            // e.g. a brick or plaster stair with no stair of its own: closest plain stone
                            rock = m.Primary == "family" ? "andesite" : null;
                            if (rock == null) return null;
                        }
                        return Shaped(p, shape, mat, wood, rock, m.Style, m.Color, false, slab);
                    }
            }
        }

        static string PaneDir(Parsed p)
        {
            string c = Conn(p);
            if (c.Contains('n') || c.Contains('s')) return "ns";
            if (c.Contains('e') || c.Contains('w')) return "ew";
            return Facing(p) is "east" or "west" ? "ns" : "ew";
        }

        string Clay(Mat m) => m.Color == null ? "fire"
            : profile?.ColorClay != null && profile.ColorClay.TryGetValue(m.Color, out var pc) ? pc
            : mods.ColorClay.TryGetValue(m.Color, out var c) ? c : "fire";

        string FillMod(string template, Parsed p, Mat m) => Fill(template, p, m.Wood, m.Rock)
            .Replace("{woodframe}", m.Wood is "walnut" or "ebony" or "purpleheart" or "kapok" ? "dark" : "oak").Replace("{metal}", m.Metal ?? "iron").Replace("{clay}", Clay(m)).Replace("{pane}", PaneDir(p));

        // -------------------------------------------------------------------------------------------- reading the name

        (string shape, HashSet<int> used) FindShape(List<string> words)
        {
            // A shape phrase that ends the name wins; else the first phrase anywhere (longest phrases first)
            (string, HashSet<int>) any = (null, new HashSet<int>());
            foreach (var (sw, shape) in modShapes.OrderByDescending(s => s.words.Length))
            {
                for (int i = words.Count - sw.Length; i >= 0; i--)
                {
                    bool ok = true;
                    for (int k = 0; k < sw.Length; k++) if (words[i + k] != sw[k]) { ok = false; break; }
                    if (!ok) continue;
                    var used = Enumerable.Range(i, sw.Length).ToHashSet();
                    if (i + sw.Length == words.Count) return (shape, used);
                    if (any.Item1 == null && shape is not ("block" or "drop" or "log" or "planks")) any = (shape, used);
                }
            }
            return any;
        }

        Mat FindMaterial(List<string> words, HashSet<int> shapeWords)
        {
            var m = new Mat();
            var cands = new List<(string kind, string key, string value, int len, int prio, bool inShape)>();
            void Scan(string kind, Func<string, string> lookup, Func<string, int> prio)
            {
                for (int len = Math.Min(3, words.Count); len >= 1; len--)
                    for (int i = 0; i + len <= words.Count; i++)
                    {
                        string key = string.Join("_", words.Skip(i).Take(len));
                        var v = lookup(key);
                        if (v == null) continue;
                        bool inShape = Enumerable.Range(i, len).All(shapeWords.Contains);
                        cands.Add((kind, key, v, len, prio(key), inShape));
                    }
            }
            string Plural(Dictionary<string, string> d, string k) =>
                d.TryGetValue(k, out var v) ? v : k.Length > 3 && k.EndsWith("s") && d.TryGetValue(k[..^1], out var v2) ? v2 : null;
            Scan("wood", k => Plural(mods.Woods, k) ?? (vsWoods.Contains(k) ? k : null), k => GenericWoods.Contains(k) ? 6 : 0);
            Scan("rock", k => Plural(mods.Rocks, k) ?? (vsRocks.Contains(k) ? k : null), k => GenericRocks.Contains(k) ? 4 : 1);
            Scan("metal", k => Plural(mods.Metals, k), k => k == "metal" ? 7 : 2);
            Scan("family", k => mods.Materials.ContainsKey(k) ? k : null, k => BrickFamilies.Contains(k) ? 5 : StrongFamilies.Contains(k) ? -1 : 3);

            foreach (var kind in new[] { "wood", "rock", "metal", "family" })
            {
                var best = cands.Where(c => c.kind == kind).OrderBy(c => c.inShape).ThenByDescending(c => c.len).ThenBy(c => c.prio).FirstOrDefault();
                if (best.key == null) continue;
                switch (kind)
                {
                    case "wood": m.Wood = Valid($"planks-{best.value}-ud") != null ? best.value : "oak"; break;
                    case "rock": m.Rock = best.value; break;
                    case "metal": m.Metal = best.value; break;
                    case "family": m.Family = best.value; break;
                }
            }
            var top = cands.OrderBy(c => c.inShape).ThenByDescending(c => c.len).ThenBy(c => c.prio).FirstOrDefault();
            // "ether_stone", "dark_stone": a wood word in front of stone/rock names a stone, unless the name also says wood
            if (top.kind == "wood" && !GenericWoods.Overlaps(words) && !words.Contains("log") && cands.Any(c => c.kind == "rock" && GenericRocks.Contains(c.key) && !c.inShape))
                top = cands.First(c => c.kind == "rock" && GenericRocks.Contains(c.key) && !c.inShape);
            if (top.key != null)
            {
                m.Primary = top.kind;
                m.Word = top.key;
                // keep the chosen material's own value (the per-kind pick may be a different word)
                switch (top.kind)
                {
                    case "wood": m.Wood = Valid($"planks-{top.value}-ud") != null ? top.value : "oak"; break;
                    case "rock": m.Rock = top.value; break;
                    case "metal": m.Metal = top.value; break;
                    case "family": m.Family = top.value; break;
                }
            }

            string joined = "_" + string.Join("_", words) + "_";
            m.Color = ColorNames.FirstOrDefault(c => joined.Contains("_" + c + "_"));
            if (m.Primary == null && m.Color != null) { m.Primary = "color"; m.Word = m.Color; }

            // Style: mossy, cracked, polished, bricks, cobble (several words may combine)
            var styles = words.Select(w => mods.Styles.TryGetValue(w, out var s) ? s : null).Where(s => s != null).ToHashSet();
            if (styles.Contains("mossy")) m.Style = styles.Contains("bricks") ? "mossybricks" : "mossy";
            else if (styles.Contains("cracked")) m.Style = "cracked";
            else if (styles.Contains("polished")) m.Style = "polished";
            else if (styles.Contains("cobble")) m.Style = "cobble";
            else if (styles.Contains("bricks")) m.Style = "bricks";
            else if (m.Primary == "rock") m.Style = top.key != null && GenericRocks.Contains(top.key) && top.key.StartsWith("cobble") ? "cobble" : "raw";
            return m;
        }

        // -------------------------------------------------------------------------------------------- searching

        string GuessWords(Parsed p, List<string> words, int minScore)
        {
            var tokens = new List<string>();
            var must = new List<string>();
            foreach (var w in words)
            {
                if (TokenSynonyms.TryGetValue(w, out var syn)) { if (syn != null) { tokens.Add(syn); must.Add(syn); } continue; }
                tokens.Add(w);
            }
            if (p.Get("facing") is string f) tokens.Add(f);
            return GuessTokens(tokens.ToArray(), must.ToArray(), minScore);
        }

        /// <summary>The chosen profile's preferred Vintage Story mods for a shape: the best block there, or null.</summary>
        MapResult Prefer(string key, Parsed p, Mat m)
        {
            if (profile == null || !profile.Prefer.TryGetValue(key, out var pf) || pf.mods.Count == 0) return null;
            var wanted = new[] { m.Wood, m.Rock, m.Metal, m.Color != null ? Clay(m) : null, Facing(p), StairHalf(p), "free" }.Where(x => x != null).ToArray();
            foreach (var mod in pf.mods)
            {
                string best = null; double bestScore = double.MinValue;
                foreach (var (code, toks) in registry)
                {
                    if (!code.StartsWith(mod + ":", StringComparison.Ordinal)) continue;
                    if (!pf.must.All(w => toks.Any(t => t.Contains(w)))) continue;
                    double s = wanted.Sum(w => toks.Contains(w) ? 3 : 0) - 0.1 * toks.Length;
                    if (s > bestScore) { bestScore = s; best = code; }
                }
                if (best != null) return R(best, "mod", "profile");
            }
            return null;
        }
    }
}
