using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vawe.Cui;

namespace Vawe
{
    /// <summary>
    /// The "vawecui" channel for the optional VAWE CUI client add-on. VAWE itself stays server-side only:
    /// nothing is sent to a player until their client says Hello, so vanilla clients never see a packet.
    /// The add-on's buttons and hotkeys just type /vawe commands, so there are no other server handlers.
    /// </summary>
    public partial class VaweSystem
    {
        IServerNetworkChannel cuiChannel;
        class CuiClient { public bool DrawsBoxes; public byte[] LastSent; public double LastSentMs; public int GhostSentFor; public int Version; public bool GhostOnly; }
        readonly Dictionary<string, CuiClient> cuiClients = new Dictionary<string, CuiClient>();
        double lastCuiMs;
        // smoothed blocks per second of the running job
        int rateJobId; long rateDone; double rateMs; float rate;

        void StartCuiLink()
        {
            if (!cfg.CuiEnabled) return;
            cuiChannel = sapi.Network.RegisterChannel(CuiProtocol.Channel)
                .RegisterMessageType<CuiHello>()
                .RegisterMessageType<CuiBox>()
                .RegisterMessageType<CuiJob>()
                .RegisterMessageType<CuiShape>()
                .RegisterMessageType<CuiState>()
                .RegisterMessageType<CuiGhost>()
                .RegisterMessageType<CuiRequest>()
                .RegisterMessageType<CuiBuild>()
                .RegisterMessageType<CuiInfo>()
                .RegisterMessageType<CuiPlan>()
                .RegisterMessageType<CuiMaterial>()
                .RegisterMessageType<CuiAsk>()
                .RegisterMessageType<CuiNumbers>()
                .RegisterMessageType<CuiBlockList>()
                .RegisterMessageType<CuiUpload>()
                .RegisterMessageType<CuiUploadReply>()
                .SetMessageHandler<CuiHello>(OnCuiHello)
                .SetMessageHandler<CuiRequest>(OnCuiRequest)
                .SetMessageHandler<CuiUpload>(OnCuiUpload);
            sapi.Event.PlayerDisconnect += pl => { cuiClients.Remove(pl.PlayerUID); uploads.Remove(pl.PlayerUID); };
            if (cfg.CuiHint) sapi.Event.PlayerNowPlaying += pl => sapi.Event.RegisterCallback(_ => CuiHint(pl, 0), 30000);
            sapi.Event.RegisterGameTickListener(_ => CuiTick(), Math.Max(100, cfg.CuiUpdateMs));
        }

        /// <summary>
        /// The menus are in the same zip as the server part, and the game only loads a player's copy when its version is
        /// exactly the server's (it leaves any other version out without a word). So a builder whose game has not said
        /// Hello is told once per VAWE version what to install. Players who cannot use VAWE never see it.
        /// </summary>
        void CuiHint(IServerPlayer pl, int tries)
        {
            try
            {
                if (pl == null || cuiClients.ContainsKey(pl.PlayerUID)) return;
                if (pl.ConnectionState != EnumClientState.Playing)
                {
                    // still picking a character (a first join): look again in a while, as long as they are connected
                    if (tries < 40 && System.Array.Exists(sapi.World.AllOnlinePlayers, p => p.PlayerUID == pl.PlayerUID))
                        sapi.Event.RegisterCallback(_ => CuiHint(pl, tries + 1), 30000);
                    return;
                }
                if (!pl.HasPrivilege(cfg.RequiredPrivilege)) return;
                string version = Mod?.Info?.Version ?? "";
                string key = "vawe-cuihint-" + pl.PlayerUID;
                var seen = sapi.WorldManager.SaveGame.GetData(key);
                if (seen != null && System.Text.Encoding.UTF8.GetString(seen) == version) return;
                sapi.WorldManager.SaveGame.StoreData(key, System.Text.Encoding.UTF8.GetBytes(version));
                pl.SendMessage(Vintagestory.API.Config.GlobalConstants.GeneralChatGroup,
                    $"VAWE {version}: want the on-screen menus, manual and wizard? Put vawe_{version}.zip in your own Mods folder. It must be exactly version {version}, the same as this server. All /vawe commands work without it. (Shown once.)",
                    EnumChatType.Notification);
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] menu hint failed: " + e.Message); }
        }

