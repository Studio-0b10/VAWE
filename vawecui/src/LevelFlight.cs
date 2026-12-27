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
    /// </summary>
    public class LevelFlight : IDisposable
    {
        const string HarmonyId = "vawecui-flight";
        static LevelFlight active;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;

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
            return sys.Cfg.MyCreativeMode ? "VAWE: My Creative Mode is on. In creative flight, forward stays level wherever you look, and up and down go at full speed." : "VAWE: My Creative Mode is off. You fly where you look, as the game does it.";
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
