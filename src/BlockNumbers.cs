using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vawe.Cui;

namespace Vawe
{
    /// <summary>
    /// Numbers to type instead of block codes. Every block has a full number from 10000 up, and a block that a list
    /// (//distr) has shown also gets the next short one: 001, 002, ... Below 10000 is always short, from 10000 always full,
    /// so one number can never mean two blocks. The ways one block can face, open, grow or pile up are its variants:
    /// 003:1, 003:2, ... A block that keeps its stone, metal or kind inside it (see Looks.cs) has a short number for each one a
    /// list has shown; its full number means all of them. A number is never given away again, not even when its block's mod is gone. Other worlds have other numbers.
    /// </summary>
    public class BlockNumbers
    {
        public const int FirstFull = 10000;
        public enum Use { Mask, Place, Replace }

        /// <summary>One numbered block with its variants, in the order of their numbers. Name is the code without the parts that differ.</summary>
        public class Family
        {
            public string Name;
            public List<string> Codes = new List<string>();
            internal List<Block> Blocks;      // the ones in this game, missing mods' placeholders left out
            internal HashSet<int> Ids;        // placeholders too
        }

        readonly List<string> shorts = new List<string>(); // [0] = 001, a family's name, with its look behind it: "game:lantern-*[material=copper]"
        readonly List<Family> full = new List<Family>();   // [0] = 10000
        readonly Dictionary<string, int> shortOf = new Dictionary<string, int>(), fullOf = new Dictionary<string, int>(); // by name
        readonly Dictionary<string, (Family family, int variant)> byCode = new Dictionary<string, (Family, int)>();
        readonly IWorldAccessor world;

        public BlockNumbers(IWorldAccessor world) { this.world = world; }

        public int ShortCount => shorts.Count;
        public int FullCount => full.Count;
        public int BlockCount => byCode.Count;
        public IReadOnlyList<string> Shorts => shorts;
        public IReadOnlyList<Family> Full => full;
        /// <summary>One line per family for the save: name, then its codes.</summary>
        public IEnumerable<string> FullLines => full.Select(f => f.Name + "\t" + string.Join("\t", f.Codes));

        static string Key(Block b) => b.Code.ToShortString();
        static bool Counts(Block b) => b?.Code != null && b.BlockId != 0 && !b.IsMissing;

        // ------------------------------------------------------------------ what is a variant and what is a block of its own

        // Which way it faces, sits or joins; open, lit or under snow; how high, how grown, how many. Stone, wood, colour,
        // shape, wear and the grass on soil stay blocks of their own. A part of the code only counts when all its values do.
        static readonly Regex Way = new Regex("^(north|east|south|west|northeast|northwest|southeast|southwest|up|down|left|right|horizontal|vertical|hor|ver|ground|f?[neswudg]{1,6}|ud-[nesw]|nwse|none|empty|0)$");
        static readonly Regex SureWay = new Regex("^(north|east|south|west|up|down|left|right|horizontal|vertical|hor|ver|[neswud]|ns|we|ew|ud|ne|nw|nwse)$");
        static readonly Regex Hand = new Regex("^(l|r|fl|fr|bl|br)$");
        static readonly Regex Condition = new Regex("^(open|opened|closed|lit|unlit|extinct|burnedout|free|snow|snow2|snow3|water|ice|land|head|feet|foot)$");
        static readonly HashSet<string> AlwaysVariant = new HashSet<string> { "layer", "height", "flow", "stage", "quantity", "amount", "candles", "coverage", "burnstate", "half", "flip", "dx", "dy", "dz" };

        Dictionary<(string start, string part), bool> variantParts;

        /// <summary>The code up to its variant parts, or null when the code is not simply built up from them.</summary>
        static string Start(Block b)
        {
            if (b.Variant == null || b.Variant.Count == 0) return null;
            string code = Key(b), end = "-" + string.Join("-", b.Variant.Select(v => v.Value));
            return code.EndsWith(end) && code.Length > end.Length ? code[..^end.Length] : null;
        }

