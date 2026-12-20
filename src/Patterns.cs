using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Vawe
{
    /// <summary>
    /// A weighted block mix, e.g. "rock-granite" or "70%rock-granite,30%cobblestone-granite".
    /// Entries without a % share whatever is left equally.
    /// </summary>
    public class BlockPattern
    {
        public readonly List<Block> Blocks = new List<Block>();
        readonly List<double> cumulative = new List<double>();
        public string Text;

        public static BlockPattern Parse(IWorldAccessor world, string text, out string error)
        {
            error = null;
            var pat = new BlockPattern { Text = text };
            var weights = new List<double?>();
            foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                double? w = null;
                int pc = part.IndexOf('%');
                if (pc > 0)
                {
                    if (!double.TryParse(part[..pc], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v < 0) { error = $"Bad percentage in '{part}'."; return null; }
                    w = v; part = part[(pc + 1)..];
                }
                Block b = world.GetBlock(new AssetLocation(part));
                if (b == null) { error = $"Unknown block '{part}'. Use the full code, e.g. rock-granite."; return null; }
                pat.Blocks.Add(b);
                weights.Add(w);
            }
            if (pat.Blocks.Count == 0) { error = "No block given."; return null; }

            double given = weights.Where(w => w.HasValue).Sum(w => w.Value);
            int unset = weights.Count(w => !w.HasValue);
            double rest = unset > 0 ? Math.Max(0, 100 - given) / unset : 0;
            if (unset > 0 && rest == 0) rest = 1;
            double sum = 0;
            foreach (var w in weights) { sum += w ?? rest; pat.cumulative.Add(sum); }
            if (sum <= 0) { error = "Percentages add up to 0."; return null; }
            for (int i = 0; i < pat.cumulative.Count; i++) pat.cumulative[i] /= sum;
            return pat;
        }

        public Block Pick(Random rnd)
        {
            if (Blocks.Count == 1) return Blocks[0];
            double r = rnd.NextDouble();
            for (int i = 0; i < cumulative.Count; i++) if (r < cumulative[i]) return Blocks[i];
            return Blocks[^1];
        }

        public string Describe() => Text;
    }

    /// <summary>
    /// Which existing blocks a job may touch (like WorldEdit masks).
    ///   rock-*            blocks whose code matches (wildcards allowed, several with commas = any of them)
    ///   !air  !rock-*     anything except these
    ///   air, solid, any   empty space / any block / everything
    ///   surface           a block with air right above it
    ///   exposed           a block touching air on any side
    ///   >X               blocks sitting on X (the block below matches X), e.g. >soil-*
    ///   <X               blocks right under X (the block above matches X)
    ///   a&b               both must match, e.g. rock-*&surface
    /// </summary>
    public class BlockMask
    {
        class Term { public bool Neg; public string Kind; public AssetLocation Code; public BlockMask Sub; }
        readonly List<List<Term>> groups = new List<List<Term>>(); // all groups must match (&)
        public string Text;

        public static BlockMask Parse(string text, out string error)
        {
            error = null;
            var m = new BlockMask { Text = text };
            foreach (string grp in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var terms = new List<Term>();
                foreach (string raw in grp.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string part = raw.Trim().ToLowerInvariant();
                    var t = new Term();
                    if (part.StartsWith("!")) { t.Neg = true; part = part[1..]; }
                    if (part.StartsWith("#")) part = part[1..];
                    if (part.Length == 0) { error = "Empty mask entry in '" + text + "'."; return null; }
                    if (part[0] == '>' || part[0] == '<')
                    {
                        t.Kind = part[0] == '>' ? "on" : "under";
                        t.Sub = Parse(part[1..], out error);
                        if (t.Sub == null) return null;
                    }
                    else if (part is "air" or "solid" or "existing" or "any" or "surface" or "exposed") t.Kind = part == "existing" ? "solid" : part;
                    else { t.Kind = "code"; t.Code = new AssetLocation(part); }
                    terms.Add(t);
                }
                if (terms.Count > 0) m.groups.Add(terms);
            }
            if (m.groups.Count == 0) { error = "Empty mask."; return null; }
            return m;
        }

        /// <summary>Both masks must match. Either may be null.</summary>
        public static BlockMask And(BlockMask a, BlockMask b)
        {
            if (a == null) return b;
            if (b == null) return a;
            var m = new BlockMask { Text = a.Text + "&" + b.Text };
            m.groups.AddRange(a.groups); m.groups.AddRange(b.groups);
            return m;
        }

        static bool IsAir(Block b) => b == null || b.BlockId == 0;

        public bool Matches(IBlockAccessor acc, BlockPos pos) => Matches(acc, pos, acc.GetBlock(pos, BlockLayersAccess.Solid));

        public bool Matches(IBlockAccessor acc, BlockPos pos, Block b)
        {
            foreach (var g in groups) if (!GroupMatches(g, acc, pos, b)) return false;
            return true;
        }

        bool GroupMatches(List<Term> terms, IBlockAccessor acc, BlockPos pos, Block b)
        {
            bool anyPositive = false, hit = false;
            foreach (var t in terms)
            {
                bool m = TermMatches(t, acc, pos, b);
                if (t.Neg) { if (m) return false; }
                else { anyPositive = true; if (m) hit = true; }
            }
            return !anyPositive || hit;
        }

        static bool TermMatches(Term t, IBlockAccessor acc, BlockPos pos, Block b)
        {
            switch (t.Kind)
            {
                case "any": return true;
                case "air": return IsAir(b);
                case "solid": return !IsAir(b);
                case "code": return !IsAir(b) && WildcardUtil.Match(t.Code, b.Code);
                case "surface": return !IsAir(b) && IsAir(acc.GetBlock(pos.UpCopy(), BlockLayersAccess.Solid));
                case "exposed":
                    if (IsAir(b)) return false;
                    foreach (var f in BlockFacing.ALLFACES) if (IsAir(acc.GetBlock(pos.AddCopy(f), BlockLayersAccess.Solid))) return true;
                    return false;
                case "on": { var p = pos.DownCopy(); return t.Sub.Matches(acc, p); }
                case "under": { var p = pos.UpCopy(); return t.Sub.Matches(acc, p); }
            }
            return false;
        }
    }
    /// <summary>
    /// Reads coordinates the way players type them: "~5" = relative to you, "=512000" = absolute world
    /// coordinate, plain "120" = the numbers shown on screen (x/z relative to world spawn, y as is).
    /// </summary>
    public static class Coords
    {
        public static int MapSizeX, MapSizeZ;

        public static bool TryParse(string[] t, int at, Vec3d caller, BlockPos spawnOffset, out BlockPos pos, out string error)
        {
            pos = null; error = null;
            if (t.Length < at + 3) { error = "Need three numbers x y z."; return false; }
            int[] v = new int[3];
            for (int i = 0; i < 3; i++)
            {
                string s = t[at + i];
                double baseV; string num;
                if (s.StartsWith("~"))
                {
                    if (caller == null) { error = "~ only works for a player, use =x =y =z from the console."; return false; }
                    baseV = i == 0 ? caller.X : i == 1 ? caller.Y : caller.Z; num = s[1..];
                }
                else if (s.StartsWith("==")) { baseV = 0; num = s[2..]; } // raw world coordinate, never adjusted
                else if (s.StartsWith("="))
                {
                    num = s[1..];
                    baseV = i == 1 && caller != null ? Dims.Base((int)caller.Y) : 0;
                    // '=' is the game's absolute coordinate (around 512000 on a normal world). A small '=' x or z
                    // (or a negative one) can only be meant as the coordinate shown on screen, so treat it that way.
                    if (i != 1 && double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double raw) && MapSizeX > 0
                        && Math.Abs(raw) < (i == 0 ? MapSizeX : MapSizeZ) / 4)
                        baseV = i == 0 ? spawnOffset.X : spawnOffset.Z;
                }
                else { baseV = i == 0 ? spawnOffset.X : i == 1 ? (caller != null ? Dims.Base((int)caller.Y) : 0) : spawnOffset.Z; num = s; }
                double d = 0;
                if (num.Length > 0 && !double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { error = $"'{s}' is not a coordinate."; return false; }
                // A plain x or z further out than the world reaches is an absolute coordinate typed without '=' (in a realm
                // it would otherwise land half a map away, out of sight).
                if (i != 1 && s[0] != '~' && s[0] != '=' && MapSizeX > 0 && Math.Abs(d) > (i == 0 ? MapSizeX : MapSizeZ) / 2)
                {
                    error = $"{(i == 0 ? "x" : "z")} {s} is a plain number, which means the coordinate shown on screen, but that is further than the world reaches. " +
                            $"For the game's own (absolute) coordinate put = in front: ={s}. In a realm, use the numbers you see on screen there.";
                    return false;
                }
                v[i] = (int)Math.Floor(baseV + d);
            }
            pos = new BlockPos(v[0], v[1], v[2], 0); // y stays internal (other worlds sit above 32768)
            return true;
        }
    }
}
