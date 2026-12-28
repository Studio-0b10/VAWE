using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// What an agent (over Facets or anything else) or another mod can ask VAWE and hear from it, over the game's event bus.
    /// The list itself is in SharedHooks.cs, the same in every DonJon's mod. VAWE works the same without anybody listening.
    /// </summary>
    public partial class VaweSystem
    {
        Hooks hooks;

        void StartHooks()
        {
            var h = hooks = new Hooks(sapi, "vawe", Mod.Info.Version);

            h.Ask("status", "what runs, what waits, the speed, the limits for players and how much can be undone", _ => new JObject
            {
                ["running"] = JobJson(current), ["paused"] = paused, ["queued"] = new JArray(queue.Concat(Previews).Select(JobJson)),
                ["msPerTick"] = cfg.MillisecondsPerTick, ["speed"] = SpeedName(cfg.MillisecondsPerTick), ["serverBusy"] = loadFactor < 0.99,
                ["heldBlocks"] = heldCount, ["liquidsWaiting"] = flowCount, ["columnsToLight"] = pendingRelight.Count,
                ["undoSteps"] = undoRecords.Select(UndoUnit).Distinct().Count(), ["slashCommands"] = cfg.SlashCommands,
                ["maxJobBlocks"] = cfg.MaxJobBlocks, ["maxQueuedJobsPerPlayer"] = cfg.MaxQueuedJobsPerPlayer, ["privilege"] = cfg.RequiredPrivilege,
            });
            h.AskPlayer("player", "one player's selection, clipboard, mask, jobs and undo steps", (p, _) =>
            {
                var sel = Selected(p.PlayerUID); var r = sel?.Region(); clipboards.TryGetValue(p.PlayerUID, out var clip); globalMasks.TryGetValue(p.PlayerUID, out var mask);
                return new JObject
                {
                    ["player"] = p.PlayerName, ["playeruid"] = p.PlayerUID, ["mayEdit"] = p.HasPrivilege(cfg.RequiredPrivilege),
                    ["selection"] = r == null ? null : new JObject { ["shape"] = sel.Name, ["min"] = PlaceOf(r.Min), ["max"] = PlaceOf(r.Max), ["blocks"] = r.Volume() },
                    ["clipboard"] = clip == null ? null : new JObject { ["name"] = clip.Name, ["ready"] = clip.Complete, ["error"] = clip.Error, ["blocks"] = clip.Complete ? clip.S.Indices.Count : null, ["turned"] = clip.Rot },
                    ["mask"] = mask?.Text,
                    ["jobs"] = new JArray((current == null ? queue : queue.Prepend(current)).Concat(Previews).Where(j => j.OwnerUid == p.PlayerUID).Select(JobJson)),
                    ["undo"] = Steps(undoRecords, p.PlayerUID, 10), ["redo"] = Steps(redoRecords, p.PlayerUID, 10),
                };
            });
            h.Ask("undo", "the steps that can be undone, newest first: job, what it was, who did it, when, and how many blocks", _ => Steps(undoRecords, null, 200));
            h.Ask("schematics", "the builds in the WorldEdit folder that can be pasted: name, kilobytes, and whether it is a Minecraft file", t =>
            {
                string find = t.GetString("find"), folder = WorldEditFolder();
                return new JArray(Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Mc.McReader.IsMinecraftFile(f))
                    .Select(f => (name: Path.GetRelativePath(folder, f).Replace('\\', '/'), file: f))
                    .Where(f => string.IsNullOrEmpty(find) || f.name.Contains(find, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.name)
                    .Select(f => new JObject { ["name"] = f.name.EndsWith(".json") ? f.name[..^5] : f.name, ["kb"] = new FileInfo(f.file).Length / 1024, ["minecraft"] = !f.file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) }));
            }, "find, if wanted");
            h.Ask("ties", "blocks that vanish when a lever is pulled: name, owner, where, how many levers, and whether they are gone now", _ => new JArray(ties.Values.Select(t => new JObject
            {
                ["name"] = t.Name, ["owner"] = t.OwnerName, ["owneruid"] = t.Owner, ["min"] = PlaceOf(t.Region.Min), ["max"] = PlaceOf(t.Region.Max), ["levers"] = t.Levers.Count, ["seconds"] = t.Seconds, ["gone"] = t.Hidden,
            })));

            const string fields = "job, kind (paste, fill, undo, redo, count, light or liquids), label, blocks, playeruid, player (when somebody did it), x1, y1, z1, x2, y2, z2, dim";
            h.DeclareHear("started", "a big edit begins, and so not a // edit or a brush stroke", fields);
            h.DeclareHear("finished", "an edit is done; its light may still follow as an edit of its own. Not for brush strokes", fields + ", counted (count), seconds, failed (pieces that could not be written)");
            h.DeclareHear("cancelled", "an edit was stopped; what it did so far stays and can be undone", fields + ", seconds");

            const string u = "/vawe undo", nothing = null;
            foreach (var (command, does, undo) in new[]
            {
                ("/vawe paste <file> [rotation]", "pastes a build at the caller's mark or feet; needs a player", u),
                ("/vawe pasteat <file> <x> <y> <z> [rotation]", "pastes a build with its lowest corner there", u),
                ("/vawe batch <file> [x y z]", "pastes the builds of a list file", u + ", for all of them at once"),
                ("/vawe run <file> [x y z]", "runs the VAWE commands in a text file", u + ", for all of them at once"),
                ("/vawe export <name> [x y z x y z]", "saves an area as a build", "delete the file in the WorldEdit folder"),
                ("/vawe fill <blocks> [x y z x y z] [m:mask]", "fills an area with a block or a mix", u),
                ("/vawe clear [x y z x y z]", "makes an area air", u),
                ("/vawe replace <mask> <blocks> [x y z x y z]", "swaps the blocks that match", u),
                ("/vawe walls <blocks> [x y z x y z] [m:mask]", "four walls around an area", u),
                ("/vawe outline <blocks> [x y z x y z] [m:mask]", "all six sides of an area", u),
                ("/vawe sphere <blocks> <radius> [x y z]", "a ball; hsphere is the hollow one", u),
                ("/vawe cyl <blocks> <radius> <height> [x y z]", "a cylinder; hcyl is the hollow one", u),
                ("/vawe pyramid <blocks> <size> [x y z]", "a pyramid; hpyramid is the hollow one", u),
                ("/vawe count <mask> [x y z x y z]", "how many blocks match", nothing),
                ("/vawe distr [x y z x y z] [m:mask]", "what an area is made of", nothing),
                ("/vawe size [x y z x y z]", "how big an area is", nothing),
                ("/vawe materials <file>", "the blocks a build needs", nothing),
                ("/vawe list [filter]", "the builds there are", nothing),
                ("/vawe status", "what runs and waits", nothing),
                ("/vawe relight [x y z x y z]", "works out the light of an area again", "nothing to undo, the light is only put right"),
                ("/vawe flow [cancel]", "lets the liquids go in that were held back, or drops them", u + " of the paste they belong to"),
                ("/vawe undo", "puts back what the last job replaced", "//redo, by the player who undid it"),
                ("/vawe cancel [all|batch|id]", "stops a job; what is done stays", "queue it again"),
                ("/vawe next <id>", "moves a waiting job to the front", "/vawe next <the other id>"),
                ("/vawe pause", "holds the running job", "/vawe resume"),
                ("/vawe resume", "carries on", "/vawe pause"),
                ("/vawe preview [on|off]", "shows the box of the caller's next edit and waits; needs a player", "/vawe preview off"),
                ("/vawe confirm", "builds what the preview shows; needs a player", u),
                ("/vawe gmask <mask|off>", "a mask for all the caller's edits", "/vawe gmask off"),
                ("/vawe ghost <file> [x y z]", "lays a build out to build by hand; needs a player", "/vawe ghost off"),
                ("/vawe speed <gentle|slow|normal|fast|turbo|ms>", "how much of each tick VAWE may use", "/vawe speed <old speed>, 8 as it came"),
                ("/vawe reload", "reads the settings file again", "put the old file back and reload"),
            }) h.DeclareDo(command, does, undo);

            // The // commands: marking and looking have nothing to undo in the world, the clipboard is the player's own, all the rest is an edit.
            foreach (var c in slashCommands)
            {
                string undo = c.Name switch
                {
                    "size" or "count" or "distr" or "help" => null,
                    "wand" => "throw it away",
                    "pos1" or "pos2" or "hpos1" or "hpos2" or "sel" or "chunk" or "expand" or "contract" or "shift" or "outset" or "inset" => "//sel, or mark again",
                    "copy" or "rotate" or "flip" or "clearclipboard" => "//copy again",
                    "schem" or "blocklist" => "delete the file it saved",
                    "tie" => "//untie", "untie" => "//tie", "ties" => "//ties with the other word",
                    "undo" => "//redo", "redo" => "//undo", "cancel" => "do the edit again", "limit" => "//limit -1", "mask" => "//mask", "brush" => "//brush none",
                    _ => "//undo",
                };
                h.DeclareDo(("//" + c.Name + " " + c.Usage).Trim(), c.Text + " Needs a player.", undo);
            }
        }

        static JObject PlaceOf(BlockPos p) => p == null ? null : new JObject { ["x"] = p.X, ["y"] = p.InternalY % BlockPos.DimensionBoundary, ["z"] = p.Z, ["dim"] = p.InternalY / BlockPos.DimensionBoundary };

        JObject JobJson(Job j) => j == null ? null : new JObject
        {
            ["job"] = j.Id, ["kind"] = KindOf(j), ["label"] = j.Label, ["blocks"] = j.Total, ["done"] = j.Done, ["owneruid"] = j.OwnerUid, ["owner"] = NameOf(j.OwnerUid), ["waitsForConfirm"] = j.Held,
        };

        string NameOf(string uid) => uid == null ? null : sapi.World.PlayerByUid(uid)?.PlayerName ?? sapi.PlayerData.GetPlayerDataByUid(uid)?.LastKnownPlayername;

        JArray Steps(System.Collections.Generic.List<UndoRecord> records, string uid, int most) => new JArray(records.AsEnumerable().Reverse().Where(r => uid == null || r.OwnerUid == uid).Take(most).Select(r => new JObject
        {
            ["job"] = r.JobId, ["label"] = r.Label, ["owner"] = NameOf(r.OwnerUid), ["owneruid"] = r.OwnerUid, ["when"] = r.Created, ["blocks"] = r.Blocks, ["whole"] = r.Complete,
        }));

        static string KindOf(Job j) => j.Kind switch { JobKind.Undo => j.Redo ? "redo" : "undo", JobKind.Relight => "light", _ => j.Kind.ToString().ToLowerInvariant() };

        /// <summary>Tells whoever listens about a job. Brush strokes, copies and the inner steps of a bigger edit are left out.</summary>
        void HearJob(string what, Job job)
        {
            if (hooks == null || job.Brush || job.Silent || job.Kind == JobKind.Copy) return;
            hooks.Hear(what, t =>
            {
                t.SetInt("job", job.Id); t.SetString("kind", KindOf(job)); t.SetString("label", job.Label ?? "");
                t.SetLong("blocks", what == "started" ? job.Total : job.Done);
                if (job.OwnerUid != null) { t.SetString("playeruid", job.OwnerUid); if (NameOf(job.OwnerUid) is string name) t.SetString("player", name); }
                if (job.Cells?.Count > 0)
                {
                    int low = job.Cells.Min(c => c.MinY), dim = low / BlockPos.DimensionBoundary, off = dim * BlockPos.DimensionBoundary;
                    t.SetInt("x1", job.Cells.Min(c => c.MinX)); t.SetInt("y1", low - off); t.SetInt("z1", job.Cells.Min(c => c.MinZ));
                    t.SetInt("x2", job.Cells.Max(c => c.MaxX) - 1); t.SetInt("y2", job.Cells.Max(c => c.MaxY) - 1 - off); t.SetInt("z2", job.Cells.Max(c => c.MaxZ) - 1); t.SetInt("dim", dim);
                }
                if (what == "started") return;
                t.SetDouble("seconds", Math.Round((sapi.World.ElapsedMilliseconds - job.StartedMs) / 1000, 1));
                if (what == "finished" && job.Kind == JobKind.Count) t.SetLong("counted", job.Counted);
                if (what == "finished" && job.Failed?.Count > 0) t.SetInt("failed", job.Failed.Count);
            });
        }
    }
}
