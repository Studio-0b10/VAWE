using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Buildport.Core
{
    /// <summary>
    /// Old (1.12 and earlier) mods such as Conquest Reforged 1.12 pack up to 16 different blocks under one name,
    /// told apart only by the number (meta) in the save. The mod's own language file names each one
    /// ("tile.stone_full_6.charlie.name=Red Brick"). MC2VS reads that file from the user's own copy of the mod
    /// at run time and turns e.g. conquest:stone_full_6 meta 2 into conquest:red_brick. Nothing is shipped.
    /// </summary>
    public static class LegacyModNames
    {
        static readonly string[] Nato = { "alpha", "bravo", "charlie", "delta", "echo", "fox", "golf", "hotel", "india", "juliet", "kilo", "lima", "mike", "november", "oscar", "papa" };
        static readonly Dictionary<string, string[]> Variants = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> Single = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static int Count => Variants.Count + Single.Count;

        /// <summary>Loads the block names from a mod .jar (or a folder holding its unpacked assets). Returns how many blocks it named.</summary>
        public static int LoadJar(string path)
        {
            int before = Count;
            if (Directory.Exists(path))
            {
                foreach (var f in Directory.GetFiles(path, "en_us.lang", SearchOption.AllDirectories))
                    Add(Domain(f.Replace('\\', '/')), File.ReadAllText(f));
            }
            else
            {
                using var z = ZipFile.OpenRead(path);
                foreach (var e in z.Entries)
                {
                    if (!e.FullName.EndsWith("lang/en_us.lang", StringComparison.OrdinalIgnoreCase)) continue;
                    using var r = new StreamReader(e.Open(), Encoding.UTF8);
                    Add(Domain(e.FullName), r.ReadToEnd());
                }
            }
            return Count - before;
        }

        static string Domain(string p) { var m = Regex.Match(p, @"assets/([^/]+)/lang/"); return m.Success ? m.Groups[1].Value : "minecraft"; }

        static void Add(string domain, string text)
        {
            foreach (var raw in text.Split('\n'))
            {
                var m = Regex.Match(raw.Trim(), @"^tile\.([a-z0-9_]+)(?:\.([a-z]+))?\.name=(.+)$");
                if (!m.Success) continue;
                string block = domain + ":" + m.Groups[1].Value, v = m.Groups[2].Value, name = m.Groups[3].Value.Trim();
                if (v.Length == 0) { Single[block] = name; continue; }
                int i = Array.IndexOf(Nato, v);
                if (i < 0) continue;
                if (!Variants.TryGetValue(block, out var arr)) Variants[block] = arr = new string[16];
                arr[i] = name;
            }
        }

        /// <summary>The modern-style state for a numbered mod block, or null when the mod's names are not loaded.</summary>
        public static string Resolve(string block, int meta)
        {
            if (!Variants.TryGetValue(block, out var arr))
                return Single.TryGetValue(block, out var one) ? Snake(block, one, Regex.Replace(block.Substring(block.IndexOf(':') + 1), @"_\d+$", "")) : null;
            int n = arr.Count(a => a != null);
            n = n > 8 ? 16 : n > 4 ? 8 : n > 2 ? 4 : n > 1 ? 2 : 1;
            int variant = n == 16 ? meta : n == 8 ? meta & 7 : n == 4 ? meta & 3 : n == 2 ? meta >> 3 : 0;
            string name = arr[variant] ?? arr.FirstOrDefault(a => a != null);
            if (name == null) return null;
            string family = Regex.Replace(block.Substring(block.IndexOf(':') + 1), @"_\d+$", "");
            string id = Snake(block, name, family);
            var props = new List<string>();
            if (family.EndsWith("_stairs")) { props.Add("facing=" + new[] { "east", "west", "south", "north" }[meta & 3]); props.Add("half=" + ((meta & 4) != 0 ? "top" : "bottom")); }
            else if (family.EndsWith("_slab")) props.Add("type=" + ((meta & 8) != 0 ? "top" : "bottom"));
            else if (family.EndsWith("_log")) { int a = meta >> 2; if (a < 3) props.Add("axis=" + new[] { "y", "x", "z" }[a]); }
            else if (family.EndsWith("_layer")) props.Add("layers=" + ((meta & 7) + 1));
            else if (n == 4) props.Add("facing=" + new[] { "south", "west", "north", "east" }[meta >> 2]);
            else if (n == 2 && family.EndsWith("_trapdoormodel")) { props.Add("facing=" + new[] { "north", "south", "west", "east" }[meta & 3]); props.Add("half=" + ((meta & 4) != 0 ? "top" : "bottom")); }
            return props.Count > 0 ? id + "[" + string.Join(",", props) + "]" : id;
        }

        static readonly (string family, string word)[] Shapes =
        {
            ("verticalslab", "vertical_slab"), ("stairs", "stairs"), ("slab", "slab"), ("fencegate", "fence_gate"), ("fence", "fence"),
            ("wall", "wall"), ("pane", "pane"), ("trapdoormodel", "trapdoor"), ("smallpillar", "small_pillar"), ("pillar", "pillar"),
            ("layer", "layer"), ("corner", "corner"), ("carpet", "carpet"),
        };

        static string Snake(string block, string name, string family = null)
        {
            string domain = block.Substring(0, block.IndexOf(':'));
            string s = Regex.Replace(name.ToLowerInvariant().Replace("'", ""), @"[^a-z0-9]+", "_").Trim('_');
            if (family != null && family.StartsWith("plants") && !s.EndsWith("_plant") && !s.Contains("leaves") && !s.Contains("log")) s += "_plant";
            if (family != null && family.Contains("nocollision") && !family.StartsWith("plants") && !s.EndsWith("_decoration")) s += "_decoration"; // hanging and lying bits: no VS block
            if (family != null && family.StartsWith("crop") && !s.EndsWith("_crop")) s += "_crop";
            if (family != null)
                foreach (var (f, w) in Shapes)
                    if (family.EndsWith("_" + f)) { if (!s.Contains(w) && !(w == "vertical_slab" && s.Contains("slab"))) s += "_" + w; break; }
            return domain + ":" + s;
        }
    }
}
