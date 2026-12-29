using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// Some blocks keep their stone, wood, metal or kind inside them instead of in their code: a lantern's metal, a chest's kind,
    /// another mod's pillar that can be of any stone. That part is the block's look. It is written behind the code in square
    /// brackets, "lantern-large-ground[material=copper]" or "crate[type=wood-aged;material=...]", works in every pattern and mask,
    /// and gets its own number from //distr. No mod has to do anything for it: VAWE reads the named texts (LookAttributes in the
    /// settings) from the saved block, and hands them over on an item, the way the game does when a player places one.
    /// </summary>
    public class Look
    {
        public static string[] Keys = { "type", "material", "stone", "wood", "mat", "of", "colour", "color" };

        /// <summary>The settings' list of words, on start and on reload.</summary>
        public static void Use(string attributes) => Keys = (attributes ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(k => k.Trim()).Distinct().ToArray();

        readonly (string key, string value)[] parts;
        public readonly string Text; // "type=wood-aged;material=game:rock-granite", always in the order of Keys

        Look(IEnumerable<(string, string)> parts)
        {
            this.parts = parts.OrderBy(p => Array.IndexOf(Keys, p.Item1)).ToArray();
            Text = string.Join(";", this.parts.Select(p => p.key + "=" + p.value));
        }

        /// <summary>Not a look but a change of what is there (//restone): block, saved data and what hangs on it.</summary>
        internal readonly Restone Change;
        internal Look(Restone change) { Change = change; parts = Array.Empty<(string, string)>(); Text = ""; }

        /// <summary>Just the values, to read.</summary>
        public static string Plain(string text) => string.Join(" ", text.Split(';').Select(p => p[(p.IndexOf('=') + 1)..]).Select(v => v.StartsWith("game:") ? v[5..] : v));

        // ------------------------------------------------------------------ written behind a block code

        static readonly Regex Written = new Regex(@"^([^\[\]]*)\[([^\[\]]*)\](~?)$", RegexOptions.Compiled);

        /// <summary>Takes "[material=...]" off the end of a block name. look stays null when there is none. False: it is written wrong.</summary>
        public static bool Split(ref string name, IWorldAccessor world, out Look look, out string error)
        {
            look = null; error = null;
            if (!name.Contains('[') && !name.Contains(']')) return true;
            var m = Written.Match(name);
            var found = new List<(string, string)>();
            if (m.Success)
                foreach (var part in m.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = part.IndexOf('=');
                    string typed = eq < 0 ? "material" : part[..eq].Trim(), value = part[(eq + 1)..].Trim();
                    string key = Keys.FirstOrDefault(k => k.Equals(typed, StringComparison.OrdinalIgnoreCase)); // the saved word can have capitals
                    if (value.Length == 0 || key == null || found.Any(f => f.Item1 == key)) { found.Clear(); break; }
                    // "rock-granite" is saved as "game:rock-granite"
                    if (!value.Contains(':') && !value.Contains('*') && world?.GetBlock(new AssetLocation(value)) != null) value = "game:" + value;
                    found.Add((key, value));
                }
            if (found.Count == 0) { error = $"'{name}' should look like block-code[material=rock-granite]. Known words: {string.Join(", ", Keys)}."; return false; }
            name = m.Groups[1].Value + m.Groups[3].Value;
            look = new Look(found);
            return true;
        }

        // ------------------------------------------------------------------ on blocks and items

        public static bool MayHave(Block b) => b?.EntityClass != null && Keys.Length > 0;

        static readonly Regex Sayable = new Regex(@"^[^\s,&%~;=\[\]!<>#*]+$", RegexOptions.Compiled);

        /// <summary>The look in a saved block or on an item, or null when it has none (or one that cannot be typed).</summary>
        public static string Of(ITreeAttribute tree)
        {
            if (tree == null) return null;
            string text = null;
            foreach (var key in Keys)
            {
                if ((tree[key] as StringAttribute)?.value is not string v || !Sayable.IsMatch(v)) continue;
                text = (text == null ? "" : text + ";") + key + "=" + v;
            }
            return text;
        }

        public static ITreeAttribute TreeAt(IBlockAccessor acc, BlockPos pos, Block b)
        {
            if (!MayHave(b) || acc.GetBlockEntity(pos) is not BlockEntity be) return null;
            var tree = new TreeAttribute();
            try { be.ToTreeAttributes(tree); } catch { return null; } // a broken one must not stop the job
            return tree;
        }

        public static string At(IBlockAccessor acc, BlockPos pos, Block b) => Of(TreeAt(acc, pos, b));

        /// <summary>True when everything this look names is the same there. What it does not name does not matter.</summary>
        public bool Fits(ITreeAttribute tree) => tree != null && parts.All(p => (tree[p.key] as StringAttribute)?.value is string v && Same(p.value, v));

        static bool Same(string wanted, string there)
        {
            static string Bare(string s) => s.StartsWith("game:", StringComparison.OrdinalIgnoreCase) ? s[5..] : s;
            wanted = Bare(wanted); there = Bare(there);
            if (!wanted.Contains('*')) return wanted.Equals(there, StringComparison.OrdinalIgnoreCase);
            return Regex.IsMatch(there, "^" + Regex.Escape(wanted).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public bool HasWildcard => parts.Any(p => p.value.Contains('*'));

        public void Write(ITreeAttribute tree) { foreach (var (key, value) in parts) tree.SetString(key, value); }

        ItemStack stack;
        /// <summary>The block as an item with this look, as if a player placed it.</summary>
        public ItemStack On(Block b)
        {
            if (stack?.Block == b) return stack;
            stack = new ItemStack(b);
            Write(stack.Attributes);
            return stack;
        }
    }

    /// <summary>What a pattern puts on a spot: a block, and the look it gets there (null = the block's own).</summary>
    public readonly struct Placed
    {
        public readonly Block Block;
        public readonly Look Look;
        public Placed(Block block, Look look) { Block = block; Look = look; }
        public static implicit operator Block(Placed p) => p.Block;
    }
}