        bool IsVariantPart(string start, string part)
        {
            if (variantParts == null)
            {
                var values = new Dictionary<(string, string), HashSet<string>>();
                foreach (var b in world.Blocks)
                {
                    if (!Counts(b) || Start(b) is not string st) continue;
                    foreach (var v in b.Variant)
                    {
                        if (!values.TryGetValue((st, v.Key), out var set)) values[(st, v.Key)] = set = new HashSet<string>();
                        set.Add(v.Value);
                    }
                }
                variantParts = values.ToDictionary(kv => kv.Key, kv => AlwaysVariant.Contains(kv.Key.Item2)
                    || kv.Value.All(x => Way.IsMatch(x)) && kv.Value.Any(x => SureWay.IsMatch(x))
                    || kv.Value.All(x => Hand.IsMatch(x)) || kv.Value.All(x => Condition.IsMatch(x)));
            }
            return variantParts.TryGetValue((start, part), out bool yes) && yes;
        }

        string NameOf(Block b)
        {
            string start = Start(b);
            return start == null ? Key(b) : start + string.Concat(b.Variant.Select(v => IsVariantPart(start, v.Key) ? "-*" : "-" + v.Value));
        }

        // ------------------------------------------------------------------ handing out

        /// <summary>Takes over saved numbers. What is already here stays as it is; a longer list adds to it.</summary>
        public void Take(IReadOnlyList<string> savedShorts, IReadOnlyList<string> savedFull)
        {
            for (int i = shorts.Count; i < savedShorts.Count && i < FirstFull - 1; i++) { shorts.Add(savedShorts[i]); shortOf.TryAdd(savedShorts[i], i + 1); }
            for (int i = 0; i < savedFull.Count; i++)
            {
                var t = savedFull[i].Split('\t');
                if (i >= full.Count) { full.Add(new Family { Name = t[0] }); fullOf.TryAdd(t[0], FirstFull + i); }
                if (full[i].Name != t[0]) continue;
                foreach (var code in t.Skip(1 + full[i].Codes.Count)) AddCode(full[i], code);
            }
        }

        void AddCode(Family f, string code)
        {
            f.Codes.Add(code);
            byCode.TryAdd(code, (f, f.Codes.Count));
        }

        /// <summary>A number for every block that has none yet (all of them in a new world, later the new mods' blocks).</summary>
        public void NumberAll()
        {
            // the variant you get from the Creative menu is :1, and that is also what a number without a variant places
            var fresh = world.Blocks.Where(b => Counts(b) && !byCode.ContainsKey(Key(b)))
                .Select(b => (name: NameOf(b), rank: b.CreativeInventoryTabs?.Length > 0 || b.Code.Path.EndsWith("-still-7") ? 0 : 1, block: b))
                .OrderBy(x => x.name, StringComparer.Ordinal).ThenBy(x => x.rank).ThenBy(x => x.block.BlockId).ToList();
            foreach (var (name, _, b) in fresh)
            {
                if (byCode.ContainsKey(Key(b))) continue;
                if (!fullOf.TryGetValue(name, out int n)) { fullOf[name] = n = FirstFull + full.Count; full.Add(new Family { Name = name }); }
                AddCode(full[n - FirstFull], Key(b));
            }
        }

        static string Named(Family f, string look) => look == null ? f.Name : f.Name + "[" + look + "]";

        /// <summary>Short numbers for these blocks, in this order. Returns the blocks (all variants) and the looks that got a new one.</summary>
        public (List<Block> blocks, List<(Family family, string look)> looks) Shorten(IEnumerable<(Block block, string look)> found)
        {
            var fresh = new List<Block>();
            var looks = new List<(Family, string)>();
            foreach (var (b, look) in found)
            {
                if (FamilyOf(b) is not Family f || shorts.Count >= FirstFull - 1 || !shortOf.TryAdd(Named(f, look), shorts.Count + 1)) continue;
                shorts.Add(Named(f, look));
                if (look == null) fresh.AddRange(BlocksOf(f)); else looks.Add((f, look));
            }
            return (fresh, looks);
        }

        /// <summary>Every look that has a number.</summary>
        public IEnumerable<(Family family, string look, int number)> Looks()
        {
            for (int i = 0; i < shorts.Count; i++)
                if (Parted(shorts[i]) is (Family f, string look) && look != null) yield return (f, look, i + 1);
        }

        (Family family, string look) Parted(string name)
        {
            int at = name.IndexOf('[');
            return fullOf.TryGetValue(at < 0 ? name : name[..at], out int n) ? (full[n - FirstFull], at < 0 ? null : name[(at + 1)..^1]) : (null, null);
        }

        // ------------------------------------------------------------------ looking up

