using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// The standard DonJon's hooks, so Facets or any other agent or mod can work with this mod without
    /// referencing its dll. Everything runs over the game's own event bus and nothing here needs AI.
    ///   Do       = chat commands (listed in Describe) that answer in one plain line, with the way to undo each.
    ///   Hear     = events pushed as "modid:what-happened" with a tree of plain values.
    ///   Ask      = push "modid:ask" with "what" set; the answer comes back in the same tree as "answer" (JSON), or "error" in words.
    ///   Voice    = before a line is shown, "modid:voice" is pushed with "slot" and "default"; a listener may
    ///              set "text". With no listener the scripted default is used.
    ///   Describe = push "modid:describe" or "donjons:describe"; the tree gets this mod's own list (JSON) under its modid.
    /// Every mod answers "status" (switches and numbers) and, where it keeps something about a player, "player".
    /// This file is the same in every mod but for the namespace. The original is addons/hooks/Hooks.cs in Facets; change it there and run sync.sh.
    /// </summary>
    public sealed class Hooks
    {
        /// <summary>The version of this list's shape. Only new fields so far: 2 added who, undo and fields.</summary>
        const int Shape = 2;

        readonly ICoreServerAPI api;
        readonly string modid;
        readonly string version;
        readonly Dictionary<string, System.Func<ITreeAttribute, JToken>> asks = new();
        readonly JArray doList = new(), hearList = new(), askList = new(), voiceList = new();

        public Hooks(ICoreServerAPI api, string modid, string version)
        {
            this.api = api; this.modid = modid; this.version = version;
            api.Event.RegisterEventBusListener(OnAsk, 0.5, modid + ":ask");
            api.Event.RegisterEventBusListener(OnDescribe, 0.5, modid + ":describe");
            api.Event.RegisterEventBusListener(OnDescribe, 0.5, "donjons:describe");
        }

        // ---- declaring (feeds Describe)

        /// <summary>A command. undo says how to take it back, or that nothing can; leave it out for a command that only looks.</summary>
        public void DeclareDo(string command, string what, string undo = null)
        {
            var row = new JObject { ["command"] = command, ["does"] = what };
            if (undo != null) row["undo"] = undo;
            doList.Add(row);
        }

        public void DeclareHear(string what, string when, string fields) => hearList.Add(new JObject { ["event"] = modid + ":" + what, ["when"] = when, ["fields"] = fields });
        public void DeclareVoice(string slot, string what, string fields) => voiceList.Add(new JObject { ["slot"] = slot, ["for"] = what, ["fields"] = fields });

        /// <summary>A question. fields names what it reads besides "what".</summary>
        public void Ask(string what, string answers, System.Func<ITreeAttribute, JToken> answer, string fields = null)
        {
            asks[what] = answer;
            var row = new JObject { ["what"] = what, ["answers"] = answers };
            if (fields != null) row["fields"] = fields;
            askList.Add(row);
        }

        /// <summary>A question about one player who is online, by name or uid. Anybody else gets the error "not online".</summary>
        public void AskPlayer(string what, string answers, System.Func<IServerPlayer, ITreeAttribute, JToken> answer, string more = null)
            => Ask(what, answers, t => Player(t) is { } p ? answer(p, t) : NotOnline(), "player (name) or playeruid" + (more == null ? "" : ", " + more));

        /// <summary>For a mod with many blocks: two questions that find the right one without reading them all.</summary>
        public void AskBlocks()
        {
            Block[] Mine() => api.World.Blocks.Where(b => b?.Code?.Domain == modid && !b.IsMissing).ToArray();
            Ask("families", "the kinds of blocks this mod has, how many of each, and one code to go by", t =>
            {
                string find = t.GetString("find");
                return new JArray(Mine().GroupBy(b => b.FirstCodePart()).Where(g => string.IsNullOrEmpty(find) || g.Key.Contains(find, StringComparison.OrdinalIgnoreCase)).OrderBy(g => g.Key).Select(g => new JObject { ["family"] = g.Key, ["blocks"] = g.Count(), ["code"] = g.First().Code.ToString() }));
            }, "find, if wanted");
            Ask("family", "one kind of block: what it comes in, and which materials, tools or light it has", t =>
            {
                string family = t.GetString("family") ?? "";
                var those = Mine().Where(b => b.FirstCodePart() == family).ToArray();
                if (those.Length == 0) return new JObject { ["error"] = "no such family; ask families" };
                var kinds = new JObject();
                foreach (var key in those.SelectMany(b => b.Variant.Select(v => v.Key)).Distinct()) kinds[key] = new JArray(those.Select(b => b.Variant[key]).Where(v => v != null).Distinct().Take(80));
                var one = those[0];
                return new JObject { ["family"] = family, ["blocks"] = those.Length, ["code"] = one.Code.ToString(), ["name"] = one.GetHeldItemName(new ItemStack(one)), ["comesIn"] = kinds, ["material"] = one.BlockMaterial.ToString(), ["light"] = (int)one.LightHsv[2] };
            }, "family");
        }

        public static JObject NotOnline() => new() { ["error"] = "not online" };

        /// <summary>The player a tree is about: playeruid, or player with a name in any case. Null when that player isn't in the game.</summary>
        public IServerPlayer Player(ITreeAttribute t)
        {
            string uid = t.GetString("playeruid"), name = t.GetString("player");
            if (string.IsNullOrEmpty(uid) && string.IsNullOrEmpty(name)) return null;
            return api.World.AllOnlinePlayers.OfType<IServerPlayer>().FirstOrDefault(p => p.Entity != null && p.ConnectionState == EnumClientState.Playing
                && (string.IsNullOrEmpty(uid) ? p.PlayerName.Equals(name, StringComparison.OrdinalIgnoreCase) : p.PlayerUID == uid));
        }

        // ---- using

        /// <summary>Announce that something happened. after reads what listeners wrote back.</summary>
        public void Hear(string what, Action<ITreeAttribute> fill = null, Action<ITreeAttribute> after = null)
        {
            try
            {
                var t = new TreeAttribute();
                fill?.Invoke(t);
                NamePlayer(t);
                api.Event.PushEvent(modid + ":" + what, t);
                after?.Invoke(t);
            }
            catch (Exception e) { api.Logger.Warning($"[{modid}] a listener of {what} failed: {e.Message}"); }
        }

        /// <summary>An event about a player always carries both player (the name) and playeruid.</summary>
        void NamePlayer(ITreeAttribute t)
        {
            string uid = t.GetString("playeruid") ?? t.GetString("playerUid"), name = t.GetString("player") ?? t.GetString("playername");
            if (string.IsNullOrEmpty(uid) && string.IsNullOrEmpty(name)) return;
            if (string.IsNullOrEmpty(uid)) uid = api.World.AllOnlinePlayers.FirstOrDefault(p => p.PlayerName == name)?.PlayerUID;
            else if (string.IsNullOrEmpty(name)) name = api.World.PlayerByUid(uid)?.PlayerName;
            if (!string.IsNullOrEmpty(uid)) t.SetString("playeruid", uid);
            if (!string.IsNullOrEmpty(name)) t.SetString("player", name);
        }

        /// <summary>Get the words for a slot. Returns the scripted default unless a listener wrote its own.</summary>
        public string Voice(string slot, string scripted, Action<ITreeAttribute> context = null, int longest = 400)
        {
            try
            {
                var t = new TreeAttribute();
                t.SetString("slot", slot);
                t.SetString("default", scripted);
                context?.Invoke(t);
                NamePlayer(t);
                api.Event.PushEvent(modid + ":voice", t);
                string text = t.GetString("text");
                if (!string.IsNullOrWhiteSpace(text)) return text.Length > longest ? text.Substring(0, longest) : text;
            }
            catch (Exception e) { api.Logger.Warning($"[{modid}] a voice listener for {slot} failed: {e.Message}"); }
            return scripted;
        }

        public JToken AskLocal(string what, ITreeAttribute args = null)
            => asks.TryGetValue(what ?? "", out var f) ? f(args ?? new TreeAttribute()) : null;

        public JObject Describe() => new JObject
        {
            ["modid"] = modid,
            ["version"] = version,
            ["hooks"] = Shape,
            ["needsAI"] = false,
            ["do"] = new JArray(doList.Select(d => new JObject((JObject)d) { ["who"] = Who((string)d["command"]) })),
            ["hear"] = hearList.DeepClone(),
            ["ask"] = new JObject { ["event"] = modid + ":ask", ["set"] = "what (+ any fields listed)", ["answerIn"] = "answer", ["errorIn"] = "error", ["topics"] = askList.DeepClone() },
            ["voice"] = new JObject { ["event"] = modid + ":voice", ["reads"] = "slot, default (+ fields)", ["writeBack"] = "text", ["slots"] = voiceList.DeepClone() }
        };

        /// <summary>Who may run a command, asked from the game itself, so this list can't be wrong: everyone, admins, off (not there now), or mods for an event.</summary>
        string Who(string command)
        {
            if (command == null || !command.StartsWith("/")) return "mods";
            string[] words = command.Substring(1).Split(' ');
            var cmd = api.ChatCommands.Get(words[0]);
            if (cmd == null) return "off";
            string role = api.Server.Config.DefaultRoleCode;
            var anyone = new Caller { Type = EnumCallerType.Player, CallerRole = role, CallerPrivileges = api.Server.Config.Roles.FirstOrDefault(r => r.Code == role)?.Privileges?.ToArray() ?? Array.Empty<string>() };
            for (int i = 1; ; i++)
            {
                if (!cmd.IsAvailableTo(anyone)) return "admins";
                var next = i < words.Length ? cmd.Subcommands?.FirstOrDefault(s => s.Name == words[i] || s.Aliases?.Contains(words[i]) == true) : null;
                if (next == null) return "everyone";
                cmd = next;
            }
        }

        void OnAsk(string eventName, ref EnumHandling handling, IAttribute data)
        {
            if (data is not ITreeAttribute t || t.GetString("what") == null) return;
            try
            {
                var ans = AskLocal(t.GetString("what"), t);
                if (ans == null) { t.SetString("error", "unknown topic; see " + modid + ":describe"); return; }
                t.SetString("answer", ans.ToString(Newtonsoft.Json.Formatting.None));
                if (ans is JObject { Count: 1 } o && o["error"] is { Type: JTokenType.String } why) t.SetString("error", (string)why);
                t.SetBool("handled", true);
            }
            catch (Exception e) { t.SetString("error", e.Message); }
        }

        void OnDescribe(string eventName, ref EnumHandling handling, IAttribute data)
        {
            if (data is not ITreeAttribute t) return;
            t.SetString(modid, Describe().ToString(Newtonsoft.Json.Formatting.None));
            t.SetBool("handled", true);
        }
    }
}
