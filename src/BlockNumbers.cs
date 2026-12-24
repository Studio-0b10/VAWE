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
    /// so one number can never mean two blocks. A number is never given away again, not even when its block's mod is gone.
    /// Other worlds have other numbers.
    /// </summary>
    public class BlockNumbers
    {
        public const int FirstFull = 10000;

        readonly List<string> shorts = new List<string>(); // [0] = 001
        readonly List<string> full = new List<string>();   // [0] = 10000
        readonly Dictionary<string, int> shortOf = new Dictionary<string, int>(), fullOf = new Dictionary<string, int>();
        readonly IWorldAccessor world;

        public BlockNumbers(IWorldAccessor world) { this.world = world; }

        public int ShortCount => shorts.Count;
        public int FullCount => full.Count;
        public IReadOnlyList<string> Shorts => shorts;
        public IReadOnlyList<string> Full => full;

        static string Key(Block b) => b.Code.ToShortString();
        static bool Counts(Block b) => b?.Code != null && b.BlockId != 0 && !b.IsMissing;

        /// <summary>Takes over saved numbers. What is already here stays as it is; a longer list adds to it.</summary>
        public void Take(IReadOnlyList<string> savedShorts, IReadOnlyList<string> savedFull)
        {
            for (int i = shorts.Count; i < savedShorts.Count && i < FirstFull - 1; i++) { shorts.Add(savedShorts[i]); shortOf.TryAdd(savedShorts[i], i + 1); }
            for (int i = full.Count; i < savedFull.Count; i++) { full.Add(savedFull[i]); fullOf.TryAdd(savedFull[i], FirstFull + i); }
        }

        /// <summary>A full number for every block that has none yet (all of them in a new world, later the new mods' blocks). True when there were any.</summary>
        public bool NumberAll()
        {
            var fresh = world.Blocks.Where(Counts).Select(Key).Where(c => !fullOf.ContainsKey(c)).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
            foreach (var c in fresh) { fullOf[c] = FirstFull + full.Count; full.Add(c); }
            return fresh.Count > 0;
        }

        /// <summary>Short numbers for these blocks, in this order. Returns the blocks that got a new one.</summary>
        public List<Block> Shorten(IEnumerable<Block> blocks)
        {
            var fresh = new List<Block>();
            foreach (var b in blocks)
            {
                if (!Counts(b) || shorts.Count >= FirstFull - 1 || shortOf.ContainsKey(Key(b))) continue;
                shorts.Add(Key(b)); shortOf[Key(b)] = shorts.Count;
                fresh.Add(b);
            }
            return fresh;
        }

        /// <summary>The number to show for a block: its short one if it has one. 0 = air, -1 = none.</summary>
        public int Of(Block b) => b == null || b.BlockId == 0 ? 0 : b.Code == null ? -1 : shortOf.TryGetValue(Key(b), out int n) || fullOf.TryGetValue(Key(b), out n) ? n : -1;

        public int ShortOf(string code) => shortOf.TryGetValue(code, out int n) ? n : -1;

        public static string Show(int n) => n < 0 ? "-" : n.ToString("000");

        // a number standing where a block name goes: not the 70 of "70%012", not the 50 of the mask "%50", no part of a name
        static readonly Regex Numbered = new Regex(@"(?<=^|[,&\s!<>]|[\d.]%)#?([0-9]+)(?=$|[,&\s])", RegexOptions.Compiled);

        /// <summary>A pattern or mask with its numbers written out as block codes. Null and an error when a number means nothing here.</summary>
        public string Expand(string text, bool toPlace, out string error)
        {
            string err = null;
            string s = Numbered.Replace(text, m =>
            {
                string digits = m.Groups[1].Value.TrimStart('0');
                if (digits.Length == 0) return "air";
                string code = !int.TryParse(digits, out int n) ? null
                    : n < FirstFull ? (n <= shorts.Count ? shorts[n - 1] : null)
                    : n - FirstFull < full.Count ? full[n - FirstFull] : null;
                if (code == null)
                {
                    err ??= $"No block has the number {m.Groups[1].Value} in this world. //distr gives the blocks in your selection short numbers, //blocklist finds any block's number.";
                    return m.Value;
                }
                var b = world.GetBlock(new AssetLocation(code));
                if (b == null || toPlace && b.IsMissing) err ??= $"Number {m.Groups[1].Value} is {code}, and that block is not in the game any more.";
                return code;
            });
            error = err;
            return err == null ? s : null;
        }
    }

    public partial class VaweSystem
    {
        BlockNumbers numbers;
        class BlockTally { public List<(Block block, long count)> Rows; public long Total; public int JobId; }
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
            sapi.Logger.Notification($"[vawe] {numbers.FullCount:N0} blocks have a number, {numbers.ShortCount:N0} of them a short one.");
        }

        void SaveNumbers(bool all)
        {
            void Save(string key, string kind, IReadOnlyList<string> codes)
            {
                string text = string.Join("\n", codes);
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
            if (all) Save(FullKey, "full", numbers.Full);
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
            var rows = job.Distr.OrderByDescending(k => k.Value).Select(k => (sapi.World.GetBlock(k.Key), k.Value)).ToList();
            var fresh = numbers.Shorten(rows.Select(r => r.Item1));
            if (fresh.Count > 0)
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
            foreach (var (b, n) in t.Rows.Skip((page - 1) * TallyRows).Take(TallyRows))
                sb.Append($"\n{BlockNumbers.Show(numbers.Of(b))}  {n:N0}  {100.0 * n / Math.Max(1, t.Total):0.0}%  {(b == null || b.BlockId == 0 ? "air" : b.Code?.ToShortString() ?? "unknown block")}");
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
            return FillSelection(a, t[^1], t.Count == 2 ? t[0] : "existing", 0, share == null ? "Replaced with" : $"Replaced {m.Groups[2].Value}% with", share);
        }

        // ------------------------------------------------------------------ //blocklist

        class ListPrint { public string Uid; public int Next; public StringBuilder Text = new StringBuilder("Number,Short number,Name,Code\r\n0,,Air,air\r\n"); public long Listener; }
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
            if (words.Length == 1 && words[0].TrimStart('#').All(char.IsDigit))
            {
                string code = numbers.Expand(words[0], false, out string e);
                if (code == null) return No(e);
                hits = new List<string> { code };
            }
            else hits = numbers.Full.Where(c => words.All(c.Contains) && sapi.World.GetBlock(new AssetLocation(c)) is { IsMissing: false }).OrderBy(c => c.Length).ToList();
            if (hits.Count == 0) return No($"No block code has '{text}' in it.");
            return Ok(string.Join("\n", hits.Take(TallyRows).Select(c => $"{BlockNumbers.Show(numbers.Of(sapi.World.GetBlock(new AssetLocation(c))))}  {c}")) + (hits.Count > TallyRows ? $"\n... and {hits.Count - TallyRows:N0} more. Add a word to narrow it down, or type //blocklist alone for a file with all of them." : ""));
        }

        void PrintSome(ListPrint p)
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (; p.Next < numbers.FullCount && clock.ElapsedMilliseconds < 8; p.Next++)
                {
                    string code = numbers.Full[p.Next], name;
                    var b = sapi.World.GetBlock(new AssetLocation(code));
                    if (b == null || b.IsMissing) name = "(not in the game any more)";
                    else try { name = new ItemStack(b).GetName(); } catch { name = ""; }
                    int s = numbers.ShortOf(code);
                    p.Text.Append(BlockNumbers.FirstFull + p.Next).Append(',').Append(s > 0 ? BlockNumbers.Show(s) : "").Append(',').Append(Csv(name)).Append(',').Append(Csv(code)).Append("\r\n");
                }
                if (p.Next < numbers.FullCount) return;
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

        /// <summary>All numbers (blocks null), or just the ones that changed.</summary>
        void SendNumbers(IServerPlayer pl, List<Block> blocks)
        {
            if (cuiChannel == null || numbers == null || pl == null || !cuiClients.TryGetValue(pl.PlayerUID, out var cl) || cl.GhostOnly) return;
            var p = new CuiNumbers();
            if (blocks != null) foreach (var b in blocks) { p.Ids.Add(b.BlockId); p.Numbers.Add(numbers.Of(b)); }
            else
            {
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) foreach (var b in sapi.World.Blocks) w.Write(numbers.Of(b));
                p.All = Zip(ms.ToArray());
            }
            cuiChannel.SendPacket(p, pl);
        }
    }
}