        public Family FamilyOf(Block b) => b?.Code != null && byCode.TryGetValue(Key(b), out var x) ? x.family : null;

        /// <summary>A family's blocks in this game, in the order of their variant numbers.</summary>
        public List<Block> BlocksOf(Family f)
        {
            if (f.Blocks == null)
            {
                var all = f.Codes.Select(c => world.GetBlock(new AssetLocation(c))).Where(b => b != null).ToList();
                f.Ids = all.Select(b => b.BlockId).ToHashSet();
                f.Blocks = all.Where(b => !b.IsMissing).ToList();
            }
            return f.Blocks;
        }

        public HashSet<int> IdsOf(Block b)
        {
            var f = FamilyOf(b);
            if (f == null) return new HashSet<int> { b.BlockId };
            BlocksOf(f);
            return f.Ids;
        }

        /// <summary>The number to show for a family: its short one if it has one.</summary>
        public int Of(Family f) => shortOf.TryGetValue(f.Name, out int n) || fullOf.TryGetValue(f.Name, out n) ? n : -1;
        /// <summary>The number of a family in one look, or the family's own when that look has none.</summary>
        public int Of(Family f, string look) => look != null && shortOf.TryGetValue(Named(f, look), out int n) ? n : Of(f);
        public int ShortOf(Family f) => shortOf.TryGetValue(f.Name, out int n) ? n : -1;

        /// <summary>The number and variant to show for a block. Number 0 = air, -1 = none. Variant 0 = it has no variants.</summary>
        public (int number, int variant) Of(Block b) => b == null || b.BlockId == 0 ? (0, 0)
            : b.Code == null || !byCode.TryGetValue(Key(b), out var x) ? (-1, 0) : (Of(x.family), x.family.Codes.Count > 1 ? x.variant : 0);

        public static string Show(int n, int variant = 0) => n < 0 ? "-" : n.ToString("000") + (variant > 0 ? ":" + variant : "");
        public string Show(Block b) { var (n, v) = Of(b); return Show(n, v); }
        /// <summary>A family's name to read: the code without its variant parts, and what it is made of.</summary>
        public static string Plain(Family f, string look = null) => f.Name.Replace("-*", "") + (look == null ? "" : "  " + Look.Plain(look));

        // ------------------------------------------------------------------ typed

        // a number standing where a block name goes: not the 70 of "70%012", not the 50 of the mask "%50", no part of a name
        static readonly Regex Numbered = new Regex(@"(?<=^|[,&\s!<>]|[\d.]%)#?([0-9]+)(?:[:-]([0-9]+))?(?=$|[,&\s\[])", RegexOptions.Compiled);

        Family ByNumber(string digits, out string look)
        {
            look = null;
            if (!int.TryParse(digits, out int n) || n <= 0) return null;
            if (n >= FirstFull) return n - FirstFull < full.Count ? full[n - FirstFull] : null;
            if (n > shorts.Count) return null;
            (var f, look) = Parted(shorts[n - 1]);
            return f;
        }

        /// <summary>The family a typed number (with or without a variant) stands for, or null.</summary>
        public Family Find(string typed, out string look)
        {
            var m = Numbered.Match(typed);
            look = null;
            return m.Success && m.Length == typed.Length ? ByNumber(m.Groups[1].Value, out look) : null;
        }

        /// <summary>
        /// A pattern or mask with its numbers written out as block codes. A number without a variant becomes "code~" where it
        /// stands for the whole family: any variant in a mask, and in a replace the variant most like the block it replaces.
        /// Null and an error when a number means nothing here.
        /// </summary>
        public string Expand(string text, Use use, out string error)
        {
            string err = null;
            string s = Numbered.Replace(text, m =>
            {
                string typed = m.Value.TrimStart('#'), number = m.Groups[1].Value;
                if (number.All(c => c == '0') && !m.Groups[2].Success) return "air";
                var f = ByNumber(number, out string look);
                string made = look == null ? "" : "[" + look + "]";
                if (f == null)
                {
                    err ??= $"No block has the number {number} in this world. //distr gives the blocks in your selection short numbers, //blocklist finds any block's number.";
                    return m.Value;
                }
                string gone = $"Number {typed} is {Plain(f, look)}, and that block is not in the game any more.";
                if (m.Groups[2].Success)
                {
                    if (!int.TryParse(m.Groups[2].Value, out int v) || v < 1 || v > f.Codes.Count)
                    {
                        err ??= $"There is no {typed}. " + (f.Codes.Count == 1 ? $"{Plain(f)} has no variants, so just {number}." : $"{Plain(f)} goes from {number}:1 to {number}:{f.Codes.Count}. //blocklist {number} lists them.");
                        return m.Value;
                    }
                    var b = world.GetBlock(new AssetLocation(f.Codes[v - 1]));
                    if (b == null || use != Use.Mask && b.IsMissing) err ??= gone;
                    return f.Codes[v - 1] + made;
                }
                var there = BlocksOf(f);
                if (use != Use.Mask && there.Count == 0 || f.Ids.Count == 0) { err ??= gone; return m.Value; }
                string code = there.Count > 0 ? Key(there[0]) : f.Codes.First(c => world.GetBlock(new AssetLocation(c)) != null);
                return code + made + (f.Codes.Count > 1 && use != Use.Place ? "~" : "");
            });
            error = err;
            return err == null ? s : null;
        }

