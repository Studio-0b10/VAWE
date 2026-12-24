using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Headless check of the levers, only when the server starts with VAWE_SELFTEST=ties (results also go to VAWE_SELFTEST_OUT).
    /// Run it three times on one flat test world: VAWE_TIEPART=1 does the checks and stops with blocks vanished, 2 checks they
    /// survived the restart and ends without saving, right after vanishing more (a crash), 3 checks nothing was lost or doubled.
    /// </summary>
    public partial class VaweSystem
    {
        BlockPos ttBase;
        const int TtDim = 7;

        /// <summary>A real server player that nobody is connected as: enough for privileges, groups and claims.</summary>
        IServerPlayer PaperPlayer(string uid, params string[] can)
        {
            var asm = sapi.World.GetType().Assembly;
            var data = asm.GetType("Vintagestory.Server.ServerWorldPlayerData").GetMethod("CreateNew").Invoke(null, new object[] { uid, uid });
            var pl = (IServerPlayer)Activator.CreateInstance(asm.GetType("Vintagestory.Server.ServerPlayer"), sapi.World, data);
            foreach (var c in can) sapi.Permissions.GrantPrivilege(uid, c, true);
            return pl;
        }

        void StartTieTest()
        {
            var sp = sapi.World.DefaultSpawnPosition.AsBlockPos;
            // the middle lies on a corner of four chunks
            ttBase = new BlockPos(sp.X / 32 * 32, sapi.World.BlockAccessor.GetTerrainMapheightAt(sp) + 1, sp.Z / 32 * 32, 0);
            int left = 4;
            for (int x = -1; x <= 0; x++) for (int z = -1; z <= 0; z++)
                    sapi.WorldManager.LoadChunkColumnPriority(ttBase.X / 32 + x, ttBase.Z / 32 + z, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() => { if (--left == 0) SafeStep(() => { switch (Environment.GetEnvironmentVariable("VAWE_TIEPART")) { case "2": TiePart2(); break; case "3": TiePart3(); break; default: TiePart1(); break; } }); }, "vawetest") });
        }

        void Check(string what, bool ok) { if (!ok) tFails++; TLog((ok ? "PASS " : "FAIL ") + what); }
        BlockPos T(int x, int y, int z) => ttBase.AddCopy(x, y, z);
        void TSet(string code, BlockPos p) { var b = B(code); if (b.ForFluidsLayer) sapi.World.BlockAccessor.SetBlock(b.BlockId, p, BlockLayersAccess.Fluid); else sapi.World.BlockAccessor.SetBlock(b.BlockId, p); }
        string TCode(BlockPos p) => sapi.World.BlockAccessor.GetBlock(p, BlockLayersAccess.Solid).Code.Path;
        InventoryBase TInv(BlockPos p) => (sapi.World.BlockAccessor.GetBlockEntity(p) as IBlockEntityContainer)?.Inventory as InventoryBase;
        int TSticks(BlockPos p) => TInv(p)?.Sum(s => s.Itemstack?.Collectible.Code.Path == "stick" ? s.StackSize : 0) ?? -1;
        int TDropped() => sapi.World.LoadedEntities.Values.Count(e => e is EntityItem);
        void TLater(int ms, Action a) => sapi.Event.RegisterCallback(_ => SafeStep(a), ms);

        Tie TTie(string name, BlockPos a, BlockPos b, double seconds = 0, BlockPos lever = null)
        {
            var api = (Dictionary<string, object>)sapi.ObjectCache[TieApiKey];
            Check($"{name}: made", ((System.Func<string, BlockPos, BlockPos, double, bool, bool>)api["make"])(name, a, b, seconds, false));
            if (lever != null) ((System.Func<string, BlockPos, bool>)api["lever"])(name, lever);
            return Named(name);
        }

        void TChest(BlockPos p, int sticks)
        {
            TSet("game:chest-east", p);
            var inv = TInv(p);
            inv[3].Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("game:stick")), sticks);
            inv[3].MarkDirty();
        }

        /// <summary>A wall 6 wide and 4 high over the chunk corner, with a chest, water, decor and a torch beside it.</summary>
        void TWall(BlockPos o, int sticks)
        {
            for (int x = -3; x < 3; x++) for (int y = 0; y < 4; y++) TSet("game:stonebricks-andesite", o.AddCopy(x, y, 0));
            TChest(o.AddCopy(1, 1, 0), sticks);
        }

        string TPrint(BlockPos a, BlockPos b)
        {
            var s = new System.Text.StringBuilder();
            var acc = sapi.World.BlockAccessor;
            for (int x = a.X; x <= b.X; x++) for (int y = a.InternalY; y <= b.InternalY; y++) for (int z = a.Z; z <= b.Z; z++)
                    {
                        var p = new BlockPos(x, y, z);
                        s.Append(SolidAt(x, y, z).Code).Append('/').Append(FluidAt(x, y, z).Code).Append('/').Append(string.Join("+", (acc.GetSubDecors(p) ?? new Dictionary<int, Block>()).OrderBy(d => d.Key).Select(d => d.Key + d.Value.Code.Path))).Append('/').Append(TSticks(p)).Append(' ');
                    }
            return s.ToString();
        }

        void TiePart1()
        {
            var acc = sapi.World.BlockAccessor;
            sapi.World.Config.SetString("creatureHostility", "off");
            // 1. a dressed wall across four chunks, there and back
            var o = T(0, 0, 0);
            TWall(o, 11);
            TSet("game:water-still-7", T(-3, 5, 0));
            TSet("game:torch-basic-lit-north", T(-1, 1, 1));
            var decor = sapi.World.Blocks.First(b => b?.Code != null && b.decorBehaviorFlags != 0 && b.HasBehavior("Decor", sapi.ClassRegistry));
            acc.SetDecor(decor, T(-2, 1, 0), BlockFacing.SOUTH);
            TSet("game:sand-andesite", T(2, 4, 0));
            string torch = TCode(T(-1, 1, 1)), before = TPrint(T(-3, 0, 0), T(2, 3, 0));
            TLog("decor " + decor.Code + ", torch " + torch);
            Check("wall: decor is on it", acc.GetSubDecors(T(-2, 1, 0))?.Count > 0);
            TSet("game:stonebricks-andesite", T(0, 0, 3));
            var tie = TTie("wall", T(-3, 0, 0), T(2, 3, 0), 0, T(0, 0, 3));
            int dropped = TDropped();
            Pulled(T(0, 0, 3), null, null);
            Check("wall: gone at once", tie.Hidden && TPrint(T(-3, 0, 0), T(2, 3, 0)).Split(' ').Where(s => s != "").All(s => s.StartsWith("game:air/game:air//")));
            Pulled(T(0, 0, 3), null, null);
            Check("wall: a second pull right away (the same pull heard twice) does nothing", tie.Hidden);
            TLater(2500, () =>
            {
                Check("wall: torch beside it stays", TCode(T(-1, 1, 1)) == torch);
                Check("wall: sand on top stays", TCode(T(2, 4, 0)).StartsWith("sand"));
                Check("wall: nothing dropped", TDropped() == dropped);
                Pulled(T(0, 0, 3), null, null);
                string after = TPrint(T(-3, 0, 0), T(2, 3, 0));
                Check("wall: back exactly as it was", !tie.Hidden && after == before);
                if (after != before) { TLog("before " + before); TLog("after  " + after); }
                Check("wall: 11 sticks in the chest", TSticks(T(1, 1, 0)) == 11);
                Check("wall: chunks keep nothing", !AnyPiece(tie));
                TieInTheWay();
            });
        }

        void TieInTheWay()
        {
            // 2. a creature standing in the gap, then a block built in it
            TSet("game:stonebricks-andesite", T(5, 0, 0)); TSet("game:stonebricks-andesite", T(5, 1, 0));
            var tie = TTie("gap", T(5, 0, 0), T(5, 1, 0));
            Want(tie, true);
            var type = sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("chicken") || e.Code.Path.StartsWith("hare"));
            var e = sapi.World.ClassRegistry.CreateEntity(type);
            e.Pos.SetPos(T(5, 0, 0).ToVec3d().Add(0.5, 0, 0.5));
            sapi.World.SpawnEntity(e);
            TLater(200, () =>
            {
                e.TeleportTo(T(5, 0, 0).ToVec3d().Add(0.5, 0, 0.5));
                Want(tie, false);
                Check("gap: waits for the creature (" + tie.WaitingFor + ")", tie.Hidden && tie.WaitingFor != null && TCode(T(5, 0, 0)) == "air");
                e.Die(EnumDespawnReason.Removed);
                TLater(1500, () =>
                {
                    Check("gap: back once it is clear", !tie.Hidden && TCode(T(5, 0, 0)).StartsWith("stonebricks"));
                    Want(tie, true);
                    TChest(T(5, 0, 0), 5);
                    Want(tie, false);
                    TLater(800, () =>
                    {
                        Check("gap: a chest built in it is not overwritten", tie.Hidden && TSticks(T(5, 0, 0)) == 5);
                        sapi.World.BlockAccessor.SetBlock(0, T(5, 0, 0));
                        TLater(800, () => { Check("gap: back when the chest is gone", !tie.Hidden && TCode(T(5, 0, 0)).StartsWith("stonebricks")); TieLevers(); });
                    });
                });
            });
        }

        void TieLevers()
        {
            // 3. timer, broken lever, water let loose, open chest
            TSet("game:stonebricks-andesite", T(8, 0, 0)); TSet("game:stonebricks-andesite", T(8, 0, 3));
            var timer = TTie("timer", T(8, 0, 0), T(8, 0, 0), 2, T(8, 0, 3));
            TSet("game:stonebricks-andesite", T(10, 0, 0)); TSet("game:stonebricks-andesite", T(10, 0, 3));
            var broken = TTie("broken", T(10, 0, 0), T(10, 0, 3), 0, T(10, 0, 3)); // the lever is inside its own area
            for (int x = 12; x < 17; x++) for (int z = -2; z < 3; z++) for (int y = 0; y < 2; y++) TSet("game:stonebricks-andesite", T(x, y, z));
            TSet("game:air", T(13, 1, 0)); TSet("game:water-still-7", T(13, 1, 0)); TSet("game:air", T(15, 1, 0));
            var dam = TTie("dam", T(14, 1, 0), T(14, 1, 0));
            Pulled(T(8, 0, 3), null, null); Pulled(T(10, 0, 3), null, null); Want(dam, true);
            Check("timer: gone", timer.Hidden);
            Check("broken: a lever inside its area stays", broken.Hidden && TCode(T(10, 0, 3)).StartsWith("stonebricks") && TCode(T(10, 0, 0)) == "air");
            sapi.World.BlockAccessor.SetBlock(0, T(10, 0, 3));
            TLater(5000, () =>
            {
                Check("timer: back by itself", !timer.Hidden && TCode(T(8, 0, 0)).StartsWith("stonebricks"));
                Check("broken: lever broken, blocks back, tie ended", TCode(T(10, 0, 0)).StartsWith("stonebricks") && Named("broken") == null);
                Check("dam: the water runs through the gap", FluidAt(T(14, 1, 0).X, T(14, 1, 0).Y, T(14, 1, 0).Z).BlockId != 0);
                Want(dam, false);
                Check("dam: the wall comes back dry", TCode(T(14, 1, 0)).StartsWith("stonebricks") && FluidAt(T(14, 1, 0).X, T(14, 1, 0).Y, T(14, 1, 0).Z).BlockId == 0);
                TieRules();
            });
        }

        void TieRules()
        {
            // 4. devices of the Workshop: a lever swaps, a plate follows
            var api = (Dictionary<string, object>)sapi.ObjectCache[TieApiKey];
            var timer = Named("timer"); timer.Seconds = 0;
            void Device(string kind, bool on) { var t = new Vintagestory.API.Datastructures.TreeAttribute(); var p = T(8, 0, 3); t.SetInt("x", p.X); t.SetInt("y", p.Y); t.SetInt("z", p.Z); t.SetInt("dim", 0); t.SetString("device", kind); t.SetBool("on", on); sapi.Event.PushEvent("djworkshop:signal", t); }
            Device("floorplate", true); bool a = timer.Hidden; Device("floorplate", true); bool b = timer.Hidden; Device("floorplate", false);
            Check("plate: gone while someone stands on it", a && b && !timer.Hidden);
            lastPull.Clear(); Device("lever", false); Pulled(T(8, 0, 3), null, null);
            Check("lever: heard twice, pulled once", timer.Hidden);
            lastPull.Clear(); Device("pushbutton", true); Device("pushbutton", false);
            Check("button: a push swaps", !timer.Hidden);

            // 5. who may
            var admin = PaperPlayer("admin", "worldedit"); var ann = PaperPlayer("ann"); var bob = PaperPlayer("bob", "vawetie");
            Region R(BlockPos p, BlockPos q) => Region.Box(Dims.Flat(p), Dims.Flat(q));
            Check("rules: a plain player may not", !MayTie(ann) && MayTie(admin) && MayTie(bob));
            ((System.Action<System.Func<IServerPlayer, bool>>)api["may"])(p => p.PlayerUID == "ann");
            Check("rules: another mod can let someone in", MayTie(ann));
            Check("rules: an editor may anywhere", TieProblem(admin, R(T(-3, 0, 0), T(2, 3, 0)), T(0, 0, 3)) == null);
            Check("rules: not on unclaimed land", TieProblem(ann, R(T(8, 0, 0), T(8, 0, 0)), T(8, 0, 3)) != null);
            var claim = new LandClaim { OwnedByPlayerUid = "ann", LastKnownOwnerName = "ann", ProtectionLevel = 1, Areas = { new Cuboidi(T(-12, -2, -12), T(40, 12, 12)) } };
            sapi.World.Claims.Add(claim);
            Check("rules: fine on your own claim", TieProblem(ann, R(T(8, 0, 0), T(8, 0, 0)), T(8, 0, 3)) == null);
            Check("rules: not on someone else's", TieProblem(bob, R(T(8, 0, 0), T(8, 0, 0)), T(8, 0, 3)) != null);
            Check("rules: not too many blocks", TieProblem(ann, R(T(-5, -2, -5), T(5, -1, 5)), T(0, 0, 3)) != null);
            Check("rules: not from afar", TieProblem(ann, R(T(-12, -1, 0), T(-12, -1, 0)), T(20, 0, 0)) is null && TieProblem(ann, R(T(-12, -1, 0), T(-12, -1, 0)), T(21, 0, 0)) != null);
            sapi.World.Claims.Remove(claim);
            // the wand's path: mark, tie, tie a second lever, list
            Mark("admin", T(8, -1, 8), true); Mark("admin", T(9, -1, 8), false);
            var made = MakeTie(admin, T(5, 0, 0), 0, false); var again = MakeTie(admin, T(5, 1, 0), 0, false);
            Check("tie: with the wand's marks (" + made.StatusMessage + ")", made.Status == EnumCommandStatus.Success && ties.Values.Any(t => t.Owner == "admin" && t.Levers.Count == 2) && made.StatusMessage.StartsWith("Tied. Pull") && again.Status == EnumCommandStatus.Success);

            // 6. another world on the same save
            sapi.WorldManager.CreateChunkColumnForDimension(ttBase.X / 32, ttBase.Z / 32, TtDim);
            var far = new BlockPos(ttBase.X + 4, 40, ttBase.Z + 4, TtDim);
            TSet("game:stonebricks-andesite", far); TChest(far.UpCopy(), 7);
            var realm = TTie("realm", far, far.UpCopy());
            Want(realm, true);
            Check("realm: gone", realm.Hidden && sapi.World.BlockAccessor.GetBlock(far).BlockId == 0);
            Want(realm, false);
            Check("realm: back with its 7 sticks", !realm.Hidden && TSticks(far.UpCopy()) == 7);

            // 7. big one, timed
            var big = TTie("big", T(-25, 10, -25), T(-6, 30, 14));
            var ba = sapi.World.GetBlockAccessorBulkUpdate(false, false);
            int id = B("game:stonebricks-andesite").BlockId;
            sapi.World.BlockAccessor.WalkBlocks(T(-25, 10, -25), T(-6, 30, 14), (_, x, y, z) => ba.SetBlock(id, new BlockPos(x, y, z)));
            ba.Commit();
            var w = System.Diagnostics.Stopwatch.StartNew(); Want(big, true); long t1 = w.ElapsedMilliseconds; w.Restart(); Want(big, false);
            TLog($"big: 16,800 blocks gone in {t1} ms, back in {w.ElapsedMilliseconds} ms");
            Check("big: back", !big.Hidden && TCode(T(-10, 20, 0)).StartsWith("stonebricks"));

            // for part 2: gone over a restart
            Want(Named("wall"), true);
            Named("timer").Seconds = 3; Want(Named("timer"), true);
            FinishSelfTest();
        }

        void TiePart2()
        {
            var wall = Named("wall");
            Check("restart: the wall is still gone", wall?.Hidden == true && TCode(T(1, 1, 0)) == "air" && AnyPiece(wall));
            // the list lost: the chunk still knows
            string id = wall.Id; ties.Remove(id);
            Adopt(sapi.WorldManager.GetChunk(ttBase.X / 32, ttBase.Y / 32, ttBase.Z / 32) as IServerChunk);
            wall = Named("wall");
            Check("restart: the chunk brings back a lost tie", wall?.Id == id && wall.Hidden);
            TLater(6000, () =>
            {
                Check("restart: a timer still ends", Named("timer")?.Hidden == false && TCode(T(8, 0, 0)).StartsWith("stonebricks"));
                Want(wall, false);
                Check("restart: the wall is back, 11 sticks", !wall.Hidden && TCode(T(0, 0, 0)).StartsWith("stonebricks") && TSticks(T(1, 1, 0)) == 11);
                Check("restart: decor is back", sapi.World.BlockAccessor.GetSubDecors(T(-2, 1, 0))?.Count > 0);
                sapi.InjectConsole("/autosavenow");
                TLater(5000, () =>
                {
                    Want(wall, true);
                    Check("crash: gone just before the server dies", wall.Hidden);
                    TReportOut();
                    System.Diagnostics.Process.GetCurrentProcess().Kill();
                });
            });
        }

        void TiePart3()
        {
            var wall = Named("wall");
            bool there = TCode(T(1, 1, 0)).StartsWith("chest"), kept = AnyPiece(wall);
            Check($"crash: the chest is there ({there}) or put away ({kept}), one of the two", there != kept);
            if (wall.Hidden) Want(wall, false);
            Check("crash: 11 sticks", TSticks(T(1, 1, 0)) == 11);
            FinishSelfTest();
        }

        void TReportOut()
        {
            string file = Environment.GetEnvironmentVariable("VAWE_SELFTEST_OUT");
            if (!string.IsNullOrEmpty(file)) File.WriteAllText(file, tReport + (tFails == 0 ? "ALL PASSED" : tFails + " FAILED"));
        }
    }
}
