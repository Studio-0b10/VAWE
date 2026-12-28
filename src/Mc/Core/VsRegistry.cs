using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Buildport.Core
{
    public class VsBlockInfo
    {
        public string Code;          // always with domain, e.g. game:planks-oak-ud
        public bool Cube, Fluid, HasEntity, Hidden, SeeThrough;
        public string Material, DrawType;
    }

    /// <summary>
    /// The list of every block a Vintage Story install knows (game + mods), made by the small "MC2VS block list"
    /// helper mod. Every block the converter writes is checked against it, so nothing gets silently skipped in game.
    /// </summary>
    public class VsRegistry
    {
        public string Name = "";
        public string GameVersion = "";
        public List<string> Mods = new List<string>();
        readonly Dictionary<string, VsBlockInfo> blocks = new Dictionary<string, VsBlockInfo>(StringComparer.Ordinal);

        public int Count => blocks.Count;
        public IEnumerable<string> Codes => blocks.Keys;
        public IEnumerable<VsBlockInfo> Blocks => blocks.Values;

        public static string Full(string code) => code.Contains(':') ? code : "game:" + code;

        public bool Exists(string code) => code != null && blocks.ContainsKey(Full(code));
        public bool IsCube(string code) => code != null && blocks.TryGetValue(Full(code), out var b) && b.Cube;
        public VsBlockInfo Get(string code) => code != null && blocks.TryGetValue(Full(code), out var b) ? b : null;
        public bool HasMod(string modid) => blocks.Keys.Any(k => k.StartsWith(modid + ":", StringComparison.Ordinal));

        public void Add(VsBlockInfo b) { b.Code = Full(b.Code); blocks[b.Code] = b; }

        public static VsRegistry Load(string path)
        {
            var r = Parse(File.ReadAllLines(path));
            if (string.IsNullOrEmpty(r.Name)) r.Name = Path.GetFileNameWithoutExtension(path);
            return r;
        }

        /// <summary>The block list that ships with MC2VS (plain Vintage Story, no mods).</summary>
        public static VsRegistry BuiltIn()
        {
            var asm = Assembly.GetExecutingAssembly();
            string res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("vanilla-blocks.txt"));
            if (res == null) throw new InvalidOperationException("The built-in block list is missing from this build.");
            using var s = asm.GetManifestResourceStream(res);
            using var rd = new StreamReader(s);
            var lines = new List<string>();
            string line;
            while ((line = rd.ReadLine()) != null) lines.Add(line);
            var r = Parse(lines);
            r.Name = "Vintage Story " + r.GameVersion + " (no mods)";
            return r;
        }

        public static VsRegistry Parse(IEnumerable<string> lines)
        {
            var r = new VsRegistry();
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (line.Length == 0) continue;
                if (line.StartsWith("#"))
                {
                    if (line.StartsWith("# game ")) r.GameVersion = line[7..].Trim();
                    else if (line.StartsWith("# mod ")) r.Mods.Add(line[6..].Trim());
                    else if (line.StartsWith("# name ")) r.Name = line[7..].Trim();
                    continue;
                }
                var p = line.Split('\t');
                string flags = p.Length > 1 ? p[1] : "";
                var b = new VsBlockInfo
                {
                    Code = Full(p[0]),
                    Cube = flags.Contains('c'), Fluid = flags.Contains('f'), HasEntity = flags.Contains('e'),
                    Hidden = flags.Contains('h'), SeeThrough = flags.Contains('t'),
                    Material = p.Length > 2 ? p[2] : "", DrawType = p.Length > 3 ? p[3] : "",
                };
                r.Add(b);
            }
            return r;
        }

        /// <summary>Mods in this list that are not plain game content (for the report).</summary>
        public IEnumerable<string> ModDomains => blocks.Keys.Select(k => k[..k.IndexOf(':')]).Where(d => d != "game").Distinct().OrderBy(d => d);
    }
}