        void OnCuiHello(IServerPlayer pl, CuiHello hello)
        {
            bool builder = pl.HasPrivilege(cfg.RequiredPrivilege);
            // nothing to show players who cannot use VAWE; ghost users (VAWE CUI 1.3+) get their ghost only
            if (!builder && !(hello.Version >= 2 && pl.HasPrivilege(cfg.GhostPrivilege))) return;
            cuiClients[pl.PlayerUID] = new CuiClient { DrawsBoxes = hello.DrawsBoxes, Version = hello.Version, GhostOnly = !builder };
            if (ghostPlans.TryGetValue(pl.PlayerUID, out var gp)) { gp.SentSeq = -1; gp.ShellSentSeq = -1; } // a fresh client gets the whole ghost again
            if (cfg.DebugLog) sapi.Logger.Notification($"[vawe] VAWE CUI {hello.Version} connected for {pl.PlayerName}");
            SendCui(pl, force: true);
            SendNumbers(pl, null);
        }

        /// <summary>True when this player's VAWE CUI draws the boxes, so the server's highlight boxes are skipped.</summary>
        bool CuiDrawsBoxes(IPlayer pl) => pl != null && cuiClients.TryGetValue(pl.PlayerUID, out var c) && c.DrawsBoxes;

        void CuiTick()
        {
            if (cuiClients.Count == 0) return;
            double now = sapi.World.ElapsedMilliseconds;
            UpdateRate(now);
            foreach (var uid in cuiClients.Keys.ToList())
            {
                var pl = sapi.World.PlayerByUid(uid) as IServerPlayer;
                if (pl == null || pl.ConnectionState != EnumClientState.Playing) continue;
                SendCui(pl, force: false);
            }
            lastCuiMs = now;
        }

        void UpdateRate(double now)
        {
            var j = current;
            if (j == null || !j.Started) { rateJobId = 0; rate = 0; return; }
            if (rateJobId != j.Id) { rateJobId = j.Id; rateDone = j.Done; rateMs = now; rate = 0; return; }
            double dt = (now - rateMs) / 1000.0;
            if (dt < 0.4) return;
            float r = (float)((j.Done - rateDone) / dt);
            rate = rate <= 0 ? r : rate * 0.7f + r * 0.3f;
            rateDone = j.Done; rateMs = now;
        }

        void SendCui(IServerPlayer pl, bool force)
        {
            if (cuiChannel == null || !cuiClients.TryGetValue(pl.PlayerUID, out var cl)) return;
            double now = sapi.World.ElapsedMilliseconds;
            CuiState st;
            try { st = cl.GhostOnly ? new CuiState { ServerVersion = Mod?.Info?.Version, Features = CuiProtocol.FeatureGhostPlan, GhostOnly = true, SpeedMs = cfg.MillisecondsPerTick, MaxSpeedMs = 1 } : BuildCuiState(pl); }
            catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning("[vawe] CUI state failed: " + e.Message); return; }

            // The ghost of a held paste goes once per job, before the state that names it: whole, in parts, to CUI 1.3+
            var held = cl.GhostOnly ? null : PreviewOf(pl.PlayerUID);
            if (held != null && held.Kind == JobKind.Paste && held.Schem != null && cl.GhostSentFor != held.Id)
            {
                // finding the outside of a big build takes a moment: off the main thread. Nothing changes a held job's blocks
                var (schem, map, origin) = (held.Schem, held.Map, held.Origin);
                bool parts = cl.Version >= 2; int cap = cfg.CuiGhostMaxBlocks;
                Task.Run(() =>
                {
                    try
                    {
                        var g = BuildGhost(held.Id, schem, map, origin, parts ? int.MaxValue : cap);
                        var looks = parts ? GhostLooks(schem, g.Positions.Zip(g.BlockIds, (a, b) => ((uint)a, b))) : null;
                        sapi.Event.EnqueueMainThreadTask(() =>
                        {
                            if (PreviewOf(pl.PlayerUID) != held || pl.ConnectionState != EnumClientState.Playing) return; // gone meanwhile
                            if (parts) SendShell(pl, held.Id, g.OriginX, g.OriginY, g.OriginZ, g.Positions.Zip(g.BlockIds, (a, b) => (a, b)).ToList(), pl.Entity?.Pos, looks);
                            else cuiChannel.SendPacket(g, pl);
                        }, "vawe-ghost");
                    }
                    catch (Exception e) { sapi.Logger.Warning("[vawe] CUI ghost failed: " + e.Message); }
                });
                cl.GhostSentFor = held.Id;
            }
            if (cl.Version >= 2) PumpShells(pl);
            st.GhostJobId = held != null && cl.GhostSentFor == held.Id ? held.Id : 0;

