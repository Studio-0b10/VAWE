using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Headless check of the block numbers, only when the server starts with VAWE_SELFTEST=numbers (results also go to
    /// VAWE_SELFTEST_OUT, the numbers of each part to VAWE_NUMBERS_KEEP). Three runs on one flat test world: VAWE_NUMBERPART=1
    /// checks the commands and saves, 2 (add a mod with blocks first) checks the numbers stayed, hands out more and dies
    /// without saving, 3 (take the mod out again) checks nothing was lost or given to another block.
    /// </summary>
    public partial class VaweSystem
    {
        void StartNumberTest()
        {
            var sp = sapi.World.DefaultSpawnPosition.AsBlockPos;
            ttBase = new BlockPos(sp.X / 32 * 32 + 4, sapi.World.BlockAccessor.GetTerrainMapheightAt(sp) + 5, sp.Z / 32 * 32 + 4, 0);
            sapi.WorldManager.LoadChunkColumnPriority(ttBase.X / 32, ttBase.Z / 32, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() => SafeStep(() => { switch (Environment.GetEnvironmentVariable("VAWE_NUMBERPART")) { case "2": NumberPart2(); break; case "3": NumberPart3(); break; default: NumberPart1(); break; } }), "vawetest") });
        }

        /// <summary>A command as the console types it. Returns its answer.</summary>
        string Typed(string line, bool wantOk = true)
        {
            bool vawe = line.StartsWith("/vawe ");
            int sp = line.IndexOf(' ');
            string name = vawe ? "vawe" : line[1..(sp < 0 ? line.Length : sp)], rest = sp < 0 ? "" : line[(sp + 1)..], said = null;
            sapi.ChatCommands.Execute(name, new TextCommandCallingArgs { Caller = new Caller { Type = EnumCallerType.Console, CallerRole = "admin", CallerPrivileges = new[] { "*" } }, RawArgs = new CmdArgs(rest) },
                r => { said = r.StatusMessage ?? ""; if (r.Status == EnumCommandStatus.Success != wantOk) { tFails++; TLog($"FAIL {line}: {said}"); } });
            return said;
        }

        /// <summary>Types the lines one after another, waiting for each edit to finish, then goes on.</summary>
        void TypedThen(Action then, params string[] lines)
        {
            if (lines.Length == 0) { then(); return; }
            Typed(lines[0]);
            TWait(() => TypedThen(then, lines[1..]), 100);
        }

        int TCount(string code) { int n = 0; for (int x = 0; x < 20; x++) for (int y = 0; y < 10; y++) for (int z = 0; z < 20; z++) if (SolidAt(ttBase.X + x, ttBase.Y + y, ttBase.Z + z).Code.ToShortString() == code) n++; return n; }

        string KeepFile => Environment.GetEnvironmentVariable("VAWE_NUMBERS_KEEP");
        void Keep() => File.WriteAllLines(KeepFile, numbers.Shorts.Select((c, i) => $"{i + 1}={c}").Concat(numbers.Full.SelectMany((f, i) => f.Codes.Select((c, v) => $"{BlockNumbers.FirstFull + i}:{v + 1}={c}"))));
        void StillTheSame(string when)
        {
            var was = File.ReadAllLines(KeepFile).Select(l => l.Split('=', 2)).ToList();
            int bad = was.Count(l =>
            {
                var n = l[0].Split(':').Select(int.Parse).ToArray();
                if (n.Length == 1) return n[0] > numbers.ShortCount || numbers.Shorts[n[0] - 1] != l[1];
                return n[0] - BlockNumbers.FirstFull >= numbers.FullCount || numbers.Full[n[0] - BlockNumbers.FirstFull].Codes.ElementAtOrDefault(n[1] - 1) != l[1];
            });
            Check($"{when}: all {was.Count} numbers seen before still mean the same block ({bad} do not)", bad == 0);
        }

        void NumberPart1()
        {
            var all = sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0 && !b.IsMissing).ToList();
            Check($"every block has a number ({all.Count} blocks)", all.All(b => numbers.Of(b).number >= BlockNumbers.FirstFull) && all.Select(b => numbers.Of(b)).Distinct().Count() == all.Count);
            TLog($"{numbers.FullCount} numbers with {numbers.BlockCount} variants");
            var again = new BlockNumbers(sapi.World);
            var st = numbers.FamilyOf(B("cobblestonestairs-granite-up-north-free"));
            again.Take(new string[0], new[] { "gone-block\tgone-block", st.Name + "\t" + st.Codes[4] });
            again.NumberAll();
            Check($"variants that come later go behind: {st.Name}", again.Full[1].Codes[0] == st.Codes[4] && again.Full[1].Codes.Count == st.Codes.Count && again.Full[1].Codes.Distinct().Count() == st.Codes.Count);
            const string A = "rock-granite", Bb = "stonebricks-andesite", C = "cobblestone-granite", D = "rock-andesite";
            var o = ttBase;
            string Corner(int x, int y, int z) => $"=={o.X + x},=={o.Y + y},=={o.Z + z}";
            Typed("//pos1 " + Corner(0, 0, 0)); Typed("//pos2 " + Corner(19, 9, 19));
            string none = Typed("//set 1", false);
            Check("a number nobody has yet is refused, not taken for stone: " + none, none.Contains("No block has the number 1"));
            TypedThen(() =>
            {
                Typed("//pos1 " + Corner(0, 0, 0)); Typed("//pos2 " + Corner(19, 9, 19));
                TypedThen(() =>
                {
                    Check("most common first: 001 granite, 002 andesite bricks, 003 cobble, 004 water", string.Join(" ", numbers.Shorts) == $"{A} {Bb} {C} water-*-*");
                    TLog(TallyText(lastTally["console"], 1));
                    Check("a block shows its short number", numbers.Of(B(C)) == (3, 0));
                    int g = TCount(A), b = TCount(Bb), c = TCount(C);
                    TLog($"granite {g}, bricks {b}, cobble {c}");
                    TypedThen(() =>
                    {
                        Check($"//replace 003 002: {TCount(C)} left", TCount(C) == 0 && TCount(Bb) == b + c);
                        TypedThen(() =>
                        {
                            Check("//undo brings it back", TCount(C) == c && TCount(Bb) == b);
                            TypedThen(() =>
                            {
                                int d1 = TCount(D);
                                Check($"//replace 001 rock-andesite 20%: {100.0 * d1 / g:0.0}%", Math.Abs(1.0 * d1 / g - 0.2) < 0.03 && TCount(A) == g - d1);
                                TypedThen(() =>
                                {
                                    int d2 = TCount(D) - d1;
                                    Check($"again takes a fifth of the rest: {100.0 * d2 / (g - d1):0.0}%", Math.Abs(1.0 * d2 / (g - d1) - 0.2) < 0.03);
                                    TypedThen(() =>
                                    {
                                        Check("two //undo bring both back", TCount(A) == g && TCount(D) == 0);
                                        NumberPart1b(g, b, c);
                                    }, "//undo 2");
                                }, $"//replace 001 with {D}, 20%");
                            }, $"//replace 001 {D} 20%");
                        }, "//undo");
                    }, "//replace 003 002");
                }, "//distr");
            }, "//set rock-granite", "//pos2 " + Corner(19, 1, 19), "//set stonebricks-andesite", "//pos1 " + Corner(0, 9, 0), "//pos2 " + Corner(4, 9, 19), "//set cobblestone-granite", "//pos1 " + Corner(10, 9, 10), "//pos2 " + Corner(11, 9, 11), "//set water");
        }

        void NumberPart1b(int g, int b, int c)
        {
            const string A = "rock-granite", Bb = "stonebricks-andesite", C = "cobblestone-granite";
            int d = numbers.Of(B("rock-basalt")).number;
            TypedThen(() =>
            {
                int na = TCount(Bb) - b, nc = TCount(C) - c;
                Check($"mix 70%002,30%#003: {100.0 * na / g:0.0}% / {100.0 * nc / g:0.0}%", TCount(A) == 0 && Math.Abs(1.0 * na / g - 0.7) < 0.04);
                TypedThen(() =>
                {
                    Check("the full number works the same, and !002 leaves 002 alone", TCount("rock-basalt") == g + c && TCount(Bb) == b);
                    TypedThen(() =>
                    {
                        Check("/vawe replace takes numbers", TCount(Bb) == 0 && TCount("rock-basalt") == g + c + b);
                        TypedThen(() =>
                        {
                            Check("000 is air", TCount("rock-basalt") == 0 && TCount("air") >= 3990);
                            Typed("//replace 003 036", false);
                            Typed("//replace 003 99999999999999", false);
                            Typed("//replace 003 001 0%", false);
                            Typed("//count %50");
                            string f = Typed("//blocklist basalt rock");
                            Check("//blocklist basalt rock finds it", f.Contains($"{d}  rock-basalt"));
                            Check("//blocklist 002 says what it is", Typed("//blocklist 002").Contains(Bb));
                            Typed("//distr 1");
                            NumberVariants();
                        }, "//replace " + d + " 000");
                    }, $"/vawe replace 002 {d}");
                }, "//undo", $"//replace !002,!004 {d}");
            }, "//replace 001 70%002,30%#003");
        }

        /// <summary>A row of stairs, slabs, logs and doors, each facing its own way.</summary>
        void NumberVariants()
        {
            var row = new[] { "cobblestonestairs-granite-up-north-free", "cobblestonestairs-granite-up-east-free", "cobblestonestairs-granite-down-south-free", "cobblestonestairs-granite-down-west-free", "log-placed-oak-ns", "log-placed-oak-ud", "cobblestoneslab-granite-up-free", "cobblestoneslab-granite-north-free" };
            void Lay() { for (int i = 0; i < row.Length; i++) TSet("game:" + row[i], T(i, 0, 0)); }
            string Row() => string.Join(" ", Enumerable.Range(0, row.Length).Select(i => TCode(T(i, 0, 0))));
            string N(string code) { var (n, v) = numbers.Of(B(code)); return BlockNumbers.Show(n, v); }
            string F(string code) => BlockNumbers.Show(numbers.Of(B(code)).number);
            Lay();
            Typed($"//pos1 =={ttBase.X},=={ttBase.Y},=={ttBase.Z}"); Typed($"//pos2 =={ttBase.X + row.Length - 1},=={ttBase.Y},=={ttBase.Z}");
            TypedThen(() =>
            {
                TLog(TallyText(lastTally["console"], 1));
                TLog(Typed("//blocklist " + F(row[0])));
                TLog(Typed("//blocklist " + N(row[3])));
                TLog(Typed("//blocklist cobblestonestairs"));
                TLog(Typed($"//replace {F(row[0])}:999 001", false));
                TLog(Typed("//replace 001:2 003", false));
                Check("four ways, one number", row.Take(4).Select(F).Distinct().Count() == 1 && row.Take(4).Select(N).Distinct().Count() == 4 && N(row[0]) == F(row[0]) + ":1");
                string an = F("cobblestonestairs-andesite-up-north-free"), a = Row();
                TypedThen(() =>
                {
                    Check("the whole family swaps and keeps its facing: " + Row(), Row() == a.Replace("stairs-granite", "stairs-andesite"));
                    TypedThen(() =>
                    {
                        Check("one variant, with a dash: only that one, placed exactly as asked", Row() == a.Replace(row[1], row[2]));
                        TypedThen(() =>
                        {
                            Check("a mix keeps the facing too: " + Row(), Row().Split(' ').Take(4).Select((c, i) => c.Replace("andesite", "granite").Replace("basalt", "granite") == row[i]).All(x => x));
                            TypedThen(() =>
                            {
                                Check("logs keep their direction, by /vawe too: " + Row(), Row() == a.Replace("log-placed-oak", "log-placed-birch"));
                                TypedThen(() =>
                                {
                                    Check("slabs become stairs, up stays up, north stays north: " + Row(), TCode(T(6, 0, 0)).Contains("-up-") && TCode(T(7, 0, 0)).Contains("-north-"));
                                    TypedThen(() =>
                                    {
                                        Check("//set with a number places variant 1", Row().Split(' ').All(c => c == row[0]));
                                        Typed("//blocklist");
                                        WaitForList(0);
                                    }, "//set " + F(row[0]));
                                }, "//undo", $"//replace {F(row[6])} {F(row[0])}");
                            }, "//undo", $"/vawe replace {F("log-placed-oak-ud")} {F("log-placed-birch-ud")}");
                        }, "//undo", $"//replace {F(row[0])} 50%{an},50%{F("cobblestonestairs-basalt-up-north-free")}");
                    }, "//undo", $"//replace {N(row[1]).Replace(':', '-')} {N(row[2])}");
                }, $"//replace {F(row[0])} {an}");
            }, "//distr");
        }

        void WaitForList(int tries)
        {
            if (printing != null && tries < 600) { TLater(200, () => WaitForList(tries + 1)); return; }
            string f = Path.Combine(WorldEditFolder(), $"block-numbers-{Safe(sapi.WorldManager.SaveGame.WorldName ?? "world")}.csv");
            var lines = File.Exists(f) ? File.ReadAllLines(f) : new string[0];
            Check($"the list file has every block ({lines.Length - 2})", lines.Length == numbers.BlockCount + 2);
            if (lines.Length > 0) TLog(string.Join("\n", lines.Take(2).Concat(lines.Where(l => l.EndsWith(",rock-granite") || l.Contains(",cobblestonestairs-granite-")))));
            Keep();
            FinishSelfTest();
        }

        void NumberPart2()
        {
            StillTheSame("after a restart with another mod");
            var fresh = sapi.World.Blocks.Where(b => b?.Code?.Domain == "numbertest").ToList();
            Check($"the new mod's blocks ({fresh.Count}) have numbers behind the old ones", fresh.Count > 0 && fresh.All(b => !File.ReadAllLines(KeepFile).Any(l => l.StartsWith(numbers.Of(b).number + ":"))));
            for (int i = 0; i < fresh.Count; i++) sapi.World.BlockAccessor.SetBlock(fresh[i].BlockId, T(i, 0, 0));
            Typed($"//pos1 =={ttBase.X},=={ttBase.Y},=={ttBase.Z}"); Typed($"//pos2 =={ttBase.X + 19},=={ttBase.Y},=={ttBase.Z}");
            TypedThen(() =>
            {
                Check("the scan gave them short numbers", fresh.All(b => numbers.Of(b).number < BlockNumbers.FirstFull));
                Keep();
                TReportOut();
                System.Diagnostics.Process.GetCurrentProcess().Kill(); // a crash: the savegame knows nothing of the last scan
            }, "//distr");
        }

        void NumberPart3()
        {
            StillTheSame("after a crash, and with the mod taken out");
            int n = numbers.ShortCount;
            Check("the last number belongs to the lost mod", numbers.Shorts[^1].StartsWith("numbertest:"));
            Typed($"//pos1 =={ttBase.X},=={ttBase.Y + 3},=={ttBase.Z}"); Typed($"//pos2 =={ttBase.X},=={ttBase.Y + 3},=={ttBase.Z}");
            string said = Typed($"//set {n}", false);
            Check("placing it is refused: " + said, said.Contains("not in the game any more"));
            sapi.World.BlockAccessor.SetBlock(B("rock-chalk").BlockId, T(0, 3, 0));
            TypedThen(() => { Check("the next scan goes on behind it", numbers.Of(B("rock-chalk")).number == n + 1); FinishSelfTest(); }, "//distr");
        }
    }
}
