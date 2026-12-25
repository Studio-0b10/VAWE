using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Vawe
{
    /// <summary>
    /// Block names as people type them after a // command: "stone", "50%stone,50%cobblestone", "hand", "rock-*",
    /// "minecraft:oak_planks", a number from //distr or a full Vintage Story code. The result is always written with full codes, so a job that
    /// carries on after a restart means the same thing.
    /// </summary>
    public partial class VaweSystem
    {
        static readonly Dictionary<string, string> BlockAliases = new Dictionary<string, string>
        {
            ["none"] = "air", ["stone"] = "rock-granite", ["rock"] = "rock-granite",
            ["dirt"] = "soil-medium-none", ["soil"] = "soil-medium-none", ["grass"] = "soil-medium-normal", ["grass_block"] = "soil-medium-normal",
            ["water"] = "water-still-7", ["saltwater"] = "saltwater-still-7", ["lava"] = "lava-still-7",
            ["snow_block"] = "snowblock", ["snow"] = "snowlayer-1", ["ice"] = "lakeice", ["packed_ice"] = "glacierice", ["blue_ice"] = "glacierice",
            ["sand"] = "sand-granite", ["gravel"] = "gravel-granite", ["cobble"] = "cobblestone-granite", ["cobblestone"] = "cobblestone-granite",
        };

        static readonly Dictionary<string, string> MaskAliases = new Dictionary<string, string>
        {
            ["none"] = "air", ["stone"] = "rock-*", ["rock"] = "rock-*", ["dirt"] = "soil-*", ["soil"] = "soil-*", ["grass"] = "soil-*-normal,soil-*-sparse,soil-*-verysparse",
            ["grass_block"] = "soil-*-normal,soil-*-sparse,soil-*-verysparse", ["water"] = "water-*,saltwater-*,boilingwater-*", ["lava"] = "lava-*", ["snow"] = "snowlayer-*", ["snow_block"] = "snowblock",
            ["ice"] = "lakeice,glacierice", ["logs"] = "log-*", ["log"] = "log-*", ["leaves"] = "leaves-*,leavesbranchy-*", ["planks"] = "planks-*",
        };

        static readonly string[] MaskWords = { "air", "solid", "existing", "any", "surface", "exposed", "liquid" };

        Mc.McMapper mcNames;

        /// <summary>What the Minecraft import makes of a Minecraft block name, or null when it only guesses.</summary>
        string FromMinecraft(string name)
        {
            try
            {
                if (mcNames == null)
                {
                    var world = sapi.World;
                    mcNames = new Mc.McMapper(c => world.GetBlock(new AssetLocation(c)) != null,
                        c => { var b = world.GetBlock(new AssetLocation(c)); return b != null && b.SideSolid.All && !b.ForFluidsLayer; },
                        world.Blocks.Where(b => b?.Code != null).Select(b => b.Code.ToString()).ToList(), Mc.McImport.LoadConfig(sapi));
                }
                var r = mcNames.Map(name.Contains(':') ? name : "minecraft:" + name);
                return r?.Code != null && r.Source is "list" or "rule" ? r.Code : null;
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] Minecraft name lookup failed: " + e.Message); return null; }
        }

        Block ByCode(string code)
        {
            try { return code.Any(char.IsWhiteSpace) ? null : sapi.World.GetBlock(new AssetLocation(code)); } catch { return null; }
        }

        /// <summary>One name, as the blocks it stands for (several with a *), or null.</summary>
        List<Block> FindBlocks(IPlayer pl, string name, out string error)
        {
            error = null;
            name = name.ToLowerInvariant();
            List<Block> One(Block b) => new List<Block> { b };
            if (name is "hand" or "#hand")
            {
                var held = pl?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
                if (held?.Block != null) return One(held.Block);
                error = pl == null ? "'hand' only works for a player." : "Hold the block you mean in your hand.";
                return null;
            }
            if (name.StartsWith("#") || name.StartsWith("^") || name.StartsWith("*")) { error = $"'{name}' is not one of the patterns VAWE knows. Use block names with commas and percentages, e.g. 70%stone,30%cobblestone, or hand."; return null; }
            var exact = ByCode(name);
            if (exact != null) return One(exact);
            if (BlockAliases.TryGetValue(name.StartsWith("minecraft:") ? name[10..] : name, out var alias) && ByCode(alias) is Block ab) return One(ab);
            if (name.Contains('*'))
            {
                var code = new AssetLocation(name);
                var hits = sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0 && WildcardUtil.Match(code, b.Code)).Take(65).ToList();
                if (hits.Count is > 0 and < 65) return hits;
                error = hits.Count == 0 ? $"No block matches '{name}'." : $"'{name}' matches more than 64 blocks. Be more exact.";
                return null;
            }
            if (ByCode("rock-" + name) is Block rock) return One(rock);
            var mc = FromMinecraft(name);
            if (mc != null && ByCode(mc) is Block mb) return One(mb);
            var kind = KindOf(name);
            if (kind.Count > 0) return One(kind.FirstOrDefault(b => b.Code.Path.Contains("granite")) ?? kind.FirstOrDefault(b => b.Code.Path.Contains("oak")) ?? kind[0]);
            error = $"There is no block called '{name}'.{SimilarBlocks(name)}";
            return null;
        }

        /// <summary>All blocks whose code starts with this name and a dash.</summary>
        List<Block> KindOf(string name)
        {
            var a = new AssetLocation(name);
            return sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0 && b.Code.Path.StartsWith(a.Path + "-") && (b.Code.Domain == a.Domain || !name.Contains(':'))).ToList();
        }

        string SimilarBlocks(string name)
        {
            string path = new AssetLocation(name).Path;
            var near = sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0 && path.Length > 2 && b.Code.Path.Contains(path)).Select(b => b.Code.ToShortString()).OrderBy(c => c.Length).Take(4).ToList();
            if (near.Count == 0)
                near = sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0).Select(b => b.Code.Path.Split('-')[0]).Distinct()
                    .Select(n => (n, d: Edits(path.Split('-')[0], n))).Where(t => t.d <= Math.Max(1, path.Length / 4)).OrderBy(t => t.d).Take(4).Select(t => t.n).ToList();
            return near.Count == 0 ? " Hold the block and type hand instead." : " Did you mean " + string.Join(", ", near) + "?";
        }

        /// <summary>A pattern as typed, rewritten with full codes and every share given. Null and an error when a name is unknown.</summary>
        string ResolvePattern(IPlayer pl, string text, out string error, bool replacing = false)
        {
            if ((text = numbers.Expand(text, replacing ? BlockNumbers.Use.Replace : BlockNumbers.Use.Place, out error)) == null) return null;
            var parts = new List<(double? share, List<Block> blocks, string tail)>();
            foreach (var raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                double? share = null;
                int pc = name.IndexOf('%');
                if (pc > 0)
                {
                    if (!double.TryParse(name[..pc], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !(v >= 0) || double.IsInfinity(v)) { error = $"'{name}' has a bad percentage. Write it like 30%cobblestone."; return null; }
                    share = v; name = name[(pc + 1)..];
                }
                if (name.Length == 0) { error = $"No block given in '{raw}'."; return null; }
                string look = LookOf(pl, ref name, out error);
                if (error != null) return null;
                string tail = look + (name.EndsWith('~') ? "~" : ""); // from a number: see BlockNumbers.Expand
                var blocks = FindBlocks(pl, name.TrimEnd('~'), out error);
                if (blocks == null) return null;
                parts.Add((share, blocks, tail));
            }
            if (parts.Count == 0) { error = "No block given."; return null; }
            if (parts.Count == 1 && parts[0].blocks.Count == 1) return parts[0].blocks[0].Code.ToShortString() + parts[0].tail;
            int open = parts.Count(p => p.share == null);
            double rest = open == 0 ? 0 : Math.Max(0, 100 - parts.Sum(p => p.share ?? 0)) / open;
            if (open > 0 && rest == 0) rest = 1;
            if (parts.Sum(p => p.share ?? rest) <= 0) { error = "The percentages add up to 0."; return null; }
            return string.Join(",", parts.SelectMany(p => p.blocks.Select(b => ((p.share ?? rest) / p.blocks.Count).ToString("0.####", CultureInfo.InvariantCulture) + "%" + b.Code.ToShortString() + p.tail)));
        }

        /// <summary>A mask as typed, rewritten so BlockMask reads it. Separate words must all match, names with commas are alternatives.</summary>
        string ResolveMask(IPlayer pl, string text, out string error)
        {
            if ((text = numbers.Expand(text, BlockNumbers.Use.Mask, out error)) == null) return null;
            var groups = new List<string>();
            foreach (var grp in text.Split(new[] { '&', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var terms = new List<string>();
                foreach (var raw in grp.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string name = raw.Trim().ToLowerInvariant(), sign = "";
                    while (name.Length > 0 && name[0] is '!' or '>' or '<') { sign += name[0]; name = name[1..]; if (name.Length == 0) break; }
                    if (name.StartsWith("#") && name != "#hand") name = name[1..];
                    if (name.Length == 0) { error = $"'{raw}' is not a mask."; return null; }
                    string look = LookOf(pl, ref name, out error);
                    if (error != null) return null;
                    if (look.Length > 0 && name.TrimEnd('~').Length == 0) name = "existing"; // "[material=...]" alone: whatever is made of it
                    // several alternatives cannot stand behind > or <, so those are written out one by one
                    void Add(string codes) { foreach (var c in codes.Split(',')) terms.Add(sign + c + look); }
                    if (name[0] == '%' && double.TryParse(name[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out _) || MaskWords.Contains(name)) { terms.Add(sign + name + look); continue; }
                    if (ByCode(name.TrimEnd('~')) != null) { terms.Add(sign + name.TrimEnd('~') + look + (name.EndsWith('~') ? "~" : "")); continue; }
                    string bare = name.StartsWith("minecraft:") ? name[10..] : name;
                    if (MaskAliases.TryGetValue(bare, out var alias)) { Add(alias); continue; }
                    if (name.Contains('*'))
                    {
                        var code = new AssetLocation(name);
                        if (!sapi.World.Blocks.Any(b => b?.Code != null && WildcardUtil.Match(code, b.Code))) { error = $"No block matches '{name}'."; return null; }
                        terms.Add(sign + name + look); continue;
                    }
                    if (KindOf(name).Count > 0) { terms.Add(sign + name + "-*" + look); continue; }
                    var found = FindBlocks(pl, name, out error);
                    if (found == null) return null;
                    Add(string.Join(",", found.Select(b => b.Code.ToShortString())));
                }
                if (terms.Count > 0) groups.Add(string.Join(",", terms));
            }
            if (groups.Count == 0) { error = "No mask given."; return null; }
            return string.Join("&", groups);
        }

        /// <summary>The "[material=...]" of a typed name, taken off the name. For "hand" it is what the held block is made of. "" = none.</summary>
        string LookOf(IPlayer pl, ref string name, out string error)
        {
            if (!Look.Split(ref name, sapi.World, out var look, out error)) return "";
            string text = look?.Text;
            if (text == null && name is "hand" or "#hand" && pl?.InventoryManager?.ActiveHotbarSlot?.Itemstack is ItemStack held && Look.MayHave(held.Block)) text = Look.Of(held.Attributes);
            return text == null ? "" : "[" + text + "]";
        }

        BlockMask MaskOf(IPlayer pl, string text, out string error)
        {
            string t = ResolveMask(pl, text, out error);
            return t == null ? null : BlockMask.Parse(t, out error);
        }
    }
}