            byte[] bytes;
            using (var ms = new MemoryStream()) { Serializer.Serialize(ms, st); bytes = ms.ToArray(); }
            if (!force && cl.LastSent != null && bytes.AsSpan().SequenceEqual(cl.LastSent) && now - cl.LastSentMs < 5000) return;
            cl.LastSent = bytes; cl.LastSentMs = now;
            cuiChannel.SendPacket(st, pl);
        }

        static CuiBox ToBox(Job j) => HeldBounds(j, out var a, out var b) ? new CuiBox(a.X, a.Y, a.Z, b.X, b.Y, b.Z) : null;

        CuiJob ToCuiJob(Job j, string uid, bool running)
        {
            var cj = new CuiJob
            {
                Id = j.Id, Label = j.Label, Kind = j.Kind.ToString(), Held = j.Held, Ready = j.Ready,
                Mine = j.OwnerUid != null && j.OwnerUid == uid, Group = j.Group,
                Done = j.Done, Total = j.Total, Box = ToBox(j),
                Pieces = j.Cells?.Count ?? 0, PieceIndex = j.Next,
                ClipTop = j.Kind == JobKind.Paste ? ClipsCeiling(j) : 0,
                LightWait = j.Kind == JobKind.Relight ? j.LightWaitNote : null,
            };
            if (running)
            {
                cj.Percent = j.Total > 0 ? (float)Math.Min(100, 100.0 * j.Done / j.Total) : 0;
                cj.Paused = paused;
                double now = sapi.World.ElapsedMilliseconds;
                cj.WaitingForChunks = j.WaitingSinceMs > 0 && now - j.WaitingSinceMs > 2000;
                cj.WaitNote = j == current ? noFreezeNote : null;
                cj.BlocksPerSecond = rateJobId == j.Id ? Math.Max(0, rate) : 0;
                if (cj.BlocksPerSecond > 0 && j.Total > j.Done) cj.SecondsLeft = (float)((j.Total - j.Done) / cj.BlocksPerSecond);
                else if (j.Started && j.Done > 0 && j.Done < j.Total)
                {
                    double secs = (now - j.StartedMs) / 1000;
                    cj.SecondsLeft = (float)(secs * (j.Total - j.Done) / j.Done);
                }
                if (j.Cells != null && j.Next < j.Cells.Count && j.Kind != JobKind.Relight && j.Kind != JobKind.Liquids)
                {
                    var c = j.Cells[j.Next];
                    cj.Piece = new CuiBox(c.MinX, c.MinY, c.MinZ, c.MaxX - 1, c.MaxY - 1, c.MaxZ - 1);
                }
            }
            return cj;
        }

        static CuiShape ToCuiShape(Shape s) => new CuiShape
        {
            Kind = (int)s.Kind, CX = s.CX, CY = s.CY, CZ = s.CZ, Radius = s.Radius, Height = s.Height, Thickness = s.Thickness, Half = s.Half, RX = s.RX, RY = s.RY, RZ = s.RZ,
            X1 = s.X1, Y1 = s.Y1, Z1 = s.Z1, X2 = s.X2, Y2 = s.Y2, Z2 = s.Z2, Faces = s.Faces,
        };

