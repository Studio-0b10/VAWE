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
        void Keep() => File.WriteAllLines(KeepFile, numbers.Shorts.Select((c, i) => $"{i + 1}={c}").Concat(numbers.Full.Select((c, i) => $"{BlockNumbers.FirstFull + i}={c}")));
        void StillTheSame(string when)
        {
            var was = File.ReadAllLines(KeepFile).Select(l => l.Split('=', 2)).ToList();
            int bad = was.Count(l => { int n = int.Parse(l[0]); var list = n < BlockNumbers.FirstFull ? numbers.Shorts : numbers.Full; int i = n < BlockNumbers.FirstFull ? n - 1 : n - BlockNumbers.FirstFull; return i >= list.Count || list[i] != l[1]; });
            Check($"{when}: all {was.Count} numbers seen before still mean the same block ({bad} do not)", bad == 0);
        }

        void NumberPart1()
        {
            var all = sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0 && !b.IsMissing).ToList();
            Check($"every block has a number ({all.Count} blocks)", all.All(b => numbers.Of(b) >= BlockNumbers.FirstFull) && all.Select(b => numbers.Of(b)).Distinct().Count() == all.Count);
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
                    Check("most common first: 001 granite, 002 andesite bricks, 003 cobble, 004 water", string.Join(" ", numbers.Shorts) == $"{A} {Bb} {C} water-still-7");
                    TLog(TallyText(lastTally["console"], 1));
                    Check("a block shows its short number", numbers.Of(B(C)) == 3);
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
            int d = numbers.Of(B("rock-basalt"));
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
                            Typed("//blocklist");
                            WaitForList(0);
                        }, "//replace " + d + " 000");
                    }, $"/vawe replace 002 {d}");
                }, "//undo", $"//replace !002,!004 {d}");
            }, "//replace 001 70%002,30%#003");
        }

        void WaitForList(int tries)
        {
            if (printing != null && tries < 600) { TLater(200, () => WaitForList(tries + 1)); return; }
            string f = Path.Combine(WorldEditFolder(), $"block-numbers-{Safe(sapi.WorldManager.SaveGame.WorldName ?? "world")}.csv");
            var lines = File.Exists(f) ? File.ReadAllLines(f) : new string[0];
            Check($"the list file has every block ({lines.Length - 2})", lines.Length == numbers.FullCount + 2);
            if (lines.Length > 0) TLog(string.Join("\n", lines.Take(2).Concat(lines.Where(l => l.EndsWith(",rock-granite") || l.EndsWith(",stonebricks-andesite")))));
            Keep();
            FinishSelfTest();
        }

        void NumberPart2()
        {
            StillTheSame("after a restart with another mod");
            var fresh = sapi.World.Blocks.Where(b => b?.Code?.Domain == "numbertest").ToList();
            Check($"the new mod's blocks ({fresh.Count}) have numbers behind the old ones", fresh.Count > 0 && fresh.All(b => numbers.Of(b) - BlockNumbers.FirstFull >= File.ReadAllLines(KeepFile).Count(l => l.Split('=')[0].Length > 4)));
            for (int i = 0; i < fresh.Count; i++) sapi.World.BlockAccessor.SetBlock(fresh[i].BlockId, T(i, 0, 0));
            Typed($"//pos1 =={ttBase.X},=={ttBase.Y},=={ttBase.Z}"); Typed($"//pos2 =={ttBase.X + 19},=={ttBase.Y},=={ttBase.Z}");
            TypedThen(() =>
            {
                Check("the scan gave them short numbers", fresh.All(b => numbers.Of(b) < BlockNumbers.FirstFull));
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
            TypedThen(() => { Check("the next scan goes on behind it", numbers.Of(B("rock-chalk")) == n + 1); FinishSelfTest(); }, "//distr");
        }
    }
}
