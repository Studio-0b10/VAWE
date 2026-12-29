using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vawe.Cui;

namespace Vawe
{
    /// <summary>
    /// Three small hooks on the server. Typed "//name" goes to VAWE's command of that name (the game itself drops the second
    /// slash). A built-in "/we" command that changes the world asks "Would you like to continue?" first and names the VAWE
    /// command for the job. And the wand's clicks mark VAWE's selection, unless one of the built-in tools is switched on.
    /// </summary>
    public partial class VaweSystem
    {
        static VaweSystem guard;              // the running server's VAWE (hooks are static)
        static MethodInfo handleChat;
        Harmony harmony;

        class BuiltInAsk { public string Message, Kind; public int Group; public double UntilMs; }
        readonly Dictionary<string, BuiltInAsk> asked = new Dictionary<string, BuiltInAsk>();
        readonly Dictionary<string, double> agreed = new Dictionary<string, double>(); // "uid|kind" -> when they said yes

        /// <summary>Built-in commands that change the world, and what to use instead.</summary>
        static readonly (string[] names, string instead)[] BuiltIn =
        {
            (new[] { "paste", "p", "v", "mpaste" }, "//paste"),
            (new[] { "block", "b" }, "//set"),
            (new[] { "undo", "u", "z" }, "//undo"),
            (new[] { "redo", "r", "y" }, "//redo"),
            (new[] { "import", "imp", "importl", "impl" }, "//schem load <name> and //paste"),
            (new[] { "rotate", "rot" }, "//rotate"),
            (new[] { "mirror", "mir", "flip" }, "//flip"),
            (new[] { "repeat", "rep" }, "//stack"),
            (new[] { "move", "m", "mmby" }, "//move"),
            (new[] { "fill", "f", "mfill" }, "//set"),
            (new[] { "delete", "del", "mdelete" }, "//set air"),
            (new[] { "pacify-water", "pw", "mpacifywater" }, "//fixwater"),
            (new[] { "deletewater", "delete-water", "delw", "mdeletewater" }, "//drain"),
            (new[] { "delete-nearby" }, "//set air"),
            (new[] { "relight-selection", "rls", "mre" }, "/vawe relight"),
            (new[] { "replace-material", "replacemat", "repmat" }, "//replace"),
        };

        /// <summary>The built-in tools in their order in the game (a tool can be picked by number).</summary>
        static readonly string[] BuiltInTools = { "move", "repeat", "select", "paintbrush", "airbrush", "line", "eraser", "floodfill", "raiselower", "growshrink", "erode", "import" };
        static readonly string[] InsteadOfTool = { "//move", "//stack", null, "//brush sphere", "//brush sphere", "//line", "//brush sphere air", "//fill", "//brush raise and //brush lower", "//brush sphere", "//brush smooth", "//schem load <name> and //paste" };