        // ------------------------------------------------------------------ keeping the way a block faces

        readonly Dictionary<(int, int), Block> fits = new Dictionary<(int, int), Block>();

        /// <summary>The variant of "wanted" most like the block it replaces: facing, half, open, height. Its first one when they share nothing.</summary>
        public Block Fit(Block wanted, Block old)
        {
            if (old == null || old.BlockId == 0 || FamilyOf(wanted) is not Family f) return wanted;
            if (fits.TryGetValue((wanted.BlockId, old.BlockId), out var fit)) return fit;
            fit = wanted;
            int best = 0;
            if (FamilyOf(old) == f) fit = old;
            else if (old.Variant != null)
                foreach (var b in BlocksOf(f))
                {
                    if (Start(b) is not string start) continue;
                    int score = b.Variant.Where(v => IsVariantPart(start, v.Key)).Sum(v => Alike(v.Key, v.Value, old));
                    if (score > best) { best = score; fit = b; }
                }
            return fits[(wanted.BlockId, old.BlockId)] = fit;
        }

        static readonly Dictionary<string, string> SameWay = new Dictionary<string, string> { ["n"] = "north", ["e"] = "east", ["s"] = "south", ["w"] = "west", ["u"] = "up", ["d"] = "down", ["ew"] = "we", ["open"] = "opened", ["l"] = "left", ["r"] = "right" };
        static string Norm(string v) => SameWay.TryGetValue(v, out var w) ? w : v;

        static int Alike(string part, string value, Block old)
        {
            string v = Norm(value);
            if (old.Variant[part] is string same && Norm(same) == v) return 8;
            int n = 0;
            foreach (var o in old.Variant)
            {
                string w = Norm(o.Value);
                if (w == v && !int.TryParse(v, out _)) n = Math.Max(n, 4);
                else if (OnAxis(v, w) || OnAxis(w, v)) n = Math.Max(n, 1);
            }
            return n;
        }

        static bool OnAxis(string axis, string way) => axis switch { "ns" => way is "north" or "south", "we" => way is "east" or "west", "ud" => way is "up" or "down", _ => false };
    }

    public partial class VaweSystem
    {
        BlockNumbers numbers;
        class BlockTally { public List<(BlockNumbers.Family family, string look, string code, long count, List<int> variants)> Rows; public long Total; public int JobId; }
        readonly Dictionary<string, BlockTally> lastTally = new Dictionary<string, BlockTally>(); // per player: what their last //distr found
        const int TallyRows = 40;
        const string ShortsKey = "vawe-numbers-short", FullKey = "vawe-numbers-full";

        string NumbersFile(string kind) => Path.Combine(sapi.GetOrCreateDataPath("VaweNumbers"), Safe(sapi.World.SavegameIdentifier) + $"-{kind}.txt");