        CuiState BuildCuiState(IServerPlayer pl)
        {
            string uid = pl.PlayerUID;
            bool admin = pl.HasPrivilege(Privilege.controlserver);
            var st = new CuiState
            {
                Running = current != null ? ToCuiJob(current, uid, true) : null,
                SpeedMs = cfg.MillisecondsPerTick,
                LoadFactor = (float)loadFactor,
                MaxSpeedMs = admin || cfg.MaxSpeedMs <= 0 ? 200 : Math.Min(200, cfg.MaxSpeedMs),
                HeldBlocks = heldCount,
                RelightColumns = LightingColumnsLeft(),
                PreviewMode = previewPlayers.Contains(uid),
                Paused = paused,
                ServerVersion = Mod?.Info?.Version,
                Lighting = LightingStage(),
                Features = CuiProtocol.FeatureRequests | CuiProtocol.FeatureBatchPreview | CuiProtocol.FeatureGhostPlan | CuiProtocol.FeatureUpload,
                UploadMaxBytes = UploadMaxBytes(pl),
            };
            if (PreviewOf(uid) is Job mine) st.Queue.Add(ToCuiJob(mine, uid, false)); // your own preview first: the menu finds it there
            foreach (var j in queue.Take(Math.Max(1, cfg.CuiQueueShown))) st.Queue.Add(ToCuiJob(j, uid, false));

            // Undo steps, newest first: a batch or script is one step
            foreach (var g in undoRecords.GroupBy(UndoUnit).OrderByDescending(g => g.Max(r => r.JobId)).Take(10))
            {
                var r = g.OrderBy(x => x.JobId).First();
                st.UndoJobIds.Add(r.JobId);
                st.UndoSteps.Add(r.Group != 0 || r.Script != 0 ? $"{UnitLabel(r)} ({g.Count()} jobs)" : $"#{r.JobId} {r.Label}" + (r.Complete ? "" : " (cancelled part way)"));
            }

            var sel = SelectedRegion(uid);
            if (sel != null)
            {
                st.Selection = new CuiBox(sel.Min.X, sel.Min.Y, sel.Min.Z, sel.Max.X, sel.Max.Y, sel.Max.Z);
                if (sel.Kind != RegionKind.Box) st.SelectionShape = ToCuiShape(sel.ToShape(0));
            }

            var held = PreviewOf(uid);
            var s = held?.Shape;
            if (s != null)
            {
                st.HeldShape = ToCuiShape(s);
                st.HeldShape.Name = s.CustomName;
                if (s.Kind == ShapeKind.Custom) st.HeldShape.Skin = held.SkinCache ??= CustomSkin(s, 30000);
            }
            st.ExtraShapes.AddRange(ExternalShapeLines());
            return st;
        }

        /// <summary>The outer surface of a held paste (blocks with an empty neighbour), at most cap of them (old CUI clients: CuiGhostMaxBlocks).</summary>
        static CuiGhost BuildGhost(int jobId, BlockSchematic schem, Dictionary<int, Block> map, BlockPos origin, int cap)
        {
            uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            var solid = new Dictionary<uint, int>();
            for (int i = 0; i < schem.Indices.Count; i++)
            {
                if (!map.TryGetValue(schem.BlockIds[i], out var b) || b == null || b.BlockId == 0 || b.ForFluidsLayer) continue;
                solid[schem.Indices[i]] = b.BlockId;
            }
            uint Pack(int x, int y, int z) => (uint)x | ((uint)z << 10) | ((uint)y << 20);
            var surface = new List<(uint idx, int id)>();
            foreach (var kv in solid)
            {
                int x = (int)(kv.Key & mask), y = (int)((kv.Key >> 20) & mask), z = (int)((kv.Key >> 10) & mask);
                bool open = x == 0 || y == 0 || z == 0
                    || !solid.ContainsKey(Pack(x - 1, y, z)) || !solid.ContainsKey(Pack(x + 1, y, z))
                    || !solid.ContainsKey(Pack(x, y - 1, z)) || !solid.ContainsKey(Pack(x, y + 1, z))
                    || !solid.ContainsKey(Pack(x, y, z - 1)) || !solid.ContainsKey(Pack(x, y, z + 1));
                if (open) surface.Add((kv.Key, kv.Value));
            }
            var g = new CuiGhost { JobId = jobId, OriginX = origin.X, OriginY = origin.Y, OriginZ = origin.Z, SurfaceTotal = surface.Count };
            cap = Math.Max(0, cap);
            // Over the cap: thin out evenly, so the whole outline still shows
            IEnumerable<(uint idx, int id)> pick = surface;
            if (surface.Count > cap)
            {
                double step = (double)surface.Count / Math.Max(1, cap);
                pick = Enumerable.Range(0, cap).Select(i => surface[(int)(i * step)]);
            }
            foreach (var (idx, id) in pick) { g.Positions.Add((int)idx); g.BlockIds.Add(id); }
            return g;
        }
    }
}
