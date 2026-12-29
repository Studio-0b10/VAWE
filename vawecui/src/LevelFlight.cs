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
    /// My Creative Mode, "MC mode" for short: while you fly in Creative or Spectator, you move by the formula builders from elsewhere have in their fingers.
    /// Twenty times a second a key adds a little speed and the air keeps 91 percent of it (60 percent up and down), so you start softly, reach 10.9 blocks a second,
    /// glide on a little when you let go, and rise and sink at 7.5. Forward and backward stay level wherever you look. Tab (its own entry in the controls screen),
    /// the sprint key or a double tap on forward double the speed until you let go of forward. Only on this player's own screen: nothing is asked of the server and
    /// the game's own axis lock is left as it is, so it survives a rejoin and a change of game mode. Gliding, walking and swimming don't change.
    /// Coming down with Shift until you stand puts you on your feet; only the game's own double tap on jump makes you fly again. On foot in Creative you
    /// walk at walking speed, whatever the flying speed is. With only the big map open, jump and sneak still take you up and down.
    /// In Creative you also reach only as far as an arm would (the game gives 100 blocks). The game's own reach setting is never touched, so
    /// off means exactly what the player had before. The magic wand and the built-in WorldEdit tools keep their long reach.
    /// </summary>
    public class LevelFlight : IDisposable
    {
        const string HarmonyId = "vawecui-flight";
        /// <summary>How far you can place, break and use in creative with the switch on, in blocks from your eyes to the spot you point at, unless the settings file says otherwise.</summary>
        public const float NormalReach = 6f;
        public static float Reach => active?.sys.Cfg.Reach is float r && r > 0 ? GameMath.Clamp(r, 1, 100) : NormalReach;
        /// <summary>Its own entry in the game's controls screen. Outside My Creative Mode the key goes to whatever else is on it.</summary>
        public const string FastKey = "vawecui-fast";
        /// <summary>The formula, per tick of 1/20 s: what a held key adds, and what is left of the speed after each tick.</summary>
        const double Push = 0.049, Keeps = 0.91, PushUp = 0.15, KeepsUp = 0.6;
        /// <summary>Blocks a second it leads to: 10.9 level, 7.5 up and down.</summary>
        public const double LevelPace = Push / (1 - Keeps) * 20, ClimbPace = PushUp / (1 - KeepsUp) * 20;
        /// <summary>The number F1 and F2 show for that pace (the game itself flies as fast at it; it sends speeds in steps of 1/64). Tab doubles it, also when you have set your own, but never past the top; the game has none.</summary>
        public const float NormalSpeed = 66 / 64f, Faster = 2f, TopSpeed = 10f;
        const float StepSeconds = 0.2f, SpeedUpSeconds = 0.4f; // faster than the formula knows, a press starts at its pace for so long, then grows to the speed you set
        const int DoubleTapMs = 350;
        static LevelFlight active;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;
        readonly StoneRow stones;
        object worldEdit;          // the game's own WorldEdit, for the tools that work at a distance
        bool lookedForWorldEdit;

        long listener;
        bool flySwitched; // by the taps going on now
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
                harmony.Patch(AccessTools.Method(typeof(PModuleInAir), nameof(PModuleInAir.ApplyFlying)), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(BeforeFlying)), postfix: new HarmonyMethod(typeof(LevelFlight), nameof(Fly)));
                harmony.Patch(AccessTools.Method(typeof(PModuleMotionDrag), nameof(PModuleMotionDrag.DoApply)), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(NoOtherDrag)));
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
            // The game gives 200 ms from letting go to the next press, and any other key let go of in between spoils it. Here it is 350 ms from press to press, whatever the
            // other keys do. A flurry of taps switches once: only after a pause can the next double tap switch it back
            var flyKey = capi.Input.GetHotKeyByCode("fly");
            if (flyKey?.Handler != null && flyKey.CurrentMapping is KeyCombination fly && fly.SecondKeyCode == fly.KeyCode && e.KeyCode == fly.KeyCode && !fly.Alt && !fly.Ctrl && !fly.Shift
                && e.KeyCode < capi.Input.KeyboardKeyStateRaw.Length && !capi.Input.KeyboardKeyStateRaw[e.KeyCode]) // not the keyboard repeating a held key
            {
                e.KeyCode2 = 0;
                if (now - lastFlyTapMs > DoubleTapMs) flySwitched = false;
                else if (!flySwitched) { flySwitched = true; flyKey.Handler(fly); }
                lastFlyTapMs = now;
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
                // Shift and Space together: hang still in the air, crouched. The game would drop Space under a low ceiling, and you would sink
                if (keys && (!capi.Input.MouseGrabbed || c.Sneak))
                {
                    if (wantJump = Pressed("jump")) c.Jump = c.Up = true;
                    if (wantSneak = Pressed("sneak")) c.Sneak = c.Down = true;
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

        float FastSpeed => sys.Cfg.FastSpeed > 0 ? Math.Min(sys.Cfg.FastSpeed, TopSpeed) : NormalSpeed * Faster;
        /// <summary>The flying speed the player is after.</summary>
        float FullPace => latched || fastHeld ? Math.Max(ownPace, Math.Min(TopSpeed, Math.Max(FastSpeed, ownPace * Faster))) : ownPace;

        /// <summary>The flying speed after a key has been down for so long. Up to the formula's own two speeds there is nothing to add to it; beyond them a tap still starts at its pace.</summary>
        static float Pace(float full, float held, float from) => full <= NormalSpeed * Faster ? full : from + (full - from) * GameMath.Clamp((held - StepSeconds) / SpeedUpSeconds, 0, 1);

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
            }
            else if (a.Walks(c)) c.MovespeedMultiplier = 1;
        }

        static void BeforeFlying(EntityPos pos, EntityControls controls, out Vec3d __state) => __state = active?.Flies(controls) == true ? pos.Motion.Clone() : null;

        /// <summary>The game has just pushed the player along in its own way: the formula instead, from the motion there was.</summary>
        static void Fly(float dt, EntityPos pos, EntityControls controls, Vec3d __state)
        {
            var a = active;
            if (a == null || __state == null) return;
            var c = controls; var m = __state;
            const double unit = 1 / 60.0; // the game counts motion in blocks per 1/60 s
            bool keys = c.TriesToMove;

            double fx = c.FlyVector.X, fz = c.FlyVector.Z, len = Math.Sqrt(fx * fx + fz * fz), want = 0;
            if (keys && len > 1e-9) { fx /= len; fz /= len; want = Pace(a.FullPace, a.sinceMove, a.latched || a.fastHeld ? NormalSpeed * Faster : NormalSpeed) / NormalSpeed * LevelPace * unit; } else fx = fz = 0;
            double keep = Math.Pow(Keeps, dt * 20), now = Math.Sqrt(m.X * m.X + m.Z * m.Z);
            // faster than the formula ever gets, or asked to stop at once: brake first
            if (now > want && now > LevelPace * Faster * unit * 1.02 || !keys && a.sys.Cfg.StopAtOnce) keep = Math.Pow(0.7, dt * 60);
            pos.Motion.X = m.X * keep + fx * want * (1 - keep);
            pos.Motion.Z = m.Z * keep + fz * want * (1 - keep);

            bool climbs = c.Up != c.Down;
            a.sinceClimb = climbs ? a.sinceClimb + dt : 0;
            double keepUp = Math.Pow(KeepsUp, dt * 20), wantUp = 0;
            if (climbs && (c.Down || pos.Y % 32768 <= 24576)) // the game's own ceiling for flying
                wantUp = Pace(a.ownPace, a.sinceClimb, NormalSpeed) / NormalSpeed * ClimbPace * unit * (c.Up ? 1 : -1);
            pos.Motion.Y = m.Y * keepUp + wantUp * (1 - keepUp);

            // the formula calls so little nothing. Exactly level then: commands count from where you stand
            const double nothing = 0.001;
            if (!climbs && Math.Abs(pos.Motion.Y) < nothing) pos.Motion.Y = 0;
            if (!keys && Math.Abs(pos.Motion.X) < nothing && Math.Abs(pos.Motion.Z) < nothing) pos.Motion.X = pos.Motion.Z = 0;
        }

        /// <summary>The formula has the air in it already.</summary>
        static bool NoOtherDrag(EntityControls controls) => active?.Flies(controls) != true;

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
            string how = words.Length > 1 ? words[1] : "", then = words.Length > 2 ? words[2] : null;
            static bool Number(string w, float most, out float n) => float.TryParse(w?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && n >= .1f && n <= most;
            string said = null;
            if (how is "" or "on" or "off") said = Switch(how == "" ? null : how == "on");
            else if (Number(how, TopSpeed, out float speed))
            {
                bool two = Number(then, TopSpeed, out float fast);
                sys.Cfg.NormalSpeed = speed;
                if (two) sys.Cfg.FastSpeed = fast;
                speedOurs = false; sys.Cfg.SpeedSet = 0; // set it anew right away
                said = TurnOn(FormattableString.Invariant($"VAWE: your normal flying speed in My Creative Mode is {speed} now, about {speed / NormalSpeed * LevelPace:0.0} blocks a second.") + (two ? FormattableString.Invariant($" {Mapped(FastKey)} takes you to {fast}.") : ""));
            }
            capi.ShowChatMessage(said ?? "VAWE: type just //mcmode, it switches My Creative Mode on or off. //mcmode 1.3 sets your normal flying speed, //mcmode 1.3 4 that and the fast one.");

            string TurnOn(string what) { sys.SaveConfig(); return sys.Cfg.MyCreativeMode ? what : what + " " + Switch(true); }
        }

        /// <summary>Turns it on or off (null = the other way round) and says so.</summary>
        public string Switch(bool? on = null)
        {
            sys.Cfg.MyCreativeMode = on ?? !sys.Cfg.MyCreativeMode;
            sys.SaveConfig();
            sys.RaiseChanged();
            return sys.Cfg.MyCreativeMode ? $"VAWE: My Creative Mode is on. WASD keeps your height, Space and Shift go up and down, both together hang still and crouch, {Mapped(FastKey)} flies twice as fast, F1 and F2 set your speed. Shift down to the ground to walk, double tap Space to fly again. You reach {Reach:0.##} blocks." : "VAWE: My Creative Mode is off. You fly where you look and reach as far as before.";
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