        /// <summary>
        /// The numbers are in the savegame, so they go where the world goes. They are also in a file that is written at once:
        /// after a crash the savegame is some minutes old, and a number somebody has already seen must not go to another block.
        /// </summary>
        void StartNumbers()
        {
            numbers = new BlockNumbers(sapi.World);
            List<string> Saved(string key)
            {
                var data = sapi.WorldManager.SaveGame.GetData(key);
                return data == null ? new List<string>() : Encoding.UTF8.GetString(Unzip(data)).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            List<string> Filed(string kind)
            {
                string f = NumbersFile(kind);
                return File.Exists(f) ? File.ReadAllText(f).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToList() : new List<string>();
            }
            numbers.Take(Saved(ShortsKey), Saved(FullKey));
            try { numbers.Take(Filed("short"), Filed("full")); }
            catch (Exception e) { sapi.Logger.Warning("[vawe] could not read the block number file: " + e.Message); }
            numbers.NumberAll();
            SaveNumbers(true);
            BlockPattern.Numbers = numbers;
            Mirrors.Forget();
            sapi.Logger.Notification($"[vawe] {numbers.FullCount:N0} blocks ({numbers.BlockCount:N0} with their variants) have a number, {numbers.ShortCount:N0} of them a short one.");
        }

        void SaveNumbers(bool all)
        {
            void Save(string key, string kind, IEnumerable<string> lines)
            {
                string text = string.Join("\n", lines);
                sapi.WorldManager.SaveGame.StoreData(key, Zip(Encoding.UTF8.GetBytes(text)));
                try
                {
                    string f = NumbersFile(kind);
                    File.WriteAllText(f + ".tmp", text);
                    File.Move(f + ".tmp", f, true);
                }
                catch (Exception e) { sapi.Logger.Warning("[vawe] could not write the block number file: " + e.Message); }
            }
            Save(ShortsKey, "short", numbers.Shorts);
            if (all) Save(FullKey, "full", numbers.FullLines);
        }

        static byte[] Zip(byte[] data)
        {
            using var ms = new MemoryStream();
            using (var z = new GZipStream(ms, CompressionLevel.Fastest)) z.Write(data);
            return ms.ToArray();
        }

        static byte[] Unzip(byte[] data)
        {
            using var z = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            z.CopyTo(ms);
            return ms.ToArray();
        }

        // ------------------------------------------------------------------ the list of a scan

        string DistrText(Job job)
        {
            var rows = job.Distr.Select(kv => (block: sapi.World.GetBlock(kv.Key.id), look: kv.Key.look, count: kv.Value))
                .GroupBy(x => (name: numbers.FamilyOf(x.block)?.Name ?? (x.block == null || x.block.BlockId == 0 ? "air" : x.block.Code?.ToShortString() ?? "unknown block"), x.look))
                .Select(g => (family: numbers.FamilyOf(g.First().block), g.Key.look, code: g.Key.name, count: g.Sum(x => x.count), variants: g.Select(x => numbers.Of(x.block).variant).Where(v => v > 0).OrderBy(v => v).ToList()))
                .OrderByDescending(x => x.count).ToList();
            var fresh = numbers.Shorten(rows.Where(x => x.family != null).Select(x => (numbers.BlocksOf(x.family).FirstOrDefault(), x.look)));
            if (fresh.blocks.Count > 0 || fresh.looks.Count > 0)
            {
                SaveNumbers(false);
                foreach (var uid in cuiClients.Keys) SendNumbers(sapi.World.PlayerByUid(uid) as IServerPlayer, fresh);
            }
            var t = new BlockTally { Rows = rows, Total = job.Counted, JobId = job.Id };
            lastTally[job.OwnerUid ?? "console"] = t;
            return TallyText(t, 1);
        }

        string TallyText(BlockTally t, int page)
        {
            int pages = Math.Max(1, (t.Rows.Count + TallyRows - 1) / TallyRows);
            page = Math.Clamp(page, 1, pages);
            var sb = new StringBuilder($"Blocks in job #{t.JobId} ({t.Total:N0} matched, {t.Rows.Count:N0} kinds):");
            foreach (var (f, look, code, n, variants) in t.Rows.Skip((page - 1) * TallyRows).Take(TallyRows))
            {
                sb.Append($"\n{BlockNumbers.Show(f != null ? numbers.Of(f, look) : code == "air" ? 0 : -1)}  {n:N0}  {100.0 * n / Math.Max(1, t.Total):0.0}%  {(f != null ? BlockNumbers.Plain(f, look) : code)}");
                if (variants.Count > 0) sb.Append("  " + string.Join(" ", variants.Take(8).Select(v => ":" + v)) + (variants.Count > 8 ? " ..." : ""));
            }
            if (pages > 1) sb.Append($"\nPage {page} of {pages}." + (page < pages ? $" //distr {page + 1} shows the next one." : ""));
            return sb.ToString();
        }

        TextCommandResult OnDistr(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count == 0) return SelectedRegion(Uid(a)) == null ? No(MarkFirst) : Edit(a, null, () => FillCore(a, null, null, null, 0, true));
            if (w.Count > 1 || !Int(w[0], out int page) || page < 1) return null;
            return lastTally.TryGetValue(Uid(a), out var t) ? Ok(TallyText(t, page)) : No("Type //distr first: it lists what the selection is made of.");
        }

