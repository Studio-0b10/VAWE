using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Vawe.Cui
{
    /// <summary>
    /// VAWE's client UI (was the separate VAWE CUI add-on, now in the same zip as VAWE). It only loads on clients, and
    /// stays asleep on servers without VAWE. It says Hello on the "vawecui" channel when the server runs
    /// VAWE 1.7.0+, then shows what the server sends. Every button and hotkey just types a /vawe command.
    /// </summary>
    public class CuiSystem : ModSystem
    {
        public const string ConfigFile = "vawecui.json";

        public ICoreClientAPI Capi;
        public CuiConfig Cfg;
        public CuiState State;            // null until the server answers
        public CuiGhost Ghost;            // the held preview's ghost (parts put together)
        public CuiGhost PlanShell;        // the build-by-hand ghost's outer surface (parts put together)
        public CuiPlan Plan;              // the build-by-hand ghost, null = none
        public int GhostGen, PlanShellGen;  // bump when a new ghost starts (not on its later parts)
        public event Action PlanChanged;
        public GhostRenderer Ghosts;
        GhostDialog ghostDialog;
        public double StateMs;            // when State arrived
        public readonly HashSet<int> ShownJobs = new HashSet<int>(); // queued jobs whose box is shown from the panel
        public event Action StateChanged;

        IClientNetworkChannel channel;
        HudJob hud;
        PanelDialog panel;
        SettingsDialog settings;
        WizardDialog wizard;
        WorldOverlay overlay;
        BlockNumberLabels numberLabels;
        LevelFlight flight;
        BuilderLight light;
        public WandLook Wand;
        bool helloSent;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            Capi = api;
            // The old separate add-on does the same job on the same channel: if it is still installed, let it and stay out of the way
            if (api.ModLoader.IsModEnabled("vawecui"))
            {
                api.Logger.Warning("[vawe] The old VAWE CUI add-on (vawecui) is still installed. VAWE now has it built in: remove vawecui_x.y.z.zip from your Mods folder. Using the old add-on for now.");
                return;
            }
            try { Cfg = api.LoadModConfig<CuiConfig>(ConfigFile); } catch (Exception e) { api.Logger.Warning("[vawecui] Bad config, using defaults: " + e.Message); }
            Cfg ??= new CuiConfig();
            SaveConfig();

            channel = api.Network.RegisterChannel(CuiProtocol.Channel)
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
                .SetMessageHandler<CuiState>(OnState)
                .SetMessageHandler<CuiGhost>(OnGhost)
                .SetMessageHandler<CuiInfo>(OnInfo)
                .SetMessageHandler<CuiPlan>(OnPlan)
                .SetMessageHandler<CuiNumbers>(p => numberLabels?.Take(p))
                .SetMessageHandler<CuiBlockList>(p => numberLabels?.SaveList(p))
                .SetMessageHandler<CuiUploadReply>(r => Sender.OnReply(r))
                .SetMessageHandler<CuiAsk>(a => new AskDialog(api, a).TryOpen());

            Sender = new BuildSender(api, this);
            numberLabels = new BlockNumberLabels(api, this);
            flight = new LevelFlight(api, this);
            light = new BuilderLight(api, this);
            hud = new HudJob(api, this);
            panel = new PanelDialog(api, this);
            settings = new SettingsDialog(api, this);
            wizard = new WizardDialog(api, this);
            Manual = ManualData.Load(api);
            overlay = new WorldOverlay(api, this);
            Wand = new WandLook(api, this);
            api.Event.RegisterRenderer(overlay, EnumRenderStage.Opaque, "vawecui");
            Ghosts = new GhostRenderer(api, this);
            api.Event.RegisterRenderer(Ghosts, EnumRenderStage.Opaque, "vawecui-ghost");
            ghostDialog = new GhostDialog(api, this);

            RegisterHotkeys();
            api.Event.ChatMessage += OnChat;
            api.Event.LevelFinalize += SayHello;
            // In case the channel connects a little after the level is ready
            api.Event.RegisterGameTickListener(_ => { if (!helloSent) SayHello(); }, 2000);
        }

        void SayHello()
        {
            if (helloSent || channel == null || !channel.Connected) return;
            helloSent = true;
            channel.SendPacket(new CuiHello { Version = CuiProtocol.Version, DrawsBoxes = true });
            hud.TryOpen();
        }

        void OnState(CuiState st)
        {
            if (State == null) Capi.Logger.Notification($"[vawecui] Connected to VAWE {st.ServerVersion} on this server.");
            State = st;
            StateMs = Capi.World.ElapsedMilliseconds;
            if (State.Queue == null) State.Queue = new List<CuiJob>();
            if (State.UndoSteps == null) State.UndoSteps = new List<string>();
            ShownJobs.RemoveWhere(id => !State.Queue.Exists(j => j.Id == id));
            StateChanged?.Invoke();
        }

        // ------------------------------------------------------------------ wizard: build list and settings (VAWE 1.8+)

        public BuildSender Sender;             // Minecraft builds from this PC (the Import tab)
        public void Send(CuiUpload part) { if (channel != null && channel.Connected) channel.SendPacket(part); }

        public ManualData Manual;
        public List<CuiBuild> Builds;          // null until asked for
        public bool BuildsPartial;
        public List<string> ServerSettings;

        /// <summary>The server understands CuiRequest (VAWE 1.8+).</summary>
        public bool CanAsk => State != null && (State.Features & CuiProtocol.FeatureRequests) != 0;

        public void Ask(string what)
        {
            if (!CanAsk || channel == null || !channel.Connected) return;
            channel.SendPacket(new CuiRequest { What = what });
        }

        void OnInfo(CuiInfo info)
        {
            if (info.What == "builds") { Builds = info.Builds ?? new List<CuiBuild>(); BuildsPartial = info.Partial; }
            else if (info.What == "settings") ServerSettings = info.Settings ?? new List<string>();
            StateChanged?.Invoke();
        }

        /// <summary>Ghosts come whole from old servers, in parts (nearest you first) from VAWE 1.9+. JobId -1 = the build-by-hand ghost.</summary>
        void OnGhost(CuiGhost g)
        {
            var have = g.JobId == -1 ? PlanShell : Ghost;
            bool more = have != null && g.Part > 0 && have.JobId == g.JobId && have.OriginX == g.OriginX && have.OriginY == g.OriginY && have.OriginZ == g.OriginZ;
            g.ReadLooks();
            var newRel = g.Positions; var newIds = g.BlockIds;
            if (more)
            {
                have.Positions.AddRange(g.Positions);
                have.BlockIds.AddRange(g.BlockIds);
                foreach (var kv in g.LookOfPosition) have.LookOfPosition[kv.Key] = kv.Value;
                have.Part = g.Part;
                g = have;
            }
            if (g.JobId == -1)
            {
                PlanShell = g;
                if (!more) PlanShellGen++;
                // later parts add on, so a big ghost fills in around you without being rebuilt from scratch
                if (more && Ghosts.Has("planshell")) Ghosts.Add("planshell", g.OriginX, g.OriginY, g.OriginZ, newRel, newIds, g.LookOfPosition);
                else PlanChanged?.Invoke();
            }
            else
            {
                Ghost = g;
                if (!more) GhostGen++;
                if (more && Ghosts.Has("preview")) Ghosts.Add("preview", g.OriginX, g.OriginY, g.OriginZ, newRel, newIds, g.LookOfPosition);
                else StateChanged?.Invoke();
            }
        }

        void OnPlan(CuiPlan p)
        {
            if (p == null || !p.Active) { Plan = null; PlanShell = null; }
            else Plan = p;
            PlanChanged?.Invoke();
        }

        public void OpenGhostDialog() { if (ghostDialog.IsOpened()) ghostDialog.TryClose(); else ghostDialog.TryOpen(); }

        public void SaveConfig() => Capi.StoreModConfig(Cfg, ConfigFile);

        /// <summary>The preview the wizard asked for: its keys, and folding the menu away.</summary>
        public HeldPreview Preview => wizard?.Preview;

        /// <summary>One command per chat line, a moment apart so the server reads them in order.</summary>
        public void CommandsInOrder(List<string> cmds)
        {
            for (int i = 0; i < cmds.Count; i++)
            {
                string s = cmds[i];
                if (i == 0) Command(s);
                else Capi.Event.RegisterCallback(_ => Command(s), 150 * i);
            }
        }

        /// <summary>Everything the add-on does on the server goes through here: a /vawe chat command, as if typed.</summary>
        public void Command(string args) { lastCommandMs = Capi.World.ElapsedMilliseconds; Capi.SendChatMessage("/vawe " + args); }

        long lastCommandMs = -100000;
        /// <summary>The server's last answer to a command (shown in the wizard, so it is seen even with the chat hidden behind the dialog).</summary>
        public string LastReply;
        public bool LastReplyError;
        public double LastReplyMs;

        void OnChat(int groupId, string message, EnumChatType type, string data)
        {
            if (string.IsNullOrEmpty(message)) return;
            bool answer = type == EnumChatType.CommandSuccess || type == EnumChatType.CommandError;
            bool soon = Capi.World.ElapsedMilliseconds - lastCommandMs < 10000 && type == EnumChatType.Notification && !message.Contains("% (");
            if (!answer && !soon) return;
            LastReply = StripTags(message);
            LastReplyError = type == EnumChatType.CommandError;
            LastReplyMs = Capi.World.ElapsedMilliseconds;
            StateChanged?.Invoke();
        }

        static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", "").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");

        public bool Active => State != null;

        // ------------------------------------------------------------------ hotkeys (rebindable in the game's controls menu)

        void RegisterHotkeys()
        {
            var inp = Capi.Input;
            void Key(string code, string name, GlKeys key, Func<bool> handler)
            {
                inp.RegisterHotKey(code, name, key, HotkeyType.GUIOrOtherControls, false, true, true); // Ctrl+Shift+key
                inp.SetHotKeyHandler(code, _ => handler());
            }
            Key("vawecui-panel", "VAWE: open the VAWE panel", GlKeys.V, () => { if (State?.GhostOnly == true) { OpenGhostDialog(); return true; } if (panel.IsOpened()) panel.TryClose(); else panel.TryOpen(); return true; });
            Key("vawecui-confirm", "VAWE: build the held preview (/vawe confirm)", GlKeys.Enter, () => { if (Active && !Preview.End("confirm")) Command("confirm"); return Active; });
            Key("vawecui-cancel", "VAWE: cancel the running job or held preview (/vawe cancel)", GlKeys.BackSpace, () => { if (Active && !Preview.End("cancel")) Command("cancel"); return Active; });
            Key("vawecui-pause", "VAWE: pause or resume (/vawe pause, /vawe resume)", GlKeys.P, () => { if (Active) Command(State.Paused ? "resume" : "pause"); return Active; });
            Key("vawecui-hud", "VAWE: show or hide the HUD", GlKeys.H, () => { Cfg.ShowHud = !Cfg.ShowHud; SaveConfig(); StateChanged?.Invoke(); return true; });
            Key("vawecui-faster", "VAWE: faster (/vawe speed), or lift the preview", GlKeys.PageUp, () => Preview.Move(0, 0, 1) || ChangeSpeed(+1));
            Key("vawecui-slower", "VAWE: slower (/vawe speed), or lower the preview", GlKeys.PageDown, () => Preview.Move(0, 0, -1) || ChangeSpeed(-1));
            Key("vawecui-settings", "VAWE: open VAWE CUI settings", GlKeys.O, () => { if (settings.IsOpened()) settings.TryClose(); else settings.TryOpen(); return true; });
            Key("vawecui-flight", "VAWE: My Creative Mode (level flight) on or off", GlKeys.F, () => { Capi.ShowChatMessage(flight.Switch()); return true; });
            inp.RegisterHotKey(LevelFlight.FastKey, "VAWE: fly faster (only in My Creative Mode)", GlKeys.Tab, HotkeyType.MovementControls); // read by LevelFlight itself
            Key("vawecui-wizard", "VAWE: open the wizard and manual", GlKeys.M, () => { if (Cfg.ClassicMode || State?.GhostOnly == true) return false; if (wizard.IsOpened()) wizard.TryClose(); else wizard.TryOpen(); return true; });
            Key("vawecui-ghost", "VAWE: open the ghost panel (build by hand)", GlKeys.G, () => { OpenGhostDialog(); return true; });
            Key("vawecui-ghostup", "VAWE: move the preview away from you, or the ghost a layer up", GlKeys.Up, () => { if (Preview.Move(1, 0, 0)) return true; if (Plan == null) return false; Command("ghost next"); return true; });
            Key("vawecui-ghostdown", "VAWE: move the preview towards you, or the ghost a layer down", GlKeys.Down, () => { if (Preview.Move(-1, 0, 0)) return true; if (Plan == null) return false; Command("ghost prev"); return true; });
            Key("vawecui-left", "VAWE: move the preview to your left", GlKeys.Left, () => Preview.Move(0, -1, 0));
            Key("vawecui-right", "VAWE: move the preview to your right", GlKeys.Right, () => Preview.Move(0, 1, 0));
            Key("vawecui-turn", "VAWE: turn the preview", GlKeys.R, () => Preview.Turn());
        }

        bool ChangeSpeed(int dir)
        {
            if (!Active) return false;
            int ms = State.SpeedMs + dir * Math.Max(1, Cfg.SpeedStep);
            SetSpeed(ms);
            return true;
        }

        public void SetSpeed(int ms)
        {
            if (!Active) return;
            ms = Math.Clamp(ms, 1, Math.Max(1, State.MaxSpeedMs));
            if (ms == State.SpeedMs) return;
            State.SpeedMs = ms; // show it right away; the server confirms on the next update
            Command("speed " + ms);
            StateChanged?.Invoke();
        }

        public void OpenSettings() => settings.TryOpen();
        public void OpenWizard(int tab = -1) { if (Cfg.ClassicMode) return; if (tab >= 0) wizard.Tab = tab; if (wizard.IsOpened()) wizard.Recompose(); else wizard.TryOpen(); }
        public void RaiseChanged() => StateChanged?.Invoke();

        public override void Dispose()
        {
            overlay?.Dispose();
            numberLabels?.Dispose();
            flight?.Dispose();
            light?.Dispose();
            Ghosts?.Dispose();
            Wand?.Dispose();
            hud?.Dispose();
            Sender?.Dispose();
            base.Dispose();
        }

        // ------------------------------------------------------------------ text helpers shared by the HUD and the panel

        public static string Duration(double s) => s < 0 ? "?" : s < 60 ? $"{s:0}s" : s < 3600 ? $"{(int)(s / 60)}m {(int)(s % 60)}s" : $"{(int)(s / 3600)}h {(int)(s % 3600 / 60)}m";

        public static string Rate(float bps) => bps >= 1e6 ? $"{bps / 1e6:0.0}M" : bps >= 1e4 ? $"{bps / 1e3:0}k" : bps >= 1e3 ? $"{bps / 1e3:0.0}k" : $"{bps:0}";

        public static string SpeedName(int ms) => ms <= 2 ? "gentle" : ms <= 4 ? "slow" : ms <= 12 ? "normal" : ms <= 35 ? "fast" : "turbo";

        /// <summary>The world (dimension) an internal y lies in: main world 0, other worlds (Manifold, DonJon's Realms) sit above 32768.</summary>
        public static int DimOf(int y) => y >= 32768 ? y / 32768 : 0;
        /// <summary>The world this player is in now. VAWE draws only what is in this world (a realm paste must not show in the main world).</summary>
        public int MyDim => Capi?.World?.Player?.Entity?.Pos?.Dimension ?? 0;
        public bool InMyWorld(int y) => DimOf(y) == MyDim;

        /// <summary>Coordinates as the game shows them on screen (x and z relative to the world spawn).</summary>
        public string Show(int x, int y, int z)
        {
            int sx = 0, sz = 0;
            try { var sp = Capi.World.DefaultSpawnPosition; if (sp != null) { sx = (int)sp.X; sz = (int)sp.Z; } } catch { }
            return $"{x - sx} {y % 32768} {z - sz}"; // y as seen, in whatever world (other worlds sit above 32768)
        }

        public string JobLine(CuiJob j)
        {
            if (j == null) return "";
            string state = j.Paused ? " - paused" : !string.IsNullOrEmpty(j.WaitNote) ? " - " + j.WaitNote : j.WaitingForChunks ? " - waiting for chunks" : "";
            // while it waits, show why instead of a rate that sinks towards "0 blocks/s" and looks broken
            string rate = j.BlocksPerSecond >= 1 && state.Length == 0 ? $" - {Rate(j.BlocksPerSecond)} blocks/s" : "";
            string left = j.SecondsLeft >= 0 ? $" - {Duration(j.SecondsLeft)} left" : "";
            return $"#{j.Id} {j.Label}: {j.Percent:0}%{rate}{left}{state}";
        }

        public static string Bar(float percent, int width = 24)
        {
            int n = (int)Math.Round(Math.Clamp(percent, 0, 100) / 100 * width);
            return "[" + new string('|', n) + new string('.', width - n) + "]";
        }
    }
}
