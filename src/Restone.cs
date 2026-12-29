using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// One stone becomes another in every shape at once. A stone is a word in a block's code ("crackedstonebricks-blueslate",
    /// "stonebrickstairs-blueslate-up-north-free"), and a piece that can be of any stone keeps such a code in its saved data: under
    /// "material", in a half of a slab pair, between bars in a longer text. Changing the word wherever it stands is what a player does who
    /// clicks every piece with the new stone, and it needs nothing from the mods the pieces come from. What lies inside a chest stays as it is.
    /// </summary>
    class Restone
    {
        readonly IWorldAccessor world;
        readonly System.Func<string, bool> takes; // which looks of the old stone, by full code
        readonly string from, to;                 // stones, or null for one look into any other
        readonly string oneFrom, oneTo;           // that one look
        readonly Stones stones;
        readonly Dictionary<string, string> known = new Dictionary<string, string>();

        /// <summary>Set to be told of every code met; then nothing changes.</summary>
        public Action<string> Read;
        public string OneLook => oneFrom;

        /// <summary>Looks met that the new stone does not have. Emptied by whoever reads it.</summary>
        public readonly HashSet<string> Missing = new HashSet<string>();

        public Restone(Stones stones, string from, string to, System.Func<string, bool> takes) { this.stones = stones; world = stones.World; this.from = from; this.to = to; this.takes = takes; }
        public Restone(Stones stones, string oneFrom, string oneTo) { this.stones = stones; world = stones.World; this.oneFrom = oneFrom; this.oneTo = oneTo; }

        /// <summary>The new code for this one, or null when it stays.</summary>
        public string Of(string code)
        {
            string full = Stones.Full(code);
            if (Read != null) { Read(full); return null; }
            if (!known.TryGetValue(full, out string now)) known[full] = now = Work(full);
            if (now == "") { Missing.Add(full); return null; }
            return now;
        }

        string Work(string full)
        {
            if (oneFrom != null) return full == oneFrom ? oneTo : null;
            if (stones.In(full) != from || !takes(full)) return null;
            return stones.With(full, from, to)?.Code.ToString() ?? "";
        }

        static readonly Regex Codes = new Regex(@"(?<![\w:/-])(?:[a-z][a-z0-9]*:)?[a-z][\w/-]*(?![\w:/-])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>A saved text with every block code in it changed. Codes stand alone or between other signs.</summary>
        public string Text(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 100000) return s;
            return Codes.Replace(s, m =>
            {
                if (!m.Value.Contains('-') && !m.Value.Contains(':')) return m.Value;
                string now = Of(m.Value);
                if (now == null) return m.Value;
                return m.Value.Contains(':') || !now.StartsWith("game:") ? now : now[5..];
            });
        }

        static readonly string[] Contents = { "inventory", "slots", "contents", "blockCode", "text", "name", "title", "line", "line2" };

        /// <summary>Changes a saved block. True when anything in it was of the old stone.</summary>
        public bool Tree(ITreeAttribute tree, bool chiseled)
        {
            bool any = false;
            foreach (var key in tree.Select(k => k.Key).ToList())
            {
                if (Contents.Contains(key)) continue;
                switch (tree[key])
                {
                    case StringAttribute s:
                        string now = Text(s.value);
                        if (now != s.value) { tree.SetString(key, now); any = true; }
                        break;
                    case ITreeAttribute t: any |= Tree(t, false); break;
                    case StringArrayAttribute a when a.value != null:
                        var texts = a.value.Select(Text).ToArray();
                        if (!texts.SequenceEqual(a.value)) { tree[key] = new StringArrayAttribute(texts); any = true; }
                        break;
                    case IntArrayAttribute i when chiseled && key == "materials" && i.value != null:
                        var ids = i.value.Select(id => world.GetBlock(id) is { Code: not null } b && Of(b.Code.ToString()) is string c ? world.GetBlock(new AssetLocation(c)).BlockId : id).ToArray();
                        if (!ids.SequenceEqual(i.value)) { tree[key] = new IntArrayAttribute(ids); any = true; }
                        break;
                }
            }
            return any;
        }

        public Block Block(Block b) => b?.Code != null && Of(b.Code.ToString()) is string c ? world.GetBlock(new AssetLocation(c)) : null;
    }

    /// <summary>The stones of this game with all its mods: every block rock-something names one.</summary>
    class Stones
    {
        public readonly IWorldAccessor World;
        readonly Dictionary<string, HashSet<string>> words = new Dictionary<string, HashSet<string>>(); // the words of each stone's name, in the game's language
        readonly Dictionary<string, List<Block>> byPath = new Dictionary<string, List<Block>>();
        static readonly HashSet<string> Filler = new HashSet<string> { "rock", "volcanic", "impact" };

        public Stones(IWorldAccessor world)
        {
            World = world;
            foreach (var b in world.Blocks)
            {
                if (b?.Code == null || b.BlockId == 0 || b.IsMissing) continue;
                if (!byPath.TryGetValue(b.Code.Path, out var same)) byPath[b.Code.Path] = same = new List<Block>(1);
                same.Add(b);
                var p = b.Code.Path.Split('-');
                if (p.Length == 2 && p[0] == "rock") words[p[1]] = new HashSet<string>();
            }
            // "redmarble" is Pink marble as rock and Red marble as a wall: both names count
            foreach (var stone in words)
                foreach (var kind in new[] { "rock-", "stonebricks-", "crackedstonebricks-" })
                    if (byPath.TryGetValue(kind + stone.Key, out var of)) stone.Value.UnionWith(WordsOf(NameOf(of[0])));
            // what every wall is called ("ashlar blocks") says nothing about the stone
            foreach (var common in words.Values.SelectMany(w => w).GroupBy(w => w).Where(g => g.Count() > words.Count / 3 && words.Count > 3).Select(g => g.Key).ToList())
                foreach (var w in words.Values) w.Remove(common);
            foreach (var w in words.Values) w.ExceptWith(Filler);
            // the reddest stone of the game does not say so in its name
            if (words.TryGetValue("jasper", out var jasper)) jasper.Add("red");
        }

        public static string Full(string code) => code.Contains(':') ? code : "game:" + code;
        public static string NameOf(Block b) { try { return b.GetHeldItemName(new ItemStack(b)) ?? b.Code.Path; } catch { return b.Code.Path; } }
        static IEnumerable<string> WordsOf(string s) => Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0);

        public Block BlockOf(string code) { try { return World.GetBlock(new AssetLocation(code)); } catch { return null; } }

        /// <summary>The stone in a block code, or null. Sand, gravel, ore and earth of that stone belong to the land, not to a building.</summary>
        public string In(string full)
        {
            string path = full[(full.IndexOf(':') + 1)..];
            string stone = path.Split('-').FirstOrDefault(words.ContainsKey);
            if (stone == null) return null;
            var b = BlockOf(full);
            return b == null || b.BlockMaterial is EnumBlockMaterial.Ore or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel or EnumBlockMaterial.Soil ? null : stone;
        }

        /// <summary>The same block in another stone, from its own mod if that has it, or null.</summary>
        public Block With(string full, string from, string to)
        {
            int c = full.IndexOf(':');
            string path = string.Join("-", full[(c + 1)..].Split('-').Select(t => t == from ? to : t));
            return byPath.TryGetValue(path, out var of) ? of.FirstOrDefault(b => b.Code.Domain == full[..c]) ?? of[0] : null;
        }

        /// <summary>How well a word fits a stone: 3 = its code, 2 = a word of its name, 1 = the start of one, 0 = not at all.</summary>
        public int Fit(string word, string stone)
        {
            if (stone == word) return 3;
            if (words[stone].Contains(word)) return 2;
            return stone.StartsWith(word) || words[stone].Any(w => w.StartsWith(word)) ? 1 : 0;
        }

        /// <summary>Whether all these words fit this look, and at least one of them its stone.</summary>
        public bool Fits(string[] typed, string full, string stone)
        {
            bool ofStone = false;
            HashSet<string> look = null;
            foreach (var w in typed)
            {
                if (Fit(w, stone) > 0) { ofStone = true; continue; }
                look ??= WordsOf(NameOf(BlockOf(full))).Concat(full[(full.IndexOf(':') + 1)..].Split('-')).ToHashSet();
                if (!look.Any(l => l.StartsWith(w))) return false;
            }
            return ofStone;
        }

        /// <summary>The stones these words can mean, only the best fits.</summary>
        public List<string> Named(string[] typed, IEnumerable<string> among)
        {
            if (typed.Length == 1 && words.ContainsKey(typed[0])) return new List<string> { typed[0] };
            var hits = among.Where(s => typed.All(w => Fit(w, s) > 0)).ToList();
            // "green marble" is that one, though other stones have longer names with both words
            var whole = hits.Where(s => words[s].SetEquals(typed) || s == string.Concat(typed)).ToList();
            if (whole.Count == 1) return whole;
            // asked for by color alone: red marble is the color of sand, so "red" is a stone that looks it, first one that says it too
            if (typed.Length == 1 && typed[0] == "red" && hits.Where(s => s != "redmarble").ToList() is { Count: > 0 } red)
                return red.Where(s => s != "jasper").ToList() is { Count: > 0 } said ? said : red;
            return hits;
        }

        public IEnumerable<string> All => words.Keys;
        /// <summary>The stone as its walls are called, "red marble", with the word to type when that is another one.</summary>
        public string Say(string stone)
        {
            var named = new[] { "stonebricks-", "rock-" }.Select(k => byPath.TryGetValue(k + stone, out var of) ? string.Join(" ", NameOf(of[0]).ToLowerInvariant().Split(' ').Where(words[stone].Contains)) : "").FirstOrDefault(n => n != "") ?? stone;
            return named.Replace(" ", "") == stone ? named : $"{named} ({stone})";
        }

        // ------------------------------------------------------------------ one finish in all its shapes

        static readonly string[] Shapes = { "stairs", "slab", "fence", "wall" };
        static readonly HashSet<string> Turned = new HashSet<string> { "north", "east", "south", "west", "up", "down", "ns", "we", "ew", "ud", "n", "e", "s", "w", "free", "snow", "plain" };

        /// <summary>
        /// The finish of a look without its stone, shape and direction: ashlar, its stairs and its slabs are one, cracked ashlar is another.
        /// </summary>
        public string Finish(string full)
        {
            string path = full[(full.IndexOf(':') + 1)..], stone = In(full);
            var t = path.Split('-').Where(p => p != stone && !Turned.Contains(p)).ToArray();
            if (t.Length == 0) return path;
            var shape = Shapes.FirstOrDefault(s => t[0].Length > s.Length && t[0].EndsWith(s));
            string first = shape == null ? t[0] : t[0][..^shape.Length];
            if (first == "rockpolished") first = "polishedrock"; // the game's own two names for one finish
            first = first.TrimEnd('s');
            return shape == null && t.Length > 1 ? first + "-" + string.Join("-", t[1..]) : first;
        }
    }

    public partial class VaweSystem
    {
        Stones stones;
        Stones AllStones => stones ??= new Stones(sapi.World);

        void AddRestoneCommand() => Add("restone", "[old stone] [new stone]", "One stone becomes another in every shape at once: blocks, stairs, slabs, and pieces that keep their stone inside, such as pillars, windows and roofs. //restone blue red changes all blue stone, //restone cracked blue red only the cracked. With one stone, or none, the old one is what you look at, and then the new one is in your hand.", "", OnRestone);

        TextCommandResult OnRestone(TextCommandCallingArgs a, SlashArgs w)
        {
            var region = SelectedRegion(Uid(a));
            if (region == null) return No(MarkFirst);
            string err = BlockLimitError(Unlimited(a.Caller), region.BoxVolume, "That area");
            if (err != null) return No(err);

            var typed = w.Words.Select(x => x.ToLowerInvariant()).ToList();
            int mid = typed.FindIndex(x => x is "to" or "into" or "with" or ">");
            if (mid == 0 || mid == typed.Count - 1 && mid > 0) return null;
            string[] old = (mid > 0 ? typed.Take(mid) : typed.Take(Math.Max(0, typed.Count - 1))).ToArray();
            string[] @new = (mid > 0 ? typed.Skip(mid + 1) : typed.Skip(Math.Max(0, typed.Count - 1))).ToArray();

            var pl = a.Caller.Player as IServerPlayer;
            string oldLook = null, newLook = null;
            if (old.Length == 0)
            {
                if (pl == null) return null;
                var at = LookedAt(pl, 100);
                oldLook = at == null ? null : LookThere(at);
                if (oldLook == null) return No("Look at a block of the old stone, or name both: //restone blue red.");
            }
            else if (old.Length == 1 && (oldLook = LookNamed(a, old[0], out err)) == null && err != null) return No(err);
            if (@new.Length == 0)
            {
                newLook = pl == null ? null : HeldLook(pl);
                if (newLook == null) return No("Hold the new stone in your hand, or name it: //restone red.");
            }
            else if (@new.Length == 1 && (newLook = LookNamed(a, @new[0], out err)) == null && err != null) return No(err);

            // names of two words, "blue green marble": which words belong together shows when it is known what stones there are
            var loose = mid < 0 && newLook == null && oldLook == null && typed.Count > 1 ? typed.ToArray() : null;
            string looked = loose != null && pl != null && LookedAt(pl, 100) is BlockPos there ? LookThere(there) : null;
            return Planned(a, "restone", null, j => PlanRestone(j, region, old, oldLook, @new, newLook, loose, looked));
        }

        /// <summary>A look typed as a block code, a number from //distr or "hand", or null when it is just a word.</summary>
        string LookNamed(TextCommandCallingArgs a, string word, out string error)
        {
            error = null;
            if (word is "hand" or "#hand")
            {
                string held = a.Caller.Player is IServerPlayer pl ? HeldLook(pl) : null;
                if (held == null) error = "Hold the block you mean in your hand.";
                return held;
            }
            bool number = char.IsDigit(word.TrimStart('#').FirstOrDefault());
            if (number)
            {
                word = numbers.Expand(word, BlockNumbers.Use.Mask, out error)?.TrimEnd('~');
                if (word == null) return null;
                if (!Look.Split(ref word, sapi.World, out var look, out error)) return null;
                if (look != null && look.Text.Split(';').Select(p => p[(p.IndexOf('=') + 1)..]).FirstOrDefault(v => AllStones.BlockOf(v) != null) is string inside) return Stones.Full(inside);
            }
            else if (!word.Contains('-') && !word.Contains(':')) return null;
            var b = ByCode(word);
            if (b == null) error = $"There is no block called '{word}'.{SimilarBlocks(word)}";
            return b?.Code.ToString();
        }

        static readonly string[] StoneFirst = { "stone", "material", "mat", "of", "wood" };
        /// <summary>What a piece is made of: the first block named in its saved data, else the block itself.</summary>
        string LookIn(Block b, ITreeAttribute tree)
        {
            if (b?.Code == null || b.BlockId == 0) return null;
            foreach (var key in StoneFirst) if (tree != null && (tree[key] as StringAttribute)?.value is string v && v.Contains('-') && AllStones.BlockOf(v) != null) return Stones.Full(v);
            return b.Code.ToString();
        }
        string LookThere(BlockPos at)
        {
            var acc = sapi.World.BlockAccessor;
            var b = acc.GetBlock(at, BlockLayersAccess.Solid);
            return LookIn(b, SavedAt(acc, at));
        }
        string HeldLook(IServerPlayer pl) => pl.InventoryManager?.ActiveHotbarSlot?.Itemstack is { Block: not null } st ? LookIn(st.Block, st.Attributes) : null;

        static ITreeAttribute SavedAt(IBlockAccessor acc, BlockPos at)
        {
            if (acc.GetBlockEntity(at) is not BlockEntity be) return null;
            var tree = new TreeAttribute();
            try { be.ToTreeAttributes(tree); return tree; } catch { return null; }
        }

        /// <summary>Every block in the area that is there, a slice at a time. False while its chunks are on their way.</summary>
        IEnumerable<bool> EachBlock(Region r, Action<BlockPos, Block> each)
        {
            var acc = sapi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            foreach (var (x1, z1, x2, z2) in Columns(r))
            {
                while (!AreaReady(x1, z1, x2, z2, r.Min.Y)) yield return false;
                for (int x = x1; x <= x2; x++)
                {
                    for (int z = z1; z <= z2; z++)
                        for (int y = r.Min.Y; y <= r.Max.Y; y++)
                        {
                            if (!r.Contains(x, y, z)) continue;
                            pos.SetAndCorrectDimension(x, y, z);
                            var b = acc.GetBlock(pos, BlockLayersAccess.Solid);
                            if (b != null && b.BlockId != 0) each(pos, b);
                        }
                    yield return true;
                }
            }
        }

        /// <summary>Changes one spot, or with "really" false only says whether it would.</summary>
        bool RestoneAt(Restone how, BlockPos pos, bool really)
        {
            var acc = sapi.World.BlockAccessor;
            var old = acc.GetBlock(pos, BlockLayersAccess.Solid);
            var now = how.Block(old);
            var be = acc.GetBlockEntity(pos);
            var tree = SavedAt(acc, pos);
            bool inside = tree != null && how.Tree(tree, be is BlockEntityMicroBlock);
            var decors = acc.GetSubDecors(pos)?.Where(d => d.Value != null && d.Value.BlockId != 0).Select(d => (d.Key, now: how.Block(d.Value))).Where(d => d.now != null).ToList();
            bool any = now != null || inside || decors?.Count > 0;
            if (!any || !really) return any;
            // exchanged, not set anew: a well or a tomb of many blocks would take its other parts along, and moss on it would be gone
            if (now != null) { if (now.EntityClass == old.EntityClass) acc.ExchangeBlock(now.BlockId, pos); else acc.SetBlock(now.BlockId, pos); }
            if (tree != null && (be = acc.GetBlockEntity(pos)) != null)
            {
                tree.SetString("blockCode", be.Block.Code.ToShortString());
                be.FromTreeAttributes(tree, sapi.World);
                be.Pos = pos.Copy();
                be.MarkDirty(true);
            }
            foreach (var (at, b) in decors ?? new()) acc.SetDecor(b, pos, at);
            acc.MarkBlockModified(pos);
            return true;
        }

        IEnumerable<bool> PlanRestone(Job job, Region r, string[] old, string oldLook, string[] @new, string newLook, string[] loose, string looked)
        {
            var all = AllStones;
            // what stones there are, and in which looks
            var acc = sapi.World.BlockAccessor;
            var seen = new Survey(all);
            foreach (bool go in EachBlock(r, (pos, b) => seen.Add(b, SavedAt(acc, pos), acc.GetBlockEntity(pos) is BlockEntityMicroBlock))) yield return go;

            if (loose != null)
            {
                bool There(string[] words) => seen.Looks.Any(l => all.Fits(words, l.Key, l.Value.stone));
                int cut = Enumerable.Range(1, loose.Length - 1).Reverse().FirstOrDefault(k => There(loose[..k]) && all.Named(loose[k..], all.All).Count > 0);
                if (cut > 0) { old = loose[..cut]; @new = loose[cut..]; }
                else if (looked != null && all.In(looked) != null && !There(old) && all.Named(loose, all.All).Count > 0) { oldLook = looked; old = Array.Empty<string>(); @new = loose; }
            }

            Restone how;
            string oldStone = oldLook == null ? null : all.In(oldLook), newStone = newLook == null ? null : all.In(newLook);
            // two looks that are not the same finish: just the one into the other
            if (oldLook != null && newLook != null && (oldStone == null || newStone == null || all.Finish(oldLook) != all.Finish(newLook)))
            {
                if (oldLook == newLook) { job.PlanError = "That is the same block."; yield break; }
                how = new Restone(all, oldLook, newLook);
            }
            else
            {
                System.Func<string, bool> takes;
                if (oldLook != null)
                {
                    if (oldStone == null) { job.PlanError = $"{Stones.NameOf(all.BlockOf(oldLook))} is not stone. Hold the block it should become, and type //restone."; yield break; }
                    string finish = all.Finish(oldLook);
                    takes = c => all.Finish(c) == finish;
                }
                else
                {
                    var hits = seen.Looks.Where(l => all.Fits(old, l.Key, l.Value.stone)).GroupBy(l => l.Value.stone).OrderByDescending(g => g.Sum(l => l.Value.n)).ToList();
                    if (hits.Count > 1 && hits.Where(g => old.Any(w => all.Fit(w, g.Key) == 3)).ToList() is { Count: 1 } exact) hits = exact;
                    string typed = string.Join(" ", old);
                    if (hits.Count == 0)
                    {
                        var stonesThere = seen.Looks.GroupBy(l => l.Value.stone).OrderByDescending(g => g.Sum(l => l.Value.n)).Take(8).Select(g => all.Say(g.Key)).ToList();
                        job.PlanError = $"There is no '{typed}' stone in the selection." + (stonesThere.Count > 0 ? " There is: " + string.Join(", ", stonesThere) + "." : "");
                        yield break;
                    }
                    if (hits.Count > 1) { job.PlanError = $"Which '{typed}' do you mean? In the selection: {string.Join(", ", hits.Take(8).Select(g => $"{all.Say(g.Key)}, {g.Sum(l => l.Value.n):N0} times"))}."; yield break; }
                    oldStone = hits[0].Key;
                    takes = c => all.Fits(old, c, oldStone);
                }
                if (newStone == null)
                {
                    if (newLook != null) { job.PlanError = $"{Stones.NameOf(all.BlockOf(newLook))} is not stone. To change one block into another whatever it is made of, look at the old one, hold the new one and type //restone."; yield break; }
                    var mine = seen.Looks.Where(l => l.Value.stone == oldStone && takes(l.Key)).Select(l => l.Key).ToList();
                    string typed = string.Join(" ", @new);
                    var could = all.Named(@new, all.All.Where(s => s != oldStone));
                    if (could.Count > 1 && could.Where(s => mine.Any(c => all.With(c, oldStone, s) != null)).ToList() is { Count: > 0 } better) could = better;
                    if (could.Count == 0) { job.PlanError = $"No stone is called '{typed}'."; yield break; }
                    if (could.Count > 1) { job.PlanError = $"Which '{typed}'? There is: {string.Join(", ", could.OrderBy(s => s).Take(12).Select(all.Say))}. Type one of these words, e.g. //restone {(old.Length > 0 ? string.Join(" ", old) + " " : "")}{could.OrderBy(s => s).First()}, or hold it in your hand and put 'hand'."; yield break; }
                    newStone = could[0];
                }
                if (newStone == oldStone) { job.PlanError = $"It is {all.Say(oldStone)} already."; yield break; }
                how = new Restone(all, oldStone, newStone, takes);
            }

            var change = new Look(how);
            var stays = new Dictionary<string, int>();
            foreach (bool go in EachBlock(r, (pos, b) =>
            {
                how.Missing.Clear();
                if (RestoneAt(how, pos, false)) Plan(job, pos.X, pos.InternalY, pos.Z, b.BlockId, -1, change);
                foreach (var m in how.Missing) stays[m] = stays.GetValueOrDefault(m) + 1;
            })) yield return go;

            // one look: by its full name. Several: by the stone, with how many looks that were
            var looks = seen.Looks.Keys.Select(l => (old: l, now: how.Of(l))).Where(l => l.now != null).ToList();
            how.Missing.Clear();
            string what = how.OneLook != null || looks.Count == 1
                ? $"{Capital(Stones.NameOf(all.BlockOf(how.OneLook ?? looks[0].old)))} to {Stones.NameOf(all.BlockOf(how.OneLook != null ? newLook : looks[0].now)).ToLowerInvariant()}"
                : $"{Capital(all.Say(oldStone))} to {all.Say(newStone)}, in {looks.Count} kinds of block";
            job.Label = "restone: " + what;
            job.DoneText = what;
            if (stays.Count > 0)
            {
                string left = $"{stays.Values.Sum():N0} time{(stays.Values.Sum() == 1 ? "" : "s")} the old stone stays, because {all.Say(newStone)} has no such block: {string.Join(", ", stays.OrderByDescending(s => s.Value).Take(8).Select(s => $"{Stones.NameOf(all.BlockOf(s.Key))} ({s.Value:N0})"))}{(stays.Count > 8 ? ", ..." : "")}.";
                if (job.PlanCells.Count == 0) job.PlanError = "Nothing changed. " + left; else Tell(job, left);
            }
        }

        /// <summary>Every stone a saved block names, to see whether two of them differ in that.</summary>
        string StonesIn(ITreeAttribute tree, bool chiseled)
        {
            var found = new List<string>();
            new Restone(AllStones, null, null, _ => false) { Read = full => { if (AllStones.In(full) != null) found.Add(full); } }.Tree(tree, chiseled);
            return string.Join(";", found);
        }

        /// <summary>Counts the stones in an area, in blocks and inside pieces.</summary>
        class Survey
        {
            public readonly Dictionary<string, (string stone, int n)> Looks = new Dictionary<string, (string, int)>();
            readonly Restone reader;
            public Survey(Stones all) => reader = new Restone(all, null, null, _ => false) { Read = full => { if (all.In(full) is string s) Looks[full] = (s, (Looks.TryGetValue(full, out var had) ? had.n : 0) + 1); } };
            public void Add(Block b, ITreeAttribute tree, bool chiseled) { reader.Block(b); if (tree != null) reader.Tree(tree, chiseled); }
        }
    }
}
