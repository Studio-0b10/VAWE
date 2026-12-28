using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// My Creative Mode, "MC mode" for short: while you fly in Creative or Spectator, forward and backward stay level wherever you look, and up and
    /// down go at full flying speed (the game gives them half). Only on this player's own screen: nothing is asked of the server and
    /// the game's own axis lock is left as it is, so it survives a rejoin and a change of game mode. Gliding, walking and swimming don't change.
    /// In Creative you also reach only as far as an arm would (the game gives 100 blocks). The game's own reach setting is never touched, so
    /// off means exactly what the player had before. The magic wand and the built-in WorldEdit tools keep their long reach.
    /// </summary>
    public class LevelFlight : IDisposable
    {
        const string HarmonyId = "vawecui-flight";
        /// <summary>How far you can place, break and use in creative with the switch on, in blocks from your eyes.</summary>
        public const float Reach = 5f;
        static LevelFlight active;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;
        object worldEdit;          // the game's own WorldEdit, for the tools that work at a distance
        bool lookedForWorldEdit;

        public LevelFlight(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi; this.sys = sys;
            active = this;
            capi.Event.OnSendChatMessage += OnChat;
            harmony = new Harmony(HarmonyId);
            try
            {
                harmony.Patch(AccessTools.Method(typeof(EntityControls), nameof(EntityControls.CalcMovementVectors)), prefix: new HarmonyMethod(typeof(LevelFlight), nameof(Steer)));
                harmony.Patch(AccessTools.Method(typeof(PModuleInAir), nameof(PModuleInAir.ApplyFlying)), postfix: new HarmonyMethod(typeof(LevelFlight), nameof(Climb)));
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] My Creative Mode is not possible with this game version: " + e.Message); }
            try
            {
                var look = AccessTools.Method("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions:UpdateCurrentSelection") ?? throw new MissingMethodException("UpdateCurrentSelection");
                harmony.Patch(look, prefix: new HarmonyMethod(typeof(LevelFlight), nameof(ShortenReach)), finalizer: new HarmonyMethod(typeof(LevelFlight), nameof(GiveReachBack)));
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] My Creative Mode can't shorten the reach with this game version: " + e.Message); }
        }

        /// <summary>Whether these are the controls of this player, flying, with the switch on.</summary>
        bool Flies(EntityControls c)
        {
            if (!sys.Cfg.MyCreativeMode) return false;
            var me = capi.World?.Player;
            return me?.Entity != null && c == me.Entity.Controls && c.IsFlying && !c.Gliding && me.WorldData.FreeMove;
        }

        /// <summary>Before the game works out where the keys lead: the same as its own lock on up and down. The game sets the lock anew every tick, so it is gone as soon as the switch is off.</summary>
        static void Steer(EntityControls __instance)
        {
            if (active?.Flies(__instance) == true && __instance.FlyPlaneLock == EnumFreeMovAxisLock.None) __instance.FlyPlaneLock = EnumFreeMovAxisLock.Y;
        }

        /// <summary>The game has just moved the player up or down at half speed: add the other half.</summary>
        static void Climb(float dt, EntityPos pos, EntityControls controls)
        {
            if (controls.Up == controls.Down || active?.Flies(controls) != true) return;
            if (controls.Up && pos.Y % 32768 > 24576) return; // the game's own ceiling for flying
            pos.Motion.Y += Math.Min(0.2f, dt) * GlobalConstants.BaseMoveSpeed * controls.MovespeedMultiplier / 2f * (controls.Up ? 1 : -1);
        }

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
            capi.ShowChatMessage(how is "" or "on" or "off" ? Switch(how == "" ? null : how == "on") : "VAWE: //mcmode turns My Creative Mode on or off. Or say which: //mcmode on, //mcmode off.");
        }

        /// <summary>Turns it on or off (null = the other way round) and says so.</summary>
        public string Switch(bool? on = null)
        {
            sys.Cfg.MyCreativeMode = on ?? !sys.Cfg.MyCreativeMode;
            sys.SaveConfig();
            sys.RaiseChanged();
            return sys.Cfg.MyCreativeMode ? "VAWE: My Creative Mode is on. In creative flight, forward stays level wherever you look, up and down go at full speed, and you reach 5 blocks." : "VAWE: My Creative Mode is off. You fly where you look and reach as far as before.";
        }

        public void Dispose()
        {
            capi.Event.OnSendChatMessage -= OnChat;
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this) active = null;
        }
    }
}
