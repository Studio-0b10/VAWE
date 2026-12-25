using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// An area tied to a lever: pull it and the blocks are gone, pull it again and they are back exactly as they were,
    /// with what was in them and what hung on them. Any block that does something when it is right-clicked can be the lever.
    /// </summary>
    public class Tie
    {
        public string Id;
        public string Name;                      // only for ties other mods make, and for //ties
        public string Owner, OwnerName;
        public string Kind = "Box";
        public int[] Min, Max;                   // internal y, inclusive
        public double[] Round;                   // middle x y z and radii x y z
        public List<int[]> Levers = new List<int[]>();
        public bool HadLever;                    // when its last lever is gone, the tie goes too
        public double Seconds;                   // 0 = until the next pull
        public bool Quiet;                       // no sparkle and no sound
        public bool Hidden;                      // the chunks have the last word (see Piece), this is what we last saw

        [JsonIgnore] public bool? Wanted;        // a change that still has to happen: true = vanish, false = come back
        [JsonIgnore] public double WantedSinceMs, BackAtMs;
        [JsonIgnore] public string WaitingFor;
        [JsonIgnore] public string LastBy;
        [JsonIgnore] public bool Told, RemoveWhenBack;
        [JsonIgnore] Region region;

        [JsonIgnore] public Region Region => region ??= new Region
        {
            Kind = Enum.TryParse(Kind, out RegionKind k) ? k : RegionKind.Box,
            Min = new BlockPos(Min[0], Min[1], Min[2], 0), Max = new BlockPos(Max[0], Max[1], Max[2], 0),
            CX = Round?[0] ?? 0, CY = Round?[1] ?? 0, CZ = Round?[2] ?? 0, RX = Round?[3] ?? 0, RY = Round?[4] ?? 0, RZ = Round?[5] ?? 0,
        };

        public void SetRegion(Region r)
        {
            region = null;
            Kind = r.Kind.ToString();
            Min = new[] { r.Min.X, r.Min.Y, r.Min.Z }; Max = new[] { r.Max.X, r.Max.Y, r.Max.Z };
            Round = r.Kind == RegionKind.Box ? null : new[] { r.CX, r.CY, r.CZ, r.RX, r.RY, r.RZ };
        }

        public bool HasLever(BlockPos p) => Levers.Any(l => l[0] == p.X && l[1] == p.InternalY && l[2] == p.Z);
    }

    /// <summary>
    /// The vanished blocks of one tie in one chunk. It is kept inside that chunk, so the chunk is always saved either with the
    /// blocks or with this, never with both or neither: a crash can not lose a chest or double one.
    /// </summary>
    class TiePiece
    {
        public Tie Tie;                          // a copy, so blocks can come back even when the list of ties was lost
        public VaweSchematic Blocks;             // positions from the chunk's lowest corner
    }

    public partial class VaweSystem
    {
        const string TieListKey = "vawe:ties", TieChunkKey = "vawe:ties";
        /// <summary>In api.ObjectCache: a dictionary of functions for other mods. See README, "For other mods".</summary>
        public const string TieApiKey = "vawe:ties";

        readonly Dictionary<string, Tie> ties = new Dictionary<string, Tie>();
        readonly Dictionary<(int, int, int), double> lastPull = new Dictionary<(int, int, int), double>();
        readonly List<System.Func<IServerPlayer, bool>> mayTie = new List<System.Func<IServerPlayer, bool>>();
        readonly List<System.Func<IServerPlayer, BlockPos, bool>> ownLand = new List<System.Func<IServerPlayer, BlockPos, bool>>();
        double lastLeverCheckMs;

        void StartTies()
        {
            sapi.Event.SaveGameLoaded += LoadTies;
            sapi.Event.GameWorldSave += SaveTies;
            sapi.Event.DidUseBlock += (pl, sel) =>
            {
                if (sel?.Position == null || ties.Count == 0) return;
                if (sapi.ModLoader.GetModSystem<ModSystemBlockReinforcement>()?.IsLockedForInteract(sel.Position, pl) == true) return;
                Pulled(sel.Position, null, pl);
            };
            // DonJon's Workshop announces its levers, buttons, floor plates and relays, also when a cord or a foot works them
            sapi.Event.RegisterEventBusListener(OnDevice, 0.5, "djworkshop:signal");
            sapi.Event.ChunkColumnLoaded += (at, chunks) => { foreach (var c in chunks) Adopt(c as IServerChunk); };
            sapi.Event.RegisterGameTickListener(_ => TieTick(), 250);
            OfferTieApi();
        }

        void LoadTies()
        {
            try
            {
                var data = sapi.WorldManager.SaveGame.GetData(TieListKey);
                if (data == null) return;
                foreach (var t in JsonConvert.DeserializeObject<List<Tie>>(Encoding.UTF8.GetString(data)) ?? new List<Tie>()) ties[t.Id] = t;
            }
            catch (Exception e) { sapi.Logger.Error("[vawe] the list of tied levers could not be read: " + e); }
        }

        void SaveTies() => sapi.WorldManager.SaveGame.StoreData(TieListKey, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(ties.Values.ToList())));

        // ------------------------------------------------------------------ what a chunk holds

        static Dictionary<string, TiePiece> Pieces(IServerChunk c)
        {
            var data = c?.GetServerModdata(TieChunkKey);
            return data == null || data.Length == 0 ? null : JsonConvert.DeserializeObject<Dictionary<string, TiePiece>>(Encoding.UTF8.GetString(data));
        }

        static void SetPieces(IServerChunk c, Dictionary<string, TiePiece> p)
        {
            c.SetServerModdata(TieChunkKey, p == null || p.Count == 0 ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(p)));
            c.MarkModified();
        }

        /// <summary>A chunk with vanished blocks of a tie we don't know (the server went down before the list was saved): take the tie over.</summary>
        void Adopt(IServerChunk c)
        {
            try
            {
                var p = Pieces(c);
                if (p == null) return;
                foreach (var kv in p)
                {
                    if (!ties.TryGetValue(kv.Key, out var t)) { if (kv.Value.Tie == null) continue; ties[kv.Key] = t = kv.Value.Tie; }
                    t.Hidden = true;
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] vanished blocks in a chunk could not be read: " + e.Message); }
        }

        List<(int cx, int cy, int cz)> ChunksOf(Region r)
        {
            var list = new List<(int, int, int)>();
            for (int cx = r.Min.X / CS; cx <= r.Max.X / CS; cx++)
                for (int cz = r.Min.Z / CS; cz <= r.Max.Z / CS; cz++)
                    for (int cy = r.Min.Y / CS; cy <= r.Max.Y / CS; cy++) list.Add((cx, cy, cz));
            return list;
        }

        bool AllLoaded(Region r)
        {
            double now = sapi.World.ElapsedMilliseconds;
            bool all = true;
            foreach (var (cx, cy, cz) in ChunksOf(r))
                if (sapi.WorldManager.GetChunk(cx, cy, cz) == null) { all = false; RequestColumn(cx, cz, cy * CS / Dims.Boundary, now); }
            return all;
        }

        // ------------------------------------------------------------------ pulling

        void OnDevice(string name, ref EnumHandling handling, IAttribute data)
        {
            if (ties.Count == 0 || data is not ITreeAttribute t || !t.HasAttribute("x")) return;
            var pos = new BlockPos(t.GetInt("x"), t.GetInt("y"), t.GetInt("z"), t.GetInt("dim"));
            bool on = t.GetBool("on");
            var by = sapi.World.PlayerByUid(t.GetString("playerUid") ?? "") as IServerPlayer;
            switch (t.GetString("device"))
            {
                case "pushbutton": if (on) Pulled(pos, null, by); break;
                case "lever": case "hiddenlever": Pulled(pos, null, by); break;
                default: Pulled(pos, on, by); break; // plates, eyes and relays: gone while it is on
            }
        }

        /// <summary>want: null = the other way round.</summary>
        void Pulled(BlockPos pos, bool? want, IServerPlayer by)
        {
            var mine = ties.Values.Where(t => t.HasLever(pos)).ToList();
            if (mine.Count == 0) return;
            if (want == null)
            {
                // a Workshop lever is heard twice: as a device and as a used block
                var key = (pos.X, pos.InternalY, pos.Z);
                double now = sapi.World.ElapsedMilliseconds;
                if (lastPull.TryGetValue(key, out double at) && now - at < 200) return;
                lastPull[key] = now;
            }
            foreach (var t in mine) Want(t, want ?? !(t.Wanted ?? t.Hidden), by);
        }

        void Want(Tie t, bool hide, IServerPlayer by = null)
        {
            t.LastBy = by?.PlayerUID;
            t.Told = false;
            t.WaitingFor = null;
            t.BackAtMs = 0;
            t.Wanted = hide;
            t.WantedSinceMs = sapi.World.ElapsedMilliseconds;
            Work(t);
        }

        void Work(Tie t)
        {
            if (t.Wanted is not bool hide) return;
            if (!AllLoaded(t.Region))
            {
                if (hide && sapi.World.ElapsedMilliseconds - t.WantedSinceMs > 60000) t.Wanted = null;
                return;
            }
            try
            {
                if (hide) Vanish(t);
                else if (!Return(t)) return;
            }
            catch (Exception e)
            {
                sapi.Logger.Error($"[vawe] tied blocks at {Show(t.Region.Min)}: {e}");
            }
            t.Wanted = null;
            t.WaitingFor = null;
            if (t.RemoveWhenBack && !t.Hidden) ties.Remove(t.Id);
        }

        void TieTick()
        {
            if (ties.Count == 0) return;
            double now = sapi.World.ElapsedMilliseconds;
            bool check = now - lastLeverCheckMs > 1000;
            if (check) lastLeverCheckMs = now;
            foreach (var t in ties.Values.ToList())
            {
                if (check) CheckLevers(t);
                if (t.Hidden && t.Seconds > 0 && t.Wanted == null)
                {
                    if (t.BackAtMs == 0) t.BackAtMs = now + t.Seconds * 1000; // also after a restart: the time starts over
                    if (now >= t.BackAtMs) { t.BackAtMs = 0; t.Told = true; t.Wanted = false; t.WantedSinceMs = now; }
                }
                if (t.Wanted != null) Work(t);
            }
        }

        /// <summary>A lever that is gone (broken, blown up, built over with air) is off the tie. Without any lever left the blocks come back and the tie ends.</summary>
        void CheckLevers(Tie t)
        {
            if (!t.HadLever || t.RemoveWhenBack) return;
            t.Levers.RemoveAll(l => sapi.WorldManager.GetChunk(l[0] / CS, l[1] / CS, l[2] / CS) != null && SolidAt(l[0], l[1], l[2]).BlockId == 0);
            if (t.Levers.Count == 0) Untie(t);
        }

        void Untie(Tie t)
        {
            if (!t.Hidden && t.Wanted == null) { ties.Remove(t.Id); return; }
            t.RemoveWhenBack = true;
            Want(t, false);
        }

        // ------------------------------------------------------------------ gone and back

        static uint Spot(int x, int y, int z) => (uint)((y & 31) << 20 | (z & 31) << 10 | (x & 31));

        void Vanish(Tie t)
        {
            var r = t.Region;
            var acc = sapi.World.BlockAccessor;
            var levers = new HashSet<(int, int, int)>(ties.Values.SelectMany(o => o.Levers).Select(l => (l[0], l[1], l[2])));
            var pieces = new Dictionary<(int, int, int), VaweSchematic>();
            var spots = new List<BlockPos>();
            for (int x = r.Min.X; x <= r.Max.X; x++)
                for (int y = r.Min.Y; y <= r.Max.Y; y++)
                    for (int z = r.Min.Z; z <= r.Max.Z; z++)
                    {
                        if (!r.Contains(x, y, z) || levers.Contains((x, y, z))) continue;
                        var pos = new BlockPos(x, y, z);
                        var solid = SolidAt(x, y, z);
                        if (solid.BlockId == 0 && FluidAt(x, y, z).BlockId == 0) continue;
                        CloseFor(acc.GetBlockEntity(pos));
                        var key = (x / CS, y / CS, z / CS);
                        if (!pieces.TryGetValue(key, out var s)) pieces[key] = s = Clip.NewSchematic();
                        StoreSpot(s, Spot(x, y, z), pos, solid, null);
                        spots.Add(pos);
                    }
            foreach (var g in SidingGuests.In(sapi, r.Min.X, r.Min.Y, r.Min.Z, r.Max.X + 1, r.Max.Y + 1, r.Max.Z + 1))
            {
                if (!r.Contains(g.X, g.Y, g.Z) || !pieces.TryGetValue((g.X / CS, g.Y / CS, g.Z / CS), out var s)) continue;
                (s.VaweSidingGuests ??= new List<SidingGuest>()).Add(g);
                SidingGuests.Put(sapi, new BlockPos(g.X, g.Y, g.Z), null, null);
            }
            t.Hidden = pieces.Count > 0 || AnyPiece(t);
            if (pieces.Count == 0) return;

            if (cfg.KeepBeamSupportMap) VaweExtras.UnregisterBeams(sapi, r.Min.X, r.Min.Y, r.Min.Z, r.Max.X + 1, r.Max.Y + 1, r.Max.Z + 1);
            foreach (var kv in pieces)
            {
                var chunk = sapi.WorldManager.GetChunk(kv.Key.Item1, kv.Key.Item2, kv.Key.Item3);
                var have = Pieces(chunk) ?? new Dictionary<string, TiePiece>();
                // still something of this tie in here (half of it was saved before a crash): keep both, the older blocks win
                if (have.TryGetValue(t.Id, out var old)) Merge(old.Blocks, kv.Value); else have[t.Id] = new TiePiece { Tie = t, Blocks = kv.Value };
                SetPieces(chunk, have);
            }
            var ba = sapi.World.GetBlockAccessorBulkUpdate(false, true);
            foreach (var p in spots) { ba.SetBlock(0, p); ba.SetBlock(0, p, BlockLayersAccess.Fluid); }
            ba.Commit();
            Tell(spots);
            WakeWater(spots);
            if (!t.Quiet) Sparkle(t, spots);
        }

        static void Merge(VaweSchematic into, VaweSchematic add)
        {
            var used = new HashSet<uint>(into.Indices);
            foreach (var kv in add.BlockCodes) into.BlockCodes.TryAdd(kv.Key, kv.Value);
            foreach (var kv in add.ItemCodes) into.ItemCodes.TryAdd(kv.Key, kv.Value);
            for (int i = 0; i < add.Indices.Count; i++) if (!used.Contains(add.Indices[i])) { into.Indices.Add(add.Indices[i]); into.BlockIds.Add(add.BlockIds[i]); }
            for (int i = 0; i < add.DecorIndices.Count; i++) if (!used.Contains(add.DecorIndices[i])) { into.DecorIndices.Add(add.DecorIndices[i]); into.DecorIds.Add(add.DecorIds[i]); }
            foreach (var kv in add.BlockEntities) if (!used.Contains(kv.Key)) into.BlockEntities[kv.Key] = kv.Value;
            foreach (var g in add.VaweSidingGuests ?? new List<SidingGuest>()) if (!used.Contains(Spot(g.X, g.Y, g.Z))) (into.VaweSidingGuests ??= new List<SidingGuest>()).Add(g);
        }

        bool AnyPiece(Tie t) => ChunksOf(t.Region).Any(c => Pieces(sapi.WorldManager.GetChunk(c.cx, c.cy, c.cz) as IServerChunk)?.ContainsKey(t.Id) == true);

        /// <summary>False when something is in the way: then nothing changes, and it is tried again until the spot is free.</summary>
        bool Return(Tie t)
        {
            var chunks = new List<(IServerChunk chunk, BlockPos at, Dictionary<string, TiePiece> all, VaweSchematic s)>();
            foreach (var (cx, cy, cz) in ChunksOf(t.Region))
            {
                var c = sapi.WorldManager.GetChunk(cx, cy, cz) as IServerChunk;
                var all = Pieces(c);
                if (all != null && all.TryGetValue(t.Id, out var piece)) chunks.Add((c, new BlockPos(cx * CS, cy * CS, cz * CS), all, piece.Blocks));
            }
            if (chunks.Count == 0) { t.Hidden = false; return true; }

            var put = new List<(BlockPos pos, Block block)>();
            foreach (var c in chunks)
                for (int i = 0; i < c.s.Indices.Count; i++)
                {
                    var b = c.s.BlockCodes.TryGetValue(c.s.BlockIds[i], out var code) ? sapi.World.GetBlock(code) ?? ReplacementFor(code) : null;
                    if (b == null) { sapi.Logger.Warning($"[vawe] a vanished block no longer exists in this game: {code}"); continue; }
                    put.Add((At(c.at, c.s.Indices[i]), b));
                }
            string blocked = InTheWay(t, put);
            if (blocked != null)
            {
                t.WaitingFor = blocked;
                if (!t.Told && t.LastBy != null && sapi.World.PlayerByUid(t.LastBy) is IServerPlayer pl)
                    pl.SendMessage(GlobalConstants.GeneralChatGroup, $"Those blocks come back as soon as nothing is in the way ({blocked}).", EnumChatType.Notification);
                t.Told = true;
                return false;
            }

            var ba = sapi.World.GetBlockAccessorBulkUpdate(false, true);
            var wet = new HashSet<BlockPos>(put.Where(p => p.block.ForFluidsLayer).Select(p => p.pos));
            var spots = put.Select(p => p.pos).Distinct().ToList();
            foreach (var p in spots) if (!wet.Contains(p)) ba.SetBlock(0, p, BlockLayersAccess.Fluid); // water that ran into the gap
            var full = new HashSet<BlockPos>(put.Where(p => !p.block.ForFluidsLayer).Select(p => p.pos));
            foreach (var p in spots) if (!full.Contains(p)) ba.SetBlock(0, p); // snow or grass where only water was
            foreach (var (pos, block) in put) if (block.ForFluidsLayer) ba.SetBlock(block.BlockId, pos, BlockLayersAccess.Fluid); else ba.SetBlock(block.BlockId, pos);
            ba.Commit();
            foreach (var c in chunks)
            {
                foreach (var kv in c.s.BlockEntities) Refill(At(c.at, kv.Key), kv.Value, c.s);
                if (c.s.DecorIndices.Count > 0) try { c.s.PlaceDecors(sapi.World.BlockAccessor, c.at); } catch (Exception e) { sapi.Logger.Warning("[vawe] decor of vanished blocks not put back: " + e.Message); }
                foreach (var g in c.s.VaweSidingGuests ?? new List<SidingGuest>()) SidingGuests.Put(sapi, new BlockPos(g.X, g.Y, g.Z), g.Code, g.Data);
                c.all.Remove(t.Id);
                SetPieces(c.chunk, c.all);
            }
            var r = t.Region;
            if (cfg.KeepBeamSupportMap) VaweExtras.RegisterBeams(sapi, r.Min.X, r.Min.Y, r.Min.Z, r.Max.X + 1, r.Max.Y + 1, r.Max.Z + 1);
            t.Hidden = false;
            Tell(spots);
            if (!t.Quiet) Sparkle(t, spots);
            return true;
        }

        static BlockPos At(BlockPos chunk, uint spot) => new BlockPos(chunk.X + (int)(spot & 0x3ff), chunk.InternalY + (int)(spot >> 20 & 0x3ff), chunk.Z + (int)(spot >> 10 & 0x3ff));

        void Refill(BlockPos pos, string data, VaweSchematic s)
        {
            try
            {
                var be = sapi.World.BlockAccessor.GetBlockEntity(pos);
                if (be == null) { sapi.Logger.Warning($"[vawe] nothing at {pos} to put the contents of a vanished block back in."); return; }
                var tree = s.DecodeBlockEntityData(data);
                tree.SetInt("posx", pos.X); tree.SetInt("posy", pos.InternalY); tree.SetInt("posz", pos.Z);
                be.FromTreeAttributes(tree, sapi.World);
                be.OnLoadCollectibleMappings(sapi.World, s.BlockCodes, s.ItemCodes, 0, false);
                be.Pos = pos.Copy();
                be.MarkDirty(true);
            }
            catch (Exception e) { sapi.Logger.Error($"[vawe] contents of the vanished block at {pos} not put back: {e}"); }
        }

        /// <summary>Someone standing where a block returns, or a block somebody built there. Nobody gets walled in and nothing gets overwritten.</summary>
        string InTheWay(Tie t, List<(BlockPos pos, Block block)> put)
        {
            var solid = new HashSet<(int, int, int)>();
            foreach (var (pos, block) in put)
            {
                if (block.ForFluidsLayer) continue;
                var now = sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
                if (now.BlockId != 0 && now.Replaceable < 6000) return $"{now.GetPlacedBlockName(sapi.World, pos)} at {Show(pos)}";
                if (block.CollisionBoxes?.Length > 0) solid.Add((pos.X, pos.InternalY, pos.Z));
            }
            var r = t.Region;
            foreach (var e in sapi.World.GetEntitiesInsideCuboid(Dims.Real(r.Min.AddCopy(-1, -3, -1)), Dims.Real(r.Max.AddCopy(2, 2, 2)), e => e is EntityAgent && e.Alive))
            {
                if (e is EntityPlayer { Player: IServerPlayer pl } && pl.WorldData.CurrentGameMode == EnumGameMode.Spectator) continue;
                var box = e.CollisionBox ?? e.SelectionBox;
                if (box == null) continue;
                const double In = 0.02; // touching is not standing in it
                int x1 = (int)Math.Floor(e.Pos.X + box.X1 + In), x2 = (int)Math.Floor(e.Pos.X + box.X2 - In);
                int y1 = (int)Math.Floor(e.Pos.InternalY + box.Y1 + In), y2 = (int)Math.Floor(e.Pos.InternalY + box.Y2 - In);
                int z1 = (int)Math.Floor(e.Pos.Z + box.Z1 + In), z2 = (int)Math.Floor(e.Pos.Z + box.Z2 - In);
                for (int x = x1; x <= x2; x++) for (int y = y1; y <= y2; y++) for (int z = z1; z <= z2; z++)
                            if (solid.Contains((x, y, z))) return e.GetName();
            }
            return null;
        }

        /// <summary>Anyone with this chest open has it closed first, or they could take things out of a chest that is already put away.</summary>
        void CloseFor(BlockEntity be)
        {
            if (be is not IBlockEntityContainer { Inventory: InventoryBase inv }) return;
            foreach (var pl in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
                if (pl.InventoryManager != null && inv.HasOpened(pl)) pl.InventoryManager.CloseInventory(inv);
        }

        /// <summary>Sent as "looks different", not as "changed": the game would check the neighbours and drop torches, ladders and loose stone beside the gap.</summary>
        void Tell(List<BlockPos> spots)
        {
            var acc = sapi.World.BlockAccessor;
            foreach (var p in spots) { acc.MarkBlockDirty(p); acc.GetBlockEntity(p)?.MarkDirty(true); }
        }

        /// <summary>Water and lava beside the gap are the exception: they start to run.</summary>
        void WakeWater(List<BlockPos> spots)
        {
            var gone = new HashSet<BlockPos>(spots);
            var seen = new HashSet<BlockPos>();
            foreach (var p in spots)
                foreach (var f in BlockFacing.ALLFACES)
                {
                    var n = p.AddCopy(f);
                    if (gone.Contains(n) || !seen.Add(n)) continue;
                    var fluid = sapi.World.BlockAccessor.GetBlock(n, BlockLayersAccess.Fluid);
                    if (fluid.BlockId != 0) fluid.OnNeighbourBlockChange(sapi.World, n, p);
                }
        }

        void Sparkle(Tie t, List<BlockPos> spots)
        {
            var r = t.Region;
            var mid = Dims.Real(new BlockPos((r.Min.X + r.Max.X) / 2, (r.Min.Y + r.Max.Y) / 2, (r.Min.Z + r.Max.Z) / 2, 0));
            sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/swoosh"), mid.X + 0.5, mid.InternalY + 0.5, mid.Z + 0.5, null, 0.7f, 24, 0.7f);
            int step = Math.Max(1, spots.Count / 60);
            for (int i = 0; i < spots.Count; i += step)
            {
                var p = spots[i];
                sapi.World.SpawnParticles(new SimpleParticleProperties
                {
                    MinQuantity = 4, AddQuantity = 4, LifeLength = 0.7f, addLifeLength = 0.5f, GravityEffect = -0.02f, MinSize = 0.15f, MaxSize = 0.4f,
                    ParticleModel = EnumParticleModel.Quad, VertexFlags = 200, WithTerrainCollision = false,
                    Color = ColorUtil.ToRgba(220, 190, 160 + sparkRand.Next(60), 255),
                    MinPos = new Vec3d(p.X, p.InternalY, p.Z), AddPos = new Vec3d(1, 1, 1), MinVelocity = new Vec3f(-0.15f, 0, -0.15f), AddVelocity = new Vec3f(0.3f, 0.35f, 0.3f),
                    OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -180f),
                });
            }
        }

        // ------------------------------------------------------------------ who may tie what

        bool FullTies(IServerPlayer pl) => pl.HasPrivilege(cfg.RequiredPrivilege);

        /// <summary>Editors of the world, holders of the TiePrivilege, and whoever another mod lets (a skill that was learned, a free building realm).</summary>
        bool MayTie(IServerPlayer pl)
        {
            if (pl == null) return false;
            if (FullTies(pl) || !string.IsNullOrEmpty(cfg.TiePrivilege) && pl.HasPrivilege(cfg.TiePrivilege)) return true;
            foreach (var f in mayTie) try { if (f(pl)) return true; } catch (Exception e) { sapi.Logger.Warning("[vawe] a mod's rule for ties failed: " + e.Message); }
            return false;
        }

        bool OwnLand(IServerPlayer pl, BlockPos pos)
        {
            foreach (var f in ownLand) try { if (f(pl, pos)) return true; } catch (Exception e) { sapi.Logger.Warning("[vawe] a mod's rule for land failed: " + e.Message); }
            var claims = sapi.World.Claims.Get(pos);
            return claims?.Length > 0 && claims.All(c => c.OwnedByPlayerUid == pl.PlayerUID || c.OwnedByPlayerGroupUid != 0 && pl.GetGroup((int)c.OwnedByPlayerGroupUid) != null);
        }

        /// <summary>Null when it is fine. World editors only have the size limit; everyone else stays small, near, and on their own land.</summary>
        string TieProblem(IServerPlayer pl, Region r, BlockPos lever)
        {
            bool full = FullTies(pl);
            int max = full ? cfg.TieMaxBlocks : cfg.TieLimitBlocks;
            if (r.BoxVolume > max * 8L) return $"That is too big for a lever (at most {max:N0} blocks).";
            if (Dims.Of(r.Min.Y) != Dims.Of(lever.Y)) return "The blocks and the lever are not in the same world.";
            long n = 0;
            for (int x = r.Min.X; x <= r.Max.X; x++) for (int y = r.Min.Y; y <= r.Max.Y; y++) for (int z = r.Min.Z; z <= r.Max.Z; z++)
                    {
                        if (!r.Contains(x, y, z)) continue;
                        if (SolidAt(x, y, z).BlockId != 0 || FluidAt(x, y, z).BlockId != 0) n++;
                        if (!full && !OwnLand(pl, new BlockPos(x, y, z))) return "Only blocks on your own land.";
                    }
            if (n > max) return $"That is {n:N0} blocks. A lever can take {max:N0}.";
            if (n == 0) return "There is nothing in that area.";
            if (full) return null;
            if (!OwnLand(pl, Dims.Real(lever))) return "The lever has to be on your own land too.";
            int far = new[] { r.Min.X - lever.X, lever.X - r.Max.X, r.Min.Y - lever.Y, lever.Y - r.Max.Y, r.Min.Z - lever.Z, lever.Z - r.Max.Z }.Max();
            if (far > cfg.TieLimitDistance) return $"The lever is too far away (at most {cfg.TieLimitDistance} blocks).";
            if (ties.Values.Count(t => t.Owner == pl.PlayerUID) >= cfg.TieLimitCount) return $"You already have {cfg.TieLimitCount} of these. //untie one first.";
            return null;
        }

        // ------------------------------------------------------------------ tying

        TextCommandResult MakeTie(IServerPlayer pl, BlockPos lever, double seconds, bool quiet)
        {
            var r = SelectedRegion(pl.PlayerUID);
            if (r == null) return No("Mark the blocks first: left click one corner with the wand, right click the other. Then tie them to the lever.");
            lever = Dims.Flat(lever);
            if (r.BoxVolume <= 8L * Math.Max(cfg.TieMaxBlocks, cfg.TieLimitBlocks) && !AllLoaded(r)) return No("Part of that area is not loaded. Go closer and try again.");
            string problem = TieProblem(pl, r, lever);
            if (problem != null) return No(problem);
            var same = ties.Values.FirstOrDefault(t => t.Kind == r.Kind.ToString() && t.Region.Min.Equals(r.Min) && t.Region.Max.Equals(r.Max) && !t.RemoveWhenBack && (FullTies(pl) || t.Owner == pl.PlayerUID));
            if (same != null)
            {
                same.Seconds = seconds; same.Quiet = quiet;
                if (same.HasLever(lever)) return Ok("This lever already works those blocks.");
                same.Levers.Add(new[] { lever.X, lever.Y, lever.Z });
                same.HadLever = true;
                return Ok("Tied. Both levers work the same blocks now.");
            }
            var tie = new Tie { Id = Guid.NewGuid().ToString("N")[..12], Owner = pl.PlayerUID, OwnerName = pl.PlayerName, Seconds = seconds, Quiet = quiet, HadLever = true };
            tie.SetRegion(r);
            tie.Levers.Add(new[] { lever.X, lever.Y, lever.Z });
            ties[tie.Id] = tie;
            sapi.Logger.Audit($"{pl.PlayerName} tied the blocks from {Show(r.Min)} to {Show(r.Max)} to the lever at {Show(lever)}.");
            return Ok(seconds > 0 ? $"Tied. Pull it and they vanish, and come back after {seconds.ToString("0.#", CultureInfo.InvariantCulture)} seconds." : "Tied. Pull it and they vanish, pull it again and they are back.");
        }

        /// <summary>Sneak and right click a lever, button or floor plate with the wand: the marked blocks are tied to it. On anything else the wand marks as always.</summary>
        bool WandTies(IServerPlayer pl, BlockPos pos)
        {
            if (pl.Entity?.Controls.ShiftKey != true || SelectedRegion(pl.PlayerUID) == null) return false;
            string code = sapi.World.BlockAccessor.GetBlock(pos).Code?.Path ?? "";
            if (!code.Contains("lever") && !code.Contains("button") && !code.Contains("switch") && !code.StartsWith("floorplate")) return false;
            var res = MakeTie(pl, pos, 0, false);
            pl.SendMessage(GlobalConstants.CurrentChatGroup, Plain(res.StatusMessage), res.Status == EnumCommandStatus.Success ? EnumChatType.CommandSuccess : EnumChatType.CommandError);
            return true;
        }

        BlockPos LeverInSight(IServerPlayer pl) => Dims.Flat(pl.CurrentBlockSelection?.Position) ?? LookedAt(pl, 10);

        TextCommandResult OnTie(TextCommandCallingArgs a, SlashArgs w)
        {
            var pl = (IServerPlayer)a.Caller.Player;
            double seconds = 0;
            if (w.Count > 1 || w.Count == 1 && (!double.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || !(seconds >= 0 && seconds <= 86400))) return null;
            var at = LeverInSight(pl);
            return at == null ? No("Look at the lever.") : MakeTie(pl, at, seconds, w.Has('q'));
        }

        TextCommandResult OnUntie(TextCommandCallingArgs a, SlashArgs w)
        {
            var pl = (IServerPlayer)a.Caller.Player;
            var at = LeverInSight(pl);
            var all = at == null ? new List<Tie>() : ties.Values.Where(t => t.HasLever(at)).ToList();
            if (all.Count == 0) return No("Look at a lever that has blocks tied to it.");
            var mine = all.Where(t => FullTies(pl) || t.Owner == pl.PlayerUID).ToList();
            if (mine.Count == 0) return No("That is someone else's.");
            foreach (var t in mine)
            {
                t.Levers.RemoveAll(l => l[0] == at.X && l[1] == at.Y && l[2] == at.Z);
                if (t.Levers.Count == 0) Untie(t);
            }
            return Ok(mine.Any(t => t.Hidden) ? "Untied. The blocks come back when nothing is in the way." : "Untied.");
        }

        TextCommandResult OnTies(TextCommandCallingArgs a, SlashArgs w)
        {
            var pl = a.Caller.Player as IServerPlayer;
            var list = ties.Values.Where(t => pl == null || FullTies(pl) || t.Owner == pl.PlayerUID).ToList();
            if (w.Count > 0 && w[0] is "show" or "hide")
            {
                if (w.Count != 2 || !int.TryParse(w[1], out int n) || n < 1 || n > list.Count) return null;
                var t = list[n - 1];
                Want(t, w[0] == "hide", pl);
                return Ok(t.WaitingFor != null ? $"Waiting: {t.WaitingFor} is in the way." : "Done.");
            }
            if (w.Count > 0) return null;
            if (list.Count == 0) return Ok("No blocks are tied to a lever.");
            return Ok(string.Join("\n", list.Take(40).Select((t, i) => $"{i + 1}. {t.Name ?? "blocks"} at {Show(t.Region.Min)}" + (t.OwnerName != null && t.Owner != pl?.PlayerUID ? $" ({t.OwnerName})" : "")
                + (t.Levers.Count > 0 ? ", lever at " + string.Join(" and ", t.Levers.Select(l => Show(new BlockPos(l[0], l[1], l[2], 0)))) : "")
                + (t.WaitingFor != null ? $": waiting, {t.WaitingFor} is in the way" : t.Hidden ? ": gone now" : ": there")))
                + (list.Count > 40 ? $"\n... and {list.Count - 40} more" : "") + "\n//ties show|hide <number> works one without its lever.");
        }

        // ------------------------------------------------------------------ for other mods

        Tie Named(string name) => ties.Values.FirstOrDefault(t => t.Name != null && t.Name == name && !t.RemoveWhenBack);

        void OfferTieApi()
        {
            sapi.ObjectCache[TieApiKey] = new Dictionary<string, object>
            {
                // name, corner, corner, seconds until it comes back by itself (0 = never), quiet -> made. The blocks may still be missing: it takes what is there when it vanishes.
                ["make"] = (System.Func<string, BlockPos, BlockPos, double, bool, bool>)((name, a, b, seconds, quiet) =>
                {
                    if (string.IsNullOrEmpty(name) || a == null || b == null) return false;
                    var r = Region.Box(Dims.Flat(a), Dims.Flat(b));
                    if (r.BoxVolume > cfg.TieMaxBlocks || Dims.Of(r.Min.Y) != Dims.Of(r.Max.Y)) return false;
                    var t = Named(name);
                    if (t != null && (t.Hidden || t.Wanted != null)) return false;
                    if (t == null) { t = new Tie { Id = Guid.NewGuid().ToString("N")[..12], Name = name }; ties[t.Id] = t; }
                    t.SetRegion(r); t.Seconds = Math.Max(0, seconds); t.Quiet = quiet;
                    return true;
                }),
                ["lever"] = (System.Func<string, BlockPos, bool>)((name, at) =>
                {
                    if (Named(name) is not Tie t || at == null) return false;
                    if (!t.HasLever(at)) t.Levers.Add(new[] { at.X, at.InternalY, at.Z });
                    return t.HadLever = true;
                }),
                ["hide"] = (System.Func<string, bool>)(name => { if (Named(name) is not Tie t) return false; Want(t, true); return true; }),
                ["show"] = (System.Func<string, bool>)(name => { if (Named(name) is not Tie t) return false; Want(t, false); return true; }),
                ["hidden"] = (System.Func<string, bool>)(name => Named(name)?.Hidden == true),
                ["remove"] = (System.Func<string, bool>)(name => { if (Named(name) is not Tie t) return false; Untie(t); return true; }),
                // rules: who may tie besides world editors, and which land counts as theirs besides their claims
                ["may"] = (System.Action<System.Func<IServerPlayer, bool>>)(f => mayTie.Add(f)),
                ["land"] = (System.Action<System.Func<IServerPlayer, BlockPos, bool>>)(f => ownLand.Add(f)),
            };
        }
    }
}