        // ------------------------------------------------------------------ //replace 003 036 20%

        static readonly Regex ShareAtEnd = new Regex(@"^(.+?)[,\s]+(\d+(?:\.\d+)?)%$");

        TextCommandResult OnReplace(TextCommandCallingArgs a, SlashArgs w)
        {
            string text = string.Join(" ", w.Words);
            double? share = null;
            var m = ShareAtEnd.Match(text);
            if (m.Success)
            {
                share = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (share <= 0 || share > 100) return No("The share at the end goes from above 0% to 100%, e.g. //replace 003 036 20%.");
                text = m.Groups[1].Value;
            }
            var t = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (t.Count == 3 && t[1].Equals("with", StringComparison.OrdinalIgnoreCase)) t.RemoveAt(1);
            if (t.Count is < 1 or > 2) return null;
            return FillSelection(a, t[^1], t.Count == 2 ? t[0] : "existing", 0, share == null ? "Replaced with" : $"Replaced {m.Groups[2].Value}% with", share, true);
        }

        // ------------------------------------------------------------------ //blocklist

        class ListPrint { public string Uid; public int Next; public StringBuilder Text = new StringBuilder("Number,Short number,Variant,Name,Code\r\n0,,,Air,air\r\n"); public long Listener; }
        ListPrint printing;

        TextCommandResult OnBlockList(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count > 0) return FindNumbers(string.Join(" ", w.Words));
            if (printing != null) return No("A block list is already being written. Try again in a moment.");
            // block names are slow to look up and there can be tens of thousands, so a little per tick
            var p = printing = new ListPrint { Uid = Uid(a) };
            p.Listener = sapi.Event.RegisterGameTickListener(_ => PrintSome(p), 20);
            return Ok($"Writing the numbers of all {numbers.FullCount:N0} blocks to a file...");
        }

        TextCommandResult FindNumbers(string text)
        {
            var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            List<string> hits;
            if (words.Length == 1 && char.IsDigit(words[0].TrimStart('#').FirstOrDefault()))
            {
                if (numbers.Expand(words[0], BlockNumbers.Use.Mask, out string e) == null) return No(e);
                if (numbers.Find(words[0], out string look) is not BlockNumbers.Family f) return Ok("000  air");
                string made = look == null ? "" : "[" + look + "]";
                hits = f.Codes.Where(c => !words[0].Contains(':') && !words[0].Contains('-') || c + made == numbers.Expand(words[0], BlockNumbers.Use.Mask, out _))
                    .Select(c => $"{BlockNumbers.Show(numbers.Of(f, look), f.Codes.Count > 1 ? f.Codes.IndexOf(c) + 1 : 0)}  {c}{made}").ToList();
                if (look == null) hits.AddRange(numbers.Looks().Where(l => l.family == f).Select(l => $"{BlockNumbers.Show(l.number)}  {BlockNumbers.Plain(f, l.look)}"));
            }
            else hits = numbers.Looks().Where(l => words.All((l.family.Name + " " + l.look).ToLowerInvariant().Contains)).Select(l => $"{BlockNumbers.Show(l.number)}  {BlockNumbers.Plain(l.family, l.look)}")
                    .Concat(numbers.Full.Where(f => numbers.BlocksOf(f).Any(b => words.All(b.Code.ToShortString().Contains))).OrderBy(f => f.Name.Length)
                    .Select(f => $"{BlockNumbers.Show(numbers.Of(f))}  {BlockNumbers.Plain(f)}{(f.Codes.Count > 1 ? $"  :1 to :{f.Codes.Count}" : "")}")).ToList();
            if (hits.Count == 0) return No($"No block code has '{text}' in it.");
            return Ok(string.Join("\n", hits.Take(TallyRows)) + (hits.Count > TallyRows ? $"\n... and {hits.Count - TallyRows:N0} more. Add a word to narrow it down, or type //blocklist alone for a file with all of them." : ""));
        }

