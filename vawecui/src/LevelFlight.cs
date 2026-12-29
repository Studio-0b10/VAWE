using System;
using System.Globalization;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Vawe.Cui
{
    /// <summary>
    /// My Creative Mode, "MC mode" for short: while you fly in Creative or Spectator, forward and backward stay level wherever you look, and up and
    /// down go at full flying speed (the game gives them half). Only on this player's own screen: nothing is asked of the server and
    /// the game's own axis lock is left as it is, so it survives a rejoin and a change of game mode. Gliding, walking and swimming don't change.
    /// The keys: Tab (its own entry in the controls screen), the sprint key or a double tap on forward make you go twice as fast until you let go
    /// of forward. A short tap is a small step at any flying speed, and letting go stops you. Coming down with Shift until you stand puts you on your
    /// feet; only the game's own double tap on jump makes you fly again. On foot in Creative you walk at walking speed, whatever the flying speed is.
    /// With only the big map open, jump and sneak still take you up and down.
    /// In Creative you also reach only as far as an arm would (the game gives 100 blocks). The game's own reach setting is never touched, so
    /// off means exactly what the player had before. The magic wand and the built-in WorldEdit tools keep their long reach.
    /// </summary>
    public class LevelFlight : IDisposable
    {
        const string HarmonyId = "vawecui-flight";
        /// <summary>How far you can place, break and use in creative with the switch on, in blocks from your eyes.</summary>
        public const float Reach = 6f;
        /// <summary>Its own entry in the game's controls screen. Outside My Creative Mode the key goes to whatever else is on it.</summary>
        public const string FastKey = "vawecui-fast";
        /// <summary>Flying speeds, by the numbers F1 and F2 show: the normal one, unless the player has set another (10.9 blocks a second, the pace builders
        /// from elsewhere have in their fingers; the game sends speeds in steps of 1/64), and where Tab takes you.</summary>
        public const float NormalSpeed = 66 / 64f, FastSpeed = 5f;
        /// <summary>When you fly nearly that fast already, Tab goes to twice your own speed instead, but never past this. The game itself has no top speed.</summary>
        public const float Faster = 2f, TopSpeed = 10f;
        const float StepSeconds = 0.2f, SpeedUpSeconds = 0.4f; // so long a press moves you as at flying speed 1, then it grows to the speed you set
        const int DoubleTapMs = 350;
        static LevelFlight active;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;
        readonly StoneRow stones;
        object worldEdit;          // the game's own WorldEdit, for the tools that work at a distance
        bool lookedForWorldEdit;

        long listener;
        bool fastHeld, latched, forwardDown; // latched: fast until forward is let go
        bool wantSprint, wantJump, wantSneak; // held for the player where the game would let go
        long lastForwardMs = -10000, lastFlyTapMs = -10000, lastLandMs = -10000;
        float sinceMove, sinceClimb, ownPace = 1;
        bool speedOurs; // My Creative Mode is on and has seen to the flying speed

        public LevelFlight(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi; this.sys = sys;
            active = this;
            capi.Event.OnSendChatMessage += OnChat;
            capi.Event.KeyDown += OnKeyDown;
            capi.Event.KeyUp += OnKeyUp;
            capi.Input.InWorldAction += KeepHeld;
            listener = capi.Event.RegisterGameTickListener(Tick, 20);
            harmony = new Harmony(HarmonyId);
            try
            {
                harmony.Patch(AccessTools.Method(typeof(EntityControls), nameof(EntityControls.CalcMovementVectors)), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(Steer)));
                harmony.Patch(AccessTools.Method(typeof(PModuleInAir), nameof(PModuleInAir.ApplyFlying)), postfix: new HarmonyMethod(typeof(LevelFlight), nameof(Climb)));
                harmony.Patch(AccessTools.Method(typeof(PModuleOnGround), nameof(PModuleOnGround.Applicable)), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(NoWalking)));
                harmony.Patch(AccessTools.Method(typeof(EntityBehaviorPlayerPhysics), "HandleSteppingOnBlocks"), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(NoSteppingUp)));
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] My Creative Mode is not possible with this game version: " + e.Message); }
            try
            {
                var look = AccessTools.Method("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions:UpdateCurrentSelection") ?? throw new MissingMethodException("UpdateCurrentSelection");
                harmony.Patch(look, prefix: new HarmonyMethod(typeof(LevelFlight), nameof(ShortenReach)), finalizer: new HarmonyMethod(typeof(LevelFlight), nameof(GiveReachBack)));
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] My Creative Mode can't shorten the reach with this game version: " + e.Message); }
            stones = new StoneRow(capi, () => On(out var me) && me.WorldData.CurrentGameMode == EnumGameMode.Creative ? me : null);
        }

        /// <summary>Whether these are the controls of this player, flying, with the switch on.</summary>
        bool Flies(EntityControls c)
        {
            if (!sys.Cfg.MyCreativeMode) return false;
            var me = capi.World?.Player;
            return me?.Entity != null && c == me.Entity.Controls && c.IsFlying && !c.Gliding && me.WorldData.FreeMove;
        }

        /// <summary>The switch is on, and this player is on their own feet or wings in Creative or Spectator.</summary>
        bool On(out IClientPlayer me)
        {
            me = capi.World?.Player;
            return sys.Cfg.MyCreativeMode && me?.Entity != null && me.WorldData != null && me.Entity.MountedOn == null
                && me.WorldData.CurrentGameMode is EnumGameMode.Creative or EnumGameMode.Spectator;
        }

        bool Walks(EntityControls c) => On(out var me) && c == me.Entity.Controls && !c.IsFlying && !c.Gliding && !me.WorldData.FreeMove;

        /// <summary>Only the big map is open: the game lets you walk with it but takes jump and sneak away. Any other window keeps its keys (Shift-click in the inventory).</summary>
        bool OnlyTheMapIsOpen()
        {
            bool map = false;
            foreach (var g in capi.Gui.OpenedGuis)
            {
                if (g.DialogType != EnumDialogType.Dialog) continue;
                if (g is not GuiDialogWorldMap) return false;
                map = true;
            }
            return map;
        }

        bool AtTheKeys => capi.Input.MouseGrabbed || OnlyTheMapIsOpen();

        KeyCombination Mapped(string code) => capi.Input.GetHotKeyByCode(code)?.CurrentMapping;
        bool Pressed(string code) => Mapped(code) is KeyCombination k && k.KeyCode >= 0 && k.KeyCode < capi.Input.KeyboardKeyState.Length && capi.Input.KeyboardKeyState[k.KeyCode];

        /// <summary>Comes before every other use of the key, so nothing else on Tab (the chat window, picking a monster) answers while you build.</summary>
        void OnKeyDown(KeyEvent e)
        {
            if (!On(out _) || !AtTheKeys) return;
            long now = capi.ElapsedMilliseconds;
            var fly = Mapped("fly");
            if (fly?.SecondKeyCode is int second && e.KeyCode == fly.KeyCode && e.KeyCode2 == second)
            {
                // the third of three quick taps is not a second double tap, or it would undo the first
                if (now - lastFlyTapMs < DoubleTapMs) e.KeyCode2 = 0; else lastFlyTapMs = now;
            }
            if (Mapped("walkforward") is KeyCombination w && e.KeyCode == w.KeyCode && !forwardDown)
            {
                forwardDown = true;
                if (now - lastForwardMs < DoubleTapMs) latched = true;
                lastForwardMs = now;
            }
            if (Mapped(FastKey) is KeyCombination f && e.KeyCode == f.KeyCode && e.AltPressed == f.Alt && (e.CtrlPressed || !f.Ctrl))
            {
                fastHeld = true;
                e.Handled = true;
            }
        }

        void OnKeyUp(KeyEvent e)
        {
            if (e.KeyCode == Mapped("walkforward")?.KeyCode) forwardDown = false;
            if (e.KeyCode == Mapped(FastKey)?.KeyCode) fastHeld = false;
        }

        /// <summary>The game sets the controls from the keys every 20 ms; this comes right after it.</summary>
        void Tick(float dt)
        {
            wantSprint = wantJump = wantSneak = false;
            KeepSpeed();
            if (!On(out var me)) { fastHeld = latched = false; return; }
            var c = me.Entity.Controls;
            bool flying = Flies(c), keys = AtTheKeys;
            if (!c.Forward && !Pressed("walkforward") || c.Sneak && !flying) latched = false;
            else if (keys && (fastHeld || Pressed("sprint"))) latched = true;

            if (flying)
            {
                if (keys && !capi.Input.MouseGrabbed)
                {
                    if (wantJump = Pressed("jump")) c.Jump = true;
                    if (wantSneak = Pressed("sneak")) c.Sneak = true;
                }
                // set down with Shift: on your feet. Skimming the ground without Shift keeps you flying
                if (c.Down && !c.Up && me.Entity.OnGround && !me.Entity.Swimming && !me.WorldData.NoClip && capi.ElapsedMilliseconds - lastLandMs > 1000
                    && capi.Input.GetHotKeyByCode("fly") is HotKey fly && fly.Handler != null)
                {
                    lastLandMs = capi.ElapsedMilliseconds;
                    fly.Handler(fly.CurrentMapping);
                }
            }
            else if (Walks(c))
            {
                c.MovespeedMultiplier = 1; // footsteps and head bobbing go by this too
                if (wantSprint = keys && c.Forward && (latched || fastHeld)) c.Sprint = true;
            }
        }

        float Normal => sys.Cfg.NormalSpeed > 0 ? GameMath.Clamp(sys.Cfg.NormalSpeed, .1f, TopSpeed) : NormalSpeed;

        /// <summary>
        /// Switched on (or back in Creative): normal flying is the player's normal speed. Switched off, or out of Creative: the speed from before, because the game
        /// uses the same number for walking in Survival. In between F1 and F2 set it as always. The speed you left the world with is there again when you come back.
        /// </summary>
        void KeepSpeed()
        {
            var me = capi.World?.Player;
            if (me?.Entity == null || me.WorldData == null) return;
            bool on = sys.Cfg.MyCreativeMode && me.WorldData.CurrentGameMode is (EnumGameMode.Creative or EnumGameMode.Spectator);
            float now = me.WorldData.MoveSpeedMultiplier;
            float before = sys.Cfg.SpeedBefore, normal = Normal;
            if (on && !speedOurs)
            {
                speedOurs = true;
                if (before > 0 && sys.Cfg.SpeedSet == normal) return; // on since an earlier session: the speed you left with stays
                sys.Cfg.SpeedSet = normal; // also when the normal speed was changed in the settings file, or by a newer VAWE
                Remember(before > 0 ? before : now);
                AskForSpeed(me, normal);
            }
            else if (!on && before > 0 && (speedOurs || now != before))
            {
                Remember(0);
                if (now != before) AskForSpeed(me, before);
            }
            if (!on) speedOurs = false;

            void Remember(float speed) { sys.Cfg.SpeedBefore = speed; sys.SaveConfig(); }
        }

        /// <summary>The way F1 and F2 do it: the server is asked, and answers with the new speed.</summary>
        void AskForSpeed(IClientPlayer me, float speed)
        {
            try
            {
                var game = Read(me, "game");
                AccessTools.Method(me.WorldData.GetType(), "SetMode", new[] { game.GetType(), typeof(float) }).Invoke(me.WorldData, new[] { game, speed });
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] My Creative Mode can't set the flying speed with this game version: " + e.Message); }
        }

        /// <summary>The game is about to let go of a key this class holds for the player.</summary>
        void KeepHeld(EnumEntityAction action, bool on, ref EnumHandling handled)
        {
            if (!on && (action == EnumEntityAction.Sprint && wantSprint || action == EnumEntityAction.Jump && wantJump || action == EnumEntityAction.Sneak && wantSneak))
                handled = EnumHandling.PreventDefault;
        }

        /// <summary>The flying speed the player is after, in every direction, up and down too: a mountain ahead is no reason to slow down.</summary>
        float FullPace => latched || fastHeld ? Math.Max(ownPace, Math.Min(TopSpeed, Math.Max(FastSpeed, ownPace * Faster))) : ownPace;

        /// <summary>The flying speed after a key has been down for so long: a tap is a small step, whatever speed is set.</summary>
        static float Pace(float full, float held) => full <= 1 ? full : 1 + (full - 1) * GameMath.Clamp((held - StepSeconds) / SpeedUpSeconds, 0, 1);

        /// <summary>Before the game works out where the keys lead: the same as its own lock on up and down. The game sets the lock and the speed anew every tick, so both are gone as soon as the switch is off.</summary>
        static void Steer(EntityControls __instance, float dt)
        {
            var a = active;
            if (a == null) return;
            var c = __instance;
            if (a.Flies(c))
            {
                if (c.FlyPlaneLock == EnumFreeMovAxisLock.None) c.FlyPlaneLock = EnumFreeMovAxisLock.Y;
                a.sinceMove = c.TriesToMove ? a.sinceMove + dt : 0;
                a.ownPace = c.MovespeedMultiplier;
                c.MovespeedMultiplier = Pace(a.FullPace, a.sinceMove);
            }
            else if (a.Walks(c)) c.MovespeedMultiplier = 1;
        }

        /// <summary>The game has just pushed the player along: make up and down as fast as sideways, and stop what no key asks for.</summary>
        static void Climb(float dt, EntityPos pos, EntityControls controls)
        {
            var a = active;
            var c = controls;
            if (a?.Flies(c) != true) return;
            var m = pos.Motion;
            if (c.Up == c.Down)
            {
                a.sinceClimb = 0;
                m.Y = Math.Abs(m.Y) < 0.01 ? 0 : m.Y * Brake(m.Y, dt); // exactly level: commands count from where you stand
            }
            else
            {
                a.sinceClimb += dt;
                float pace = Pace(a.FullPace, a.sinceClimb);
                float gave = c.MovespeedMultiplier / 2f; // what the game added
                if (c.Down || pos.Y % 32768 <= 24576) // the game's own ceiling for flying
                    m.Y += Math.Min(0.2f, dt) * GlobalConstants.BaseMoveSpeed * (pace - gave) * (c.Up ? 1 : -1);
            }
            // the part of the movement along the pressed direction stays, the rest is stopped
            double fx = c.FlyVector.X, fz = c.FlyVector.Z, len = Math.Sqrt(fx * fx + fz * fz), along = 0;
            if (c.TriesToMove && len > 1e-9) { fx /= len; fz /= len; along = Math.Max(0, m.X * fx + m.Z * fz); }
            double restX = m.X - fx * along, restZ = m.Z - fz * along;
            double brake = Brake(Math.Sqrt(restX * restX + restZ * restZ), dt);
            m.X = fx * along + restX * brake;
            m.Z = fz * along + restZ * brake;
            c.MovespeedMultiplier = a.ownPace;
        }

        static double Brake(double speed, float dt) => Math.Pow(Math.Abs(speed) > 0.3 ? 0.4 : 0.7, dt * 60);

        /// <summary>Touching the ground while flying is not walking: no footwork on top of the flight, no jump.</summary>
        static bool NoWalking(EntityControls controls, ref bool __result)
        {
            if (active?.Flies(controls) != true) return true;
            __result = false;
            return false;
        }

        /// <summary>Nor do you climb steps while you skim over them: the height stays yours.</summary>
        static bool NoSteppingUp(EntityControls controls, ref bool __result) => NoWalking(controls, ref __result);

        /// <summary>The game is about to work out which block the player points at: for that moment only, let it look no farther than an arm.</summary>
        static void ShortenReach(out float? __state)
        {
            __state = null;
            var me = active?.capi.World?.Player;
            if (me?.WorldData == null || !active.sys.Cfg.MyCreativeMode || me.WorldData.CurrentGameMode != EnumGameMode.Creative) return;
            float own = me.WorldData.PickingRange;
            if (own <= Reach || active.NeedsLongReach(me)) return;
            __state = own;
            me.WorldData.PickingRange = Reach;
        }

        static void GiveReachBack(float? __state)
        {
            if (__state is float own && active?.capi.World?.Player?.WorldData is IWorldPlayerData d) d.PickingRange = own;
        }

        /// <summary>The magic wand in hand, or one of the built-in WorldEdit tools switched on (its select tool only listens to the wand).</summary>
        bool NeedsLongReach(IClientPlayer me)
        {
            if (me.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Item?.Class == "ItemMagicWand") return true;
            if (!lookedForWorldEdit)
            {
                lookedForWorldEdit = true;
                worldEdit = capi.ModLoader?.GetModSystem("Vintagestory.ServerMods.WorldEdit.WorldEdit");
            }
            var space = Read(Read(worldEdit, "clientHandler"), "ownWorkspace");
            return Read(space, "ToolsEnabled") is true && Read(space, "ToolName") is string tool && tool.Length > 0 && !tool.Equals("select", StringComparison.OrdinalIgnoreCase);
        }

        static object Read(object from, string name)
        {
            if (from == null) return null;
            var t = from.GetType();
            var field = AccessTools.DeclaredField(t, name);
            return field != null ? field.GetValue(from) : AccessTools.DeclaredProperty(t, name)?.GetValue(from);
        }

        /// <summary>//mcmode [on|off]: answered here, never sent to the server, so it also works on a server without VAWE.</summary>
        void OnChat(int groupId, ref string message, ref EnumHandling handled)
        {
            var words = message.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] != "//mcmode") return;
            handled = EnumHandling.PreventDefault;
            string how = words.Length > 1 ? words[1] : "";
            if (float.TryParse(how.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float speed) && speed >= .1f && speed <= TopSpeed)
            {
                sys.Cfg.NormalSpeed = speed;
                speedOurs = false; sys.Cfg.SpeedSet = 0; // set it anew right away
                string now = sys.Cfg.MyCreativeMode ? "" : " " + Switch(true);
                sys.SaveConfig();
                capi.ShowChatMessage(FormattableString.Invariant($"VAWE: your normal flying speed in My Creative Mode is {speed} now, about {speed * 10.616:0.0} blocks a second.") + now);
                return;
            }
            capi.ShowChatMessage(how is "" or "on" or "off" ? Switch(how == "" ? null : how == "on") : FormattableString.Invariant($"VAWE: type just //mcmode, it switches My Creative Mode on or off. With a number from 0.1 to {TopSpeed}, as in //mcmode 1.3, it sets your normal flying speed."));
        }

        /// <summary>Turns it on or off (null = the other way round) and says so.</summary>
        public string Switch(bool? on = null)
        {
            sys.Cfg.MyCreativeMode = on ?? !sys.Cfg.MyCreativeMode;
            sys.SaveConfig();
            sys.RaiseChanged();
            return sys.Cfg.MyCreativeMode ? $"VAWE: My Creative Mode is on. WASD keeps your height, Space and Shift go up and down, {Mapped(FastKey)} flies faster, F1 and F2 set your normal speed. Shift down to the ground to walk, double tap Space to fly again. You reach {Reach:0} blocks." : "VAWE: My Creative Mode is off. You fly where you look and reach as far as before.";
        }

        public void Dispose()
        {
            capi.Event.OnSendChatMessage -= OnChat;
            capi.Event.KeyDown -= OnKeyDown;
            capi.Event.KeyUp -= OnKeyUp;
            capi.Input.InWorldAction -= KeepHeld;
            capi.Event.UnregisterGameTickListener(listener);
            stones?.Dispose();
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this) active = null;
        }
    }
}
