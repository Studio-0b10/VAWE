using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Time-sliced WorldEdit-style paste / clear / fill. Work is split into chunk-sized cells and a
    /// few are done every tick, so the server never holds a whole huge edit in memory at once.
    /// </summary>
    public partial class VaweSystem : ModSystem
    {
        const string ConfigFile = "vawe.json";
        const int CS = GlobalConstants.ChunkSize; // 32
        int CellHeight => GameMath.Clamp(cfg.LayerHeight, 1, 32);

        ICoreServerAPI sapi;
        VaweConfig cfg;

        readonly Queue<Job> queue = new Queue<Job>();
        Job current;
        bool paused;
        int nextJobId = 1;
        readonly Dictionary<long, double> columnRequested = new Dictionary<long, double>();
        readonly List<UndoRecord> undoRecords = new List<UndoRecord>();
        string undoRoot;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            try { cfg = api.LoadModConfig<VaweConfig>(ConfigFile); } catch (Exception e) { api.Logger.Error("[vawe] Bad config, using defaults: " + e.Message); }
            if (cfg == null) { cfg = new VaweConfig(); }
            else if (cfg.UndoJobsKept == 3 && !SettingWritten("UndoDiskMB")) cfg.UndoJobsKept = new VaweConfig().UndoJobsKept; // the old default, never picked by anybody
            api.StoreModConfig(cfg, ConfigFile);

            BlockMask.World = api.World;
            Coords.MapSizeX = Coords.MapSizeZ = 0; // asked for when the world runs; another world can have another size
            Look.Use(cfg.LookAttributes);
            Mirrors.KeepUpright = cfg.KeepUpright;
            RegisterCommands();
            StartSlashCommands();
            OpenShapeApi();
            if (cfg.EnableTheRealWand) RegisterTheRealWand();
            Readable(api.ChatCommands.Get("vawe"));
            StartCuiLink();
            StartTies();
            StartHooks();
            api.Event.PlayerDisconnect += pl => { DropPreview(pl.PlayerUID); ForgetAnomalies(pl.PlayerUID); };
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, OnRunGame);
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, () => { lightGuard?.Release(); CloseUnfinished(); RestoreFalling(); try { SaveQueueState(); } catch (Exception e) { sapi.Logger.Warning("[vawe] could not save the job list: " + e.Message); } });
            // (no RestoreFalling on world save any more: see Liquids.cs)
            api.Event.RegisterGameTickListener(OnTick, Math.Max(10, cfg.TickIntervalMs));
            if (cfg.KeepBeamSupportMap) api.Event.ChunkColumnLoaded += (col, chunks) => VaweExtras.OnColumnLoaded(sapi, col, chunks);
        }

        /// <summary>Whether the settings file has this setting in it (a file from an older version lacks the newer ones).</summary>
        bool SettingWritten(string name)
        {
            try { return File.ReadAllText(Path.Combine(GamePaths.ModConfig, ConfigFile)).Contains("\"" + name + "\""); } catch { return true; }
        }

        void OnRunGame()
        {
            RepairFallingAfterCrash();
            StartNumbers();
            undoRoot = Path.Combine(sapi.GetOrCreateDataPath("VaweUndo"), Safe(sapi.World.SavegameIdentifier));
            Directory.CreateDirectory(undoRoot);
            foreach (var dir in Directory.GetDirectories(undoRoot))
            {
                try
                {
                    var rec = JsonConvert.DeserializeObject<UndoRecord>(File.ReadAllText(Path.Combine(dir, "manifest.json")));
                    rec.Dir = dir;
                    if (rec.Bytes <= 0) rec.Bytes = FolderBytes(dir); // from a version that did not write its size down
                    (rec.IsRedo ? redoRecords : undoRecords).Add(rec);
                    nextJobId = Math.Max(nextJobId, rec.JobId + 1);
                }
                catch { /* half-written folder from a crash: ignore */ }
            }
            undoRecords.Sort((a, b) => a.JobId.CompareTo(b.JobId));
            redoRecords.Sort((a, b) => a.JobId.CompareTo(b.JobId));
            // job numbers keep counting across restarts (not only past the undo records kept), so logs never repeat one
            try { if (int.TryParse(File.ReadAllText(Path.Combine(undoRoot, "next-job.txt")).Trim(), out int nj)) nextJobId = Math.Max(nextJobId, nj); } catch { }
            StartGhosts();
            if (cfg.ResumeAfterRestart) sapi.Event.RegisterCallback(_ => ResumeQueue(), 5000); else resumeChecked = true;
            if (Environment.GetEnvironmentVariable("VAWE_SELFTEST") == "ties") sapi.Event.RegisterCallback(_ => StartTieTest(), 3000);
            if (Environment.GetEnvironmentVariable("VAWE_SELFTEST") == "numbers") sapi.Event.RegisterCallback(_ => StartNumberTest(), 3000);
            if (Environment.GetEnvironmentVariable("VAWE_SELFTEST") == "1") sapi.Event.RegisterCallback(_ => StartSelfTest(), 6000);
        }

        // ------------------------------------------------------------------ carry on after a restart

        class SavedJob { public string Cmd; public string Owner; public int Next; public string Mask; public int Group; public string GroupLabel; public int Script; public string ScriptLabel; }
        class SavedState { public List<SavedJob> Jobs = new List<SavedJob>(); public List<long[]> Relight = new List<long[]>(); }

        string QueueFile() => Path.Combine(sapi.GetOrCreateDataPath("VaweQueue"), Safe(sapi.World.SavegameIdentifier) + ".json");
        double lastQueueSaveMs;
        bool resuming, resumeChecked; // never save before the old list has been read back

        void SaveQueueState()
        {
            try { if (undoRoot != null) File.WriteAllText(Path.Combine(undoRoot, "next-job.txt"), nextJobId.ToString()); } catch { }
            if (!cfg.ResumeAfterRestart || resuming || !resumeChecked || sapi?.World == null) return;
            var st = new SavedState();
            var jobs = new List<Job>();
            if (current != null) jobs.Add(current);
            jobs.AddRange(queue);
            foreach (var j in jobs)
            {
                if (j.Kind == JobKind.Relight && j.Replay == null)
                {
                    // the "lighting for everything" job: put what is left back on the waiting list
                    for (int i = j.Next; i < (j.Cells?.Count ?? 0); i++) foreach (var key in ColumnKeys(j.Cells[i])) st.Relight.Add(new long[] { key, j.Cells[i].MinY, j.Cells[i].MaxY });
                    continue;
                }
                if (j.Held) continue; // a preview nobody confirmed is not built after a restart
                if (j.Replay == null) continue; // includes the liquid pass: what it has not placed yet is saved below
                st.Jobs.Add(new SavedJob { Cmd = j.Replay, Owner = j.OwnerUid, Next = j.Started ? j.Next : j.ResumeAt, Mask = j.Mask?.Text, Group = j.Group, GroupLabel = j.GroupLabel, Script = j.Script, ScriptLabel = j.ScriptLabel });
            }
            foreach (var kv in pendingRelight) st.Relight.Add(new long[] { kv.Key, kv.Value.minY, kv.Value.maxY });
            SaveHeld();
            SaveFlow();
            string file = QueueFile();
            if (st.Jobs.Count == 0 && st.Relight.Count == 0) { if (File.Exists(file)) File.Delete(file); return; }
            File.WriteAllText(file + ".tmp", JsonConvert.SerializeObject(st, Formatting.Indented));
            File.Copy(file + ".tmp", file, true);
            File.Delete(file + ".tmp");
        }

        void ResumeQueue()
        {
            try { LoadHeld(); } catch (Exception e) { sapi.Logger.Warning("[vawe] could not read the waiting liquids: " + e.Message); }
            try { LoadFlow(); } catch (Exception e) { sapi.Logger.Warning("[vawe] could not read the liquids waiting to flow: " + e.Message); }
            if (flowCount > 0) sapi.Logger.Notification($"[vawe] {flowCount:N0} liquid blocks are waiting to flow (/vawe flow, /vawe flow cancel).");
            try { ResumeQueueInner(); } finally { resumeChecked = true; }
            if (heldCount > 0) sapi.Logger.Notification($"[vawe] {heldCount:N0} blocks (sand, gravel, liquids) are still waiting to be placed after the building.");
        }

        void ResumeQueueInner()
        {
            string file = QueueFile();
            if (!File.Exists(file)) return;
            SavedState st;
            try { st = JsonConvert.DeserializeObject<SavedState>(File.ReadAllText(file)); }
            catch (Exception e) { sapi.Logger.Warning("[vawe] saved job list unreadable, ignored: " + e.Message); return; }
            if (st == null) return;
            foreach (var r in st.Relight ?? new List<long[]>())
                pendingRelight[r[0]] = pendingRelight.TryGetValue(r[0], out var have) ? ((int)Math.Min(have.minY, r[1]), (int)Math.Max(have.maxY, r[2])) : ((int)r[1], (int)r[2]);
            int ok = 0, failed = 0;
            resuming = true;
            try
            {
                foreach (var sj in st.Jobs ?? new List<SavedJob>())
                {
                    int before = nextJobId;
                    string cmd = "/vawe " + sj.Cmd + (string.IsNullOrEmpty(sj.Mask) || sj.Cmd.StartsWith("replace ") || sj.Cmd.Contains(" m:") ? "" : " m:" + sj.Mask);
                    var callArgs = new TextCommandCallingArgs { Caller = new Caller { Type = EnumCallerType.Console, CallerRole = "admin", CallerPrivileges = new[] { "*" }, FromChatGroupId = GlobalConstants.ConsoleGroup } };
                    TextCommandResult res = null;
                    sapi.ChatCommands.ExecuteUnparsed(cmd, callArgs, r => res = r);
                    var job = (current != null && current.Id >= before ? current : null) ?? queue.LastOrDefault(j => j.Id >= before);
                    if (job == null || res?.Status == EnumCommandStatus.Error) { failed++; sapi.Logger.Warning("[vawe] could not resume '" + sj.Cmd + "': " + res?.StatusMessage); continue; }
                    job.OwnerUid = sj.Owner;
                    job.ResumeAt = sj.Next;
                    job.Group = sj.Group;
                    job.GroupLabel = sj.GroupLabel;
                    job.Script = sj.Script;
                    job.ScriptLabel = sj.ScriptLabel;
                    ok++;
                }
            }
            finally { resuming = false; }
            if (ok + failed + pendingRelight.Count == 0) return;

            string msg = "[VAWE] Carrying on after the restart: " + (ok > 0 ? $"{ok} unfinished job(s)" + (pendingRelight.Count > 0 ? ", then the lighting that was still waiting." : ".") : "the lighting that was still waiting.") + (failed > 0 ? $" {failed} job(s) could not be restarted, see the server log." : "");
            sapi.Logger.Notification(msg);
            sapi.BroadcastMessageToAllGroups(msg, EnumChatType.Notification);
        }

        static string Safe(string s) => string.Concat((s ?? "world").Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));

        // ------------------------------------------------------------------ commands

        void RegisterCommands()
        {
            var p = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("vawe")
                .WithDescription("VAWE: huge WorldEdit pastes, clears and fills done a little every tick. Try /vawe help")
                .RequiresPrivilege(cfg.RequiredPrivilege)
                .HandleWith(Said(_ => TextCommandResult.Success(HelpText())))

                .BeginSubCommand("help").WithDescription("Show the commands, or /vawe help <command> for one in detail").RequiresPrivilege(cfg.GhostPrivilege).WithArgs(p.OptionalAll("command")).HandleWith(Said(OnHelp)).EndSubCommand()

                .BeginSubCommand("paste")
                    .WithDescription("Paste a schematic from the WorldEdit folder at your WorldEdit start mark (or your feet). Optional rotation 0/90/180/270, and -nolava, -nowater or -noliquids to leave liquids out.")
                    .WithArgs(p.Word("file"), p.OptionalAll("rotation and options"))
                    .HandleWith(Said(OnPaste))
                .EndSubCommand()

                .BeginSubCommand("batch")
                    .WithDescription("Paste several schematics in a row from a list file in the WorldEdit folder. Each line: <file> <dx> <dy> <dz> [rotation]. Offsets are from your start mark, your feet, or x y z.")
                    .WithArgs(p.Word("listfile"), p.OptionalAll("x y z"))
                    .HandleWith(Said(OnBatch))
                .EndSubCommand()

                .BeginSubCommand("flow")
                    .WithDescription("Place the liquids held back by -flowlater, -flowmanual or the LiquidFlow setting, and let them flow (after the building and lighting now queued). /vawe flow cancel drops them.")
                    .WithArgs(p.OptionalWord("cancel"))
                    .HandleWith(Said(OnFlow))
                .EndSubCommand()

                .BeginSubCommand("run")
                    .WithDescription("Run a list of VAWE commands from a .txt in the WorldEdit folder, one per line, all queued in order. In the file, ~x ~y ~z means relative to where you stand (or to x y z given here).")
                    .WithArgs(p.Word("scriptfile"), p.OptionalAll("x y z"))
                    .HandleWith(Said(OnRun))
                .EndSubCommand()

                .BeginSubCommand("export")
                    .WithDescription("Save your WorldEdit selection (or a box x y z x y z) to the WorldEdit folder like /we export, plus the VS Siding panels that share a block with something else. /we import still reads the file.")
                    .WithArgs(p.Word("file"), p.OptionalAll("corners"))
                    .HandleWith(Said(OnExport))
                .EndSubCommand()
                .BeginSubCommand("pasteat")
                    .WithDescription("Paste a schematic with its lowest corner at x y z. Optional rotation 0/90/180/270.")
                    .WithArgs(p.Word("file"), p.All("x y z [rotation]"))
                    .HandleWith(Said(OnPasteAt))
                .EndSubCommand()

                .BeginSubCommand("clear")
                    .WithDescription("Make your WorldEdit selection air, or the box between two corners: /vawe clear [x y z x y z]")
                    .WithArgs(p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, "air", null, 0)))
                .EndSubCommand()

                .BeginSubCommand("fill")
                    .WithDescription("Fill your selection (or a box) with a block or a % mix: /vawe fill 70%rock-granite,30%cobblestone-granite [x y z x y z]")
                    .WithArgs(p.Word("pattern"), p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, (string)a[0], null, 1)))
                .EndSubCommand()

                .BeginSubCommand("replace")
                    .WithDescription("Replace only blocks matching a mask: /vawe replace rock-* 60%rock-granite,40%cobblestone-granite [x y z x y z]")
                    .WithArgs(p.Word("mask"), p.Word("pattern"), p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, (string)a[1], (string)a[0], 2)))
                .EndSubCommand()

                .BeginSubCommand("count")
                    .WithDescription("Count blocks in your selection (or a box) matching a mask: /vawe count solid [x y z x y z]")
                    .WithArgs(p.Word("mask"), p.OptionalAll("corners"))
                    .HandleWith(Said(OnCount))
                .EndSubCommand()

                .BeginSubCommand("walls")
                    .WithDescription("Four walls around your selection (or a box): /vawe walls <blocks> [x y z x y z] [m:mask]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, (string)a[0], null, 1, 1)))
                .EndSubCommand()
                .BeginSubCommand("outline")
                    .WithAlias("faces")
                    .WithDescription("All six sides of your selection (or a box), a hollow box: /vawe outline <blocks> [x y z x y z] [m:mask]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, (string)a[0], null, 1, 2)))
                .EndSubCommand()
                .BeginSubCommand("distr")
                    .WithDescription("List the blocks in your selection (or a box), most common first: /vawe distr [x y z x y z] [m:mask]")
                    .WithArgs(p.OptionalAll("corners"))
                    .HandleWith(Said(a => OnFill(a, null, null, 0, 0, true)))
                .EndSubCommand()
                .BeginSubCommand("gmask")
                    .WithDescription("Set a mask for all your VAWE edits (fill, shapes, paste) until you turn it off: /vawe gmask <mask> | off")
                    .WithArgs(p.OptionalWord("mask"))
                    .HandleWith(Said(OnGmask))
                .EndSubCommand()

                .BeginSubCommand("sphere")
                    .WithDescription("Solid sphere: /vawe sphere <blocks> <radius> [x y z] (centre = where you stand)")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("radius [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Sphere, false)))
                .EndSubCommand()
                .BeginSubCommand("hsphere")
                    .WithDescription("Hollow sphere: /vawe hsphere <blocks> <radius> [thickness] [x y z]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("radius [thickness] [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Sphere, true)))
                .EndSubCommand()
                .BeginSubCommand("cyl")
                    .WithDescription("Solid cylinder going up: /vawe cyl <blocks> <radius> <height> [x y z]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("radius height [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Cylinder, false)))
                .EndSubCommand()
                .BeginSubCommand("hcyl")
                    .WithDescription("Hollow cylinder (open ends): /vawe hcyl <blocks> <radius> <height> [thickness] [x y z]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("radius height [thickness] [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Cylinder, true)))
                .EndSubCommand()
                .BeginSubCommand("pyramid")
                    .WithDescription("Solid pyramid: /vawe pyramid <blocks> <size> [x y z]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("size [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Pyramid, false)))
                .EndSubCommand()
                .BeginSubCommand("hpyramid")
                    .WithDescription("Hollow pyramid: /vawe hpyramid <blocks> <size> [thickness] [x y z]")
                    .WithArgs(p.Word("blocks"), p.OptionalAll("size [thickness] [x y z]"))
                    .HandleWith(Said(a => OnShape(a, ShapeKind.Pyramid, true)))
                .EndSubCommand()

                .BeginSubCommand("relight")
                    .WithDescription("Recalculate light in your selection (or a box): fixes dark or wrongly lit patches. /vawe relight [x y z x y z]")
                    .WithArgs(p.OptionalAll("corners"))
                    .HandleWith(Said(OnRelight))
                .EndSubCommand()

                .BeginSubCommand("undo")
                    .WithDescription("Put back what the last finished (or cancelled) job replaced")
                    .WithArgs(p.OptionalAll("#job"))
                    .HandleWith(Said(OnUndo))
                .EndSubCommand()

                .BeginSubCommand("cancel")
                    .WithDescription("Stop the running job (what is done stays, and can be undone). '/vawe cancel all' also empties the queue. '/vawe cancel batch' stops a whole batch or script and takes back what it built. '/vawe cancel <id>' stops or unqueues that one job.")
                    .WithArgs(p.OptionalWord("all|batch|id"))
                    .HandleWith(Said(OnCancel))
                .EndSubCommand()

                .BeginSubCommand("next")
                    .WithDescription("Move a queued job to the front, so it runs as soon as the job (or batch piece) running now is done: /vawe next <id>. /vawe status lists the ids.")
                    .WithArgs(p.Int("id"))
                    .HandleWith(Said(args => OnNext((int)args[0])))
                .EndSubCommand()

                .BeginSubCommand("pause").WithDescription("Pause the running job").HandleWith(Said(_ => { paused = true; return TextCommandResult.Success("VAWE paused. /vawe resume to go on."); })).EndSubCommand()
                .BeginSubCommand("resume").WithDescription("Resume after /vawe pause").HandleWith(Said(_ => { paused = false; return TextCommandResult.Success("VAWE resumed."); })).EndSubCommand()

                .BeginSubCommand("preview")
                    .WithDescription("Show the box of your next paste, fill or shape and wait for /vawe confirm: /vawe preview [on|off]")
                    .WithArgs(p.OptionalWord("on|off"))
                    .HandleWith(Said(OnPreview))
                .EndSubCommand()
                .BeginSubCommand("confirm").WithDescription("Build the job shown by /vawe preview").HandleWith(Said(OnConfirm)).EndSubCommand()
                .BeginSubCommand("size")
                    .WithDescription("Width, height, length and block count of your selection (or a box x y z x y z)")
                    .WithArgs(p.OptionalAll("corners"))
                    .HandleWith(Said(OnSize))
                .EndSubCommand()

                .BeginSubCommand("status").WithDescription("Show the running job and the queue").HandleWith(Said(_ => TextCommandResult.Success(StatusText()))).EndSubCommand()
                .BeginSubCommand("reload").WithDescription("Read ModConfig/vawe.json again (settings apply right away, no restart)").HandleWith(Said(_ => OnReload())).EndSubCommand()

                .BeginSubCommand("speed")
                    .WithDescription("gentle, slow, normal, fast, turbo, or a number of milliseconds per tick (1-200)")
                    .WithArgs(p.OptionalWord("speed"))
                    .HandleWith(Said(OnSpeed))
                .EndSubCommand()

                .BeginSubCommand("ghost")
                    .WithDescription("Lay a build out as a ghost to build by hand (nothing is placed): /vawe ghost <file> [x y z] [rotation] [mirror:x|z], progress, layer <n>|all|auto, next, prev, off, list")
                    .RequiresPrivilege(cfg.GhostPrivilege)
                    .WithArgs(p.OptionalAll("file or progress|layer|next|prev|off|list"))
                    .HandleWith(Said(OnGhost))
                .EndSubCommand()
                .BeginSubCommand("materials")
                    .WithDescription("Blocks a build needs: /vawe materials <file>, or ghost for what your ghost still needs and what you have")
                    .RequiresPrivilege(cfg.GhostPrivilege)
                    .WithArgs(p.OptionalAll("file or ghost"))
                    .HandleWith(Said(OnMaterials))
                .EndSubCommand()
                .BeginSubCommand("list")
                    .WithDescription("List schematics in the WorldEdit folder (optional name filter)")
                    .RequiresPrivilege(cfg.GhostPrivilege)
                    .WithArgs(p.OptionalWord("filter"))
                    .HandleWith(Said(OnList))
                .EndSubCommand();
        }

        /// <summary>/help and the handbook put a command's description straight into their markup, where a bare "&lt;file&gt;" is an unclosed tag. So it is kept in codes, the command's own words included.</summary>
        static void Readable(IChatCommand c)
        {
            if (c.Description != null) c.WithDescription(Plain(c.Description));
            foreach (var sub in c.AllSubcommands.Values) Readable(sub);
        }

        /// <summary>A player's chat reads &lt;file&gt; as markup and shows nothing there, so what a command answers goes out in codes. The console gets it as it is.</summary>
        static OnCommandDelegate Said(OnCommandDelegate run) => a =>
        {
            var r = run(a);
            if (a.Caller.Player != null && !string.IsNullOrEmpty(r?.StatusMessage)) r.StatusMessage = Plain(r.StatusMessage);
            return r;
        };

        string HelpText() =>
            "VAWE commands (the area is your WorldEdit selection: //wand, then left and right click two corners; or add two corners x y z x y z):\n" +
            "/vawe paste <file> [rotation] [-nolava|-nowater|-noliquids] - paste at your WorldEdit start mark, or where you stand\n" +
            "/vawe pasteat <file> <x y z> [rotation] [mirror:x|z] [-a] [-nolava|-nowater|-noliquids] - also brings support beams, decor and armor stands\n" +
            "/vawe export <file> [x y z x y z] - save your selection like /we export, plus VS Siding panels that share a block\n" +
            "/vawe batch <listfile> [x y z] - paste many pieces in a row (lines: file dx dy dz [rotation])\n" +
            "/vawe flow [cancel] - let held-back liquids (-flowlater, -flowmanual) flow now, or drop them\n" +
            "/vawe run <script> [x y z] - queue every VAWE command in a .txt (~x ~y ~z = from where you stand)\n" +
            "/vawe clear - make the area air\n" +
            "/vawe fill <blocks> - e.g. rock-granite or 70%rock-granite,30%cobblestone-granite\n" +
            "/vawe replace <mask> <blocks> - only change blocks matching the mask, e.g. rock-* or !air\n" +
            "/vawe count <mask> - count matching blocks; /vawe distr - list the blocks in an area and give each a short number to type\n" +
            "/vawe walls|outline <blocks> - walls or a hollow box around the selection\n" +
            "/vawe gmask <mask>|off - limit all your edits to matching blocks\n" +
            "Masks: rock-*, !air, air, solid, existing, liquid, %30 (random), surface, exposed, >soil-* (on soil), <air (under air), a&b (both). Add m:<mask> to shapes, fill and paste; -a on pasteat skips the file's air\n" +
            "/vawe sphere|hsphere <blocks> <radius> [thickness] [x y z] - centred where you stand\n" +
            "/vawe cyl|hcyl <blocks> <radius> <height> [thickness] [x y z], pyramid|hpyramid <blocks> <size> [thickness] [x y z]\n" +
            "/vawe relight [x y z x y z | pending] - fix dark or wrongly lit patches (done by itself once all queued building is finished)\n" +
            "/vawe preview [on|off] - see the box first, then /vawe confirm; /vawe size - size of your selection\n" +
            "/vawe ghost <file> [x y z] [rotation] - lay a build out as a ghost to build by hand (nothing placed); progress, layer <n>|all|auto, next, prev, off\n" +
            "/vawe materials <file>|ghost - the blocks a build needs, or what your ghost still needs and what you have\n" +
            "If you know WorldEdit, you already know the // commands: //help lists them. Same engine, same undo\n" +
            "/vawe status, pause, resume, next <id>, cancel [all|batch|<id>], undo (a batch or script undoes as one), speed gentle|slow|normal|fast|turbo, list [filter]\n" +
            "Coordinates: ~ = relative to you, = absolute, plain = as shown on screen (in a realm too: the numbers you see there).\n" + LimitsText() + "\nType /vawe help <command> for details and an example, e.g. /vawe help pasteat";

        // /vawe help <command>: syntax, what it does and an example, from the same manual the VAWE CUI add-on shows
        List<(string syntax, string text, string example)> manual;

        List<(string syntax, string text, string example)> Manual()
        {
            if (manual != null) return manual;
            manual = new List<(string, string, string)>();
            try
            {
                using var s = typeof(VaweSystem).Assembly.GetManifestResourceStream("vawe-manual.json");
                if (s == null) return manual;
                using var r = new StreamReader(s);
                var root = Newtonsoft.Json.Linq.JObject.Parse(r.ReadToEnd());
                foreach (var c in root["commands"] ?? new Newtonsoft.Json.Linq.JArray())
                    manual.Add(((string)c["syntax"] ?? "", (string)c["text"] ?? "", (string)c["example"] ?? ""));
            }
            catch (Exception e) { sapi.Logger.Warning("[vawe] manual not readable: " + e.Message); }
            return manual;
        }

        /// <summary>The command words a manual line covers: "/vawe walls|outline <blocks>" covers walls and outline.</summary>
        static IEnumerable<string> CommandWords(string syntax)
        {
            var parts = syntax.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != "/vawe") return Enumerable.Empty<string>();
            return parts[1].Split('|').Select(w => w.Trim(',', '[', ']').ToLowerInvariant()).Where(w => w.Length > 0);
        }

        TextCommandResult OnHelp(TextCommandCallingArgs args)
        {
            if (args.Parsers[0].IsMissing) return TextCommandResult.Success(HelpText());
            string want = ((string)args[0]).Trim().TrimStart('/').ToLowerInvariant();
            if (want.StartsWith("vawe ")) want = want.Substring(5).Trim();
            want = want.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            var hits = Manual().Where(m => CommandWords(m.syntax).Contains(want)).ToList();
            if (hits.Count == 0)
            {
                var words = Manual().SelectMany(m => CommandWords(m.syntax)).Distinct().ToList();
                var near = words.Select(w => (w, d: Edits(want, w))).Where(t => t.d <= 2 || t.w.Contains(want)).OrderBy(t => t.d).Take(3).Select(t => t.w).ToList();
                return TextCommandResult.Error($"No VAWE command called {want}." + (near.Count > 0 ? " Did you mean " + string.Join(" or ", near) + "?" : "") + " /vawe help lists them all.");
            }
            var sb = new System.Text.StringBuilder();
            foreach (var (syntax, text, example) in hits)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(syntax).Append('\n').Append(text);
                if (example.Length > 0) sb.Append("\nExample: ").Append(example);
            }
            return TextCommandResult.Success(sb.ToString());
        }

        string WorldEditFolder() => sapi.GetOrCreateDataPath("WorldEdit");

        TextCommandResult OnList(TextCommandCallingArgs args)
        {
            string filter = args.Parsers[0].IsMissing ? null : (string)args[0];
            var files = Directory.GetFiles(WorldEditFolder(), "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Mc.McImport.IsMinecraftFile(f))
                .Select(f => Path.GetRelativePath(WorldEditFolder(), f).Replace('\\', '/'))
                .Select(f => f.EndsWith(".json") ? f[..^5] : f)
                .Where(f => filter == null || f.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f).ToList();
            if (files.Count == 0) return TextCommandResult.Success("No schematics found in " + WorldEditFolder());
            var shown = files.Take(60).ToList();
            return TextCommandResult.Success($"{files.Count} schematic(s): " + string.Join(", ", shown) + (files.Count > shown.Count ? ", ..." : ""));
        }

        readonly Dictionary<string, BlockMask> globalMasks = new Dictionary<string, BlockMask>();
        BlockMask GlobalMask(TextCommandCallingArgs args) => globalMasks.TryGetValue(args.Caller.Player?.PlayerUID ?? "console", out var m) ? m : null;

        TextCommandResult OnGmask(TextCommandCallingArgs args)
        {
            string uid = args.Caller.Player?.PlayerUID ?? "console";
            if (args.Parsers[0].IsMissing) return TextCommandResult.Success(globalMasks.TryGetValue(uid, out var cur) ? $"Your mask: {cur.Text}. /vawe gmask off to remove it." : "No mask set. Example: /vawe gmask air (only fill empty space).");
            string w = (string)args[0];
            if (w.Equals("off", StringComparison.OrdinalIgnoreCase) || w.Equals("none", StringComparison.OrdinalIgnoreCase)) { globalMasks.Remove(uid); return TextCommandResult.Success("Mask removed."); }
            var m = BlockMask.Parse(w, out string err);
            if (m == null) return TextCommandResult.Error(err);
            globalMasks[uid] = m;
            return TextCommandResult.Success($"From now on your VAWE edits only touch blocks matching '{m.Text}'. /vawe gmask off to remove it.");
        }

        TextCommandResult OnCount(TextCommandCallingArgs args) => OnFill(args, null, (string)args[0], 1);

        TextCommandResult OnSpeed(TextCommandCallingArgs args)
        {
            if (args.Parsers[0].IsMissing) return TextCommandResult.Success($"Speed: {cfg.MillisecondsPerTick} ms per tick ({SpeedName(cfg.MillisecondsPerTick)}). Options: gentle (busy servers), slow, normal, fast, turbo, or 1-200.");
            string w = ((string)args[0]).ToLowerInvariant();
            int ms;
            bool? gentle = null; // presets also pick how lighting is done; a plain number leaves that alone
            switch (w)
            {
                case "gentle": ms = 2; gentle = true; break; // busy servers: slow, lit as it goes, few blocks a second
                case "slow": ms = 3; gentle = false; break;
                case "normal": ms = 8; gentle = false; break;
                case "fast": ms = 20; gentle = false; break;
                case "turbo": ms = 60; gentle = false; break;
                default:
                    if (!int.TryParse(w, out ms) || ms < 1 || ms > 200) return TextCommandResult.Error("Use gentle, slow, normal, fast, turbo, or a number from 1 to 200.");
                    break;
            }
            bool capped = false;
            bool isAdmin = args.Caller.HasPrivilege(Privilege.controlserver);
            if (!isAdmin && cfg.MaxSpeedMs > 0 && ms > cfg.MaxSpeedMs) { ms = cfg.MaxSpeedMs; capped = true; }
            cfg.MillisecondsPerTick = ms;
            string lightNote = "";
            if (gentle == true)
            {
                cfg.LightWhileBuilding = true; cfg.MaxBlocksPerSecond = GentleBlocksPerSecond;
                lightNote = $" Gentle: every block is lit as it goes in and at most {GentleBlocksPerSecond:N0} blocks change per second, so big pastes take a long while but players barely notice.";
            }
            else if (gentle == false)
            {
                if (cfg.LightWhileBuilding || cfg.MaxBlocksPerSecond == GentleBlocksPerSecond) lightNote = " Big jobs go in unlit again and are lit in the background after.";
                cfg.LightWhileBuilding = false;
                if (cfg.MaxBlocksPerSecond == GentleBlocksPerSecond) cfg.MaxBlocksPerSecond = 200000;
            }
            sapi.StoreModConfig(cfg, ConfigFile);
            string nf = cfg.NoFreeze && ms > cfg.MaxMsPerTickWithPlayers ? $" While players are online, no-freeze mode keeps it to {cfg.MaxMsPerTickWithPlayers} ms (MaxMsPerTickWithPlayers)." : "";
            return TextCommandResult.Success($"VAWE speed set to {ms} ms per tick ({SpeedName(ms)})." + (capped ? " That is the top speed this server allows (MaxSpeedMs)." : "") + nf + lightNote);
        }

        const int GentleBlocksPerSecond = 20000;
        string SpeedName(int ms) => cfg.LightWhileBuilding && ms <= 2 ? "gentle" : ms <= 4 ? "slow" : ms <= 12 ? "normal" : ms <= 35 ? "fast" : "turbo";

        bool runningScript;

        TextCommandResult OnRun(TextCommandCallingArgs args)
        {
            if (runningScript) return TextCommandResult.Error("A script cannot run another script.");
            string name = (string)args[0];
            if (name.Contains("..") || Path.IsPathRooted(name)) return TextCommandResult.Error("Give just the script file name from the WorldEdit folder.");
            string path = Path.Combine(WorldEditFolder(), name);
            if (!File.Exists(path) && File.Exists(path + ".txt")) path += ".txt";
            if (!File.Exists(path)) return TextCommandResult.Error($"No script {name} in the WorldEdit folder.{DidYouMean(name, true)}");

            BlockPos basePos;
            string rest = args.Parsers[1].IsMissing ? null : (string)args[1];
            // -nolava / -nowater / -noliquids after the script name: for every paste, pasteat and batch line that does not say otherwise
            int runLiq = DefaultLiquids(), runFlow = DefaultFlow(); bool runLiqGiven = false, runFlowGiven = false;
            if (rest != null) { var rw = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries); runLiqGiven = TakeLiquidFlags(ref rw, ref runLiq); runFlowGiven = TakeFlowFlags(ref rw, ref runFlow); rest = string.Join(" ", rw); }
            if (!string.IsNullOrWhiteSpace(rest))
            {
                if (!Coords.TryParse(rest.Split(' ', StringSplitOptions.RemoveEmptyEntries), 0, args.Caller.Pos, SpawnOffset(), out basePos, out string cerr)) return TextCommandResult.Error(cerr);
            }
            else
            {
                basePos = Dims.Flat(args.Caller.Pos?.AsBlockPos);
                if (basePos == null) return TextCommandResult.Error("From the console, add the base position: x y z.");
            }

            var lines = new List<(int no, string cmd)>();
            int lineNo = 0;
            foreach (string raw in File.ReadAllLines(path))
            {
                lineNo++;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("/vawe ", StringComparison.OrdinalIgnoreCase)) line = line[6..].Trim();
                else if (line.StartsWith("/")) return TextCommandResult.Error($"Line {lineNo}: only VAWE commands can go in a script (leave out '/vawe').");
                var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t[0].Equals("run", StringComparison.OrdinalIgnoreCase)) return TextCommandResult.Error($"Line {lineNo}: a script cannot run another script.");
                // ~a ~b ~c (three in a row) = offset from the base position
                for (int i = 0; i + 2 < t.Length; i++)
                {
                    bool Rel(string s) => s.StartsWith("~");
                    bool RelOrAbs(string s) => s.StartsWith("~") || s.StartsWith("=");
                    if (!(RelOrAbs(t[i]) && RelOrAbs(t[i + 1]) && RelOrAbs(t[i + 2]) && (Rel(t[i]) || Rel(t[i + 1]) || Rel(t[i + 2])))) continue;
                    int[] b = { basePos.X, basePos.Y, basePos.Z };
                    for (int k = 0; k < 3; k++)
                    {
                        if (!Rel(t[i + k])) continue; // =number stays absolute
                        string s = t[i + k][1..];
                        int d = 0;
                        if (s.Length > 0 && !int.TryParse(s, out d)) return TextCommandResult.Error($"Line {lineNo}: '{t[i + k]}' is not a ~number.");
                        t[i + k] = "=" + (b[k] + d);
                    }
                    i += 2;
                }
                string extra = "";
                if ((runLiqGiven || runFlowGiven) && (t[0].Equals("paste", StringComparison.OrdinalIgnoreCase) || t[0].Equals("pasteat", StringComparison.OrdinalIgnoreCase) || t[0].Equals("batch", StringComparison.OrdinalIgnoreCase)))
                { var probe = t.ToArray(); int pm = 0; if (runLiqGiven && !TakeLiquidFlags(ref probe, ref pm)) extra += LiquidFlag(runLiq); probe = t.ToArray(); if (runFlowGiven && !TakeFlowFlags(ref probe, ref pm)) extra += FlowFlag(runFlow); }
                lines.Add((lineNo, "/vawe " + string.Join(" ", t) + extra));
            }
            if (lines.Count == 0) return TextCommandResult.Error("The script has no commands.");

            int ok = 0;
            var errors = new List<string>();
            { string le = QueueLimitError(args); if (le != null) return TextCommandResult.Error(le); }
            int firstJob = nextJobId;
            runningScript = true;
            try
            {
                limitFree++;
                foreach (var (no, cmd) in lines)
                {
                    var callArgs = new TextCommandCallingArgs { Caller = args.Caller };
                    TextCommandResult res = null;
                    sapi.ChatCommands.ExecuteUnparsed(cmd, callArgs, r => res = r);
                    if (res == null || res.Status == EnumCommandStatus.Success) { ok++; if (res?.StatusMessage != null) Tell(args, res.StatusMessage); }
                    else errors.Add($"line {no}: {res.StatusMessage}");
                }
            }
            finally { runningScript = false; limitFree--; }
            // the whole script is one undo step, batches inside it included (they keep their own group for /vawe cancel batch)
            MarkScript(firstJob, "script " + Path.GetFileName(path));
            return errors.Count == 0
                ? TextCommandResult.Success($"Script {Path.GetFileName(path)}: {ok} command(s) queued from {Show(basePos)}. /vawe status to watch.")
                : TextCommandResult.Error($"Script {Path.GetFileName(path)}: {ok} queued, {errors.Count} failed: " + string.Join("; ", errors.Take(5)));
        }

        void Tell(TextCommandCallingArgs args, string msg)
        {
            sapi.Logger.Notification("[VAWE] " + msg);
            if (args.Caller.Player is IServerPlayer sp) sp.SendMessage(GlobalConstants.GeneralChatGroup, Plain(msg), EnumChatType.Notification);
        }

        TextCommandResult OnBatch(TextCommandCallingArgs args)
        {
            string name = (string)args[0];
            if (name.Contains("..") || Path.IsPathRooted(name)) return TextCommandResult.Error("Give just the list file name from the WorldEdit folder.");
            string path = Path.Combine(WorldEditFolder(), name);
            if (!File.Exists(path) && File.Exists(path + ".txt")) path += ".txt";
            if (!File.Exists(path)) return TextCommandResult.Error($"No list file {name} in the WorldEdit folder.{DidYouMean(name, true)} A list is a .txt with one line per piece: <file> <dx> <dy> <dz> [rotation]");

            BlockPos basePos;
            string rest = args.Parsers[1].IsMissing ? null : (string)args[1];
            // -nolava / -nowater / -noliquids after the list file: for every piece (a piece line can also say it)
            int batchLiq = DefaultLiquids(), batchFlow = DefaultFlow();
            if (rest != null) { var rw = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries); TakeLiquidFlags(ref rw, ref batchLiq); TakeFlowFlags(ref rw, ref batchFlow); rest = string.Join(" ", rw); }
            if (!string.IsNullOrWhiteSpace(rest))
            {
                if (!Coords.TryParse(rest.Split(' ', StringSplitOptions.RemoveEmptyEntries), 0, args.Caller.Pos, SpawnOffset(), out basePos, out string cerr)) return TextCommandResult.Error(cerr);
            }
            else
            {
                var ws = GetWorldEditMarks(args.Caller.Player?.PlayerUID ?? "console");
                basePos = Dims.Flat(ws.start?.Copy()) ?? Dims.Flat(args.Caller.Pos?.AsBlockPos);
                if (basePos == null) return TextCommandResult.Error("No position: set a WorldEdit start mark, stand somewhere, or add x y z.");
            }

            var pieces = new List<(string file, BlockPos at, int rot, int liq, int flow)>();
            int lineNo = 0;
            foreach (string raw in File.ReadAllLines(path))
            {
                lineNo++;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var t = line.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                int lineLiq = batchLiq, lineFlow = batchFlow; TakeLiquidFlags(ref t, ref lineLiq); TakeFlowFlags(ref t, ref lineFlow);
                if (t.Length < 4 || !int.TryParse(t[1], out int dx) || !int.TryParse(t[2], out int dy) || !int.TryParse(t[3], out int dz))
                    return TextCommandResult.Error($"Line {lineNo} of {Path.GetFileName(path)} should be: <file> <dx> <dy> <dz> [rotation]");
                int rot = 0;
                if (t.Length > 4 && (!int.TryParse(t[4], out rot) || rot % 90 != 0)) return TextCommandResult.Error($"Line {lineNo}: rotation must be 0, 90, 180 or 270.");
                if (ResolveSchematic(t[0], out string ferr) == null) return TextCommandResult.Error($"Line {lineNo}: {ferr}");
                pieces.Add((t[0], basePos.AddCopy(dx, dy, dz), ((rot % 360) + 360) % 360, lineLiq, lineFlow));
            }
            if (pieces.Count == 0) return TextCommandResult.Error("The list file has no pieces.");
            { string le = QueueLimitError(args); if (le != null) return TextCommandResult.Error(le); }
            int first = nextJobId;
            limitFree++;
            try { foreach (var pc in pieces) QueuePaste(args, pc.file, pc.at, pc.rot, null, liquids: pc.liq, flow: pc.flow); } finally { limitFree--; }
            GroupJobsFrom(first, "batch " + Path.GetFileName(path), 1);
            SetBatchBox(first, pieces.Select(pc => (pc.file, pc.at, pc.rot)).ToList());
            return TextCommandResult.Success($"VAWE: queued {pieces.Count} pieces from {Path.GetFileName(path)} (jobs #{first} to #{nextJobId - 1}), starting at {Show(basePos)}. They print one after another. /vawe status to watch. /vawe undo takes back the whole batch; /vawe cancel batch stops it and takes it back.");
        }

        TextCommandResult OnPaste(TextCommandCallingArgs args)
        {
            string file = (string)args[0];
            var t = args.Parsers[1].IsMissing ? new string[0] : ((string)args[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int liq = -1; { int m = DefaultLiquids(); if (TakeLiquidFlags(ref t, ref m)) liq = m; }
            int flo = -1; { int m = DefaultFlow(); if (TakeFlowFlags(ref t, ref m)) flo = m; }
            int rot = 0;
            if (t.Length > 0 && (!int.TryParse(t[0], out rot) || rot % 90 != 0)) return TextCommandResult.Error("Rotation must be 0, 90, 180 or 270. Options: -nolava, -nowater, -noliquids.");
            BlockPos at = null;
            var ws = GetWorldEditMarks(args.Caller.Player?.PlayerUID ?? "console");
            if (ws.start != null) at = Dims.Flat(ws.start);
            else if (args.Caller.Pos != null) at = Dims.Flat(args.Caller.Pos.AsBlockPos);
            if (at == null) return TextCommandResult.Error("No position: set a WorldEdit start mark, stand somewhere, or use /vawe pasteat.");
            return QueuePaste(args, file, at, ((rot % 360) + 360) % 360, ws.start != null ? "your WorldEdit start mark" : "your feet", liquids: liq, flow: flo);
        }

        TextCommandResult OnExport(TextCommandCallingArgs args)
        {
            string name = (string)args[0];
            if (string.IsNullOrWhiteSpace(name) || name.Contains("..") || Path.IsPathRooted(name)) return TextCommandResult.Error("Give a file name for the WorldEdit folder, e.g. /vawe export mytower");
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name += ".json";
            string corners = args.Parsers[1].IsMissing ? null : (string)args[1];
            if (!GetArea(args, corners, out BlockPos a, out BlockPos b, out string err)) return TextCommandResult.Error(err);
            var start = new BlockPos(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
            var end = new BlockPos(Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1, Math.Max(a.Z, b.Z) + 1);
            if (end.X - start.X > 1024 || end.Y - start.Y > 1024 || end.Z - start.Z > 1024) return TextCommandResult.Error("The export format holds at most 1024 blocks in each direction.");

            // The area has to be loaded, or the file comes out empty (from the console, or far from every player).
            // a and b carry the world in Y; start and end have it split off, so their Y alone would always say "main world".
            if (Dims.Of(a.InternalY) != Dims.Of(b.InternalY)) return TextCommandResult.Error("Both corners must be in the same world.");
            int bottom = Dims.Base(start.InternalY);
            int cy = Math.Clamp(start.InternalY, bottom, bottom + sapi.WorldManager.MapSizeY - 1) / CS;
            int mapX = Dims.Width(start.InternalY, sapi.WorldManager.MapSizeX), mapZ = Dims.Width(start.InternalY, sapi.WorldManager.MapSizeZ);
            var columns = new List<(int cx, int cz)>();
            for (int cx = Math.Max(0, start.X) / CS; cx <= (Math.Min(end.X, mapX) - 1) / CS; cx++)
                for (int cz = Math.Max(0, start.Z) / CS; cz <= (Math.Min(end.Z, mapZ) - 1) / CS; cz++)
                    columns.Add((cx, cz));
            int missing = columns.Count(c => sapi.World.BlockAccessor.GetChunk(c.cx, cy, c.cz) == null);
            if (missing == 0) return TextCommandResult.Success(ExportNow(name, start, end));
            ExportWhenLoaded(args, name, start, end, columns, cy);
            return TextCommandResult.Success($"VAWE: loading {missing} chunk column(s) first, then saving {name}.");
        }

        /// <summary>Loads these chunk columns in the area's own world and saves once all of them are there together. Nothing is
        /// saved when they do not all come within two minutes: a file with holes in it would look like a good one.</summary>
        void ExportWhenLoaded(TextCommandCallingArgs args, string name, BlockPos start, BlockPos end, List<(int cx, int cz)> columns, int cy)
        {
            double giveUpAt = sapi.World.ElapsedMilliseconds + 120000;
            long listener = 0;
            listener = sapi.Event.RegisterGameTickListener(_ =>
            {
                double now = sapi.World.ElapsedMilliseconds;
                int waiting = columns.Count(c => !ColumnReady(c.cx, c.cz, cy, now, 10000));
                if (waiting > 0 && now < giveUpAt) return;
                sapi.Event.UnregisterGameTickListener(listener);
                string msg;
                if (waiting > 0) msg = $"VAWE: {name} was not saved: {waiting} chunk column(s) of that area did not load. Try again closer to it, or in smaller parts.";
                else
                    try { msg = ExportNow(name, start, end); }
                    catch (Exception e) { msg = "VAWE: export failed: " + e.Message; sapi.Logger.Error("[vawe] " + e); }
                Tell(args, msg);
            }, 100);
        }

        string ExportNow(string name, BlockPos start, BlockPos end)
        {
            var sch = new VaweSchematic();
            sch.AddArea(sapi.World, start, end);
            sch.EntitiesUnpacked.RemoveAll(e => e is EntityItem); // things lying on the ground are not part of the build
            if (!sch.Pack(sapi.World, start)) return "VAWE: could not pack the area (too big?).";
            var guests = SidingGuests.In(sapi, start.X, start.Y, start.Z, end.X, end.Y, end.Z);
            var off = sch.PackedOffset;
            if (guests.Count > 0)
                sch.VaweSidingGuests = guests.Select(g => new SidingGuest { X = g.X - start.X - off.X, Y = g.Y - start.Y - off.Y, Z = g.Z - start.Z - off.Z, Code = g.Code, Data = g.Data }).ToList();

            string path = Path.Combine(WorldEditFolder(), name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sch.ToJson());
            int beams = VaweExtras.BeamsInSchematic(sch).Count;
            return ($"VAWE: saved {name}: {sch.SizeX}x{sch.SizeY}x{sch.SizeZ}, {sch.Indices.Count:N0} blocks, {sch.BlockEntities.Count} block entities ({beams} support beam(s)), {sch.DecorIndices.Count} decor, {sch.Entities.Count} creature(s)/armor stand(s)" + (guests.Count > 0 ? $", {guests.Count} VS Siding panel(s) sharing a block." : "."));
        }

        TextCommandResult OnPasteAt(TextCommandCallingArgs args)
        {
            var t = ((string)args[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!TakeFlags(ref t, out BlockMask fm, out bool skipAir, out string ferr)) return TextCommandResult.Error(ferr);
            int liq = -1; { int m = DefaultLiquids(); if (TakeLiquidFlags(ref t, ref m)) liq = m; }
            int flo = -1; { int m = DefaultFlow(); if (TakeFlowFlags(ref t, ref m)) flo = m; }
            EnumAxis? mirror = null;
            var mw = t.FirstOrDefault(w => w.StartsWith("mirror:", StringComparison.OrdinalIgnoreCase));
            if (mw != null)
            {
                if (!VaweExtras.TryParseAxis(mw[7..], out var ax)) return TextCommandResult.Error("mirror: takes x, y or z, e.g. mirror:x");
                mirror = ax;
                t = t.Where(w => w != mw).ToArray();
            }
            if (!Coords.TryParse(t, 0, args.Caller.Pos, SpawnOffset(), out BlockPos pos, out string err)) return TextCommandResult.Error(err + " Usage: /vawe pasteat <file> <x> <y> <z> [rotation] [mirror:x|z] [-a] [m:mask] [-nolava|-nowater|-noliquids]");
            int rot = 0;
            if (t.Length > 3 && !int.TryParse(t[3], out rot)) return TextCommandResult.Error("Rotation must be 0, 90, 180 or 270.");
            return QueuePaste(args, (string)args[0], pos, ((rot % 360) + 360) % 360, null, fm, skipAir, mirror, liq, flo);
        }

        /// <summary>Takes "m:&lt;mask&gt;" and "-a" (skip air) out of the word list.</summary>
        bool TakeFlags(ref string[] t, out BlockMask mask, out bool skipAir, out string error)
        {
            mask = null; skipAir = false; error = null;
            var rest = new List<string>();
            foreach (var w in t)
            {
                if (w.StartsWith("m:", StringComparison.OrdinalIgnoreCase) || w.StartsWith("mask:", StringComparison.OrdinalIgnoreCase))
                {
                    var m = BlockMask.Parse(w[(w.IndexOf(':') + 1)..], out error);
                    if (m == null) return false;
                    mask = BlockMask.And(mask, m);
                }
                else if (w == "-a" || w.Equals("skipair", StringComparison.OrdinalIgnoreCase)) skipAir = true;
                else rest.Add(w);
            }
            t = rest.ToArray();
            return true;
        }

        TextCommandResult QueuePaste(TextCommandCallingArgs args, string file, BlockPos at, int rot, string where, BlockMask pmask = null, bool skipAir = false, EnumAxis? mirror = null, int liquids = -1, int flow = -1)
        {
            if (rot % 90 != 0) return TextCommandResult.Error("Rotation must be 0, 90, 180 or 270.");
            string path = ResolveSchematic(file, out string err);
            if (path == null) return TextCommandResult.Error(err);
            { string le = QueueLimitError(args); if (le != null) return TextCommandResult.Error(le); }
            if (at.X < 0 || at.Z < 0 || at.X >= Dims.Width(at.Y, sapi.WorldManager.MapSizeX) || at.Z >= Dims.Width(at.Y, sapi.WorldManager.MapSizeZ))
                return TextCommandResult.Error($"{Show(at)} is outside the world. Use the coordinates shown on your screen (plain numbers), or ~ for relative to you.");

            var job = new Job
            {
                Id = nextJobId++,
                Kind = JobKind.Paste,
                Mask = BlockMask.And(pmask, GlobalMask(args)),
                SkipAir = skipAir,
                Liquids = liquids < 0 ? DefaultLiquids() : liquids,
                Flow = flow < 0 ? DefaultFlow() : flow,
                Replay = $"pasteat {file} =={at.X} =={at.Y} =={at.Z} {rot}" + (mirror != null ? $" mirror:{mirror.ToString().ToLowerInvariant()}" : "") + (skipAir ? " -a" : "") + LiquidFlag(liquids < 0 ? DefaultLiquids() : liquids) + FlowFlag(flow < 0 ? DefaultFlow() : flow),
                Label = Path.GetFileNameWithoutExtension(path) + (rot != 0 ? $" (rotated {rot})" : "") + (mirror != null ? $" (mirrored {mirror.ToString().ToLowerInvariant()})" : ""),
                Mirror = mirror,
                OwnerUid = args.Caller.Player?.PlayerUID,
                Origin = at,
                FileBytes = new FileInfo(path).Length,
            };
            queue.Enqueue(job);

            // Read + sort the schematic off the main thread, so even a 25 MB file does not stall the server. Only the
            // next few pastes are read ahead (PumpPrepare): a long batch or script would otherwise hold every file in memory.
            job.PrepareStart = () =>
            {
                int mapX = sapi.WorldManager.MapSizeX, mapY = sapi.WorldManager.MapSizeY, mapZ = sapi.WorldManager.MapSizeZ;
                Task.Run(() =>
                {
                    try { PrepareSchematic(job, path, rot, mapX, mapY, mapZ); }
                    catch (Exception e) { job.LoadError = e.Message; sapi.Logger.Error("[vawe] " + e); }
                    sapi.Event.EnqueueMainThreadTask(() => OnPrepared(job), "vawe");
                });
            };
            PumpPrepare();

            string w = where != null ? $" at {where}" : "";
            return TextCommandResult.Success($"VAWE: reading {Path.GetFileName(path)}{w} ({Show(at)}). Job #{job.Id}" + (queue.Count > 1 || current != null ? $", {queue.Count - 1 + (current != null ? 1 : 0)} job(s) ahead." : ".") + LightingNote());
        }

        string ResolveSchematic(string file, out string err)
        {
            err = null;
            if (file.Contains("..") || Path.IsPathRooted(file)) { err = "Give just the file name from the WorldEdit folder."; return null; }
            string fext = Path.GetExtension(file).ToLowerInvariant();
            if (fext == ".mca" || fext == ".mcr" || fext == ".dat" || fext == ".zip")
            {
                err = "That looks like a Minecraft world (or part of one). VAWE imports builds, not whole worlds. In Minecraft, mark the part you want and save it: WorldEdit //pos1, //pos2, //copy, //schem save <name> (or a Litematica area). Put the .schem, .schematic or .litematic in the WorldEdit folder" + $" (at most {cfg.MaxImportSize} blocks each way).";
                return null;
            }
            string root = WorldEditFolder();
            string p = Path.Combine(root, file);
            bool minecraft = Mc.McImport.IsMinecraftFile(p);
            if (minecraft && File.Exists(p)) return p;
            if (!minecraft && !p.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(p + ".json"))
                    foreach (var ext in Mc.McImport.Extensions)
                        if (File.Exists(p + ext)) return p + ext;
                p += ".json";
            }
            if (!minecraft && File.Exists(p)) return p;
            // allow a unique file name match in subfolders
            var hits = Directory.GetFiles(root, Path.GetFileName(p), SearchOption.AllDirectories);
            if (hits.Length == 0) hits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories).Where(f => Mc.McImport.IsMinecraftFile(f)
                && Path.GetFileName(f).Equals(minecraft ? Path.GetFileName(p) : Path.GetFileName(file) + Path.GetExtension(f), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (hits.Length == 1) return hits[0];
            err = hits.Length > 1 ? $"More than one {Path.GetFileName(p)} found, include the folder name." : $"No schematic called {file} in the WorldEdit folder.{DidYouMean(file, false)} Try /vawe list";
            return null;
        }

        /// <summary>" Did you mean gazamo_town_pieces?" for a mistyped file name (the closest names in the WorldEdit folder), or "".</summary>
        string DidYouMean(string typed, bool lists)
        {
            try
            {
                string want = Path.GetFileNameWithoutExtension(typed ?? "").ToLowerInvariant();
                if (want.Length == 0) return "";
                var names = Directory.EnumerateFiles(WorldEditFolder(), "*.*", SearchOption.AllDirectories)
                    .Where(f => lists ? f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                                      : f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Mc.McImport.IsMinecraftFile(f))
                    .Select(Path.GetFileNameWithoutExtension).Distinct().ToList();
                var best = names.Select(n => (n, d: Edits(want, n.ToLowerInvariant())))
                    .Where(t => t.d <= Math.Max(2, want.Length / 4) || (want.Length >= 4 && t.n.ToLowerInvariant().Contains(want)))
                    .OrderBy(t => t.d).ThenBy(t => t.n.Length).Take(3).Select(t => t.n).ToList();
                return best.Count == 0 ? "" : " Did you mean " + string.Join(" or ", best) + "?";
            }
            catch { return ""; }
        }

        static int Edits(string a, string b)
        {
            var d = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) d[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int prev = d[0]; d[0] = i;
                for (int j = 1; j <= b.Length; j++) { int t = d[j]; d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1)); prev = t; }
            }
            return d[b.Length];
        }

        void PrepareSchematic(Job job, string path, int rot, int mapX, int mapY, int mapZ)
        {
            string error = null;
            BlockSchematic schem;
            job.Minecraft = Mc.McImport.IsMinecraftFile(path);
            if (job.Minecraft) schem = Mc.McImport.Convert(sapi, path, out job.McNote, Math.Max(1, cfg.MaxImportSize));
            else
            {
                // read as a VAWE schematic, so the extras from /vawe export come along (plain WorldEdit files read the same)
                try { schem = JsonConvert.DeserializeObject<VaweSchematic>(File.ReadAllText(path)); }
                catch (Exception e) { schem = null; error = "Failed loading " + path + " : " + e.Message; }
            }
            if (schem == null) { job.LoadError = error ?? "could not read file"; return; }

            // VS Siding panels sharing a block: turned and mirrored the same way as the blocks
            var guests = (schem as VaweSchematic)?.VaweSidingGuests?.Where(g => g?.Code != null).Select(g => new SidingGuest { X = g.X, Y = g.Y, Z = g.Z, Code = g.Code, Data = g.Data }).ToList();
            if (guests?.Count > 0 && !SidingGuests.Available(sapi)) { job.McNote = (job.McNote == null ? "" : job.McNote + " ") + $"{guests.Count} VS Siding panel(s) in the file are skipped (VS Siding is not installed)."; guests = null; }

            if (job.Mirror != null)
            {
                var max = VaweExtras.MaxIndex(schem);
                var air = VaweExtras.AirCells(sapi.World, schem);
                VaweExtras.Mirror(sapi.World, schem, job.Mirror.Value);
                var off = schem.PackedOffset;
                VaweExtras.PutAirBack(schem, VaweExtras.Moved(air, (x, y, z) => (
                    (job.Mirror == EnumAxis.X ? max.x - x : x) - off.X, (job.Mirror == EnumAxis.Y ? max.y - y : y) - off.Y, (job.Mirror == EnumAxis.Z ? max.z - z : z) - off.Z)));
                if (guests != null)
                    foreach (var g in guests)
                    {
                        if (job.Mirror == EnumAxis.X) g.X = max.x - g.X; else if (job.Mirror == EnumAxis.Y) g.Y = max.y - g.Y; else g.Z = max.z - g.Z;
                        g.X -= off.X; g.Y -= off.Y; g.Z -= off.Z;
                    }
            }
            if (rot != 0)
            {
                var air = VaweExtras.AirCells(sapi.World, schem);
                var map = guests != null || air.Count > 0 ? VaweExtras.RotationMap(sapi.World, schem, rot) : null;
                if (guests != null) foreach (var g in guests) (g.X, g.Y, g.Z) = map(g.X, g.Y, g.Z);
                var airTo = VaweExtras.Moved(air, map); // before the turn: the map goes by the file's size, which the turn changes
                schem.TransformWhilePacked(sapi.World, EnumOrigin.BottomCenter, rot, null);
                VaweExtras.PutAirBack(schem, airTo);
            }
            if (guests != null) foreach (var g in guests) g.Code = SidingGuests.Transform(sapi.World, g.Code, job.Mirror, rot);

            job.Schem = schem;
            job.Map = new Dictionary<int, Block>();
            foreach (var kv in schem.BlockCodes)
            {
                Block b = sapi.World.GetBlock(kv.Value);
                if (b == null)
                {
                    b = ReplacementFor(kv.Value);
                    if (b == null) job.MissingCodes.Add(kv.Value.ToShortString());
                    else job.Replaced.Add($"{kv.Value.ToShortString()} -> {b.Code.ToShortString()}");
                }
                job.Map[kv.Key] = b;
            }

            uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            var cells = new Dictionary<(int, int, int), Cell>();
            int ox = job.Origin.X, oy = job.Origin.Y, oz = job.Origin.Z;
            int yLo = Dims.Base(oy), yHi = yLo + mapY; // its own world's floor and ceiling
            mapX = Dims.Width(oy, mapX); mapZ = Dims.Width(oy, mapZ); // other worlds run past the main map's edge
            for (int i = 0; i < schem.Indices.Count; i++)
            {
                uint idx = schem.Indices[i];
                int x = ox + (int)(idx & mask), y = oy + (int)((idx >> 20) & mask), z = oz + (int)((idx >> 10) & mask);
                if (x < 0 || z < 0 || y < yLo || x >= mapX || y >= yHi || z >= mapZ) { job.CutOff++; continue; }
                if (!job.Map.TryGetValue(schem.BlockIds[i], out var b) || b == null) continue;
                if (IsLiquid(b))
                {
                    if (IsLava(b)) job.LavaInFile++; else job.WaterInFile++;
                    if (SkipsLiquid(job.Liquids, b)) { job.LiquidsSkipped++; continue; }
                }

                var key = (x / CS, z / CS, y / CellHeight);
                if (!cells.TryGetValue(key, out var cell))
                {
                    cell = NewCell(key.Item1, key.Item2, key.Item3, yHi);
                    cell.Entries = new List<int>();
                    cells[key] = cell;
                }
                cell.Entries.Add(i);
            }

            // Support beams the file brings, by the cell their anchor block is in
            foreach (var (bidx, start, end) in VaweExtras.BeamsInSchematic(schem))
            {
                int bx = ox + (int)(bidx & mask), by = oy + (int)((bidx >> 20) & mask), bz = oz + (int)((bidx >> 10) & mask);
                if (!cells.TryGetValue((bx / CS, bz / CS, by / CellHeight), out var bc)) continue;
                (bc.Beams ??= new List<(Vec3d, Vec3d)>()).Add((start.AddCopy(bx, by, bz), end.AddCopy(bx, by, bz)));
            }

            // VS Siding panels, by the cell their host block is in
            if (guests != null)
                foreach (var g in guests)
                {
                    int gx = ox + g.X, gy = oy + g.Y, gz = oz + g.Z;
                    if (!cells.TryGetValue((gx / CS, gz / CS, gy / CellHeight), out var gc)) continue;
                    (gc.Guests ??= new List<SidingGuest>()).Add(new SidingGuest { X = gx, Y = gy, Z = gz, Code = g.Code, Data = g.Data });
                }

            // Shrink each cell box to the schematic's footprint, so undo snapshots stay small
            int maxX = ox + schem.SizeX, maxY = oy + schem.SizeY, maxZ = oz + schem.SizeZ;
            foreach (var c in cells.Values)
            {
                c.MinX = Math.Max(c.MinX, ox); c.MinY = Math.Max(c.MinY, oy); c.MinZ = Math.Max(c.MinZ, oz);
                c.MaxX = Math.Min(c.MaxX, maxX); c.MaxY = Math.Min(c.MaxY, maxY); c.MaxZ = Math.Min(c.MaxZ, maxZ);
                job.Total += c.Entries.Count;
            }
            job.Cells = OrderCells(cells.Values);
        }

        List<(Block block, string[] tokens)> blockTokens;

        /// <summary>A stand-in for a block code this game does not have: the config list first, then the closest name.</summary>
        Block ReplacementFor(AssetLocation code)
        {
            string full = code.ToString();
            foreach (var kv in cfg.MissingBlockReplacements)
            {
                string target = null;
                if (kv.Key.EndsWith("*") && full.StartsWith(kv.Key[..^1])) target = kv.Value.Replace("*", full[(kv.Key.Length - 1)..]);
                else if (kv.Key == full) target = kv.Value;
                if (target == null) continue;
                var b = sapi.World.GetBlock(new AssetLocation(target));
                if (b != null) return b;
            }
            // Closest name: same block family (first part of the code), most parts in common, preferring the same mod
            lock (this) blockTokens ??= sapi.World.Blocks.Where(b => b?.Code != null && b.BlockId != 0).Select(b => (b, b.Code.Path.Split('-'))).ToList();
            var want = code.Path.Split('-');
            Block best = null; double bestScore = 0;
            foreach (var (b, toks) in blockTokens)
            {
                if (toks[0] != want[0]) continue;
                double s = 1;
                foreach (var w in want.Skip(1)) if (toks.Contains(w)) s += 2;
                if (toks.Length == want.Length) s += 1;
                if (b.Code.Domain == code.Domain) s += 0.5;
                if (s > bestScore) { bestScore = s; best = b; }
            }
            return bestScore >= 3 ? best : null;
        }

        /// <summary>top = the internal y of the ceiling of the piece's world.</summary>
        Cell NewCell(int cx, int cz, int slice, int top) => new Cell
        {
            CX = cx, CZ = cz, Slice = slice,
            MinX = cx * CS, MaxX = cx * CS + CS,
            MinZ = cz * CS, MaxZ = cz * CS + CS,
            MinY = slice * CellHeight, MaxY = Math.Min(top, slice * CellHeight + CellHeight),
        };

        /// <summary>Column by column in a back-and-forth sweep, bottom to top inside each column.</summary>
        List<Cell> OrderCells(IEnumerable<Cell> cells, bool forceColumns = false)
        {
            if (forceColumns || cfg.BuildOrder == "columns")
                return cells.OrderBy(c => c.CX).ThenBy(c => (c.CX & 1) == 0 ? c.CZ : -c.CZ).ThenBy(c => c.Slice).ToList();
            // "printer": one thin layer at a time, bottom to top, sweeping back and forth. Big builds are done in
            // tiles of a few chunk columns, so the game does not have to load the whole footprint for every layer.
            var list = cells as IList<Cell> ?? cells.ToList();
            int t = Math.Max(1, cfg.PrinterTileColumns);
            if (list.Count > 0)
            {
                int minCX = list.Min(c => c.CX), maxCX = list.Max(c => c.CX), minCZ = list.Min(c => c.CZ), maxCZ = list.Max(c => c.CZ);
                if (maxCX - minCX >= t || maxCZ - minCZ >= t)
                    return list.OrderBy(c => (c.CX - minCX) / t)
                               .ThenBy(c => (((c.CX - minCX) / t) & 1) == 0 ? (c.CZ - minCZ) / t : -((c.CZ - minCZ) / t))
                               .ThenBy(c => c.Slice)
                               .ThenBy(c => (c.Slice & 1) == 0 ? c.CX : -c.CX)
                               .ThenBy(c => ((c.CX + c.Slice) & 1) == 0 ? c.CZ : -c.CZ)
                               .ToList();
            }
            return list.OrderBy(c => c.Slice)
                        .ThenBy(c => (c.Slice & 1) == 0 ? c.CX : -c.CX)
                        .ThenBy(c => ((c.CX + c.Slice) & 1) == 0 ? c.CZ : -c.CZ)
                        .ToList();
        }

        void OnPrepared(Job job)
        {
            if (!queue.Contains(job) && current != job && !previews.Values.Any(l => l.Contains(job))) return; // cancelled meanwhile
            if (job.LoadError != null)
            {
                Tell(job, $"Job #{job.Id} failed to read the schematic: {job.LoadError}");
                RemoveFromQueue(job);
                return;
            }
            if (PasteTooBig(job)) return;
            var s = job.Schem;
            string msg = $"Job #{job.Id} {job.Label}: {s.SizeX}x{s.SizeY}x{s.SizeZ}, {job.Total:N0} blocks in {job.Cells.Count:N0} pieces, from {Show(job.Origin)} to {Show(job.Origin.AddCopy(s.SizeX - 1, s.SizeY - 1, s.SizeZ - 1))}.";
            int clip = ClipsCeiling(job);
            if (clip > 0)
                msg += $" WARNING: it clips the ceiling by {clip:N0} block layer(s). The world is {sapi.WorldManager.MapSizeY} high, so the top {clip:N0} layers ({job.CutOff:N0} blocks) are cut off." +
                       (s.SizeY <= sapi.WorldManager.MapSizeY ? $" To keep them, /vawe cancel {job.Id} and paste {clip:N0} blocks lower." : $" The build is {s.SizeY} tall, taller than the world itself.");
            else if (job.CutOff > 0) msg += $" Warning: {job.CutOff:N0} blocks are outside the world and will be skipped.";
            if (job.Replaced.Count > 0) msg += $" {job.Replaced.Count} block type(s) this game does not have were swapped for the closest match: {string.Join(", ", job.Replaced.Take(4))}" + (job.Replaced.Count > 4 ? ", ..." : "") + ".";
            if (job.MissingCodes.Count > 0) msg += $" {job.MissingCodes.Count} unknown block type(s) skipped, e.g. {string.Join(", ", job.MissingCodes.Take(4))}.";
            if (job.McNote != null) msg += " " + job.McNote;
            msg += LiquidText(job) + FlowText(job);
            if (s.Entities?.Count > 0) msg += cfg.PasteEntities ? $" {s.Entities.Count} creature(s)/armor stand(s) in the file are placed when the paste is done." : $" {s.Entities.Count} creature(s)/entities in the file are not placed (PasteEntities is off in the config).";
            Tell(job, msg);
            ExpectAnomalies(job.OwnerUid, job.Minecraft, s.BlockCodes?.Values, job.Group > 0 ? "batch" + job.Group : null);
            job.Ready = true;
        }

        /// <summary>The /we selection, or two corners typed after the command.</summary>
        bool GetArea(TextCommandCallingArgs args, string corners, out BlockPos a, out BlockPos b, out string err)
        {
            a = b = null; err = null;
            if (!string.IsNullOrWhiteSpace(corners))
            {
                var t = corners.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length != 6) { err = "Give two corners: x y z x y z (or leave them out to use your WorldEdit selection)."; return false; }
                var so = SpawnOffset();
                return Coords.TryParse(t, 0, args.Caller.Pos, so, out a, out err) && Coords.TryParse(t, 3, args.Caller.Pos, so, out b, out err);
            }
            var ws = GetWorldEditMarks(args.Caller.Player?.PlayerUID ?? "console");
            if (ws.min == null) { err = "Mark an area first: open WorldEdit with .we in chat (or the WorldEdit key), pick the Select tool, then left and right click two corners with the magic wand. Or add two corners: x y z x y z."; return false; }
            // WorldEdit's marked max is exclusive, like its own /we del
            a = ws.min; b = ws.max.AddCopy(-1, -1, -1);
            return true;
        }

        BlockPos SpawnOffset()
        {
            try { var sp = sapi.World.DefaultSpawnPosition; if (sp != null) return new BlockPos((int)sp.X, 0, (int)sp.Z); } catch { }
            return new BlockPos(sapi.WorldManager.MapSizeX / 2, 0, sapi.WorldManager.MapSizeZ / 2);
        }

        TextCommandResult OnFill(TextCommandCallingArgs args, string patternText, string maskText, int cornersArg, int boxMode = 0, bool distr = false)
            => FillCore(args, patternText, maskText, args.Parsers[cornersArg].IsMissing ? null : (string)args[cornersArg], boxMode, distr);

        TextCommandResult FillCore(TextCommandCallingArgs args, string patternText, string maskText, string corners, int boxMode = 0, bool distr = false)
        {
            bool count = patternText == null;
            BlockPattern pattern = null;
            if (!count) { pattern = BlockPattern.Parse(sapi.World, patternText, out string perr, maskText != null && boxMode == 0); if (pattern == null) return TextCommandResult.Error(perr); }
            BlockMask mask = null;
            if (maskText != null) { mask = BlockMask.Parse(maskText, out string merr); if (mask == null) return TextCommandResult.Error(merr); }
            if (corners != null)
            {
                var ct = corners.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (!TakeFlags(ref ct, out BlockMask cm, out _, out string cferr)) return TextCommandResult.Error(cferr);
                mask = BlockMask.And(mask, cm);
                corners = ct.Length > 0 ? string.Join(" ", ct) : null;
            }
            if (!count) mask = BlockMask.And(mask, GlobalMask(args));
            if (!GetArea(args, corners, out BlockPos c1, out BlockPos c2, out string aerr)) return TextCommandResult.Error(aerr);
            int mapX = Dims.Width(c1.Y, sapi.WorldManager.MapSizeX), mapY = sapi.WorldManager.MapSizeY, mapZ = Dims.Width(c1.Y, sapi.WorldManager.MapSizeZ);
            int x1 = GameMath.Clamp(Math.Min(c1.X, c2.X), 0, mapX - 1), x2 = GameMath.Clamp(Math.Max(c1.X, c2.X), 0, mapX - 1);
            if (Dims.Of(c1.Y) != Dims.Of(c2.Y)) return TextCommandResult.Error("Both corners must be in the same world.");
            int yLo = Dims.Base(c1.Y);
            int y1 = GameMath.Clamp(Math.Min(c1.Y, c2.Y), yLo, yLo + mapY - 1), y2 = GameMath.Clamp(Math.Max(c1.Y, c2.Y), yLo, yLo + mapY - 1);
            int z1 = GameMath.Clamp(Math.Min(c1.Z, c2.Z), 0, mapZ - 1), z2 = GameMath.Clamp(Math.Max(c1.Z, c2.Z), 0, mapZ - 1);

            var job = new Job
            {
                Id = nextJobId++,
                Kind = count ? JobKind.Count : JobKind.Fill,
                Pattern = pattern,
                Mask = mask,
                Label = distr ? "block list" : count ? $"count {mask.Text}" : boxMode > 0 ? $"{(boxMode == 2 ? "outline" : "walls")} of {pattern.Text}" : mask != null ? $"replace {mask.Text} with {pattern.Text}" : (pattern.Blocks.Count == 1 && pattern.Blocks[0].BlockId == 0 ? "clear" : "fill " + pattern.Text),
                Distr = distr ? new Dictionary<(int, string), long>() : null,
                Shape = boxMode > 0 ? new Shape { Kind = ShapeKind.Box, X1 = x1, Y1 = y1, Z1 = z1, X2 = x2, Y2 = y2, Z2 = z2, Faces = boxMode == 2, Thickness = 1 } : null,
                OwnerUid = args.Caller.Player?.PlayerUID,
                Origin = new BlockPos(x1, y1, z1),
            };
            var cells = new List<Cell>();
            for (int cx = x1 / CS; cx <= x2 / CS; cx++)
                for (int cz = z1 / CS; cz <= z2 / CS; cz++)
                    for (int s = y1 / CellHeight; s <= y2 / CellHeight; s++)
                    {
                        var c = NewCell(cx, cz, s, yLo + mapY); // ceiling of this box's own world
                        c.MinX = Math.Max(c.MinX, x1); c.MaxX = Math.Min(c.MaxX, x2 + 1);
                        c.MinY = Math.Max(c.MinY, y1); c.MaxY = Math.Min(c.MaxY, y2 + 1);
                        c.MinZ = Math.Max(c.MinZ, z1); c.MaxZ = Math.Min(c.MaxZ, z2 + 1);
                        job.Total += c.Volume;
                        cells.Add(c);
                    }
            // a cylinder or sphere selection (//sel cyl): only what is inside it
            var region = corners == null ? SelectedRegion(args.Caller.Player?.PlayerUID ?? "console") : null;
            if (region != null && region.Kind != RegionKind.Box)
            {
                job.Shape = region.ToShape(boxMode);
                job.Label = distr || count ? job.Label : job.Shape.Describe() + " of " + pattern.Text;
                cells.RemoveAll(c => !job.Shape.BoxMayContain(c.MinX, c.MinY, c.MinZ, c.MaxX, c.MaxY, c.MaxZ));
                job.Total = cells.Sum(c => c.Volume);
            }
            string box = $"=={x1} =={y1} =={z1} =={x2} =={y2} =={z2}";
            if (!count) job.Replay = boxMode > 0 ? $"{(boxMode == 2 ? "outline" : "walls")} {pattern.Text} {box}" + (mask != null ? " m:" + mask.Text : "")
                                   : mask != null ? $"replace {mask.Text} {pattern.Text} {box}" : $"fill {pattern.Text} {box}";
            if (!count && region != null && region.Kind != RegionKind.Box) job.Replay = ShapeReplay(job.Shape, pattern, mask);
            job.Cells = OrderCells(cells, count);
            job.Ready = true;
            if (!count) { string le = QueueLimitError(args) ?? SessionLimitError(args, job.Total) ?? BlockLimitError(Unlimited(args.Caller), job.Total, "That area"); if (le != null) return TextCommandResult.Error(le); }
            queue.Enqueue(job);
            int ahead = queue.Count - 1 + (current != null ? 1 : 0);
            return TextCommandResult.Success($"VAWE job #{job.Id}: {job.Label}, {x2 - x1 + 1}x{y2 - y1 + 1}x{z2 - z1 + 1} = {job.Total:N0} blocks, from {Show(new BlockPos(x1, y1, z1))} to {Show(new BlockPos(x2, y2, z2))}." + (ahead > 0 ? $" {ahead} job(s) ahead." : "") + LightingNote());
        }

        TextCommandResult OnShape(TextCommandCallingArgs args, ShapeKind kind, bool hollow)
        {
            string cmd = (kind == ShapeKind.Sphere ? "sphere" : kind == ShapeKind.Cylinder ? "cyl" : "pyramid");
            if (hollow) cmd = "h" + cmd;
            string usage = kind switch
            {
                ShapeKind.Cylinder => $"/vawe {cmd} <blocks> <radius> <height>" + (hollow ? " [thickness]" : "") + " [x y z]",
                ShapeKind.Pyramid => $"/vawe {cmd} <blocks> <size>" + (hollow ? " [thickness]" : "") + " [x y z]",
                _ => $"/vawe {cmd} <blocks> <radius>" + (hollow ? " [thickness]" : "") + " [x y z]",
            };
            return ShapeCore(args, kind, hollow, cmd, usage, (string)args[0], args.Parsers[1].IsMissing ? new string[0] : ((string)args[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        TextCommandResult ShapeCore(TextCommandCallingArgs args, ShapeKind kind, bool hollow, string cmd, string usage, string blocks, string[] t)
        {
            var pattern = BlockPattern.Parse(sapi.World, blocks, out string perr);
            if (pattern == null) return TextCommandResult.Error(perr);
            int half = 0;
            if (t.Any(w => w.Equals("top", StringComparison.OrdinalIgnoreCase))) half = 1;
            if (t.Any(w => w.Equals("bottom", StringComparison.OrdinalIgnoreCase))) half = -1;
            t = t.Where(w => !w.Equals("top", StringComparison.OrdinalIgnoreCase) && !w.Equals("bottom", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (!TakeFlags(ref t, out BlockMask smask, out _, out string sferr)) return TextCommandResult.Error(sferr);

            int need = kind == ShapeKind.Cylinder ? 2 : 1;
            if (t.Length < need) return TextCommandResult.Error("Usage: " + usage);
            var nums = new int[need];
            // an oval, as in WorldEdit: 5,7 (cylinder: north-south, east-west) or 5,3,7 (sphere: north-south, up-down, east-west)
            double[] oval = null;
            string radiusText = t[0];
            if (kind != ShapeKind.Pyramid && (t[0].Contains(',') || t[0].Contains('.')))
            {
                var parts = t[0].Split(',');
                oval = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out oval[i]) || oval[i] < 0 || double.IsInfinity(oval[i]) || double.IsNaN(oval[i])) return TextCommandResult.Error($"'{t[0]}' is not a radius. Usage: {usage}");
                int want = kind == ShapeKind.Sphere ? 3 : 2;
                if (oval.Length != 1 && oval.Length != want) return TextCommandResult.Error($"Give one radius, or {want} with commas between them. Usage: {usage}");
                if (oval.Length == 1) oval = Enumerable.Repeat(oval[0], want).ToArray();
                t[0] = Math.Max(1, (int)Math.Ceiling(oval.Max())).ToString();
            }
            for (int i = 0; i < need; i++)
                if (!int.TryParse(t[i], out nums[i]) || nums[i] < 1) return TextCommandResult.Error($"'{t[i]}' should be a whole number of 1 or more. Usage: {usage}");
            int rest = t.Length - need;
            int thickness = hollow ? 1 : 0;
            int at = need;
            if (hollow && (rest == 1 || rest == 4))
            {
                if (!int.TryParse(t[at], out thickness) || thickness < 1) return TextCommandResult.Error($"Thickness '{t[at]}' should be a whole number of 1 or more.");
                at++; rest--;
            }
            if (rest != 0 && rest != 3) return TextCommandResult.Error("Usage: " + usage);

            BlockPos c;
            if (rest == 3)
            {
                if (!Coords.TryParse(t, at, args.Caller.Pos, SpawnOffset(), out c, out string cerr)) return TextCommandResult.Error(cerr);
            }
            else
            {
                c = Dims.Flat(args.Caller.Pos?.AsBlockPos);
                if (c == null) return TextCommandResult.Error("From the console, add the centre: x y z.");
            }

            int maxSize = sapi.WorldManager.MapSizeY * 4;
            if (nums[0] > maxSize) return TextCommandResult.Error($"That is too big (max {maxSize}).");
            var shape = new Shape { Kind = kind, CX = c.X, CY = c.Y, CZ = c.Z, Radius = nums[0], Height = kind == ShapeKind.Cylinder ? nums[1] : 0, Thickness = hollow ? thickness : 0, Half = kind == ShapeKind.Sphere ? half : 0 };
            if (oval != null)
            {
                shape.RZ = Math.Max(oval[0], 0.01); shape.RX = Math.Max(oval[^1], 0.01); shape.RY = kind == ShapeKind.Sphere ? Math.Max(oval[1], 0.01) : 0;
            }
            if (hollow && thickness >= (kind == ShapeKind.Pyramid ? nums[0] : nums[0] + 1)) shape.Thickness = 0;
            string replay = $"{cmd} {pattern.Text} {(oval != null ? radiusText : nums[0].ToString())}" + (need > 1 ? " " + nums[1] : "") + (hollow ? $" {thickness}" : "") + $" =={c.X} =={c.Y} =={c.Z}" + (half > 0 ? " top" : half < 0 ? " bottom" : "");
            return QueueShape(args, shape, pattern, smask, replay, c);
        }

        /// <summary>Queues a shape (built in or from another mod) as a fill job: pieces, preview, undo and restart all work the same.</summary>
        TextCommandResult QueueShape(TextCommandCallingArgs args, Shape shape, BlockPattern pattern, BlockMask smask, string replay, BlockPos c)
        {
            shape.Bounds(out int bx1, out int by1, out int bz1, out int bx2, out int by2, out int bz2);
            int mapX = Dims.Width(c.Y, sapi.WorldManager.MapSizeX), mapY = sapi.WorldManager.MapSizeY, mapZ = Dims.Width(c.Y, sapi.WorldManager.MapSizeZ);
            int x1 = Math.Max(bx1, 0), x2 = Math.Min(bx2, mapX - 1);
            int sLo = Dims.Base(c.Y);
            int y1 = Math.Max(by1, sLo), y2 = Math.Min(by2, sLo + mapY - 1);
            int z1 = Math.Max(bz1, 0), z2 = Math.Min(bz2, mapZ - 1);
            if (x1 > x2 || y1 > y2 || z1 > z2) return TextCommandResult.Error("That shape is completely outside the world.");
            bool cut = y1 != by1 || y2 != by2 || x1 != bx1 || x2 != bx2 || z1 != bz1 || z2 != bz2;

            var job = new Job
            {
                Id = nextJobId++,
                Kind = JobKind.Fill,
                Pattern = pattern,
                Shape = shape,
                Mask = BlockMask.And(smask, GlobalMask(args)),
                Replay = replay,
                Label = shape.Describe() + " of " + pattern.Text,
                OwnerUid = args.Caller.Player?.PlayerUID,
                Origin = new BlockPos(x1, y1, z1),
            };
            var cells = new List<Cell>();
            for (int cx = x1 / CS; cx <= x2 / CS; cx++)
                for (int cz = z1 / CS; cz <= z2 / CS; cz++)
                    for (int s = y1 / CellHeight; s <= y2 / CellHeight; s++)
                    {
                        var cell = NewCell(cx, cz, s, sLo + mapY); // ceiling of this shape's own world
                        cell.MinX = Math.Max(cell.MinX, x1); cell.MaxX = Math.Min(cell.MaxX, x2 + 1);
                        cell.MinY = Math.Max(cell.MinY, y1); cell.MaxY = Math.Min(cell.MaxY, y2 + 1);
                        cell.MinZ = Math.Max(cell.MinZ, z1); cell.MaxZ = Math.Min(cell.MaxZ, z2 + 1);
                        if (!shape.BoxMayContain(cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ)) continue;
                        job.Total += cell.Volume;
                        cells.Add(cell);
                    }
            job.Cells = OrderCells(cells, false);
            job.Ready = true;
            {
                bool free = Unlimited(args.Caller);
                string le = QueueLimitError(args) ?? (HasSessionLimit(args) ? SessionLimitError(args, ShapeBlocks(shape, cells, SessionLimit(args) + 1)) : null);
                if (le == null && !free && cfg.MaxJobBlocks > 0 && job.Total > cfg.MaxJobBlocks) le = BlockLimitError(false, ShapeBlocks(shape, cells), "That shape");
                if (le != null) return TextCommandResult.Error(le);
            }
            queue.Enqueue(job);
            int ahead = queue.Count - 1 + (current != null ? 1 : 0);
            return TextCommandResult.Success($"VAWE job #{job.Id}: {job.Label} centred at {Show(c)}, {cells.Count:N0} pieces to print." +
                (cut ? " Part of it is outside the world (too high, too low or past the edge) and will be skipped." : "") +
                (ahead > 0 ? $" {ahead} job(s) ahead." : "") + LightingNote());
        }

        readonly Dictionary<long, (int minY, int maxY)> pendingRelight = new Dictionary<long, (int minY, int maxY)>();
        double relightDueMs, liquidsDueMs;
        string relightOwner;
        bool lightingInterrupted;   // new building pushed the lighting pass back onto the waiting list

        /// <summary>Lighting is its own stage: running, queued, or pushed back by new building.</summary>
        bool LightingStage() => current?.Kind == JobKind.Relight || lightingInterrupted || queue.Any(j => j.Kind == JobKind.Relight);

        int LightingColumnsLeft() => pendingRelight.Count + (current?.Kind == JobKind.Relight ? LightColumns(current, current.Next) : 0)
            + queue.Where(j => j.Kind == JobKind.Relight).Sum(j => LightColumns(j));

        /// <summary>The chunk columns of a lighting piece (a tile's members, or the piece's own column).</summary>
        static IEnumerable<long> ColumnKeys(Cell c) => c.Members == null
            ? new[] { c.ColumnKey }
            : c.Members.Select(m => Dims.ColKey(m.cx, m.cz, Dims.Of(c.MinY)));

        /// <summary>Chunk columns a lighting job still has to do, from piece 'from' on.</summary>
        static int LightColumns(Job j, int from = 0)
        {
            if (j.Cells == null) return 0;
            int n = 0;
            for (int i = from; i < j.Cells.Count; i++) n += j.Cells[i].Members?.Count ?? 1;
            return n;
        }

        /// <summary>
        /// Groups the chunk columns to relight into 3x3 tiles. LightPass works out one column all round each piece as well,
        /// so nine columns in one go cost far less than nine times one.
        /// </summary>
        static List<Cell> LightTiles(List<Cell> columns)
        {
            var tiles = new Dictionary<(int, int), Cell>();
            foreach (var c in columns)
            {
                var key = (c.CX / 3, c.CZ / 3);
                if (!tiles.TryGetValue(key, out var t))
                {
                    t = new Cell { CX = key.Item1 * 3 + 1, CZ = key.Item2 * 3 + 1, Members = new List<(int, int)>(),
                        MinX = c.MinX, MaxX = c.MaxX, MinY = c.MinY, MaxY = c.MaxY, MinZ = c.MinZ, MaxZ = c.MaxZ };
                    tiles[key] = t;
                }
                t.Members.Add((c.CX, c.CZ));
                t.MinX = Math.Min(t.MinX, c.MinX); t.MaxX = Math.Max(t.MaxX, c.MaxX);
                t.MinY = Math.Min(t.MinY, c.MinY); t.MaxY = Math.Max(t.MaxY, c.MaxY);
                t.MinZ = Math.Min(t.MinZ, c.MinZ); t.MaxZ = Math.Max(t.MaxZ, c.MaxZ);
            }
            return tiles.Values.ToList();
        }

        /// <summary>The chunk columns of a lighting piece.</summary>
        static (int cx1, int cz1, int cx2, int cz2, int dim) LightColumnsOf(Cell c)
        {
            int around = c.Members == null ? 0 : 1;
            return (Math.Max(0, c.CX - around), Math.Max(0, c.CZ - around), c.CX + around, c.CZ + around, Dims.Of(c.MinY));
        }

        /// <summary>Send the relit chunks of a lighting piece to the players (once each), and whatever else its light reached.</summary>
        void BroadcastLit(Cell c, List<Vec3i> changed)
        {
            int mapY = sapi.WorldManager.MapSizeY;
            int lo = Dims.Base(c.MinY) / CS;
            int cy1 = Math.Max(lo, c.MinY / CS - 1), cy2 = Math.Min(lo + mapY / CS - 1, (c.MaxY - 1) / CS + 1);
            int x1 = c.Members == null ? c.CX : c.CX - 1, x2 = c.Members == null ? c.CX : c.CX + 1;
            int z1 = c.Members == null ? c.CZ : c.CZ - 1, z2 = c.Members == null ? c.CZ : c.CZ + 1;
            for (int cx = Math.Max(0, x1); cx <= x2; cx++)
                for (int cz = Math.Max(0, z1); cz <= z2; cz++)
                    for (int cy = cy1; cy <= cy2; cy++)
                        try { sapi.WorldManager.BroadcastChunk(cx, cy, cz, true); } catch { }
            if (changed == null) return;
            foreach (var p in changed)
                if (p.X < x1 || p.X > x2 || p.Z < z1 || p.Z > z2 || p.Y < cy1 || p.Y > cy2)
                    try { sapi.WorldManager.BroadcastChunk(p.X, p.Y, p.Z, true); } catch { }
        }

        /// <summary>Added to the answer of any building command given while the lighting stage runs.</summary>
        string LightingNote() => !LightingStage() ? "" :
            $" Note: lighting is still in progress ({LightingColumnsLeft():N0} chunk columns left). More VAWE commands now are not recommended: new building pauses the lighting until it is done, and the server is already working hard.";

        /// <summary>Clips the world ceiling: how many block layers of the paste are above world height.</summary>
        int ClipsCeiling(Job job) => job.Schem == null || job.Origin == null ? 0 : Math.Max(0, Dims.Local(job.Origin.Y) + job.Schem.SizeY - sapi.WorldManager.MapSizeY);

        Job QueuePendingRelight(string label)
        {
            lightingInterrupted = false;
            var job = new Job { Id = nextJobId++, Kind = JobKind.Relight, Label = label, OwnerUid = relightOwner, Ready = true };
            int mapY = sapi.WorldManager.MapSizeY;
            var cells = new List<Cell>();
            foreach (var kv in pendingRelight)
            {
                var (cx, cz, dim) = Dims.FromColKey(kv.Key);
                int lo = dim * Dims.Boundary;
                var c = new Cell { CX = cx, CZ = cz, Slice = 0, MinX = cx * CS, MaxX = cx * CS + CS,
                    MinY = Math.Max(lo, kv.Value.minY), MaxY = Math.Min(lo + mapY, kv.Value.maxY), MinZ = cz * CS, MaxZ = cz * CS + CS };
                job.Total += c.Volume;
                cells.Add(c);
            }
            pendingRelight.Clear();
            job.Cells = OrderCells(LightTiles(cells), true);
            job.Total = job.Cells.Sum(c => c.Volume);
            job.Origin = new BlockPos(job.Cells[0].MinX, job.Cells[0].MinY, job.Cells[0].MinZ);
            queue.Enqueue(job);
            return job;
        }

        TextCommandResult OnRelight(TextCommandCallingArgs args)
        {
            string corners = args.Parsers[0].IsMissing ? null : (string)args[0];
            if (corners != null && corners.Trim().Equals("pending", StringComparison.OrdinalIgnoreCase))
            {
                if (pendingRelight.Count == 0) return TextCommandResult.Success("Nothing is waiting for lighting.");
                var pj = QueuePendingRelight("lighting for everything built so far");
                return TextCommandResult.Success($"VAWE job #{pj.Id}: relight {LightColumns(pj):N0} chunk columns (queued after the current builds).");
            }
            if (!GetArea(args, corners, out BlockPos c1, out BlockPos c2, out string aerr)) return TextCommandResult.Error(aerr);
            var job = MakeRelightJob(args.Caller.Player?.PlayerUID, c1, c2, "relight");
            if (job == null) return TextCommandResult.Error("That area is outside the world.");
            queue.Enqueue(job);
            return TextCommandResult.Success($"VAWE job #{job.Id}: relight, {LightColumns(job):N0} chunk columns.");
        }

        Job MakeRelightJob(string owner, BlockPos c1, BlockPos c2, string label)
        {
            int mapX = Dims.Width(c1.Y, sapi.WorldManager.MapSizeX), mapY = sapi.WorldManager.MapSizeY, mapZ = Dims.Width(c1.Y, sapi.WorldManager.MapSizeZ);
            int x1 = GameMath.Clamp(Math.Min(c1.X, c2.X), 0, mapX - 1), x2 = GameMath.Clamp(Math.Max(c1.X, c2.X), 0, mapX - 1);
            int rLo = Dims.Base(c1.Y);
            int y1 = GameMath.Clamp(Math.Min(c1.Y, c2.Y), rLo, rLo + mapY - 1), y2 = GameMath.Clamp(Math.Max(c1.Y, c2.Y), rLo, rLo + mapY - 1);
            int z1 = GameMath.Clamp(Math.Min(c1.Z, c2.Z), 0, mapZ - 1), z2 = GameMath.Clamp(Math.Max(c1.Z, c2.Z), 0, mapZ - 1);
            if (x1 > x2 || z1 > z2) return null;
            var job = new Job { Id = nextJobId++, Kind = JobKind.Relight, Label = label, OwnerUid = owner, Origin = new BlockPos(x1, y1, z1), Ready = true };
            var cells = new List<Cell>();
            for (int cx = x1 / CS; cx <= x2 / CS; cx++)
                for (int cz = z1 / CS; cz <= z2 / CS; cz++)
                {
                    var c = new Cell { CX = cx, CZ = cz, Slice = 0,
                        MinX = Math.Max(cx * CS, x1), MaxX = Math.Min(cx * CS + CS, x2 + 1),
                        MinY = y1, MaxY = Math.Min(rLo + mapY, y2 + 1),
                        MinZ = Math.Max(cz * CS, z1), MaxZ = Math.Min(cz * CS + CS, z2 + 1) };
                    job.Total += c.Volume;
                    cells.Add(c);
                }
            job.Cells = OrderCells(LightTiles(cells), true);
            job.Total = job.Cells.Sum(c => c.Volume);
            return job;
        }

        TextCommandResult OnUndo(TextCommandCallingArgs args)
        {
            // "undo #<job>": a saved undo carrying on after a restart (or one step named on purpose)
            var words = args.Parsers[0].IsMissing ? new string[0] : ((string)args[0]).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string which = words.FirstOrDefault();
            if (which != null && which.StartsWith("#") && int.TryParse(which.Substring(1), out int wid))
            {
                var wr = undoRecords.FirstOrDefault(r => r.JobId == wid);
                if (wr == null) return TextCommandResult.Error($"No undo step for job #{wid}.");
                bool busy(Job j) => j != null && j.Kind == JobKind.Undo && (j.Replays == wr || j.ReplaysAll?.Contains(wr) == true);
                if (busy(current) || queue.Any(busy)) return TextCommandResult.Error($"Job #{wid} is already being undone.");
                return TextCommandResult.Success(QueueUndo(wr, args.Caller.Player?.PlayerUID, words.Contains("batch")));
            }
            if (UndoWaits(args.Caller.Player?.PlayerUID) is string wait) return TextCommandResult.Success(wait);
            string also = args.Caller.Player != null && DropPreview(args.Caller.Player.PlayerUID) is Job p ? $"Dropped preview #{p.Id} too. " : "";
            // the lighting stage steps aside for new work (it carries on afterwards), so it does not block an undo
            bool lightingOnly(Job j) => j.Kind == JobKind.Relight && j.Replay == null;
            if ((current != null && !lightingOnly(current)) || queue.Any(j => !lightingOnly(j))) return TextCommandResult.Error("A job is still running or queued. Wait for it, or /vawe cancel all first (or /vawe cancel batch to stop a batch and take it back).");
            var rec = undoRecords.LastOrDefault();
            if (rec == null) return TextCommandResult.Error(cfg.UndoEnabled ? "Nothing to undo." : "Nothing to undo (undo is turned off in the config).");
            return TextCommandResult.Success(also + QueueUndo(rec, args.Caller.Player?.PlayerUID));
        }

        /// <summary>Pressed again while an undo already waits in line: say what it waits for, instead of taking back one more step later.</summary>
        string UndoWaits(string uid)
        {
            var waiting = queue.FirstOrDefault(j => j.Kind == JobKind.Undo && !j.Redo && j.OwnerUid == uid && sapi.World.ElapsedMilliseconds - j.AskedMs > 1500);
            return waiting == null ? null : $"Your undo is already waiting for {WaitsFor(Math.Max(1, JobsAhead(waiting.Id)))}. //cancel drops it.";
        }

        /// <summary>Queue an undo of this record, or of its whole batch/script if it belongs to one.</summary>
        string QueueUndo(UndoRecord rec, string owner, bool batchOnly = false)
        {
            // batchOnly (/vawe cancel batch): just that batch, not the rest of a script around it
            var recs = batchOnly && rec.Group != 0 ? undoRecords.Where(r => r.Group == rec.Group).OrderBy(r => r.JobId).ToList()
                : undoRecords.Where(r => UndoUnit(r) == UndoUnit(rec)).OrderBy(r => r.JobId).ToList();
            if (recs.Count == 0) recs.Add(rec);
            bool group = recs.Count > 1 || rec.Group != 0 || rec.Script != 0;
            string unitLabel = batchOnly ? rec.GroupLabel ?? "the batch" : UnitLabel(rec);
            var job = new Job
            {
                Id = nextJobId++,
                Kind = JobKind.Undo,
                Label = group ? $"undo of {unitLabel} ({recs.Count} jobs)" : "undo of #" + rec.JobId + " " + rec.Label,
                OwnerUid = owner,
                Replays = rec,
                ReplaysAll = recs,
                Replay = "undo #" + rec.JobId + (batchOnly ? " batch" : ""), // so a restart carries on with it
                Ready = true, AskedMs = sapi.World.ElapsedMilliseconds,
            };
            int pieces = UndoCells(job, recs);
            queue.Enqueue(job);
            bool partial = recs.Any(r => !r.Complete);
            return group
                ? $"VAWE: undoing {unitLabel}: {recs.Count} job(s), {pieces:N0} pieces" + (partial ? " (it was cancelled part way)." : ".")
                : $"VAWE: undoing job #{rec.JobId} ({rec.Label}), {rec.Cells.Count:N0} pieces" + (rec.Complete ? "." : " (it was cancelled part way).");
        }

        /// <summary>The pieces that put these records back: newest job first and each job's pieces in reverse, so overlapping snapshots end at the oldest state.</summary>
        static int UndoCells(Job job, List<UndoRecord> recs)
        {
            int pieces = 0;
            for (int r = recs.Count - 1; r >= 0; r--)
            {
                var ur = recs[r];
                for (int i = ur.Cells.Count - 1; i >= 0; i--)
                {
                    var u = ur.Cells[i];
                    var c = new Cell { CX = u.CX, CZ = u.CZ, Slice = u.Slice, MinX = u.MinX, MinY = u.MinY, MinZ = u.MinZ, MaxX = u.MaxX, MaxY = u.MaxY, MaxZ = u.MaxZ, UndoFile = Path.Combine(ur.Dir, u.File), Sparse = u.Sparse, SparseCount = u.Count };
                    job.Total += c.Sparse ? c.SparseCount : c.Volume;
                    job.Cells.Add(c);
                    pieces++;
                }
            }
            return pieces;
        }

        TextCommandResult OnCancel(TextCommandCallingArgs args)
        {
            string word = args.Parsers[0].IsMissing ? "" : ((string)args[0]).Trim();
            if (word.Equals("batch", StringComparison.OrdinalIgnoreCase)) return CancelBatch(args);
            if (int.TryParse(word.TrimStart('#'), out int id)) return CancelById(id);
            bool all =word.Equals("all", StringComparison.OrdinalIgnoreCase);
            int dropped = 0;
            if (all)
            {
                dropped = queue.Count + previews.Count; queue.Clear();
                foreach (var uid in previews.Keys.ToList()) DropPreview(uid);
            }
            else if (PreviewOf(args.Caller.Player?.PlayerUID) is Job held)
                return TextCommandResult.Success(DroppedPreview(held) + (current != null && current.OwnerUid == held.OwnerUid ? $" Job #{current.Id} ({current.Label}) goes on; /vawe cancel again stops it." : ""));
            if (current == null && dropped == 0)
            {
                if (queue.Count > 0) { var j = queue.Dequeue(); return TextCommandResult.Success($"Removed queued job #{j.Id} ({j.Label})."); }
                return TextCommandResult.Success("Nothing is running.");
            }
            string msg = "";
            if (current != null)
            {
                var j = current;
                FinishJob(j, cancelled: true);
                msg = $"Cancelled job #{j.Id} ({j.Label}) at {Percent(j)}%." + (j.Undo != null ? " /vawe undo puts back what was changed." : "");
            }
            if (dropped > 0) msg += $" Removed {dropped} queued job(s).";
            if (!all && queue.Any(j => j.Group != 0)) msg += " The rest of the batch carries on; /vawe cancel batch stops it all and takes it back.";
            return TextCommandResult.Success(msg.Trim());
        }

        /// <summary>/vawe cancel &lt;id&gt;: stop the running job or take one job out of the queue.</summary>
        /// <summary>/vawe next: a queued job jumps to the front (e.g. a small platform stuck behind a big batch).</summary>
        TextCommandResult OnNext(int id)
        {
            if (current != null && current.Id == id) return TextCommandResult.Success($"Job #{id} is already running.");
            var q = queue.FirstOrDefault(x => x.Id == id);
            if (q == null) return TextCommandResult.Error(Previews.Any(x => x.Id == id) ? $"Job #{id} is a preview: /vawe confirm builds it." : $"No queued job #{id}. /vawe status lists them.");
            var rest = queue.Where(x => x != q).ToList();
            queue.Clear();
            queue.Enqueue(q);
            foreach (var x in rest) queue.Enqueue(x);
            try { SaveQueueState(); } catch { }
            string after = current != null ? $" It runs as soon as job #{current.Id} ({current.Label}) is done" + (current.Group != 0 ? ", before the rest of that batch" : "") + "." : " It runs next.";
            return TextCommandResult.Success($"Moved job #{q.Id} ({q.Label}) to the front of the queue." + after + (paused ? " VAWE is paused: /vawe resume to go on." : ""));
        }

        TextCommandResult CancelById(int id)
        {
            if (current != null && current.Id == id)
            {
                var j = current;
                FinishJob(j, cancelled: true);
                return TextCommandResult.Success($"Cancelled job #{j.Id} ({j.Label}) at {Percent(j)}%." + (j.Undo != null ? " /vawe undo puts back what was changed." : ""));
            }
            if (Previews.FirstOrDefault(x => x.Id == id) is Job held) return TextCommandResult.Success(DroppedPreview(held));
            var q = queue.FirstOrDefault(x => x.Id == id);
            if (q == null) return TextCommandResult.Error($"No running or queued job #{id}. /vawe status lists them.");
            RemoveFromQueue(q);
            return TextCommandResult.Success($"Removed queued job #{q.Id} ({q.Label})." + (q.Group != 0 ? " The rest of its batch carries on." : ""));
        }

        string DroppedPreview(Job held)
        {
            DropPreview(held.OwnerUid);
            return held.BatchBox != null ? $"Dropped {held.GroupLabel ?? "the batch"} ({held.BatchPieces} pieces). Nothing was built." : $"Dropped preview #{held.Id} ({held.Label}). Nothing was built.";
        }

        /// <summary>/vawe cancel batch: stop the running batch or script, drop the rest of it, and take back everything it built.</summary>
        TextCommandResult CancelBatch(TextCommandCallingArgs args)
        {
            // the innermost one: the running batch (even inside a script), else the script, else the last batch or script built
            if (PreviewOf(args.Caller.Player?.PlayerUID) is Job held && held.BatchBox != null) return TextCommandResult.Success(DroppedPreview(held));
            int g = 0, sc = 0; string label;
            Job head = current ?? queue.FirstOrDefault(j => j.Group != 0 || j.Script != 0);
            if (head != null && (head.Group != 0 || head.Script != 0)) { g = head.Group; sc = g == 0 ? head.Script : 0; label = g != 0 ? head.GroupLabel ?? "the batch" : head.ScriptLabel ?? "the script"; }
            else
            {
                var last = undoRecords.LastOrDefault();
                if (last == null || last.Group == 0 && last.Script == 0) return TextCommandResult.Error("No batch or script is running. /vawe cancel stops a single job, /vawe undo takes back the last one.");
                g = last.Group; sc = g == 0 ? last.Script : 0; label = g != 0 ? last.GroupLabel ?? "the batch" : last.ScriptLabel ?? "the script";
            }
            bool inJob(Job j) => g != 0 ? j.Group == g : j.Script == sc;
            bool inRec(UndoRecord r) => g != 0 ? r.Group == g : r.Script == sc;

            if (current != null && inJob(current)) FinishJob(current, cancelled: true);
            var keep = queue.Where(j => !inJob(j)).ToList();
            int dropped = queue.Count - keep.Count;
            queue.Clear();
            foreach (var j in keep) queue.Enqueue(j);

            var mine = undoRecords.Where(inRec).ToList();
            var rec = mine.LastOrDefault();
            if (rec == null) return TextCommandResult.Success($"Cancelled {label}: removed {dropped} queued job(s). Nothing had been built yet.");
            if (heldCount > 0) foreach (var r in mine) ForgetHeldOfJob(r.JobId);
            if (flowCount > 0) foreach (var r in mine) ForgetFlowOfJob(r.JobId);
            string rest = keep.Count > 0 ? $" {keep.Count} other job(s) in the queue carry on." : "";
            return TextCommandResult.Success($"Cancelled {label} and removed {dropped} queued job(s).{rest} " + QueueUndo(rec, args.Caller.Player?.PlayerUID, batchOnly: g != 0));
        }

        string StatusText()
        {
            string waits = string.Concat(Previews.Select(j => $"\nPreview: #{j.Id} {j.Label}{(OwnerOf(j) is IServerPlayer o ? " of " + o.PlayerName : "")} waits for /vawe confirm or /vawe cancel; nothing waits for it."));
            if (current == null && queue.Count == 0) return $"VAWE is idle. Speed {SpeedName(cfg.MillisecondsPerTick)} ({cfg.MillisecondsPerTick} ms/tick). {undoRecords.Select(UndoUnit).Distinct().Count()} undo step(s) kept (a batch or script is one step)." + (heldCount > 0 ? $" {heldCount:N0} blocks (sand, gravel, liquids) wait to go in last." : "") + FlowStatus() + waits;
            string s = "";
            if (current != null) s = ProgressLine(current) + (paused ? " (paused)" : "");
            if (heldCount > 0) s += $"\n{heldCount:N0} blocks wait to go in last: sand and gravel, then liquids, after the building and before the lighting.";
            if (flowCount > 0) s += "\n" + FlowStatus().Trim();
            if (queue.Count > 0) s += $"\nQueued: " + string.Join(", ", queue.Select(j => $"#{j.Id} {j.Label}" + (j.Ready ? "" : j.PrepareStart != null ? " (read when its turn is near)" : " (reading)")));
            if (loadFactor < 0.99) s += $"\nServer is busy: running at {(int)(loadFactor * 100)}% of the set speed.";
            s += waits;
            return s.Trim();
        }

        void RemoveFromQueue(Job job)
        {
            var rest = queue.Where(j => j != job).ToList();
            queue.Clear();
            foreach (var j in rest) queue.Enqueue(j);
            foreach (var kv in previews.Where(kv => kv.Value.Contains(job)).ToList())
                if (kv.Value[0] == job) DropPreview(kv.Key); else kv.Value.Remove(job);
        }

        // ------------------------------------------------------------------ WorldEdit marks (optional, by reflection)

        /// <summary>The area this player has marked: VAWE's own selection (//pos1, //pos2, the wand), which follows the built-in editor's marks.</summary>
        (BlockPos start, BlockPos min, BlockPos max) GetWorldEditMarks(string uid)
        {
            var sel = Selected(uid);
            if (sel == null) return (null, null, null);
            var r = sel.Region();
            if (r == null) return (sel.P1, null, null);
            return (sel.P1 ?? r.Min, r.Min, r.Max.AddCopy(1, 1, 1)); // max is exclusive, like the built-in editor's
        }

        (BlockPos start, BlockPos min, BlockPos max) BuiltInMarks(string uid)
        {
            try
            {
                var we = sapi.ModLoader.GetModSystem("Vintagestory.ServerMods.WorldEdit.WorldEdit");
                if (we == null) return (null, null, null);
                var ws = we.GetType().GetMethod("GetWorkSpace")?.Invoke(we, new object[] { uid });
                if (ws == null) return (null, null, null);
                var t = ws.GetType();
                var start = t.GetProperty("StartMarker")?.GetValue(ws) as BlockPos;
                var end = t.GetProperty("EndMarker")?.GetValue(ws) as BlockPos;
                BlockPos min = null, max = null;
                if (start != null && end != null)
                {
                    min = t.GetMethod("GetMarkedMinPos")?.Invoke(ws, null) as BlockPos;
                    max = t.GetMethod("GetMarkedMaxPos")?.Invoke(ws, null) as BlockPos;
                }
                return (Dims.Flat(start), Dims.Flat(min), Dims.Flat(max));
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[vawe] Could not read WorldEdit marks: " + e.Message);
                return (null, null, null);
            }
        }

        // ------------------------------------------------------------------ work loop

        double loadFactor = 1;
        // no-freeze mode
        double hitchPauseUntilMs, lastLightQueueCheckMs;
        bool lightQueueBehind;
        long lightBacklog;
        int hitches;
        string noFreezeNote;

        /// <summary>Any player in the game (the console does not count).</summary>
        bool PlayersOnline()
        {
            foreach (var p in sapi.World.AllOnlinePlayers) if (p is IServerPlayer sp && sp.ConnectionState == EnumClientState.Playing) return true;
            return false;
        }

        void OnTick(float dt)
        {
            // While a lighting tile is worked on in the background, VAWE writes nothing to the world (and keeps the
            // game's own lighting thread paused): nothing may change the blocks or light being worked on
            if (lightWorker != null)
            {
                if (lightWorker.Busy) return;
                if (lightWorker.TakeResult(out string lerr, out double lms, out var lit)) FinishLightTile(lerr, lms, lit);
            }
            // A pause asked of the game's lighting thread never outlives the lighting job that asked for it
            if (lightGuard != null && (current == null || current.Kind != JobKind.Relight || paused)) lightGuard.Release();
            if (lightingInterrupted && pendingRelight.Count == 0) lightingInterrupted = false;
            if (cfg.ResumeAfterRestart && sapi.World.ElapsedMilliseconds - lastQueueSaveMs > 10000)
            {
                lastQueueSaveMs = sapi.World.ElapsedMilliseconds;
                try { SaveQueueState(); } catch (Exception e) { sapi.Logger.Warning("[vawe] could not save the job list: " + e.Message); }
            }
            if (Coords.MapSizeX == 0) { Coords.MapSizeX = sapi.WorldManager.MapSizeX; Coords.MapSizeZ = sapi.WorldManager.MapSizeZ; }
            // Back off when the server is struggling (ticks arriving late), speed back up when it recovers
            bool playersOn = PlayersOnline();
            if (cfg.AdaptToServerLoad)
            {
                // no-freeze mode: with players online, a smaller delay already counts as lag, and the back-off is stronger
                bool late = cfg.NoFreeze && playersOn ? dt * 1000 > Math.Max(cfg.TickIntervalMs + 10, cfg.LagTickMs) : dt * 1000 > cfg.TickIntervalMs * 2.5;
                if (late) loadFactor = Math.Max(0.1, loadFactor * (cfg.NoFreeze && playersOn ? 0.5 : 0.7));
                else loadFactor = Math.Min(1, loadFactor + 0.05);
            }
            else loadFactor = 1;
            if (cfg.NoFreeze && dt * 1000 > cfg.HitchMs && sapi.World.ElapsedMilliseconds > 60000)
            {
                hitchPauseUntilMs = sapi.World.ElapsedMilliseconds + cfg.PauseAfterHitchSeconds * 1000;
                hitches++;
                if (cfg.DebugLog) sapi.Logger.Notification($"[vawe] no-freeze: a {dt * 1000:0} ms hitch, resting {cfg.PauseAfterHitchSeconds:0.#} s");
            }

            // Building comes first: if new building is queued while the lighting pass runs, put the lighting back on the waiting list
            if (current != null && current.Kind == JobKind.Relight && current.Replay == null && queue.Any(j => j.Kind != JobKind.Relight))
            {
                for (int i = current.Next; i < current.Cells.Count; i++)
                {
                    var cl = current.Cells[i];
                    foreach (var key in ColumnKeys(cl)) pendingRelight[key] = pendingRelight.TryGetValue(key, out var r) ? (Math.Min(r.minY, cl.MinY), Math.Max(r.maxY, cl.MaxY)) : (cl.MinY, cl.MaxY);
                }
                Tell(current, "Lighting paused while the new building goes in; it carries on afterwards. Tip: let lighting finish before giving more commands.");
                lightingInterrupted = true;
                current.Cells = null;
                current = null;
            }
            // Liquids last: the liquid pass also steps aside for new building (what is left stays held)
            if (current != null && current.Kind == JobKind.Liquids && current.Spread == null && queue.Any(j => j.Kind != JobKind.Relight && j.Kind != JobKind.Liquids))
            {
                if (current.Flow == FlowManual) flowReleased = true; // the rest still goes once the new building is done
                Tell(current, "Placing sand, gravel and liquids paused while the new building goes in; it carries on afterwards.");
                current.Cells = null;
                current = null;
            }
            if (current == null && queue.Count == 0 && heldCount > 0 && sapi.World.ElapsedMilliseconds >= liquidsDueMs)
                QueueLatePass();
            if (current == null && queue.Count == 0 && heldCount == 0 && pendingRelight.Count > 0 && cfg.RelightAfterPaste && sapi.World.ElapsedMilliseconds >= relightDueMs)
                QueuePendingRelight("lighting for everything just built");
            // liquids that flow later: once all building, the late pass and the lighting are done
            if (current == null && queue.Count == 0 && heldCount == 0 && (pendingRelight.Count == 0 || !cfg.RelightAfterPaste) && flowCount > 0 && sapi.World.ElapsedMilliseconds >= relightDueMs)
                MaybeStartFlow();

            SetPreviewsAside();
            PumpPrepare(); // read the next paste's file while this one builds
            if (current == null)
            {
                if (queue.Count == 0) return;
                if (queue.Peek().Plan != null) { if (!paused) RunPlan(queue.Peek(), playersOn); return; }
                if (!queue.Peek().Ready) return;
                if (!queue.Peek().HoldChecked) return; // it may want a preview: looked at next tick
                current = queue.Dequeue();
                StartJob(current);
                ShowJobArea(current);
            }
            if (paused) return;

            var job = current;
            double now = sapi.World.ElapsedMilliseconds;
            // no-freeze mode: rest after a hitch, and let the game's own lighting catch up before writing more blocks
            if (cfg.NoFreeze)
            {
                if (now < hitchPauseUntilMs) { noFreezeNote = "resting after a server hitch"; return; }
                if (cfg.MaxGameLightBacklog > 0 && job.Kind != JobKind.Relight && job.Kind != JobKind.Count && now - lastLightQueueCheckMs >= 500)
                {
                    lastLightQueueCheckMs = now;
                    lightGuard ??= MakeLightGuard();
                    lightBacklog = lightGuard.QueuedLightUpdates();
                    lightQueueBehind = lightBacklog > cfg.MaxGameLightBacklog;
                }
                if (lightQueueBehind && job.Kind != JobKind.Relight && job.Kind != JobKind.Count && job.Kind != JobKind.Copy && job.Total >= cfg.LightWhileBuildingBelow) // small fix-up jobs never wait for it
                    { noFreezeNote = $"waiting for the game's lighting to catch up ({lightBacklog:N0} light updates queued)"; return; }
                noFreezeNote = null;
            }
            UpdateJobPiece(job, now);
            var sw = Stopwatch.StartNew();
            Prefetch(job);

            double budget = Math.Max(1, cfg.MillisecondsPerTick * loadFactor);
            if (cfg.NoFreeze && playersOn) budget = Math.Min(budget, Math.Max(1, cfg.MaxMsPerTickWithPlayers * Math.Max(loadFactor, 0.25)));
            int pieces = 0;
            // Blocks-per-second cap: refill an allowance over time (only blocks really written count)
            if (cfg.MaxBlocksPerSecond > 0)
            {
                blockAllowance = Math.Min(cfg.MaxBlocksPerSecond, blockAllowance + (now - lastAllowanceMs) / 1000.0 * cfg.MaxBlocksPerSecond);
                lastAllowanceMs = now;
            }
            while (sw.ElapsedMilliseconds < budget && pieces < Math.Max(1, cfg.MaxPiecesPerTick))
            {
                // Relighting a column freezes the server for about a second, so space them out
                if (job.Kind == JobKind.Relight && (pieces > 0 || now - lastRelightMs < 1000.0 * (UseLightWorker() ? Math.Max(0, cfg.NoFreeze && playersOn ? Math.Max(cfg.SecondsBetweenBackgroundLighting, cfg.SecondsBetweenBackgroundLightingWithPlayers) : cfg.SecondsBetweenBackgroundLighting) : Math.Max(0.5, cfg.SecondsBetweenRelights)))) break;
                if (cfg.MaxBlocksPerSecond > 0 && job.Kind != JobKind.Count && job.Kind != JobKind.Relight && blockAllowance <= 0) break;
                if (job.Next >= job.Cells.Count) { FinishJob(job, cancelled: false); return; }
                var cell = job.Cells[job.Next];

                // undo pieces are written to disk in the background; each one waiting holds its blocks in memory, so let a slow disk catch up
                if (job.Undo != null && job.PendingWrites.Count >= cfg.MaxPendingUndoWrites)
                {
                    job.PendingWrites.RemoveAll(t => t.IsCompleted);
                    if (job.PendingWrites.Count >= cfg.MaxPendingUndoWrites) break;
                }

                if (cell.Members != null ?cell.Members.Count(m => ColumnReady(m.cx, m.cz, cell.MinY / CS, now, 3000)) < cell.Members.Count : !ColumnReady(cell.CX, cell.CZ, cell.MinY / CS, now))
                {
                    if (job.WaitingSinceMs == 0) job.WaitingSinceMs = now;
                    break;
                }
                job.WaitingSinceMs = 0;
                // pace for the time-left estimate starts at the first piece that can really go in (lighting: once the game lets it)
                if (job.EtaFromMs == 0 && job.Kind != JobKind.Relight) { job.EtaFromMs = now; job.EtaFromDone = job.Done; job.EtaFromNext = job.Next; }
                // Never relight while the game's own lighting thread writes light: in 1.7.1 that clash crashed the server
                if (job.Kind == JobKind.Relight)
                {
                    lightGuard ??= MakeLightGuard();
                    if (job.LightWaitSinceMs == 0) job.LightWaitSinceMs = now;
                    if (!lightGuard.TryHold(now, now - job.LightWaitSinceMs, cfg.MaxSecondsWaitingForGameLighting * 1000, out string lw)) { job.LightWaitNote = lw; break; }
                    job.LightWaitSinceMs = 0;
                    job.LightWaitNote = null;
                    if (job.EtaFromMs == 0) { job.EtaFromMs = now; job.EtaFromDone = job.Done; job.EtaFromNext = job.Next; }
                    if (UseLightWorker())
                    {
                        // Hand the tile to the background thread; the next tick that finds it done sends and counts it
                        if (lightWorker.Start(LightColumnsOf(cell))) { lightTileJob = job; lightTileCell = cell; }
                        else lightGuard.Release();
                        break;
                    }
                }

                blocksWritten = 0;
                // A fill over a piece that already is all the target block (empty sky for a fill with air) has nothing
                // to do: skip it without a snapshot or a write, and without using up this tick's pieces.
                bool skipped = false;
                try { skipped = AlreadyFilled(job, cell); } catch { skipped = false; }
                if (skipped)
                {
                    cell.Skipped = true;
                    job.Done += cell.Volume;
                    job.Next++;
                    if (job.ColumnCellsLeft.TryGetValue(cell.ColumnKey, out int sl))
                    {
                        if (sl <= 1) { job.ColumnCellsLeft.Remove(cell.ColumnKey); columnRequested.Remove(cell.ColumnKey); columnLoaded.TryRemove(cell.ColumnKey, out _); }
                        else job.ColumnCellsLeft[cell.ColumnKey] = sl - 1;
                    }
                    continue;
                }
                bool ok = false;
                try
                {
                    // the chunk can be unloaded between the check above and here: writes into it would vanish without a word
                    ok = job.Kind == JobKind.Relight || sapi.WorldManager.GetChunk(cell.CX, cell.MinY / CS, cell.CZ) != null;
                    if (ok) ProcessCell(job, cell);
                    ok = ok && (job.Kind == JobKind.Relight || sapi.WorldManager.GetChunk(cell.CX, cell.MinY / CS, cell.CZ) != null);
                }
                catch (Exception e) { ok = false; sapi.Logger.Error($"[vawe] Job #{job.Id} piece at chunk {cell.CX},{cell.CZ} failed: {e}"); }
                if (!ok) RetryPiece(job, cell);
                // Undo: check the piece against its snapshot right away and put it back again if a write did not stick
                if (ok && job.Kind == JobKind.Undo) try { CheckUndoCell(job, cell); } catch (Exception e) { sapi.Logger.Warning($"[vawe] undo check of the piece at chunk {cell.CX},{cell.CZ} failed: {e.Message}"); }
                blockAllowance -= blocksWritten;
                job.Next++;
                pieces++;

                if (job.ColumnCellsLeft.TryGetValue(cell.ColumnKey, out int left))
                {
                    if (left <= 1) { job.ColumnCellsLeft.Remove(cell.ColumnKey); columnRequested.Remove(cell.ColumnKey); columnLoaded.TryRemove(cell.ColumnKey, out _); }
                    else job.ColumnCellsLeft[cell.ColumnKey] = left - 1;
                }
            }

            if (now - job.LastMessageMs >= cfg.ProgressMessageSeconds * 1000)
            {
                job.LastMessageMs = now;
                string extra = job.WaitingSinceMs > 0 && now - job.WaitingSinceMs > 5000 ? " (waiting for chunks to load)" : job.LightWaitNote != null ? $" ({job.LightWaitNote})" : "";
                if (!job.Silent) Tell(job, ProgressLine(job) + extra);
            }
            if (cfg.SaveIntervalSeconds > 0 && now - job.LastSaveMs >= cfg.SaveIntervalSeconds * 1000)
            {
                job.LastSaveMs = now;
                SaveWorld();
            }
        }

        void StartJob(Job job)
        {
            double now = sapi.World.ElapsedMilliseconds;
            job.Started = true;
            if (job.ResumeAt > 0 && job.ResumeAt < job.Cells.Count)
            {
                job.Next = job.ResumeAt;
                for (int i = 0; i < job.Next; i++) job.Done += job.Kind == JobKind.Paste ? job.Cells[i].Entries?.Count ?? 0 : job.Cells[i].Volume;
            }
            for (int i = job.Next; i < job.Cells.Count; i++) { var c = job.Cells[i]; job.ColumnCellsLeft[c.ColumnKey] = job.ColumnCellsLeft.TryGetValue(c.ColumnKey, out int n) ? n + 1 : 1; }
            // Beams in the file go on the support map before any block lands, so raw rock they hold up does not cave in mid-paste
            if (cfg.KeepBeamSupportMap && job.Kind == JobKind.Paste)
                for (int i = job.Next; i < job.Cells.Count; i++) VaweExtras.AddBeams(sapi, job.Cells[i].Beams);
            job.StartedMs = job.LastMessageMs = job.LastSaveMs = now;
            if (job.Kind == JobKind.Undo && job.Replays != null && heldCount > 0) foreach (var r in job.ReplaysAll ?? new List<UndoRecord> { job.Replays }) ForgetHeldOfJob(r.JobId);
            if (job.Kind == JobKind.Undo && job.Replays != null && flowCount > 0) foreach (var r in job.ReplaysAll ?? new List<UndoRecord> { job.Replays }) ForgetFlowOfJob(r.JobId);
            if (cfg.UndoEnabled && (job.Kind != JobKind.Undo || cfg.RedoEnabled) && job.Kind != JobKind.Count && job.Kind != JobKind.Copy && job.Kind != JobKind.Relight && job.Kind != JobKind.Liquids && undoRoot != null)
            {
                job.Undo = new UndoRecord { JobId = job.Id, Label = job.Label, Group = job.Group, GroupLabel = job.GroupLabel, Script = job.Script, ScriptLabel = job.ScriptLabel, Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Dir = Path.Combine(undoRoot, "job-" + job.Id), OwnerUid = job.OwnerUid };
                if (job.Kind == JobKind.Undo)
                {
                    // undoing records how to redo, and redoing how to undo again. The step keeps its own name both ways
                    var from = job.ReplaysAll ?? new List<UndoRecord> { job.Replays };
                    job.Undo.IsRedo = !job.Redo;
                    job.Undo.Label = from.Count > 1 ? UnitLabel(from[0]) : from[0].Label;
                    job.Undo.OwnerUid = from[^1].OwnerUid;
                    var fillers = from.SelectMany(r => (job.Redo ? r.CarryFillers : r.Fillers) ?? new List<int[]>()).ToList();
                    if (fillers.Count > 0) { if (job.Redo) job.Undo.Fillers = fillers; else job.Undo.CarryFillers = fillers; }
                }
                Directory.CreateDirectory(job.Undo.Dir);
                WriteManifest(job.Undo);
            }
            if (!job.Slash) HearJob("started", job);
            if (job.Slash) return; // short answers: one line when it is done
            if (job.Kind == JobKind.Relight && job.Replay == null)
                Tell(job, $"Started job #{job.Id} {job.Label}: {LightColumns(job):N0} chunk columns. Lighting is the slow, important last step; more VAWE commands now are not recommended. /vawe status, /vawe pause, /vawe cancel.");
            else Tell(job, $"Started job #{job.Id} {job.Label}: {job.Total:N0} blocks. /vawe status, /vawe pause, /vawe cancel.");
        }

        void Prefetch(Job job)
        {
            double now = sapi.World.ElapsedMilliseconds;
            long last = long.MinValue;
            int seen = 0;
            var seenKeys = new HashSet<long>();
            for (int i = job.Next; i < job.Cells.Count && seen <= cfg.LoadAheadColumns && i < job.Next + 20000; i++)
            {
                var c = job.Cells[i];
                if (c.ColumnKey == last || !seenKeys.Add(c.ColumnKey)) continue;
                last = c.ColumnKey;
                seen++;
                if (!columnLoaded.ContainsKey(c.ColumnKey)) RequestColumn(c.CX, c.CZ, Dims.Of(c.MinY), now);
            }
        }

        void RequestColumn(int cx, int cz, int dim, double now, double retryMs = 30000)
        {
            long key = Dims.ColKey(cx, cz, dim);
            if (columnRequested.TryGetValue(key, out double t) && now - t < (dim == 0 ? retryMs : Math.Min(retryMs, 5000))) return;
            columnRequested[key] = now;
            if (dim == 0) sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions { OnLoaded = () => columnLoaded[key] = true });
            else LoadColumn(cx, cz, dim);
        }

        /// <summary>
        /// Loads (or has made) a chunk column of another world. With Manifold its own generator makes it (flat ground, void,
        /// whatever that world is); without Manifold the game loads it from the save.
        /// </summary>
        void LoadColumn(int cx, int cz, int dim)
        {
            if (manifold.TryGenerate(dim, cx, cz)) return;
            try { sapi.WorldManager.LoadChunkColumnForDimension(cx, cz, dim); }
            catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning($"[vawe] could not load chunk column {cx},{cz} of world #{dim}: {e.Message}"); }
        }

        ManifoldLink manifoldLink;
        ManifoldLink manifold => manifoldLink ??= new ManifoldLink(sapi);

        // Columns the game has told us are fully loaded (and generated). Writing into a column that is
        // still being generated can be thrown away when generation finishes, so we wait for this.
        readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> columnLoaded = new System.Collections.Concurrent.ConcurrentDictionary<long, bool>();

        System.Reflection.PropertyInfo passProp;
        bool passPropTried;

        /// <summary>True when the game has finished generating this chunk column (all world generation passes done).</summary>
        bool GenerationDone(int cx, int cz)
        {
            try
            {
                var mc = sapi.WorldManager.GetMapChunk(cx, cz);
                if (mc == null) return false;
                if (!passPropTried) { passPropTried = true; passProp = mc.GetType().GetProperty("CurrentIncompletePass"); }
                if (passProp == null) return false;
                return passProp.GetValue(mc)?.ToString() == "Done";
            }
            catch { return false; }
        }

        /// <summary>cy = the internal chunk y (it carries the dimension).</summary>
        bool ColumnReady(int cx, int cz, int cy, double now, double retryMs = 30000)
        {
            int dim = cy * CS / Dims.Boundary;
            long key = Dims.ColKey(cx, cz, dim);
            bool here = sapi.WorldManager.GetChunk(cx, cy, cz) != null;
            if (dim != 0)
            {
                // Other worlds: no load callback and no world generation passes of the game's own. The column is there or it is not;
                // ask again every few seconds until it is. In a Manifold world it must also have had its ground made: writing into
                // a column Manifold has not generated yet would be overwritten (or left without ground) when it does.
                bool generated = manifold.IsGenerated(dim, cx, cz) ?? true;
                if (here && generated) { columnLoaded[key] = true; return true; }
                columnLoaded.TryRemove(key, out _);
                RequestColumn(cx, cz, dim, now, retryMs);
                return false;
            }
            if (here && (columnLoaded.ContainsKey(key) || GenerationDone(cx, cz))) return true;
            if (!here) columnLoaded.TryRemove(key, out _); // unloaded since: wait for a fresh load
            RequestColumn(cx, cz, 0, now, retryMs);
            // Safety net in case the game never calls back for a column that was already loaded:
            // after 15 s, accept it if it is there and nothing is being generated.
            if (here && columnRequested.TryGetValue(key, out double t) && now - t > 15000 && sapi.WorldManager.CurrentGeneratingChunkCount == 0)
            {
                columnLoaded[key] = true;
                return true;
            }
            return false;
        }

        double blockAllowance, lastAllowanceMs, lastRelightMs;
        LightGuard lightGuard;
        LightWorker lightWorker;
        LightPass lightPass;
        bool lightWorkerTried;
        Job lightTileJob;
        Cell lightTileCell;
        int lightTilesDone;
        double lightTileMsTotal, lightTileMsMax;

        /// <summary>Light on VAWE's own background thread (default), unless that is turned off or not possible with this game version.</summary>
        bool UseLightWorker()
        {
            if (!cfg.LightingInBackground) return false;
            if (!lightWorkerTried)
            {
                lightWorkerTried = true;
                var w = new LightWorker(sapi, lightPass ??= new LightPass(sapi));
                if (w.Available) lightWorker = w;
                else sapi.Logger.Warning("[vawe] background lighting not available (" + w.Problem + "); lighting runs on the main thread instead.");
            }
            return lightWorker != null;
        }

        /// <summary>Main thread, once a tile handed to the background thread is done: let the game's lighting go, send the chunks, count it.</summary>
        void FinishLightTile(string err, double ms, List<Vec3i> changed)
        {
            lightGuard?.Release();
            var job = lightTileJob; var cell = lightTileCell;
            lightTileJob = null; lightTileCell = null;
            if (cell == null) return;
            lastRelightMs = sapi.World.ElapsedMilliseconds;
            lightTilesDone++; lightTileMsTotal += ms; lightTileMsMax = Math.Max(lightTileMsMax, ms);
            if (err != null) sapi.Logger.Warning($"[vawe] lighting around chunk column {cell.CX},{cell.CZ} failed and was skipped: {err}");
            BroadcastLit(cell, changed);
            // The job may have been cancelled (or pushed back by new building) meanwhile
            if (job != null && job == current && job.Cells != null && job.Next < job.Cells.Count && job.Cells[job.Next] == cell)
            {
                job.Done += cell.Volume;
                job.Next++;
            }
        }

        LightGuard MakeLightGuard()
        {
            var g = new LightGuard(sapi);
            if (g.Problem != null) sapi.Logger.Warning("[vawe] lighting guard limited (" + g.Problem + "). VAWE will only relight while the game's own light queue is empty.");
            return g;
        }
        long blocksWritten;

        /// <summary>Whether the game lights blocks as this job places them. Big jobs go in unlit at full speed (the build visibly
        /// beams in, and no light backlog brakes it); RelightAfterPaste lights them in the background once building is done.</summary>
        bool LightAsPlaced(Job job) => cfg.Relight && (cfg.LightWhileBuilding || !cfg.RelightAfterPaste || job.Total < cfg.LightWhileBuildingBelow);

        void ProcessCell(Job job, Cell cell)
        {
            if (job.Kind == JobKind.Count) { CountBox(job, cell); job.Done += cell.Volume; return; }
            if (job.Kind == JobKind.Copy) { CopyPiece(job, cell); job.Done += cell.Volume; return; }
            if (job.Kind == JobKind.Relight)
            {
                lastRelightMs = sapi.World.ElapsedMilliseconds;
                // Fallback when the background lighting thread is not available: light this tile on the main thread
                List<Vec3i> lit = null;
                try { var (cx1, cz1, cx2, cz2, dim) = LightColumnsOf(cell); lit = (lightPass ??= new LightPass(sapi)).Run(cx1, cz1, cx2, cz2, dim); }
                catch (Exception e) { sapi.Logger.Warning($"[vawe] lighting around chunk column {cell.CX},{cell.CZ} failed and was skipped: {e.Message}"); }
                finally { lightGuard?.Release(); }
                BroadcastLit(cell, lit);
                job.Done += cell.Volume;
                return;
            }
            NoteFresh(job, cell);
            if (job.Kind == JobKind.Liquids) { if (cell.Slice == 3) RemoveSpread(job, cell); else if (cell.Slice == 2) PlaceFlowing(job, cell); else PlaceHeld(job, cell); return; }
            // VS Siding panels sharing a block live outside the blocks: record them for undo, and take away the ones this
            // piece overwrites before writing (otherwise VS Siding would drop them as items or turn them into walls)
            var oldGuests = SidingGuests.Available(sapi) ? SidingGuests.In(sapi, cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ) : new List<SidingGuest>();
            var oldControllers = new List<(BlockPos, Block)>();
            BlockSchematic undoSnap = null;
            if (job.Kind == JobKind.Undo && cell.UndoFile != null && File.Exists(cell.UndoFile))
            {
                string err = null;
                undoSnap = BlockSchematic.LoadFromFile(cell.UndoFile, ref err);
                if (undoSnap == null) { sapi.Logger.Warning($"[vawe] Undo piece {cell.UndoFile} unreadable: {err}"); (job.Failed ??= new List<string>()).Add(Show(new BlockPos(cell.MinX, cell.MinY, cell.MinZ))); return; }
            }
            List<(BlockPos pos, Block block)> beside = null;
            if (job.Undo != null && !cell.NoSnapshot) beside = PartsBeside(cell, Snapshot(job, cell, oldGuests, oldControllers, cell.Sparse && undoSnap != null ? new HashSet<uint>(undoSnap.Indices) : null));
            if (oldGuests.Count > 0)
            {
                if (job.Kind == JobKind.Undo) SidingGuests.Clear(sapi, oldGuests);
                else if (job.Kind == JobKind.Paste) SidingGuests.Clear(sapi, oldGuests.Where(g => PasteWrites(job, cell, g)).ToList());
            }

            // A small // edit goes in at once, sand and water too (no late pass). The game and the players then hear of it only
            // when all of it is in (SendQuiet), so water never looks for a way out of a half-built pool
            bool atOnce = (job.Slash || job.Kind == JobKind.Undo) && job.Total < cfg.LightWhileBuildingBelow;
            // A big undo puts back what already stood there and held. The game is not asked about it at all: with the next piece
            // still missing it would drop plants and torches at the edges, and fences and benches would turn into end pieces.
            bool quiet = job.Kind == JobKind.Undo && !atOnce;
            if (job.Kind == JobKind.Undo)
            {
                if (cell == job.Cells[0]) RemoveFalling(p => job.Cells.Any(c => InPiece(c, p, null)));
                RemoveFalling(p => InPiece(cell, p, undoSnap));
                NoteWet(job, cell);
                cell.PutBackMs = sapi.World.ElapsedMilliseconds;
            }
            var ba = sapi.World.GetBlockAccessorBulkUpdate(!atOnce && !quiet, LightAsPlaced(job));
            var blockEntities = new List<(BlockPos pos, string data, BlockSchematic schem)>();
            changedNow = 0;
            looksToSet.Clear();
            StartSeams(job, cell, atOnce);
            if (cfg.KeepBeamSupportMap)
            {
                VaweExtras.UnregisterBeams(sapi, cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ);
                VaweExtras.AddBeams(sapi, cell.Beams); // the file's beams for this piece stay on the map while it is written
            }
            placingJob = !atOnce && (cfg.LiquidsLast || cfg.GravityBlocksLast || job.Flow != FlowNow) && (job.Kind == JobKind.Paste || job.Kind == JobKind.Fill) ? job : null;
            try {
            switch (job.Kind)
            {
                case JobKind.Paste when job.Exact:
                    PlaceExact(ba, job.Schem, job.Map, job.Origin.X, job.Origin.InternalY, job.Origin.Z, cell, job.Region, job.SkipAir, job.Mask, blockEntities);
                    job.Done += job.SkipAir ? cell.Entries.Count : cell.Volume;
                    break;

                case JobKind.Paste:
                    PlaceEntries(ba, job.Schem, job.Map, job.Origin, cell.Entries, blockEntities, job.Mask, job.SkipAir);
                    job.Done += cell.Entries.Count;
                    break;

                case JobKind.Fill when cell.Spots != null:
                    PlaceSpots(ba, cell);
                    job.Done += cell.Spots.Count;
                    break;

                case JobKind.Fill:
                    FillBox(ba, cell, job.Pattern, job.Mask, job.Rand, job.Shape);
                    job.Done += cell.Volume;
                    break;

                case JobKind.Undo:
                    if (undoSnap != null)
                    {
                        // Both layers of a spot together. (Emptying the piece first and then filling it lost liquid that was still in place.)
                        var map = new Dictionary<int, Block>();
                        foreach (var kv in undoSnap.BlockCodes) map[kv.Key] = sapi.World.GetBlock(kv.Value);
                        PlaceExact(ba, undoSnap, map, cell.MinX, cell.MinY, cell.MinZ, cell, null, cell.Sparse, null, blockEntities, true);
                        changedNow += LooksPutBack(ba, blockEntities);
                    }
                    job.Done += cell.Sparse ? cell.SparseCount : cell.Volume;
                    break;
            }
            } finally { placingJob = null; }
            job.Changed += changedNow;

            if (atOnce) NoteQuiet(job, ba.StagedBlocks.Keys);
            var shown = quiet && LightAsPlaced(job) ? ba.StagedBlocks.Keys.ToList() : null;
            CommitStill(ba);
            // Players see the piece as a whole chunk; when the game does the lighting itself, block by block, so their light follows
            if (shown != null) foreach (var p in shown) sapi.World.BlockAccessor.MarkBlockDirty(p);
            else if (quiet) sapi.WorldManager.BroadcastChunk(cell.CX, cell.MinY / CS, cell.CZ, true);
            CommitSeams();
            ApplyBlockEntities(blockEntities);
            ApplyLooks();
            job.Changed += restoned;
            RunAfterPlaced();
            NoteTakenAlong(job, beside);
            TidyMultiblocks(job, cell, oldControllers);
            if (atOnce && undoSnap?.DecorIndices?.Count > 0) (job.QuietDecors ??= new List<(BlockSchematic, BlockPos)>()).Add((undoSnap, new BlockPos(cell.MinX, cell.MinY, cell.MinZ)));
            else if (undoSnap?.DecorIndices?.Count > 0)
            {
                try { undoSnap.PlaceDecors(sapi.World.BlockAccessor, new BlockPos(cell.MinX, cell.MinY, cell.MinZ)); }
                catch (Exception e) { sapi.Logger.Warning("[vawe] Undo decors not put back: " + e.Message); }
            }
            if (cfg.KeepBeamSupportMap) VaweExtras.RegisterBeams(sapi, cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ);

            // VS Siding panels: the file's ones after a paste, the old ones after an undo
            if (job.Kind == JobKind.Paste && cell.Guests != null)
                foreach (var g in cell.Guests)
                    if (job.Mask == null || PasteWrites(job, cell, g)) SidingGuests.Put(sapi, new BlockPos(g.X, g.Y, g.Z), g.Code, g.Data);
            if (job.Kind == JobKind.Undo && cell.UndoFile != null && File.Exists(cell.UndoFile + ".guests"))
            {
                try
                {
                    var back = JsonConvert.DeserializeObject<List<SidingGuest>>(File.ReadAllText(cell.UndoFile + ".guests"));
                    foreach (var g in back ?? new List<SidingGuest>()) SidingGuests.Put(sapi, new BlockPos(g.X, g.Y, g.Z), g.Code, g.Data);
                }
                catch (Exception e) { sapi.Logger.Warning("[vawe] Undo siding panels not put back: " + e.Message); }
            }
        }

        /// <summary>True when this paste piece writes a block where the guest wall is (file has a block there, not skipped).</summary>
        bool PasteWrites(Job job, Cell cell, SidingGuest g)
        {
            uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            var pos = new BlockPos(g.X, g.Y, g.Z);
            if (job.Exact && !job.SkipAir) return (job.Region == null || job.Region.Contains(g.X, g.Y, g.Z)) && (job.Mask == null || job.Mask.Matches(sapi.World.BlockAccessor, pos));
            foreach (int i in cell.Entries ?? new List<int>())
            {
                uint idx = job.Schem.Indices[i];
                if (job.Origin.X + (int)(idx & mask) != g.X || job.Origin.Y + (int)((idx >> 20) & mask) != g.Y || job.Origin.Z + (int)((idx >> 10) & mask) != g.Z) continue;
                if (!job.Map.TryGetValue(job.Schem.BlockIds[i], out Block b) || b == null || b.ForFluidsLayer) continue;
                if (job.SkipAir && b.BlockId == 0) continue;
                if (job.Mask != null && !job.Mask.Matches(sapi.World.BlockAccessor, pos)) continue;
                return true;
            }
            return false;
        }

        void PlaceEntries(IBulkBlockAccessor ba, BlockSchematic schem, Dictionary<int, Block> map, BlockPos origin, IEnumerable<int> entries, List<(BlockPos, string, BlockSchematic)> bes, BlockMask pmask = null, bool skipAir = false)
        {
            uint mask = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
            foreach (int i in entries)
            {
                if (!map.TryGetValue(schem.BlockIds[i], out Block b) || b == null) continue;
                uint idx = schem.Indices[i];
                var pos = new BlockPos(0, 0, 0);
                pos.SetAndCorrectDimension(origin.X + (int)(idx & mask), origin.InternalY + (int)((idx >> 20) & mask), origin.Z + (int)((idx >> 10) & mask)); // InternalY: the origin may be in either form (undo pieces pass the game's form); the result is the game's form
                if (skipAir && b.BlockId == 0) continue;
                if (pmask != null && !pmask.Matches(sapi.World.BlockAccessor, pos)) continue;
                if (b.ForFluidsLayer)
                {
                    Put(ba, sapi.World.BlockAccessor, pos, -1, b.BlockId);
                }
                else
                {
                    Put(ba, sapi.World.BlockAccessor, pos, b.BlockId, b.BlockId == 0 ? 0 : -1); // air in the file also empties liquid
                    if (schem.BlockEntities != null && schem.BlockEntities.TryGetValue(idx, out string data)) bes.Add((pos, data, schem));
                }
            }
        }

        void CountBox(Job job, Cell c)
        {
            var shape = job.Shape;
            var acc = sapi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            for (int x = c.MinX; x < c.MaxX; x++)
                for (int y = c.MinY; y < c.MaxY; y++)
                    for (int z = c.MinZ; z < c.MaxZ; z++)
                    {
                        if (shape != null && !shape.Contains(x, y, z)) continue;
                        pos.SetAndCorrectDimension(x, y, z);
                        var blk = acc.GetBlock(pos, BlockLayersAccess.Solid);
                        if (job.Mask == null || job.Mask.Matches(acc, pos, blk))
                        {
                            job.Counted++;
                            if (job.Distr != null) { int id = blk?.BlockId ?? 0; if (id == 0) id = acc.GetBlock(pos, BlockLayersAccess.Fluid)?.BlockId ?? 0; var key = (id, id == 0 ? null : Look.At(acc, pos, blk)); job.Distr[key] = job.Distr.TryGetValue(key, out long n) ? n + 1 : 1; }
                        }
                        if (acc.GetBlock(pos, BlockLayersAccess.Fluid)?.BlockId > 0) job.CountedFluid++;
                    }
        }

        // A torch, ladder, shelf or lantern at the edge of a piece may hang on a block of the next piece, which isn't there yet.
        // The game asks every block a paste places, a tick later, whether it still holds, and drops those that don't.
        // So these go in without the game being asked; the players' screens are told of them by hand.
        IBulkBlockAccessor seams;
        readonly List<BlockPos> seamSpots = new List<BlockPos>();
        Cell seamCell;
        BlockPos seamMin, seamMax; // the whole paste, max exclusive

        void StartSeams(Job job, Cell cell, bool atOnce)
        {
            seamSpots.Clear();
            seams = null; seamCell = null;
            if (job.Kind != JobKind.Paste || atOnce || job.Schem == null) return;
            seams = sapi.World.GetBlockAccessorBulkUpdate(false, LightAsPlaced(job));
            seamCell = cell;
            seamMin = new BlockPos(job.Origin.X, job.Origin.InternalY, job.Origin.Z, 0);
            seamMax = new BlockPos(seamMin.X + job.Schem.SizeX, seamMin.Y + job.Schem.SizeY, seamMin.Z + job.Schem.SizeZ, 0);
        }

        /// <summary>Whether this block has no solid side of its own and touches a piece of the same paste that may come later (beside or above it).</summary>
        bool OnSeam(BlockPos pos, int solid)
        {
            var c = seamCell;
            if (c == null) return false;
            int y = pos.InternalY;
            bool edge = pos.X == c.MinX && pos.X > seamMin.X || pos.X == c.MaxX - 1 && pos.X < seamMax.X - 1
                     || pos.Z == c.MinZ && pos.Z > seamMin.Z || pos.Z == c.MaxZ - 1 && pos.Z < seamMax.Z - 1
                     || y == c.MaxY - 1 && y < seamMax.Y - 1;
            if (!edge) return false;
            var b = sapi.World.Blocks[solid];
            return b != null && !BlockFacing.ALLFACES.Any(f => b.SideSolid[f.Index]);
        }

        void CommitSeams()
        {
            seamCell = null;
            if (seamSpots.Count == 0) return;
            CommitStill(seams);
            foreach (var p in seamSpots) sapi.World.BlockAccessor.MarkBlockDirty(p);
            seamSpots.Clear();
        }

        bool loggedBoth;

        /// <summary>Stage a change of the solid and/or liquid layer (-1 = leave that layer alone). The liquid layer is only touched when it really changes.</summary>
        void Put(IBulkBlockAccessor ba, IBlockAccessor acc, BlockPos pos, int solid, int fluid)
        {
            bool fluidChange = fluid >= 0 && (acc.GetBlock(pos, BlockLayersAccess.Fluid)?.BlockId ?? 0) != fluid;
            if (fluidChange || solid >= 0 && (acc.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0) != solid) changedNow++;
            if (placingJob != null)
            {
                // sand, gravel and liquids last: held back until all queued building is done (see Liquids.cs)
                bool any = solid >= 0 || fluid >= 0;
                HoldLateBlocks(pos, ref solid, ref fluid);
                if (any && solid < 0 && fluid < 0) { blocksWritten++; return; }
                fluidChange &= fluid >= 0;
            }
            else
            {
                if (heldCount > 0 && (solid >= 0 || fluid >= 0)) Forget(pos, solid >= 0, fluid >= 0);
                if (flowCount > 0 && fluid >= 0) ForgetFlow(pos);
            }
            if (solid > 0 && OnSeam(pos, solid)) { ba = seams; seamSpots.Add(pos.Copy()); }
            if (fluidChange) ba.SetBlock(fluid, pos, BlockLayersAccess.Fluid);
            if (solid >= 0) ba.SetBlock(solid, pos);
            blocksWritten++;
            if (fluidChange && solid >= 0 && !loggedBoth && cfg.DebugLog)
            {
                loggedBoth = true;
                if (ba.StagedBlocks.TryGetValue(pos, out var bu)) sapi.Logger.Notification($"[vawe] debug staged both layers at {pos}: solid {bu.NewSolidBlockId} fluid {bu.NewFluidBlockId} (wanted {solid}/{fluid})");
            }
        }

        AssetLocation airCode;
        AssetLocation AirCode => airCode ??= sapi.World.GetBlock(0)?.Code ?? new AssetLocation("game", "air");

        /// <summary>True when a fill of one block type has nothing to change in this piece: every spot already is that block
        /// (solid and liquid layer). Empty sky chunks are recognised without looking at their blocks.</summary>
        bool AlreadyFilled(Job job, Cell c)
        {
            if (job.Kind != JobKind.Fill || job.Pattern == null || c.Spots != null || !job.Pattern.Uniform) return false;
            if (heldCount > 0 && heldBlocks.ContainsKey(c.ColumnKey)) return false; // sand or liquid still waiting here must be dealt with
            var target = job.Pattern.Blocks[0];
            int tid = target.BlockId;
            bool fluidTarget = target.ForFluidsLayer;
            for (int cy = c.MinY / CS; cy <= (c.MaxY - 1) / CS; cy++)
            {
                var chunk = sapi.WorldManager.GetChunk(c.CX, cy, c.CZ);
                if (chunk == null) return false;
                if (tid == 0 && chunk.Empty) continue;
                chunk.Unpack();
                var data = chunk.Data;
                int y0 = Math.Max(c.MinY, cy * CS), y1 = Math.Min(c.MaxY, cy * CS + CS);
                for (int y = y0; y < y1; y++)
                    for (int z = c.MinZ; z < c.MaxZ; z++)
                    {
                        int row = ((y & 31) * 32 + (z & 31)) * 32;
                        for (int x = c.MinX; x < c.MaxX; x++)
                        {
                            int idx = row + (x & 31);
                            int solid = data[idx], fluid = data.GetFluid(idx);
                            if (fluidTarget ? (fluid != tid || solid != 0) : (solid != tid || fluid != 0)) return false;
                        }
                    }
            }
            return true;
        }

        void FillBox(IBulkBlockAccessor ba, Cell c, BlockPattern pattern, BlockMask mask, Random rnd, Shape shape = null)
        {
            afterPlaced.Clear();
            var acc = sapi.World.BlockAccessor;
            for (int x = c.MinX; x < c.MaxX; x++)
                for (int y = c.MinY; y < c.MaxY; y++)
                    for (int z = c.MinZ; z < c.MaxZ; z++)
                    {
                        int spot = 1;
                        if (shape != null)
                        {
                            if (shape.Kind == ShapeKind.Custom) { spot = shape.Classify == null ? 0 : shape.Classify(x - shape.CX, y - shape.CY, z - shape.CZ); if (spot <= 0) continue; }
                            else if (!shape.Contains(x, y, z)) continue;
                        }
                        var pos = new BlockPos(x, y, z);
                        if (mask != null && !mask.Matches(acc, pos)) continue;
                        var pick = pattern.Pick(rnd, acc, pos);
                        Block block = pick;
                        if (spot > 1) block = FinishSpot(shape, spot, block, pos);
                        if (pick.Look != null && block == pick.Block) PutLook(ba, acc, pos, block, pick.Look);
                        else if (block.ForFluidsLayer) Put(ba, acc, pos, 0, block.BlockId);
                        else Put(ba, acc, pos, block.BlockId, 0);
                    }
        }

        void ApplyBlockEntities(List<(BlockPos pos, string data, BlockSchematic schem)> list)
        {
            foreach (var (pos, data, schem) in list)
            {
                try
                {
                    var be = sapi.World.BlockAccessor.GetBlockEntity(pos);
                    if (be == null) continue;
                    var tree = schem.DecodeBlockEntityData(data);
                    tree.SetInt("posx", pos.X);
                    tree.SetInt("posy", pos.Y);
                    tree.SetInt("posz", pos.Z);
                    be.FromTreeAttributes(tree, sapi.World);
                    be.OnLoadCollectibleMappings(sapi.World, schem.BlockCodes, schem.ItemCodes, 0, true);
                    be.Pos = pos.Copy();
                    be.MarkDirty(true);
                }
                catch (Exception e)
                {
                    sapi.Logger.Warning($"[vawe] Block entity at {pos} not restored: {e.Message}");
                }
            }
        }

        /// <summary>Undo check, right after a piece goes back: compare it with its snapshot (solid blocks) and put it back again if any differ.</summary>
        void CheckUndoCell(Job job, Cell cell)
        {
            var expected = new Dictionary<uint, int>();
            if (cell.UndoFile != null && File.Exists(cell.UndoFile))
            {
                string err = null;
                var snap = BlockSchematic.LoadFromFile(cell.UndoFile, ref err);
                if (snap == null) return; // unreadable: the restore already said so
                for (int i = 0; i < snap.Indices.Count; i++)
                {
                    var b = snap.BlockCodes.TryGetValue(snap.BlockIds[i], out var code) ? sapi.World.GetBlock(code) : null;
                    if (b == null || b.ForFluidsLayer) continue;
                    expected[snap.Indices[i]] = b.BlockId;
                }
            }
            var acc = sapi.World.BlockAccessor;
            if (acc.GetChunk(cell.CX, cell.MinY / CS, cell.CZ) == null) { sapi.Logger.Warning($"[vawe] undo check: chunk {cell.CX},{cell.MinY / CS},{cell.CZ} was unloaded while its piece went back; it may not have stuck."); return; }
            var pos = new BlockPos(0, 0, 0);
            int wrong = 0;
            if (cell.Sparse)
            {
                // only the spots the fill wrote went back
                uint m = BlockSchematic.PosBitMask != 0 ? BlockSchematic.PosBitMask : 0x3ff;
                foreach (var kv in expected)
                {
                    pos.SetAndCorrectDimension(cell.MinX + (int)(kv.Key & m), cell.MinY + (int)((kv.Key >> 20) & m), cell.MinZ + (int)((kv.Key >> 10) & m));
                    if ((acc.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0) != kv.Value) wrong++;
                }
            }
            else
            for (int x = cell.MinX; x < cell.MaxX; x++)
                for (int y = cell.MinY; y < cell.MaxY; y++)
                    for (int z = cell.MinZ; z < cell.MaxZ; z++)
                    {
                        pos.SetAndCorrectDimension(x, y, z);
                        uint idx = (uint)((y - cell.MinY) << 20 | (z - cell.MinZ) << 10 | (x - cell.MinX));
                        int want = expected.TryGetValue(idx, out int id) ? id : 0;
                        if ((acc.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0) != want) wrong++;
                    }
            if (wrong == 0) return;
            sapi.Logger.Notification($"[vawe] undo check: {wrong:N0} block(s) in the piece at {cell.MinX} {cell.MinY} {cell.MinZ} did not stick; putting it back again.");
            var redo = new Cell { CX = cell.CX, CZ = cell.CZ, Slice = cell.Slice, MinX = cell.MinX, MinY = cell.MinY, MinZ = cell.MinZ, MaxX = cell.MaxX, MaxY = cell.MaxY, MaxZ = cell.MaxZ, UndoFile = cell.UndoFile, Sparse = cell.Sparse, SparseCount = cell.SparseCount, NoSnapshot = true };
            long done = job.Done;
            ProcessCell(job, redo);
            job.Done = done;
            job.VerifyFixed += wrong;
        }

        /// <summary>Record the current blocks of a cell (solid + fluid layer + block entities) into a small schematic file.</summary>
        BlockSchematic Snapshot(Job job, Cell cell, List<SidingGuest> guests = null, List<(BlockPos, Block)> controllers = null, HashSet<uint> only = null)
        {
            var snap = new BlockSchematic { SizeX = cell.MaxX - cell.MinX, SizeY = cell.MaxY - cell.MinY, SizeZ = cell.MaxZ - cell.MinZ, GameVersion = GameVersion.ShortGameVersion };
            snap.BlockCodes ??= new Dictionary<int, AssetLocation>();
            snap.ItemCodes ??= new Dictionary<int, AssetLocation>();
            snap.Indices ??= new List<uint>();
            snap.BlockIds ??= new List<int>();
            snap.BlockEntities ??= new Dictionary<uint, string>();
            snap.DecorIndices ??= new List<uint>();
            snap.DecorIds ??= new List<long>();
            snap.Entities ??= new List<string>();

            var acc = sapi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            // A shape or masked fill writes only some spots of its piece (a hollow globe: a thin shell). Record just those,
            // empty ones as air, so the undo puts back only them instead of clearing and rewriting the whole box.
            bool sparse = job.Kind == JobKind.Fill && (job.Shape != null || job.Mask != null || cell.Spots != null) || only != null;
            for (int x = cell.MinX; x < cell.MaxX; x++)
                for (int y = cell.MinY; y < cell.MaxY; y++)
                    for (int z = cell.MinZ; z < cell.MaxZ; z++)
                    {
                        pos.SetAndCorrectDimension(x, y, z);
                        if (sparse && ((job.Shape != null && !job.Shape.Contains(x, y, z)) || (job.Mask != null && !job.Mask.Matches(acc, pos)))) continue;
                        uint idx = (uint)((y - cell.MinY) << 20 | (z - cell.MinZ) << 10 | (x - cell.MinX));
                        if (only != null && !only.Contains(idx)) continue;
                        if (cell.Spots != null && !cell.Spots.ContainsKey(SpotKey(x, y, z))) continue;
                        Block solid = acc.GetBlock(pos, BlockLayersAccess.Solid);
                        if (sparse && (solid == null || solid.BlockId == 0))
                        {
                            snap.Indices.Add(idx);
                            snap.BlockIds.Add(0);
                            snap.BlockCodes[0] = AirCode;
                        }
                        StoreSpot(snap, idx, pos, solid, controllers);
                    }

            string file = $"c{job.Undo.Cells.Count:D6}.json";
            job.Undo.Cells.Add(new UndoCell { CX = cell.CX, CZ = cell.CZ, Slice = cell.Slice, MinX = cell.MinX, MinY = cell.MinY, MinZ = cell.MinZ, MaxX = cell.MaxX, MaxY = cell.MaxY, MaxZ = cell.MaxZ, File = file, Sparse = sparse, Count = sparse ? snap.Indices.Count : 0 });
            job.Undo.Blocks += sparse ? snap.Indices.Count : cell.Volume;
            string path = Path.Combine(job.Undo.Dir, file);
            if (guests?.Count > 0) { var gj = JsonConvert.SerializeObject(guests); job.PendingWrites.Add(Task.Run(() => File.WriteAllText(path + ".guests", gj))); }
            job.PendingWrites.Add(Task.Run(() => File.WriteAllText(path, snap.ToJson())));
            if (job.PendingWrites.Count > 64) job.PendingWrites.RemoveAll(t => t.IsCompleted);
            return snap;
        }

        void FinishJob(Job job, bool cancelled)
        {
            ClearJobArea(job);
            current = null;
            paused = false;
            if (job.Kind == JobKind.Relight && lightWorker?.Busy != true) lightPass?.Rest();

            // A cancelled paste: take the beams it never got to off the support map again
            if (cancelled && job.Kind == JobKind.Paste && job.Started && job.Cells != null && cfg.KeepBeamSupportMap)
                for (int i = job.Next; i < job.Cells.Count; i++) VaweExtras.RemoveBeams(sapi, job.Cells[i].Beams);

            // Cancelling the liquid pass drops the liquids still waiting (otherwise it would just start again)
            if (cancelled && job.Kind == JobKind.Liquids && job.Flow == FlowNow)
            {
                ClearHeld();
                heldCount = 0;
                heldDirty = true;
            }

            SendQuiet(job);

            if (job.Kind == JobKind.Paste && !cancelled && job.Schem?.DecorIndices?.Count > 0)
            {
                try { job.Schem.PlaceDecors(sapi.World.BlockAccessor, Dims.Real(job.Origin)); }
                catch (Exception e) { sapi.Logger.Warning("[vawe] Decors not placed: " + e.Message); }
            }

            if (job.Kind == JobKind.Copy) FinishCopy(job, cancelled);

            if (job.Kind == JobKind.Paste && !cancelled && cfg.PasteEntities && (!job.Exact || job.WantEntities) && job.Schem?.Entities?.Count > 0)
            {
                var ids = VaweExtras.PlaceEntities(sapi, job.Schem, Dims.Real(job.Origin));
                if (job.Undo != null) job.Undo.Entities = ids;
                if (ids.Count > 0) Tell(job, $"Placed {ids.Count} creature(s)/armor stand(s) from the file.");
            }

            if (job.Kind == JobKind.Undo) SweepHardened(job, job.Wet);
            DrainLeaks(job);
            if (job.Kind == JobKind.Undo && job.Cells != null) RemoveFalling(p => job.Cells.Take(job.Next).Any(c => InPiece(c, p, null)));
            if (job.Kind == JobKind.Undo && !cancelled && job.Replays != null)
            {
                try { QueueSpreadCleanup(job.ReplaysAll ?? new List<UndoRecord> { job.Replays }); } catch (Exception e) { sapi.Logger.Warning("[vawe] spread liquid cleanup not queued: " + e.Message); }
                int gone = 0;
                var turned = job.ReplaysAll ?? new List<UndoRecord> { job.Replays };
                TurnCreatures(turned, job.Undo, out gone, out int back);
                foreach (var r in turned) UndoMultiblocks(r);
                if (turned.Any(r => r.Cells.Count > 0))
                {
                    if (gone > 0) Tell(job, $"Took away {gone} creature(s)/armor stand(s) that the edit had placed.");
                    if (back > 0) Tell(job, $"Brought back {back} creature(s)/armor stand(s).");
                }
                else job.CreaturesText = gone > 0 ? $"{gone:N0} creature{(gone == 1 ? " is" : "s are")} gone again" : back > 0 ? $"{back:N0} creature{(back == 1 ? " is" : "s are")} back" : "";
                if (job.VerifyFixed > 0) Tell(job, $"Undo check: {job.VerifyFixed:N0} block(s) had not stuck the first time and were put back again.");
            }

            if (job.Undo != null)
            {
                try { Task.WaitAll(job.PendingWrites.ToArray(), 60000); } catch (Exception e) { sapi.Logger.Error("[vawe] Undo write failed: " + e); }
                job.Undo.Complete = !cancelled;
                job.Undo.Bytes = FolderBytes(job.Undo.Dir);
                bool creatures = job.Undo.Gone != null || job.Undo.Entities != null && job.Undo.Cells.Count == 0 || job.Undo.ZoneSet != null || job.Undo.ZoneEnd != null;
                if (creatures && job.Undo.Cells.Count == 0) job.Undo.Blocks = 1;
                if (job.Undo.Cells.Count > 0 || creatures)
                {
                    WriteManifest(job.Undo);
                    if (job.Undo.IsRedo) redoRecords.Add(job.Undo); else undoRecords.Add(job.Undo);
                    if (job.Kind != JobKind.Undo) DropRedo(job.OwnerUid); // a new edit: what was undone before it can't be redone any more
                    PruneUndo();
                }
                else TryDeleteDir(job.Undo.Dir);
            }

            if (job.Kind == JobKind.Undo && !cancelled && job.Replays != null)
            {
                foreach (var r in job.ReplaysAll ?? new List<UndoRecord> { job.Replays })
                {
                    undoRecords.Remove(r);
                    redoRecords.Remove(r);
                    TryDeleteDir(r.Dir);
                }
            }

            // Lighting is done once, after all queued building is finished: remember which columns changed (undo too: it
            // writes the old blocks back without the game recalculating sunlight through the emptied space)
            if ((job.Kind == JobKind.Paste || job.Kind == JobKind.Fill || job.Kind == JobKind.Undo) && cfg.RelightAfterPaste && job.Cells != null && job.Done > 0
                && !(job.Slash && LightAsPlaced(job))) // a small // edit was lit by the game as it went in: nothing left to redo
            {
                foreach (var cl in job.Cells.Take(Math.Min(job.Next, job.Cells.Count)).Where(c => !c.Skipped))
                {
                    long key = cl.ColumnKey;
                    if (pendingRelight.TryGetValue(key, out var r)) pendingRelight[key] = (Math.Min(r.minY, cl.MinY), Math.Max(r.maxY, cl.MaxY));
                    else pendingRelight[key] = (cl.MinY, cl.MaxY);
                }
                relightOwner = job.OwnerUid;
            }

            // the same thing asked for twice: a preview of what stands there now has nothing left to show
            if (!cancelled && job.Replay != null && job.Kind != JobKind.Undo && PreviewOf(job.OwnerUid) is Job twin && twin.BatchBox == null && twin.Replay == job.Replay) DropPreview(job.OwnerUid);
            ReportFailed(job);
            HearJob(cancelled ? "cancelled" : "finished", job);
            job.Schem = null; job.Cells = null; job.Map = null; job.Clip = null; // let the memory go
            double secs = (sapi.World.ElapsedMilliseconds - job.StartedMs) / 1000;
            if (!cancelled && job.Kind == JobKind.Count && job.Distr != null) Tell(job, DistrText(job));
            else if (!cancelled && job.Kind == JobKind.Count) Tell(job, $"Count #{job.Id}: {job.Counted:N0} blocks match '{job.Mask.Text}' ({job.CountedFluid:N0} liquid blocks) out of {job.Total:N0}.");
            else if (job.Slash) { if (!cancelled && !job.Silent && job.Kind != JobKind.Copy) Tell(job, SlashDone(job)); }
            else if (!cancelled) Tell(job, $"Finished job #{job.Id} {job.Label}: {job.Done:N0} blocks in {Duration(secs)}." + (job.LiquidsSkipped > 0 ? $" {job.LiquidsSkipped:N0} liquid blocks from the file were left out." : "") + (job.Undo == null ? "" : job.Undo.IsRedo ? (cfg.SlashCommands ? " //redo does it again." : "") : " /vawe undo to take it back.")
                + (job.Kind != JobKind.Count && job.Kind != JobKind.Relight && !LightAsPlaced(job) ? (job.Kind == JobKind.Undo ? " The lighting there is redone in the background in a moment." : " It went in unlit for speed: the lighting follows in the background once all building is done (dark patches until then).") : ""));
            // Liquids and then lighting wait until nothing new has been queued for a little while (see OnTick)
            if (queue.Count == 0 && heldCount > 0) liquidsDueMs = sapi.World.ElapsedMilliseconds + 5000;
            if (queue.Count == 0 && pendingRelight.Count > 0 && cfg.RelightAfterPaste) relightDueMs = sapi.World.ElapsedMilliseconds + 10000;
            else if (cfg.SaveWhenDone && queue.Count == 0 && !shuttingDown && !(job.Slash && job.Total < cfg.LightWhileBuildingBelow)) SaveWorld(); // small // edits wait for the game's own autosave
        }

        /// <summary>A /vawe run script: all its jobs are one undo step. It gets its own number, never a batch's
        /// group number (a batch's group is its first job's id, which can be the script's first job too).</summary>
        void MarkScript(int firstJobId, string label)
        {
            var jobs = (current != null ? new[] { current } : Array.Empty<Job>()).Concat(queue).Where(j => j.Id >= firstJobId && j.Kind != JobKind.Undo).ToList();
            if (jobs.Count == 0) return;
            int id = nextJobId++;
            foreach (var j in jobs)
            {
                j.Script = id;
                j.ScriptLabel = label;
                if (j.Undo != null) { j.Undo.Script = id; j.Undo.ScriptLabel = label; WriteManifest(j.Undo); }
            }
        }

        /// <summary>A batch: its jobs are undone, kept and cancelled as one unit.</summary>
        void GroupJobsFrom(int firstJobId, string label, int atLeast = 2)
        {
            var jobs = (current != null ? new[] { current } : Array.Empty<Job>()).Concat(queue).Where(j => j.Id >= firstJobId && j.Group == 0).ToList();
            if (jobs.Count < atLeast) return;
            foreach (var j in jobs)
            {
                j.Group = firstJobId;
                j.GroupLabel = label;
                if (j.Undo != null) { j.Undo.Group = firstJobId; j.Undo.GroupLabel = label; WriteManifest(j.Undo); }
            }
        }

        static long UndoUnit(UndoRecord r) => r.Script != 0 ? ((long)r.Script << 32) : r.Group != 0 ? r.Group : -(long)r.JobId - 1;
        static string UnitLabel(UndoRecord r) => r.Script != 0 ? r.ScriptLabel ?? "the script" : r.GroupLabel ?? "the batch";

        /// <summary>Keep the last UndoJobsKept big undo units (fewer when they take more than UndoDiskMB) and SmallUndoJobsKept small ones per player; a whole batch or script counts as one. The data is on disk, not in memory.</summary>
        void PruneUndo()
        {
            Prune(undoRecords);
            Prune(redoRecords);
        }

        static long FolderBytes(string dir)
        {
            try { return new DirectoryInfo(dir).EnumerateFiles().Sum(f => f.Length); } catch { return 0; }
        }

        void WriteManifest(UndoRecord rec)
        {
            try { File.WriteAllText(Path.Combine(rec.Dir, "manifest.json"), JsonConvert.SerializeObject(rec)); }
            catch (Exception e) { sapi.Logger.Error("[vawe] Could not write undo manifest: " + e.Message); }
        }

        void TryDeleteDir(string dir)
        {
            // Off the main thread: an undo folder of a big build holds thousands of files, and deleting them stalled the
            // server for about 3 s at the end of every big undo
            if (dir == null || undoRoot == null || !dir.StartsWith(undoRoot) || !Directory.Exists(dir)) return;
            Task.Run(() => { try { Directory.Delete(dir, true); } catch (Exception e) { sapi.Logger.Warning("[vawe] Could not delete " + dir + ": " + e.Message); } });
        }

        void SaveWorld()
        {
            try { sapi.InjectConsole("/autosavenow"); }
            catch (Exception e) { sapi.Logger.Warning("[vawe] Save request failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ messages

        static int Percent(Job j) => j.Total == 0 ? 100 : (int)(100 * j.Done / j.Total);

        string ProgressLine(Job j)
        {
            if (!j.Started) return $"Job #{j.Id} {j.Label}: waiting";
            // the estimate goes by the pace since the first blocks went in, once a few pieces are done
            // (waiting for the game's own lighting at the start made the first guesses far too long)
            double now = sapi.World.ElapsedMilliseconds;
            if (j.EtaFromMs == 0 && j.Done > 0) { j.EtaFromMs = now; j.EtaFromDone = j.Done; j.EtaFromNext = j.Next; }
            string eta = "";
            if (j.Done > 0 && j.Done < j.Total)
                eta = j.Next - j.EtaFromNext >= 2 && j.Done > j.EtaFromDone && now > j.EtaFromMs
                    ? ", about " + Duration((now - j.EtaFromMs) / 1000 * (j.Total - j.Done) / (j.Done - j.EtaFromDone)) + " left"
                    : ", estimating the time left";
            string wait = j == current && noFreezeNote != null ? $" - {noFreezeNote}"
                : j.WaitingSinceMs > 0 && now - j.WaitingSinceMs > 2000 ? (j.Cells != null && j.Next < j.Cells.Count && Dims.Of(j.Cells[j.Next].MinY) != 0 ? " - waiting for the ground there to be loaded or made" : " - waiting for chunks to load") : "";
            return $"Job #{j.Id} {j.Label}: {Percent(j)}% ({j.Done:N0} of {j.Total:N0} blocks, piece {j.Next:N0} of {j.Cells?.Count ?? 0:N0}{eta}){wait}";
        }

        static string Duration(double s) => s < 60 ? $"{s:0}s" : s < 3600 ? $"{(int)(s / 60)}m {(int)(s % 60)}s" : $"{(int)(s / 3600)}h {(int)(s % 3600 / 60)}m";

        string Show(BlockPos p)
        {
            // Same numbers the player sees on screen (relative to world spawn)
            EntityPos sp = null;
            try { sp = sapi.World.DefaultSpawnPosition; } catch { }
            int dx = sp != null ? (int)sp.X : sapi.WorldManager.MapSizeX / 2;
            int dz = sp != null ? (int)sp.Z : sapi.WorldManager.MapSizeZ / 2;
            int dim = Dims.Of(p.InternalY);
            return $"{p.X - dx} {Dims.Local(p.InternalY)} {p.Z - dz}" + (dim != 0 ? $" in {manifold.Name(dim) ?? "world #" + dim}" : "");
        }

        void Tell(Job job, string msg)
        {
            msg = "[VAWE] " + msg;
            sapi.Logger.Notification(msg);
            if (job.OwnerUid == null) return;
            var pl = sapi.World.PlayerByUid(job.OwnerUid) as IServerPlayer;
            if (pl?.ConnectionState == EnumClientState.Playing) pl.SendMessage(GlobalConstants.GeneralChatGroup, Plain(msg), EnumChatType.Notification);
        }
    }
}
