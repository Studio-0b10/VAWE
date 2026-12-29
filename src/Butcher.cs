using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Vawe
{
    /// <summary>
    /// //butcher: the monsters around you, or in the marked area, are gone. With a time they are also kept out of that place: the game is told
    /// not to let any appear there, and once a second whoever walked in is taken away. Only monsters, unless you name something else; what
    /// belongs to somebody stays even then, unless you add -t.
    /// </summary>
    public partial class VaweSystem
    {
        const int ButcherReach = 50, ButcherMost = 500, ZonesMost = 100;
        const string ZonesKey = "vaweButcherZones";

        enum Sort { Other, Monster, Boss, Animal }

        public class ButcherZone
        {
            public int Id;
            public string Owner, OwnerName;
            public double X, Y, Z, Radius;     // a ball around where you stood (Y with the dimension in it)
            public ZoneArea Area;              // or a marked area
            public DateTime? Until;            // null = forever
            public bool Over;                  // the time is up, its owner has not been told yet
            public bool Holds(EntityPos p) => Holds(p.X, p.InternalY, p.Z);
            public bool Holds(double x, double y, double z) => Area != null ? Area.Holds(x, y, z) : Ball(x, y, z, X, Y, Z, Radius);
        }

        /// <summary>A marked area as it is saved. The ground counts for everything above it, up to the sky: people mark what they build on.</summary>
        public class ZoneArea
        {
            public RegionKind Kind;
            public int X1, Y1, Z1, X2, Y2, Z2;
            public double CX, CY, CZ, RX, RY, RZ;
            Region region;

            public static ZoneArea Of(Region r) => new ZoneArea { Kind = r.Kind, X1 = r.Min.X, Y1 = r.Min.Y, Z1 = r.Min.Z, X2 = r.Max.X, Y2 = r.Max.Y, Z2 = r.Max.Z, CX = r.CX, CY = r.CY, CZ = r.CZ, RX = r.RX, RY = r.RY, RZ = r.RZ };

            public bool Holds(double x, double y, double z)
            {
                int bx = (int)Math.Floor(x), by = (int)Math.Floor(y), bz = (int)Math.Floor(z);
                if (bx < X1 || bx > X2 || bz < Z1 || bz > Z2 || by < Y1 || by / BlockPos.DimensionBoundary != Y1 / BlockPos.DimensionBoundary) return false;
                if (Kind == RegionKind.Box) return true;
                region ??= new Region { Kind = Kind, Min = new BlockPos(X1, Y1, Z1, 0), Max = new BlockPos(X2, Y2, Z2, 0), CX = CX, CY = CY, CZ = CZ, RX = RX, RY = RY, RZ = RZ };
                // the widest layer at or below: the round areas are widest at their middle
                int wide = Kind == RegionKind.Ball ? Math.Min(by, (int)CY) : Math.Min(by, Y2);
                return region.Contains(bx, wide, bz);
            }
        }

        static bool Ball(double x, double y, double z, double cx, double cy, double cz, double r)
            => (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz) <= r * r;

        readonly List<ButcherZone> zones = new List<ButcherZone>();
        readonly Dictionary<string, Sort> sorts = new Dictionary<string, Sort>();

        void AddButcherCommand()
        {
            Add("butcher killall", "[-t] [radius|sel] [time|forever] [monsters|animals|all|a kind]",
                "The monsters around you are gone, 50 blocks far unless you give a radius. //butcher sel takes the marked area and everything above it. With a time, as in //butcher 50 2h or //butcher sel forever, monsters are kept out of that place too. "
                + "Other creatures stay: name them if they should go, as in //butcher 30 wolf or //butcher 30 animals. Tame, bred, named and owned ones stay even then; -t takes those too. //butcher list shows the places kept clear, //butcher off ends the one you stand in, //butcher off 2 that one, //butcher off all every one of yours. //undo brings back what is gone.",
                "t", OnButcher, player: true);
            sapi.Event.SaveGameLoaded += LoadZones;
            sapi.Event.GameWorldSave += SaveZones;
            sapi.Event.OnTrySpawnEntity += MayAppear;
            sapi.Event.OnEntitySpawn += Appeared;
            sapi.Event.PlayerNowPlaying += TellOver;
            sapi.Event.RegisterGameTickListener(_ => ZoneTick(), 1000);
        }

        // ------------------------------------------------------------------ the command

        TextCommandResult OnButcher(TextCommandCallingArgs a, SlashArgs w)
        {
            var me = a.Caller.Player as IServerPlayer;
            if (w[0]?.ToLowerInvariant() == "list" && w.Count == 1) return Ok(ZoneList());
            if (w[0]?.ToLowerInvariant() is "off" or "end" or "stop") return w.Count > 2 ? null : EndZones(me, w[1]?.ToLowerInvariant());

            int? radius = null; bool sel = false, forever = false; TimeSpan? time = null;
            var kinds = new List<string>();
            foreach (var word in w.Words.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(x => x.ToLowerInvariant()))
            {
                if (Int(word, out int n)) { if (radius != null || n < 1) return null; radius = n; }
                else if (word is "sel" or "selection" or "area") sel = true;
                else if (word is "forever" or "always") forever = true;
                else if (Times.IsMatch(word)) { if (time != null || (time = TimeOf(word)) == null) return No("That time is too long. Say forever."); }
                else kinds.Add(word);
            }
            if (sel && radius != null || forever && time != null) return null;
            if (radius > ButcherMost) return No($"At most {ButcherMost} blocks. For a bigger place mark it and type //butcher sel.");
            bool keepOut = forever || time != null;
            if (keepOut && kinds.Any(k => !(k is "monsters" or "monster" or "mobs" or "mob"))) return No("Only monsters can be kept out for a time. Leave the time away to clear other creatures once.");
            if (keepOut && zones.Count(z => !z.Over) >= ZonesMost) return No($"There are {ZonesMost} places kept clear already. //butcher list shows them.");

            var takes = Taker(kinds, w.Has('t'), out string unknown);
            if (takes == null) return No($"No creature here is called '{unknown}'. Say monsters, animals, all, or a kind such as wolf or drifter.");

            var zone = new ButcherZone { Owner = me.PlayerUID, OwnerName = me.PlayerName };
            string where;
            if (sel)
            {
                var r = SelectedRegion(me.PlayerUID);
                if (r == null) return No(MarkFirst);
                zone.Area = ZoneArea.Of(r);
                where = $"in the marked area ({r.W} by {r.L} blocks) and above it";
            }
            else
            {
                var p = me.Entity.Pos;
                zone.X = p.X; zone.Y = p.InternalY; zone.Z = p.Z; zone.Radius = radius ?? ButcherReach;
                where = $"within {zone.Radius:0} blocks";
            }

            var there = sapi.World.LoadedEntities.Values.Where(e => e.Alive && !(e is EntityPlayer) && zone.Holds(e.Pos)).ToList();
            var go = new List<Entity>();
            int animals = 0, kept = 0, bosses = 0;
            foreach (var e in there)
            {
                switch (takes(e))
                {
                    case Fate.Goes: go.Add(e); break;
                    case Fate.Kept: kept++; break;
                    default: if (SortOf(e.Properties) == Sort.Animal) animals++; else if (SortOf(e.Properties) == Sort.Boss) bosses++; break;
                }
            }
            string names = Names(go);
            var record = go.Count > 0 || keepOut ? NewStep(me.PlayerUID, "the butcher") : null;
            if (record != null) record.Gone = Take(go);
            if (keepOut)
            {
                zone.Id = Enumerable.Range(1, ZonesMost + zones.Count + 1).First(i => zones.All(z => z.Id != i));
                if (time != null) zone.Until = DateTime.UtcNow + time;
                zones.Add(zone);
                record.ZoneSet = zone;
            }
            if (record != null) KeepStep(record);

            var left = new List<string>();
            if (animals > 0) left.Add($"{animals} animal{S(animals)}");
            if (kept > 0) left.Add($"{kept} that belong{(kept == 1 ? "s" : "")} to somebody");
            if (bosses > 0) left.Add($"{bosses} boss{(bosses == 1 ? "" : "es")}");
            string said = go.Count > 0 ? $"{go.Count:N0} gone {where}: {names}." : $"{(kinds.Count == 0 ? "No monsters" : "Nothing to take")} {where}.";
            if (left.Count > 0) said += $" Left alone: {string.Join(", ", left)}.";
            if (keepOut) said += $" Monsters stay out of there {(forever ? "until //butcher off" : "for " + TimeText(time.Value))} (place {zone.Id}).";
            if (go.Count > 0) said += !cfg.UndoEnabled ? "" : keepOut ? " //undo takes back both." : $" //undo brings {(go.Count == 1 ? "it" : "them")} back.";
            return Ok(said);
        }

        static string S(int n) => n == 1 ? "" : "s";

        static readonly Regex Times = new Regex(@"^(\d+(s|m|min|h|d))+$", RegexOptions.CultureInvariant);
        static TimeSpan? TimeOf(string s)
        {
            double sec = 0;
            foreach (Match m in Regex.Matches(s, @"(\d+)(min|s|m|h|d)"))
                sec += double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value switch { "s" => 1, "h" => 3600, "d" => 86400, _ => 60 });
            return sec < 1 || sec > 86400.0 * 3650 ? null : TimeSpan.FromSeconds(sec);
        }

        static string TimeText(TimeSpan t)
        {
            if (t.TotalMinutes >= 5) t = TimeSpan.FromMinutes(Math.Ceiling(t.TotalMinutes - 0.01));
            var parts = new List<string>();
            if (t.Days > 0) parts.Add($"{t.Days} day{S(t.Days)}");
            if (t.Hours > 0) parts.Add($"{t.Hours} h");
            if (t.Minutes > 0) parts.Add($"{t.Minutes} min");
            if (t.TotalMinutes < 5 && t.Seconds > 0 || parts.Count == 0) parts.Add($"{Math.Max(1, t.Seconds)} s");
            return string.Join(" ", parts);
        }

        static string Names(List<Entity> all)
        {
            var g = all.GroupBy(e => { try { return e.GetName() ?? e.Code.Path; } catch { return e.Code.Path; } }).OrderByDescending(x => x.Count()).ToList();
            return string.Join(", ", g.Take(8).Select(x => $"{x.Count()} {x.Key}")) + (g.Count > 8 ? $" and {g.Skip(8).Sum(x => x.Count())} more" : "");
        }

        // ------------------------------------------------------------------ who goes

        enum Fate { Stays, Goes, Kept }

        System.Func<Entity, Fate> Taker(List<string> kinds, bool tameToo, out string unknown)
        {
            unknown = null;
            bool monsters = kinds.Count == 0, animals = false;
            var named = new HashSet<string>();
            foreach (var k in kinds)
            {
                if (k is "monsters" or "monster" or "mobs" or "mob") monsters = true;
                else if (k is "animals" or "animal") animals = true;
                else if (k is "all" or "everything") monsters = animals = true;
                else
                {
                    int had = named.Count;
                    foreach (var t in sapi.World.EntityTypes) if (t?.Code != null && Called(t.Code, k)) named.Add(t.Code.ToString());
                    if (named.Count == had && !sapi.World.EntityTypes.Any(t => t?.Code != null && Called(t.Code, k))) { unknown = k; return null; }
                }
            }
            return e =>
            {
                if (e is EntityPlayer || e.Properties == null) return Fate.Stays;
                var s = SortOf(e.Properties);
                bool meant = named.Contains(e.Code.ToString()) || monsters && s == Sort.Monster || animals && s == Sort.Animal;
                return !meant ? Fate.Stays : !tameToo && Belongs(e, s) ? Fate.Kept : Fate.Goes;
            };
        }

        /// <summary>"wolf" and "wolves" are every kind of wolf, "drifter-deep" and "game:wolf-*" what they say.</summary>
        static bool Called(AssetLocation code, string word)
        {
            if (word.Contains('*') || word.Contains(':')) return WildcardUtil.Match(word.Contains(':') ? new AssetLocation(word) : new AssetLocation(code.Domain, word), code);
            if (code.Path.StartsWith("animalbot") && !word.StartsWith("animalbot")) return false; // the metal look-alikes in the story places
            foreach (var one in new[] { word, word.EndsWith("ves") ? word[..^3] + "f" : null, word.EndsWith("s") ? word[..^1] : null })
                if (one?.Length > 1 && ("-" + code.Path + "-").Contains("-" + one + "-")) return true;
            return false;
        }

        Sort SortOf(EntityProperties t)
        {
            if (t?.Code == null) return Sort.Other;
            string code = t.Code.ToString();
            if (!sorts.TryGetValue(code, out var s)) sorts[code] = s = WorkSort(t);
            return s;
        }

        /// <summary>By what the game knows about a kind: its tags, the group it appears with, and whether it attacks players. A mod can say it itself with the attribute vaweMonster.</summary>
        Sort WorkSort(EntityProperties t)
        {
            var own = t.Attributes?["vaweMonster"];
            if (own?.Exists == true) return own.AsBool() ? Sort.Monster : Sort.Other;
            var tags = new HashSet<string>();
            try { TagsOf(t, tags); } catch (Exception e) { sapi.Logger.VerboseDebug("[vawe] tags of " + t.Code + ": " + e.Message); }
            string path = t.Code.Path, cls = t.Class ?? "";
            if (tags.Overlaps(new[] { "inanimate", "bot", "humanoid", "human", "trader", "villager" })) return Sort.Other;
            if (Regex.IsMatch(path + " " + cls, "trader|villager|guard|npc|folk|citizen|armorstand|mannequin|boat|elevator|projectile", RegexOptions.IgnoreCase)) return Sort.Other;
            if (tags.Contains("boss")) return Sort.Boss;
            if (path.Contains("hacked")) return Sort.Other; // a locust somebody made their own
            if (tags.Contains("undead") || tags.Contains("rust-creature") || tags.Contains("rift") && tags.Contains("predator")) return Sort.Monster;
            if (tags.Contains("animal") || path.StartsWith("fish")) return Sort.Animal;
            if (t.Server?.SpawnConditions?.Runtime?.Group == "hostile" || t.Attributes?["djmasteryFoe"].AsBool() == true) return Sort.Monster;
            if (Regex.IsMatch(path, "^(drifter|shiver|bowtorn|locust|bell)(-|$)")) return Sort.Monster;
            string ai = string.Concat((t.Server?.BehaviorsAsJsonObj ?? Array.Empty<JsonObject>()).Select(b => b?.ToString()));
            return ai.Contains("\"player\"") && Regex.IsMatch(ai, "meleeattack|shootatentity|throwatentity") ? Sort.Monster : Sort.Other;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void TagsOf(EntityProperties t, HashSet<string> into) { foreach (var n in sapi.EntityTagRegistry.SlowEnumerateTagNames(t.Tags)) into.Add(n); }

        static readonly string[] OwnWords = { "tame", "summon", "raised", "bound", "pet" };

        /// <summary>Somebody's: owned, tamed, bred, named, on a rope, or with a rider. Any mod's: they all write an owner of some kind.</summary>
        static bool Belongs(Entity e, Sort s)
        {
            if (e.Code.Path.Split('-').Any(p => OwnWords.Any(p.Contains))) return true;
            var at = e.WatchedAttributes;
            foreach (var kv in at)
            {
                string k = kv.Key.ToLowerInvariant();
                if (!k.Contains("owner") && !k.Contains("ownedby") && !k.Contains("tamed") && !k.Contains("domestic") && k != "clothids") continue;
                if (kv.Value is StringAttribute t ? !string.IsNullOrEmpty(t.value) : kv.Value is BoolAttribute b ? b.value : kv.Value is ITreeAttribute tree ? tree.Count > 0 : kv.Value is IntArrayAttribute i ? i.value?.Length > 0 : kv.Value != null && kv.Value.GetValue()?.ToString() is not (null or "0" or "")) return true;
            }
            if (s != Sort.Monster && (at.GetInt("generation") > 0 || !string.IsNullOrEmpty(at.GetTreeAttribute("nametag")?.GetString("name")))) return true; // other mods write levels into a monster's name tag
            try { return e.GetInterface<IMountable>()?.AnyMounted() == true; } catch { return false; }
        }

        // ------------------------------------------------------------------ gone and back

        UndoRecord NewStep(string uid, string label)
        {
            int id = nextJobId++;
            return new UndoRecord { JobId = id, Label = label, OwnerUid = uid, Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Complete = true, Dir = undoRoot == null ? null : Path.Combine(undoRoot, "job-" + id) };
        }

        /// <summary>A step without any blocks in it: only creatures and a place kept clear.</summary>
        void KeepStep(UndoRecord r)
        {
            if (!cfg.UndoEnabled || r.Dir == null) return;
            r.Blocks = Math.Max(1, r.Gone?.Count ?? 0);
            Directory.CreateDirectory(r.Dir);
            WriteManifest(r);
            r.Bytes = FolderBytes(r.Dir);
            undoRecords.Add(r);
            DropRedo(r.OwnerUid);
            PruneUndo();
        }

        /// <summary>Takes them out of the world, without a corpse or anything dropped, and returns what it needs to bring them back.</summary>
        List<string> Take(IEnumerable<Entity> all)
        {
            var kept = new List<string>();
            foreach (var e in all)
            {
                try { kept.Add(EncodeEntity(e)); } catch (Exception x) { sapi.Logger.Warning($"[vawe] {e.Code} can't be brought back: {x.Message}"); }
                e.Die(EnumDespawnReason.Removed);
            }
            return kept;
        }

        /// <summary>undo or redo of what was done to creatures and places. "again" (the record the other way) gets what it takes to turn it round once more.</summary>
        void TurnCreatures(List<UndoRecord> recs, UndoRecord again, out int gone, out int back)
        {
            gone = back = 0;
            var away = new List<string>(); var come = new List<long>();
            foreach (var r in recs)
            {
                if (r.ZoneSet != null) { zones.RemoveAll(z => z.Id == r.ZoneSet.Id && z.Owner == r.ZoneSet.Owner); if (again != null) again.ZoneEnd = r.ZoneSet; }
                if (r.ZoneEnd != null && zones.All(z => z.Id != r.ZoneEnd.Id) && !(r.ZoneEnd.Until < DateTime.UtcNow)) { zones.Add(r.ZoneEnd); if (again != null) again.ZoneSet = r.ZoneEnd; }
                var here = (r.Entities ?? new List<long>()).Select(id => sapi.World.GetEntityById(id)).Where(e => e?.Alive == true).ToList();
                gone += here.Count;
                away.AddRange(Take(here));
                foreach (var data in r.Gone ?? new List<string>()) if (Bring(data, come)) back++;
            }
            if (again == null) return;
            if (away.Count > 0) again.Gone = away;
            if (come.Count > 0 || back > 0) again.Entities = come; // the list goes on filling when land has to be loaded first
        }

        bool Bring(string data, List<long> ids)
        {
            try
            {
                using var ms = new MemoryStream(Ascii85.Decode(data));
                var reader = new BinaryReader(ms);
                var e = sapi.World.ClassRegistry.CreateEntity(reader.ReadString());
                e.FromBytes(reader, false, ((IServerWorldAccessor)sapi.World).RemappedEntities);
                if (sapi.World.GetEntityType(e.Code) == null) return false;
                void Now() { try { sapi.World.SpawnEntity(e); ids.Add(e.EntityId); } catch (Exception x) { sapi.Logger.Warning($"[vawe] {e.Code} not brought back: {x.Message}"); } }
                var at = e.Pos.AsBlockPos;
                if (e.Pos.Dimension != 0 || sapi.World.BlockAccessor.GetChunkAtBlockPos(at) != null) Now();
                else sapi.WorldManager.LoadChunkColumnPriority(at.X / 32, at.Z / 32, new ChunkLoadOptions { OnLoaded = Now });
                return true;
            }
            catch (Exception x) { sapi.Logger.Warning("[vawe] a creature was not brought back: " + x.Message); return false; }
        }

        // ------------------------------------------------------------------ places kept clear

        void LoadZones()
        {
            try
            {
                var data = sapi.WorldManager.SaveGame.GetData(ZonesKey);
                if (data != null) zones.AddRange(JsonConvert.DeserializeObject<List<ButcherZone>>(Encoding.UTF8.GetString(data)) ?? new List<ButcherZone>());
            }
            catch (Exception e) { sapi.Logger.Error("[vawe] the places kept clear of monsters could not be read: " + e); }
        }

        void SaveZones() => sapi.WorldManager.SaveGame.StoreData(ZonesKey, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(zones)));

        bool KeptClear(double x, double y, double z)
        {
            foreach (var q in zones) if (!q.Over && q.Holds(x, y, z)) return true;
            return false;
        }

        bool MayAppear(IBlockAccessor ba, ref EntityProperties t, Vec3d at, long herd)
            => zones.Count == 0 || t == null || SortOf(t) != Sort.Monster || !KeptClear(at.X, at.Y, at.Z);

        /// <summary>Some don't ask first (storms, bells, spawner blocks). Taken away a moment later: whoever made it may still be busy with it, or give it an owner.</summary>
        void Appeared(Entity e)
        {
            if (zones.Count == 0 || SortOf(e?.Properties) != Sort.Monster || !KeptClear(e.Pos.X, e.Pos.InternalY, e.Pos.Z)) return;
            sapi.Event.EnqueueMainThreadTask(() => { if (e.Alive && !Belongs(e, Sort.Monster) && KeptClear(e.Pos.X, e.Pos.InternalY, e.Pos.Z)) e.Die(EnumDespawnReason.Removed); }, "vawe-butcher");
        }

        void ZoneTick()
        {
            if (zones.Count == 0) return;
            var now = DateTime.UtcNow;
            foreach (var z in zones.Where(z => !z.Over && z.Until < now).ToList())
            {
                z.Over = true;
                if (sapi.World.PlayerByUid(z.Owner) is IServerPlayer pl && pl.ConnectionState == EnumClientState.Playing) TellOver(pl);
            }
            List<Entity> out_ = null;
            foreach (var e in sapi.World.LoadedEntities.Values)
                if (SortOf(e.Properties) == Sort.Monster && e.Alive && KeptClear(e.Pos.X, e.Pos.InternalY, e.Pos.Z) && !Belongs(e, Sort.Monster)) (out_ ??= new List<Entity>()).Add(e);
            if (out_ != null) foreach (var e in out_) e.Die(EnumDespawnReason.Removed);
        }

        void TellOver(IServerPlayer pl)
        {
            foreach (var z in zones.Where(z => z.Over && z.Owner == pl.PlayerUID).ToList())
            {
                zones.Remove(z);
                Vawe(pl, $"The time is up: monsters can come back to place {z.Id}, {Place(z)}.");
            }
        }

        void Vawe(IServerPlayer pl, string s) => pl.SendMessage(Vintagestory.API.Config.GlobalConstants.GeneralChatGroup, Plain("[VAWE] " + s), EnumChatType.Notification);

        string Place(ButcherZone z)
        {
            if (z.Area == null) return $"{z.Radius:0} blocks around {Show(new BlockPos((int)Math.Floor(z.X), (int)Math.Floor(z.Y), (int)Math.Floor(z.Z)))}";
            return $"the marked area of {z.Area.X2 - z.Area.X1 + 1} by {z.Area.Z2 - z.Area.Z1 + 1} blocks at {Show(new BlockPos((z.Area.X1 + z.Area.X2) / 2, z.Area.Y1, (z.Area.Z1 + z.Area.Z2) / 2))}";
        }

        string ZoneList()
        {
            var now = DateTime.UtcNow;
            var all = zones.Where(z => !z.Over).OrderBy(z => z.Id).ToList();
            if (all.Count == 0) return "No place is kept clear of monsters. //butcher 50 2h does it for two hours, //butcher sel forever for the marked area.";
            return "Kept clear of monsters:\n" + string.Join("\n", all.Select(z => $"{z.Id}: {Place(z)}, {(z.Until == null ? "forever" : "for another " + TimeText(z.Until.Value - now))}, by {z.OwnerName}")) + "\n//butcher off <number> ends one.";
        }

        TextCommandResult EndZones(IServerPlayer me, string which)
        {
            var all = zones.Where(z => !z.Over).ToList();
            var end = which == "all" ? all.Where(z => z.Owner == me.PlayerUID).ToList()
                : which == null ? all.Where(z => z.Holds(me.Entity.Pos)).ToList()
                : Int(which, out int id) ? all.Where(z => z.Id == id).ToList() : null;
            if (end == null) return null;
            if (end.Count == 0) return No(which == null ? "You don't stand in a place kept clear of monsters. //butcher list shows them." : which == "all" ? "You have none." : $"There is no place {which}. //butcher list shows them.");
            foreach (var z in end) zones.Remove(z);
            return Ok($"Monsters can come back to {string.Join(" and ", end.Select(z => $"place {z.Id}"))}.");
        }
    }
}