        void PrintSome(ListPrint p)
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (; p.Next < numbers.FullCount && clock.ElapsedMilliseconds < 8; p.Next++)
                {
                    var f = numbers.Full[p.Next];
                    int s = numbers.ShortOf(f);
                    for (int v = 0; v < f.Codes.Count; v++)
                    {
                        string code = f.Codes[v], name;
                        var b = sapi.World.GetBlock(new AssetLocation(code));
                        if (b == null || b.IsMissing) name = "(not in the game any more)";
                        else try { name = new ItemStack(b).GetName(); } catch { name = ""; }
                        p.Text.Append(BlockNumbers.FirstFull + p.Next).Append(',').Append(s > 0 ? BlockNumbers.Show(s) : "").Append(',').Append(f.Codes.Count > 1 ? (v + 1).ToString() : "").Append(',').Append(Csv(name)).Append(',').Append(Csv(code)).Append("\r\n");
                    }
                }
                if (p.Next < numbers.FullCount) return;
                foreach (var (f, look, n) in numbers.Looks())
                    p.Text.Append(',').Append(BlockNumbers.Show(n)).Append(",,").Append(Csv(BlockNumbers.Plain(f, look))).Append(',').Append(Csv(f.Codes[0] + "[" + look + "]")).Append("\r\n");
            }
            catch (Exception e) { EndPrint(p, "The block list failed: " + e.Message); return; }
            try
            {
                string name = $"block-numbers-{Safe(sapi.WorldManager.SaveGame.WorldName ?? "world")}.csv";
                var data = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(p.Text.ToString())).ToArray(); // the mark tells Excel it is UTF-8
                File.WriteAllBytes(Path.Combine(WorldEditFolder(), name), data);
                var pl = sapi.World.PlayerByUid(p.Uid) as IServerPlayer;
                if (cuiChannel != null && pl?.ConnectionState == EnumClientState.Playing && cuiClients.TryGetValue(p.Uid, out var cl) && !cl.GhostOnly)
                {
                    cuiChannel.SendPacket(new CuiBlockList { World = Safe(sapi.WorldManager.SaveGame.WorldName ?? "world"), Data = Zip(data) }, pl); // their game says where it put the file
                    EndPrint(p, null);
                }
                else EndPrint(p, $"The numbers of {numbers.FullCount:N0} blocks are in the server's WorldEdit folder: {name}");
            }
            catch (Exception e) { EndPrint(p, "The block list could not be written: " + e.Message); }
        }

        void EndPrint(ListPrint p, string say)
        {
            sapi.Event.UnregisterGameTickListener(p.Listener);
            printing = null;
            if (say == null) return;
            sapi.Logger.Notification("[VAWE] " + say);
            if (sapi.World.PlayerByUid(p.Uid) is IServerPlayer { ConnectionState: EnumClientState.Playing } pl) pl.SendMessage(GlobalConstants.GeneralChatGroup, "[VAWE] " + say, EnumChatType.Notification);
        }

        static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";

        // ------------------------------------------------------------------ to the player's own VAWE, which shows them on blocks

        /// <summary>All numbers (changed null), or just the ones that changed.</summary>
        void SendNumbers(IServerPlayer pl, (List<Block> blocks, List<(BlockNumbers.Family family, string look)> looks)? changed)
        {
            if (cuiChannel == null || numbers == null || pl == null || !cuiClients.TryGetValue(pl.PlayerUID, out var cl) || cl.GhostOnly) return;
            var p = new CuiNumbers();
            if (changed != null) foreach (var b in changed.Value.blocks) { p.Ids.Add(b.BlockId); p.Numbers.Add(numbers.Of(b).number); }
            else
            {
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) foreach (var b in sapi.World.Blocks) { var (n, v) = numbers.Of(b); w.Write(n); w.Write(v); }
                p.All = Zip(ms.ToArray());
            }
            p.LookKeys = Look.Keys.ToList();
            foreach (var (f, look) in changed?.looks ?? numbers.Looks().Select(l => (l.family, l.look)).ToList())
            {
                if (numbers.BlocksOf(f).FirstOrDefault() is not Block b) continue;
                p.LookIds.Add(b.BlockId); p.Looks.Add(look); p.LookNumbers.Add(numbers.Of(f, look));
            }
            cuiChannel.SendPacket(p, pl);
        }
    }
}