        /// <summary>False when the game does not let us in: the // commands then only work under their plain names.</summary>
        bool StartWeGuard()
        {
            guard = this;
            try
            {
                harmony = new Harmony("vawe");
                var server = sapi.World.GetType(); // ServerMain
                handleChat = AccessTools.Method(server, "HandleChatMessage", new[] { typeof(IServerPlayer), typeof(int), typeof(string) });
                var console = AccessTools.Method(server, "ReceiveServerConsole", new[] { typeof(string) });
                if (handleChat == null) throw new Exception("this game version handles chat differently");
                harmony.Patch(handleChat, prefix: new HarmonyMethod(typeof(VaweSystem), nameof(ChatPrefix)));
                if (console != null) harmony.Patch(console, prefix: new HarmonyMethod(typeof(VaweSystem), nameof(ConsolePrefix)));
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[vawe] // commands could not hook the chat (" + e.Message + "). They work with a single / where that name is free.");
                return false;
            }
            WatchHardening();
            WatchLooseDrops();
            sapi.ChatCommands.Get("vawe")
                .BeginSubCommand("yes").WithDescription("Go on with the built-in command VAWE asked about").HandleWith(a => AnswerBuiltIn(a, true)).EndSubCommand()
                .BeginSubCommand("no").WithDescription("Drop the built-in command VAWE asked about").HandleWith(a => AnswerBuiltIn(a, false)).EndSubCommand();
            try
            {
                var we = sapi.ModLoader.GetModSystem("Vintagestory.ServerMods.WorldEdit.WorldEdit")?.GetType();
                if (we != null)
                {
                    harmony.Patch(AccessTools.Method(we, "OnAttackStart"), prefix: new HarmonyMethod(typeof(VaweSystem), nameof(WandLeftPrefix)));
                    harmony.Patch(AccessTools.Method(we, "OnInteractStart"), prefix: new HarmonyMethod(typeof(VaweSystem), nameof(WandRightPrefix)));
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] the wand could not be hooked (" + e.Message + "). Mark with //pos1 and //pos2, or the built-in Select tool."); }
            return true;
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll("vawe");
            harmony = null;
            if (guard == this) guard = null;
            LetGoOfWorld();
            base.Dispose();
        }

        /// <summary>In single player the program runs on after a world is closed. One lasting field that leads to the closed world keeps all of it in memory, gigabytes with a full pack.</summary>
        void LetGoOfWorld()
        {
            if (sapi == null) return;
            VaweExtras.Forget(sapi);
            Mc.McImport.Forget(sapi);
            if (BlockMask.World != sapi.World) return; // a newer world has these already
            BlockMask.World = null;
            BlockPattern.Numbers = null;
            Mirrors.Forget();
            Coords.MapSizeX = Coords.MapSizeZ = 0;
        }

        // ------------------------------------------------------------------ the hooks (false = the game's own code is skipped)

        static bool ChatPrefix(IServerPlayer player, int groupid, string message)
        {
            try { return guard == null || !guard.OnTyped(player, groupid, message); }
            catch (Exception e) { guard?.sapi.Logger.Error("[vawe] chat hook: " + e); return true; }
        }

        static bool ConsolePrefix(string message)
        {
            var g = guard;
            if (g == null || !Split(message, out string name, out string rest) || !message.StartsWith("//") || g.sapi.ChatCommands.Get("/" + name) == null) return true;
            g.sapi.Logger.Notification("Handling Console Command //{0} {1}", name, rest);
            g.sapi.ChatCommands.Execute("/" + name, new TextCommandCallingArgs
            {
                Caller = new Caller { Type = EnumCallerType.Console, CallerRole = "admin", CallerPrivileges = new[] { "*" }, FromChatGroupId = GlobalConstants.ConsoleGroup },
                RawArgs = new CmdArgs(rest),
            }, r => { if (!string.IsNullOrEmpty(r.StatusMessage)) g.sapi.Logger.Notification("{0}", r.StatusMessage); });
            return false;
        }

        static bool WandLeftPrefix(IServerPlayer byPlayer, BlockSelection blockSel) => !WandClick(byPlayer, blockSel, true);
        static bool WandRightPrefix(IServerPlayer byPlayer, BlockSelection blockSel) => !WandClick(byPlayer, blockSel, false);

        static bool WandClick(IServerPlayer pl, BlockSelection sel, bool first)
        {
            var g = guard;
            if (g == null || pl == null || !g.MayTie(pl) || g.BuiltInToolOn(pl.PlayerUID)) return false;
            try
            {
                if (!first && sel?.Position != null && g.WandTies(pl, sel.Position)) return true;
                if (sel?.Position != null) pl.SendMessage(GlobalConstants.CurrentChatGroup, g.Mark(pl.PlayerUID, sel.Position, first), EnumChatType.CommandSuccess);
                return true;
            }
            catch (Exception e) { g.sapi.Logger.Error("[vawe] wand: " + e); return false; }
        }

        /// <summary>A built-in tool that does its own thing with clicks: anything but Select, or Select in its magic mode.</summary>
        bool BuiltInToolOn(string uid)
        {
            try
            {
                var ws = BuiltInWorkspace(uid, false);
                if (ws == null || !(GetMember(ws, "ToolsEnabled") is true)) return false;
                var tool = GetMember(ws, "ToolInstance");
                return tool != null && (tool.GetType().Name != "SelectTool" || GetMember(tool, "MagicSelect") is true);
            }
            catch { return true; }
        }

        static object GetMember(object o, string name)
        {
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var p = o.GetType().GetProperty(name, f);
            return p != null ? p.GetValue(o) : o.GetType().GetField(name, f)?.GetValue(o);
        }

        // ------------------------------------------------------------------ typed commands

        static bool Split(string message, out string name, out string rest)
        {
            name = rest = "";
            if (string.IsNullOrEmpty(message) || message[0] != '/') return false;
            int sp = message.IndexOf(' ');
            name = (sp < 0 ? message : message[..sp]).Replace("/", "").ToLowerInvariant();
            rest = sp < 0 ? "" : message[(sp + 1)..];
            return name.Length > 0;
        }

        /// <summary>Chat reads &lt;name&gt; as markup and would swallow it, so a usage line has to say it in codes.</summary>
        static string Plain(string text) => text.Replace("<", "&lt;").Replace(">", "&gt;");

        /// <summary>True when VAWE dealt with it.</summary>
        bool OnTyped(IServerPlayer pl, int group, string message)
        {
            if (!Split(message, out string name, out string rest)) return false;
            if (message.StartsWith("//") && sapi.ChatCommands.Get("/" + name) != null)
            {
                sapi.Logger.Audit("Handling command for {0} //{1} {2}", pl.PlayerName, name, rest);
                try
                {
                    sapi.ChatCommands.Execute("/" + name, new TextCommandCallingArgs { Caller = new Caller { Player = pl, Pos = pl.Entity?.Pos.XYZ, FromChatGroupId = group }, RawArgs = new CmdArgs(rest) },
                        r => { if (!string.IsNullOrEmpty(r.StatusMessage)) pl.SendMessage(group, Plain(r.MessageParams == null ? r.StatusMessage : Lang.GetL(pl.LanguageCode, r.StatusMessage, r.MessageParams)), r.Status == EnumCommandStatus.Success ? EnumChatType.CommandSuccess : EnumChatType.CommandError); });
                }
                catch (Exception e)
                {
                    sapi.Logger.Error($"[vawe] //{name} {rest}: {e}");
                    pl.SendMessage(group, $"//{name} failed: {Plain(e.Message)}", EnumChatType.CommandError);
                }
                return true;
            }
            if (name != "we" || !cfg.AskBeforeBuiltIn) return false;
            var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string instead = Instead(words, out string kind);
            // only for someone who can use both
            if (instead == null || !pl.HasPrivilege(cfg.RequiredPrivilege) || !pl.HasPrivilege("worldedit") || pl.WorldData?.CurrentGameMode != EnumGameMode.Creative) return false;
            double now = sapi.World.ElapsedMilliseconds, wait = Math.Max(0, cfg.AskAgainMinutes) * 60000;
            bool Agreed(string k) => agreed.TryGetValue(pl.PlayerUID + "|" + k, out double at) && now - at < wait;
            // someone who has just used a built-in command also needs its undo: that is the only one that takes it back
            if (Agreed(kind) || kind is "undo" or "redo" && Agreed("any")) return false;
            asked[pl.PlayerUID] = new BuiltInAsk { Message = message, Kind = kind, Group = group, UntilMs = now + 120000 };
            string typed = "/we " + string.Join(" ", words.Take(2));
            if (cuiChannel != null && cuiClients.ContainsKey(pl.PlayerUID))
                cuiChannel.SendPacket(new CuiAsk { Text = $"You typed {typed.Trim()}.\nWe recommend this command instead: {instead}\nWould you like to continue?", Yes = "/vawe yes", No = "/vawe no" }, pl);
            else
                pl.SendMessage(group, $"We recommend this command instead: {Plain(instead)}. Would you like to continue? <a href=\"command:///vawe yes\">Yes</a> / <a href=\"command:///vawe no\">No</a>", EnumChatType.Notification);
            return true;
        }

        /// <summary>What to recommend for this built-in command, or null when it changes nothing. kind = what a yes counts for.</summary>
        static string Instead(string[] words, out string kind)
        {
            kind = null;
            if (words.Length == 0) return null;
            string sub = words[0].ToLowerInvariant();
            if (sub is "tool" or "t")
            {
                if (words.Length < 2) return null;
                int i = int.TryParse(words[1], out int n) ? n : Array.FindIndex(BuiltInTools, t => t.StartsWith(words[1].ToLowerInvariant()));
                kind = "tool";
                return i >= 0 && i < InsteadOfTool.Length ? InsteadOfTool[i] : null;
            }
            foreach (var (names, instead) in BuiltIn)
                if (names.Contains(sub)) { kind = names[0]; return instead; }
            return null;
        }

        TextCommandResult AnswerBuiltIn(TextCommandCallingArgs a, bool yes)
        {
            if (a.Caller.Player is not IServerPlayer pl || !asked.Remove(pl.PlayerUID, out var ask)) return No("Nothing to answer right now.");
            double now = sapi.World.ElapsedMilliseconds;
            if (now > ask.UntilMs) return No("That was a while ago. Type the command again.");
            if (!yes) return Ok("Nothing was changed.");
            agreed[pl.PlayerUID + "|" + ask.Kind] = agreed[pl.PlayerUID + "|any"] = now;
            handleChat.Invoke(sapi.World, new object[] { pl, ask.Group, ask.Message });
            return Ok();
        }
    }
}
