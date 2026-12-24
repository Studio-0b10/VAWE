using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace Vawe
{
    /// <summary>
    /// Headless check, only when the server starts with VAWE_SELFTEST=1 (results also go to VAWE_SELFTEST_OUT).
    /// Builds a small decorated piece (support beam, decor on two faces, chest with sticks, water, armor stand),
    /// exports it the way /we export does, then pastes it with VAWE (turned and mirrored), the vanilla WorldEdit way
    /// and the worldgen-structure way, and checks what came along. Also checks /vawe undo takes it all back.
    /// </summary>
    public partial class VaweSystem
    {
        const string TestFile = "vawe-selftest";
        BlockPos tBase;
        readonly StringBuilder tReport = new StringBuilder();
        int tFails;
        Source tSrc;

        class Source
        {
            public int Beams, Decors, Sticks, Fluids, Stands, Guests;
            public string DecorSig = "";
            public double BeamLen;
        }

        void StartSelfTest()
        {
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / 32, cz = spawn.Z / 32, want = 3 * 8, loaded = 0;
            bool started = false;
            for (int x = cx - 1; x <= cx + 1; x++)
                for (int z = cz - 1; z <= cz + 6; z++)
                {
                    sapi.WorldManager.LoadChunkColumnPriority(x, z, new ChunkLoadOptions
                    {
                        KeepLoaded = true,
                        OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() =>
                        {
                            if (++loaded < want || started) return;
                            started = true;
                            SafeStep(() => BuildSource(spawn));
                        }, "vawetest")
                    });
                }
        }

        void SafeStep(Action a)
        {
            try { a(); }
            catch (Exception e) { tFails++; TLog("CRASH " + e); FinishSelfTest(); }
        }

        void TLog(string s)
        {
            sapi.Logger.Notification("[vawe selftest] " + s);
            tReport.AppendLine(s);
        }

        void TWait(Action then, int ms = 500)
        {
            sapi.Event.RegisterCallback(_ => SafeStep(() =>
            {
                if (current != null || queue.Count > 0 || heldCount > 0) TWait(then, 500);
                else sapi.Event.RegisterCallback(__ => SafeStep(then), 1500);
            }), ms);
        }

        Block B(string code) => sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);

        // a block that stays put in mid-air (raw rock breaks when floating)
        Block Marker => sapi.World.GetBlock(new AssetLocation("game:stonebricks-andesite")) ?? sapi.World.Blocks.First(b => b?.Code?.Path.StartsWith("stonebricks") == true);

        void BuildSource(BlockPos spawn)
        {
            var ba = sapi.World.BlockAccessor;
            int y = ba.GetTerrainMapheightAt(spawn) + 30;
            tBase = new BlockPos(spawn.X - 5, y, spawn.Z - 5);
            var granite = B("game:rock-granite");
            var andesite = Marker;

            // clear the test lane, then the floor
            for (int x = -2; x < 14; x++) for (int z = -2; z < 7 * 24; z++) for (int dy = -1; dy < 10; dy++)
            {
                var p = tBase.AddCopy(x, dy, z);
                ba.SetBlock(0, p);
                ba.SetBlock(0, p, BlockLayersAccess.Fluid);
            }
            // and armor stands left from an earlier run in the same world
            foreach (var old in sapi.World.GetEntitiesInsideCuboid(tBase.AddCopy(-2, -1, -2), tBase.AddCopy(14, 10, 7 * 24), e => e.Code?.Path == "armorstand")) old.Die(EnumDespawnReason.Removed);
            for (int x = 0; x < 10; x++) for (int z = 0; z < 10; z++) ba.SetBlock(granite.BlockId, tBase.AddCopy(x, 0, z));

            // a support beam from (1,1,1) to the centre of the andesite marker at (5,3,3)
            ba.SetBlock(andesite.BlockId, tBase.AddCopy(5, 3, 3));
            var beamBlock = B("game:supportbeam-aged");
            var anchor = tBase.AddCopy(1, 1, 1);
            ba.SetBlock(beamBlock.BlockId, anchor);
            var beh = ba.GetBlockEntity(anchor)?.GetBehavior<BEBehaviorSupportBeam>() ?? throw new Exception("beam block has no beam behaviour");
            beh.AddBeam(new Vec3f(0.5f, 0.5f, 0.5f), new Vec3f(4.5f, 2.5f, 2.5f), BlockFacing.UP, beamBlock);
            ba.GetBlockEntity(anchor).MarkDirty(true);

            // decor: one on top of the floor, one on the east side of a pillar
            var decor = sapi.World.Blocks.FirstOrDefault(b => b?.Code != null && b.HasBehavior("Decor", sapi.ClassRegistry) && b.Code.Path.Contains("moss"))
                     ?? sapi.World.Blocks.First(b => b?.Code != null && b.HasBehavior("Decor", sapi.ClassRegistry));
            TLog("decor block used: " + decor.Code);
            ba.SetDecor(decor, tBase.AddCopy(7, 0, 7), BlockFacing.UP);
            ba.SetBlock(granite.BlockId, tBase.AddCopy(7, 1, 2));
            ba.SetDecor(decor, tBase.AddCopy(7, 1, 2), BlockFacing.EAST);

            // chest with 5 sticks
            var chestBlock = sapi.World.GetBlock(new AssetLocation("game:chest-east")) ?? sapi.World.Blocks.First(b => b?.EntityClass == "GenericTypedContainer");
            var chestPos = tBase.AddCopy(3, 1, 7);
            ba.SetBlock(chestBlock.BlockId, chestPos);
            var chest = ba.GetBlockEntity(chestPos) as BlockEntityContainer ?? throw new Exception("no chest BE");
            chest.Inventory[0].Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("game:stick")), 5);
            chest.MarkDirty(true);

            // water in a small basin
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) if (dx != 0 || dz != 0) ba.SetBlock(granite.BlockId, tBase.AddCopy(8 + dx, 1, 8 + dz));
            ba.SetBlock(B("game:water-still-7").BlockId, tBase.AddCopy(8, 1, 8), BlockLayersAccess.Fluid);

            // armor stand
            var standType = sapi.World.GetEntityType(new AssetLocation("game:armorstand"));
            var stand = sapi.World.ClassRegistry.CreateEntity(standType);
            stand.Pos.SetPos(tBase.X + 5.5, tBase.Y + 1, tBase.Z + 8.5);
            stand.Pos.Yaw = 0.3f;
            sapi.World.SpawnEntity(stand);

            SelfTestExtraSource(tBase);

            sapi.Event.RegisterCallback(_ => SafeStep(ExportSource), 1000);
        }

        /// <summary>Hook for blocks from other mods (VS Siding) when they are loaded.</summary>
        partial void SelfTestExtraSource(BlockPos at);

        void ExportSource()
        {
            // export with /vawe export, so the VS Siding panels go in the file too
            var res = Vawe($"export {TestFile} {At(tBase)} {At(tBase.AddCopy(9, 5, 9))}");
            TLog("/vawe export: " + res?.StatusMessage);
            string lerr = null;
            var sch = BlockSchematic.LoadFromFile(Path.Combine(WorldEditFolder(), TestFile + ".json"), ref lerr) ?? throw new Exception("export not readable by the game's loader: " + lerr);
            tSrc = Measure(tBase, 10, 10, "source");
            TLog($"source: beams {tSrc.Beams}, decors {tSrc.Decors}, sticks {tSrc.Sticks}, water {tSrc.Fluids}, armor stands {tSrc.Stands}, siding guests {tSrc.Guests} ({lastDetail})");
            TLog($"exported: {sch.Indices.Count} blocks, {sch.BlockEntities.Count} block entities, {sch.DecorIndices.Count} decors, {sch.Entities.Count} entities");
            Case1();
        }

        TextCommandResult Vawe(string cmd)
        {
            var callArgs = new TextCommandCallingArgs { Caller = new Caller { Type = EnumCallerType.Console, CallerRole = "admin", CallerPrivileges = new[] { "*" }, FromChatGroupId = GlobalConstants.ConsoleGroup } };
            TextCommandResult res = null;
            sapi.ChatCommands.ExecuteUnparsed("/vawe " + cmd, callArgs, r => res = r);
            if (res?.Status == EnumCommandStatus.Error) TLog("command failed: /vawe " + cmd + " -> " + res.StatusMessage);
            return res;
        }

        BlockPos Lane(int n) => tBase.AddCopy(0, 0, 24 * n);
        string At(BlockPos p) => $"=={p.X} =={p.Y} =={p.Z}";

        void Case1()
        {
            Vawe($"pasteat {TestFile} {At(Lane(1))} 0");
            TWait(() =>
            {
                Check("VAWE paste", Lane(1), 0, null);
                Vawe("undo");
                TWait(() => { CheckEmpty("VAWE undo", Lane(1)); Case2(); });
            });
        }

        void Case2()
        {
            Vawe($"pasteat {TestFile} {At(Lane(2))} 90");
            TWait(() => { Check("VAWE paste turned 90", Lane(2), 90, null); Case3(); });
        }

        void Case3()
        {
            Vawe($"pasteat {TestFile} {At(Lane(3))} 270 mirror:x");
            TWait(() => { Check("VAWE paste turned 270 + mirrored", Lane(3), 270, EnumAxis.X); Case4(); });
        }

        void Case4()
        {
            // the way /we paste with /we imr 90 does it (WorldEditWorkspace.PasteBlockData)
            string err = null;
            var data = BlockSchematic.LoadFromFile(Path.Combine(WorldEditFolder(), TestFile + ".json"), ref err);
            var at = Lane(4);
            var ba = sapi.World.GetBlockAccessorRevertable(true, true);
            var sch = data.ClonePacked();
            sch.TransformWhilePacked(sapi.World, EnumOrigin.BottomCenter, 90, null);
            sch.Init(ba);
            sch.Place(ba, sapi.World, at, EnumReplaceMode.ReplaceAll, true);
            sch.PlaceDecors(ba, at);
            ba.Commit();
            data.PlaceEntitiesAndBlockEntities(ba, sapi.World, at, data.BlockCodes, data.ItemCodes, false, null, 0, null, true);
            ba.CommitBlockEntityData();
            sapi.Event.RegisterCallback(_ => SafeStep(() =>
            {
                Check("vanilla /we paste with /we imr 90", at, 90, null);
                // and with no turn: the plain /we paste
                var at0 = Lane(5);
                var ba0 = sapi.World.GetBlockAccessorRevertable(true, true);
                var s0 = data.ClonePacked();
                s0.Init(ba0);
                s0.Place(ba0, sapi.World, at0, EnumReplaceMode.ReplaceAll, true);
                s0.PlaceDecors(ba0, at0);
                ba0.Commit();
                data.PlaceEntitiesAndBlockEntities(ba0, sapi.World, at0, data.BlockCodes, data.ItemCodes, false, null, 0, null, true);
                ba0.CommitBlockEntityData();
                sapi.Event.RegisterCallback(__ => SafeStep(() => { Check("vanilla /we paste", at0, 0, null); RepairAndRecheck("vanilla /we paste, after VAWE's chunk-load fix", at0); Case5(); }), 1500);
            }), 1500);
        }

        void Case5()
        {
            // the way worldgen places a structure: BlockSchematicStructure, turned by orientation
            var json = File.ReadAllText(Path.Combine(WorldEditFolder(), TestFile + ".json"));
            var st = JsonConvert.DeserializeObject<BlockSchematicStructure>(json);
            st.FromFile = new AssetLocation("vawe", TestFile);
            st.Unpack(sapi, 1);
            var at = Lane(6);
            st.PlaceReplacingBlocks(sapi.World.BlockAccessor, sapi.World, at, EnumReplaceMode.ReplaceAll, new Dictionary<int, Dictionary<int, int>>(), B("game:rock-granite").BlockId, true);
            sapi.Event.RegisterCallback(_ => SafeStep(() =>
            {
                Check("worldgen structure turned 90", at, 90, null);
                RepairAndRecheck("worldgen structure, after VAWE's chunk-load fix", at);
                Case6();
            }), 1500);
        }

        void RepairAndRecheck(string label, BlockPos at)
        {
            // what VAWE's chunk-load hook does when this area is next loaded
            VaweExtras.RegisterBeams(sapi, at.X - 1, at.Y, at.Z - 1, at.X + 12, at.Y + 8, at.Z + 12);
            Check(label, at, 0, null);
        }

        void Case6()
        {
            // vanilla /we flip x: the game calls TransformWhilePacked(0, X)
            string err = null;
            var data = BlockSchematic.LoadFromFile(Path.Combine(WorldEditFolder(), TestFile + ".json"), ref err);
            var before = data.ToJson();
            data.TransformWhilePacked(sapi.World, EnumOrigin.BottomCenter, 0, EnumAxis.X);
            TLog("vanilla /we flip (turn 0 + mirror x): " + (data.ToJson() == before ? "the file is unchanged, the game's mirror does nothing without a turn" : "the file changed"));
            FinishSelfTest();
        }

        Source Measure(BlockPos at, int sx, int sz, string label)
        {
            var ba = sapi.World.BlockAccessor;
            var sbp = sapi.ModLoader.GetModSystem<ModSystemSupportBeamPlacer>();
            var m = new Source();
            var andesite = Marker.BlockId;
            int beamEndsOnMarker = 0, indexed = 0, decorOnAir = 0;
            var sigs = new List<string>();
            guestDetail = "";
            for (int x = -1; x <= sx + 1; x++) for (int y = 0; y <= 7; y++) for (int z = -1; z <= sz + 1; z++)
            {
                var p = at.AddCopy(x, y, z);
                var beh = ba.GetBlockEntity(p)?.GetBehavior<BEBehaviorSupportBeam>();
                if (beh?.Beams != null)
                    foreach (var b in beh.Beams)
                    {
                        m.Beams++;
                        m.BeamLen = b.End.DistanceTo(b.Start);
                        var endW = b.End.ToVec3d().Add(p);
                        if (ba.GetBlock(endW.AsBlockPos).BlockId == andesite) beamEndsOnMarker++;
                        else TLog($"  {label}: column x5z3 y0-5: {string.Join(",", Enumerable.Range(0, 6).Select(yy => ba.GetBlock(at.AddCopy(5, yy, 3)).Code?.Path))}; andesite in box: {CountId(at, andesite)}; beam at {p.X - at.X},{p.Y - at.Y},{p.Z - at.Z} from {b.Start} to {b.End}, end block {ba.GetBlock(endW.AsBlockPos).Code}");
                        var se = new StartEnd { Start = b.Start.ToVec3d().Add(p), End = endW };
                        if (sbp.GetSbData(se.Start.AsBlockPos)?.Beams.Contains(se) == true) indexed++;
                    }
                var decors = ba.GetSubDecors(p);
                if (decors != null)
                    foreach (var kv in decors)
                    {
                        if (kv.Value == null) continue;
                        m.Decors++;
                        var face = BlockFacing.ALLFACES[kv.Key % 6];
                        if (ba.GetBlock(p.AddCopy(face)).BlockId == 0) decorOnAir++;
                        sigs.Add(ba.GetBlock(p).Code?.Path + ">" + ba.GetBlock(p.AddCopy(face)).Code?.Path);
                    }
                if (ba.GetBlockEntity(p) is BlockEntityContainer c)
                    foreach (var slot in c.Inventory) if (slot.Itemstack?.Collectible?.Code?.Path == "stick") m.Sticks += slot.StackSize;
                if (ba.GetBlock(p, BlockLayersAccess.Fluid).BlockId != 0) m.Fluids++;
                m.Guests += SelfTestCountGuests(p);
            }
            m.Stands = sapi.World.GetEntitiesInsideCuboid(at.AddCopy(-1, 0, -1), at.AddCopy(sx + 2, 8, sz + 2), e => e.Code?.Path == "armorstand").Length;
            lastDetail = $"beam ends on marker {beamEndsOnMarker}/{m.Beams}, in support map {indexed}/{m.Beams}, decors facing air {decorOnAir}/{m.Decors}";
            m.DecorSig = string.Join(" ", sigs.OrderBy(q => q));
            lastDetail += $", decor sides {m.DecorSig}" + (m.Guests > 0 ? ", guests" + guestDetail : "");
            beamOk = beamEndsOnMarker == m.Beams; indexOk = indexed == m.Beams; decorOk = tSrc == null || m.DecorSig == tSrc.DecorSig;
            return m;
        }

        string lastDetail; bool beamOk, indexOk, decorOk;

        int CountId(BlockPos at, int id)
        {
            int n = 0;
            for (int x = -1; x <= 12; x++) for (int y = -1; y <= 8; y++) for (int z = -1; z <= 12; z++) if (sapi.World.BlockAccessor.GetBlock(at.AddCopy(x, y, z)).BlockId == id) n++;
            return n;
        }

        partial void SelfTestCountGuestsImpl(BlockPos p, ref int n);
        int SelfTestCountGuests(BlockPos p) { int n = 0; SelfTestCountGuestsImpl(p, ref n); return n; }

        void Check(string label, BlockPos at, int rot, EnumAxis? flip)
        {
            var m = Measure(at, 10, 10, label);
            var parts = new List<string>
            {
                Part("beams", m.Beams, tSrc.Beams, beamOk && Math.Abs(m.BeamLen - tSrc.BeamLen) < 0.01),
                Part("beam support map", indexOk ? m.Beams : 0, tSrc.Beams, indexOk && m.Beams > 0),
                Part("decors", m.Decors, tSrc.Decors, decorOk),
                Part("chest sticks", m.Sticks, tSrc.Sticks, true),
                Part("water", m.Fluids, tSrc.Fluids, true),
                Part("armor stands", m.Stands, tSrc.Stands, true),
            };
            if (tSrc.Guests > 0) parts.Add(Part("siding guests", m.Guests, tSrc.Guests, true));
            bool ok = parts.All(s => s.EndsWith("ok"));
            if (!ok) tFails++;
            TLog($"{label}: {string.Join(", ", parts)} ({lastDetail}) -> {(ok ? "OK" : "LOST SOMETHING")}");
        }

        string Part(string name, int got, int want, bool extra) => $"{name} {got}/{want} " + (got == want && extra ? "ok" : "BAD");

        void CheckEmpty(string label, BlockPos at)
        {
            var m = Measure(at, 10, 10, label);
            bool ok = m.Beams == 0 && m.Decors == 0 && m.Sticks == 0 && m.Fluids == 0 && m.Stands == 0 && m.Guests == 0;
            var sbp = sapi.ModLoader.GetModSystem<ModSystemSupportBeamPlacer>();
            int stale = sbp.GetSbData(at.AddCopy(1, 1, 1))?.Beams.Count(b => b.Start.AsBlockPos.Equals(at.AddCopy(1, 1, 1))) ?? 0;
            if (stale > 0) ok = false;
            if (!ok) tFails++;
            TLog($"{label}: left behind beams {m.Beams}, support map entries {stale}, decors {m.Decors}, sticks {m.Sticks}, water {m.Fluids}, armor stands {m.Stands}, guests {m.Guests} -> {(ok ? "OK" : "LEFT SOMETHING")}");
        }

        void FinishSelfTest()
        {
            TLog(tFails == 0 ? "ALL OK" : $"{tFails} case(s) lost something");
            var outFile = Environment.GetEnvironmentVariable("VAWE_SELFTEST_OUT");
            if (!string.IsNullOrEmpty(outFile)) File.WriteAllText(outFile, tReport.ToString());
            sapi.Event.RegisterCallback(_ => sapi.Server.ShutDown(), 2000);
        }
    }
}
