using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Buildport.Core
{
    /// <summary>What MC2VS knows about one Minecraft mod namespace.</summary>
    public class ModNamespace
    {
        /// <summary>building, variant, neighbor, furniture, decor, light, machine, marker</summary>
        public string kind = "building";
        public string label;
        /// <summary>A shape every block of this mod has unless its name says otherwise (mcwroofs: roof).</summary>
        public string shape;
        /// <summary>Words to ignore in block names (framedblocks: framed).</summary>
        public List<string> strip = new List<string>();
    }

    public class ModPrefer
    {
        public List<string> mods = new List<string>();
        public List<string> must = new List<string>();
    }

    public class ModProfile
    {
        public string _readme;
        /// <summary>Vintage Story mods whose blocks may stand in for a game block of the same code (djmb:clayshingleblock-blue).</summary>
        public List<string> Domains = new List<string>();
        /// <summary>Minecraft color -> clay shingle color, on top of the built-in one.</summary>
        public Dictionary<string, string> ColorClay = new Dictionary<string, string>();
        public Dictionary<string, ModPrefer> Prefer = new Dictionary<string, ModPrefer>();
        public Dictionary<string, string> Blocks = new Dictionary<string, string>();
    }

    public class ModMaterial : Dictionary<string, string> { }

    /// <summary>
    /// The word lists behind modded-block recognition (Data/mod-blocks.json). No Minecraft assets: only names.
    /// </summary>
    public class ModCatalog
    {
        public string _readme;
        public Dictionary<string, ModNamespace> Namespaces = new Dictionary<string, ModNamespace>();
        public Dictionary<string, string> Woods = new Dictionary<string, string>();
        public Dictionary<string, string> Rocks = new Dictionary<string, string>();
        public Dictionary<string, string> Metals = new Dictionary<string, string>();
        public Dictionary<string, string> ColorClay = new Dictionary<string, string>();
        public List<List<string>> Shapes = new List<List<string>>();
        public Dictionary<string, string> Styles = new Dictionary<string, string>();
        public Dictionary<string, ModMaterial> Materials = new Dictionary<string, ModMaterial>();
        public Dictionary<string, string> Blocks = new Dictionary<string, string>();
        public Dictionary<string, ModProfile> Profiles = new Dictionary<string, ModProfile>();

        static readonly JsonSerializerOptions Opts = new JsonSerializerOptions { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        static ModCatalog builtIn;

        /// <summary>The list that ships with MC2VS.</summary>
        public static ModCatalog BuiltIn()
        {
            if (builtIn != null) return builtIn;
            var asm = Assembly.GetExecutingAssembly();
            string res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("mod-blocks.json"));
            if (res == null) return builtIn = new ModCatalog();
            using var s = asm.GetManifestResourceStream(res);
            return builtIn = JsonSerializer.Deserialize<ModCatalog>(s, Opts) ?? new ModCatalog();
        }

        public static ModCatalog Load(string path) => JsonSerializer.Deserialize<ModCatalog>(File.ReadAllText(path), Opts) ?? new ModCatalog();

        public static void SaveBuiltIn(string path)
        {
            var asm = Assembly.GetExecutingAssembly();
            string res = asm.GetManifestResourceNames().First(n => n.EndsWith("mod-blocks.json"));
            using var s = asm.GetManifestResourceStream(res);
            using var f = File.Create(path);
            s.CopyTo(f);
        }

        /// <summary>Adds another catalog's entries on top of this one (the other wins).</summary>
        public ModCatalog Merge(ModCatalog o)
        {
            if (o == null) return this;
            var r = (ModCatalog)MemberwiseClone();
            r.Namespaces = new Dictionary<string, ModNamespace>(Namespaces); foreach (var kv in o.Namespaces) r.Namespaces[kv.Key] = kv.Value;
            r.Woods = Over(Woods, o.Woods); r.Rocks = Over(Rocks, o.Rocks); r.Metals = Over(Metals, o.Metals); r.ColorClay = Over(ColorClay, o.ColorClay);
            r.Styles = Over(Styles, o.Styles); r.Blocks = Over(Blocks, o.Blocks);
            r.Materials = new Dictionary<string, ModMaterial>(Materials); foreach (var kv in o.Materials) r.Materials[kv.Key] = kv.Value;
            r.Profiles = new Dictionary<string, ModProfile>(Profiles); foreach (var kv in o.Profiles) r.Profiles[kv.Key] = kv.Value;
            r.Shapes = o.Shapes.Concat(Shapes).ToList();
            return r;
        }

        static Dictionary<string, string> Over(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            var r = new Dictionary<string, string>(a);
            foreach (var kv in b) r[kv.Key] = kv.Value;
            return r;
        }
    }
}
