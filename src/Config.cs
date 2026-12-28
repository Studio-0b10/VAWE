namespace Vawe
{
    /// <summary>Stored as ModConfig/vawe.json in the data folder.</summary>
    public class VaweConfig
    {
        /// <summary>Privilege needed for every /vawe command.</summary>
        public string RequiredPrivilege = "worldedit";

        /// <summary>Players (not admins) may do at most this many blocks per job; a batch or script counts as one job. 0 = no limit.</summary>
        public long MaxJobBlocks = 2000000;

        /// <summary>Players (not admins) may have at most this many jobs waiting or running; a batch or script counts as one. 0 = no limit.</summary>
        public int MaxQueuedJobsPerPlayer = 5;

        /// <summary>Players with this privilege (and the console) have no MaxJobBlocks or MaxQueuedJobsPerPlayer limit.</summary>
        public string LimitsBypassPrivilege = "controlserver";

        /// <summary>Largest Minecraft build VAWE imports, in blocks along each side. Whole Minecraft worlds (.mca region files) are never read.</summary>
        public int MaxImportSize = 1024;

        /// <summary>Who may send a Minecraft build from their own PC to this server, from the Import page of the menu. Default controlserver = admins. "" = nobody.</summary>
        public string UploadPrivilege = "controlserver";

        /// <summary>Largest file a player may send, in MB.</summary>
        public int MaxUploadMB = 20;

        /// <summary>How many sent files the server keeps for each player (not admins); a new one takes the place of the oldest. 0 = no limit.</summary>
        public int MaxUploadsPerPlayer = 20;

        /// <summary>How many milliseconds of each server tick VAWE may use. Higher = faster but laggier. "/vawe speed" changes this.</summary>
        public int MillisecondsPerTick = 8;

        /// <summary>Slow down automatically when the server falls behind, so players do not feel lag.</summary>
        public bool AdaptToServerLoad = true;

        /// <summary>No-freeze mode: a safety margin on top of the speed. While players are online VAWE never uses more than
        /// MaxMsPerTickWithPlayers of a tick, backs off sooner when ticks come late, stops for a moment after a hitch, and
        /// waits while the game's own lighting is far behind. With nobody online the /vawe speed setting applies as is.</summary>
        public bool NoFreeze = true;

        /// <summary>No-freeze mode: most milliseconds of each tick VAWE may use while players are online, whatever /vawe speed says.</summary>
        public int MaxMsPerTickWithPlayers = 20;

        /// <summary>No-freeze mode: with players online, a gap between VAWE's ticks longer than this (ms) counts as lag and VAWE slows down.</summary>
        public int LagTickMs = 80;

        /// <summary>No-freeze mode: a gap between ticks longer than this (ms) is a hitch; VAWE then rests for PauseAfterHitchSeconds.</summary>
        public int HitchMs = 400;

        /// <summary>No-freeze mode: how long VAWE rests after a hitch.</summary>
        public double PauseAfterHitchSeconds = 2;

        /// <summary>No-freeze mode: building waits only while the game has more than this many light updates still to do (a real
        /// backlog that could freeze the server). 0 = never wait. (Was MaxGameLightQueue = 50000 in 1.11.0-1.11.2: that braked big
        /// pastes to a crawl, so the old key is no longer read.)</summary>
        public int MaxGameLightBacklog = 500000;

        /// <summary>"printer" = thin layers from the bottom up across the whole build (default). "columns" = one chunk column at a time, bottom to top.</summary>
        public string BuildOrder = "printer";

        /// <summary>How many block layers one work piece covers (1-32). Smaller = smoother printing, a bit more overhead.</summary>
        public int LayerHeight = 4;

        /// <summary>At most this many work pieces (chunk-sized slices) per tick, even when there is time left.</summary>
        public int MaxPiecesPerTick = 8;

        /// <summary>How often the work loop runs, in milliseconds.</summary>
        public int TickIntervalMs = 50;

        /// <summary>Seconds between progress messages in chat.</summary>
        public int ProgressMessageSeconds = 5;

        /// <summary>Save what was replaced to disk, so "/vawe undo" can put it back.</summary>
        public bool UndoEnabled = true;

        /// <summary>How many big edits can be undone (older undo data is deleted). Before 1.23.3 this was 3.</summary>
        public int UndoJobsKept = 15;

        /// <summary>Undo data of big edits may take this much disk space, in MB: older steps go when it is more. The newest three always stay. 0 = no limit.</summary>
        public int UndoDiskMB = 2048;

        /// <summary>Small edits (under LightWhileBuildingBelow blocks) have their own, longer list: this many steps for each player.</summary>
        public int SmallUndoJobsKept = 25;

        /// <summary>Undoing also records how to do it again, for //redo.</summary>
        public bool RedoEnabled = true;

        /// <summary>The // commands (//set, //copy, //undo, ...), named and used as in WorldEdit.</summary>
        public bool SlashCommands = true;

        /// <summary>Most blocks //copy and //cut take into memory (about 30 bytes each while they are on somebody's clipboard).</summary>
        public long MaxClipboardBlocks = 20000000;

        /// <summary>Largest brush radius for players, and for players with LimitsBypassPrivilege.</summary>
        public int MaxBrushRadius = 12;
        public int MaxBrushRadiusAdmin = 32;

        /// <summary>When somebody uses a built-in WorldEdit command (/we ...) that VAWE does better, ask first: yes runs it, no does not.</summary>
        public bool AskBeforeBuiltIn = true;

        /// <summary>After a yes, the same built-in command is not asked about again for this many minutes.</summary>
        public double AskAgainMinutes = 10;

        /// <summary>During long jobs, save the world every this many seconds (0 = only at the end).</summary>
        public int SaveIntervalSeconds = 300;

        /// <summary>Save the world when a job finishes or is cancelled.</summary>
        public bool SaveWhenDone = true;

        /// <summary>Recalculate light for changed chunks (turn off only if you relight yourself).</summary>
        public bool Relight = true;

        /// <summary>How many chunk columns ahead to ask the server to load.</summary>
        public int PrefetchColumns = 3; // old setting, not used any more

        /// <summary>How many chunk columns ahead of the build to ask the game to load (or generate).</summary>
        public int LoadAheadColumns = 48;

        /// <summary>"printer" order on a big build works in square tiles of this many chunk columns a side, each printed bottom to top,
        /// so the game does not have to load the whole footprint again for every layer.</summary>
        public int PrinterTileColumns = 6;

        /// <summary>Remember unfinished jobs and waiting lighting work, and carry on after a server restart.</summary>
        public bool ResumeAfterRestart = true;

        /// <summary>When a schematic names a block this game does not have, use this one instead. Key = missing code (may use * at the end, the matching part is carried over), value = replacement. Blocks still missing after this get the closest name match in the game.</summary>
        public System.Collections.Generic.Dictionary<string, string> MissingBlockReplacements = new System.Collections.Generic.Dictionary<string, string>
        {
            ["game:lantern-up"] = "game:lantern-large-up",
            ["game:lantern-down"] = "game:lantern-large-down",
            ["game:water-still-0"] = "game:water-still-7",
            ["game:rockpolishedslab-*"] = "game:polishedrockslab-*",
            ["materialneeds:plaster-blue-plain"] = "materialneeds:plaster-cobalt-plain",
            ["materialneeds:plaster-plain"] = "materialneeds:plaster-ashen-plain",
            ["materialneeds:plaster-white-plain"] = "materialneeds:plaster-ashen-plain",
        };

        /// <summary>At most this many blocks actually changed per second (0 = no limit). Keeps the game's lighting (and lighting mods) from being flooded. Empty space inside a hollow shape does not count.</summary>
        public int MaxBlocksPerSecond = 200000;

        /// <summary>Light blocks as they are placed, even in big jobs. Off (default): with RelightAfterPaste on, big jobs go in unlit at full speed so
        /// the build visibly beams in, and the lighting is done in the background once the building is finished (dark patches until then).
        /// On: the game lights every block as it goes in (slower, and its light backlog makes no-freeze mode wait).</summary>
        public bool LightWhileBuilding = false;

        /// <summary>Jobs smaller than this many blocks are lit as they go in anyway (a small edit should not sit dark until the background lighting reaches it).</summary>
        public long LightWhileBuildingBelow = 20000;

        /// <summary>Recalculate light over everything pasted or filled, once the whole queue of building is finished (fixes dark or wrongly lit patches). Overlapping builds are relit only once.</summary>
        public bool RelightAfterPaste = true;

        /// <summary>Hold back water, lava and other liquids from pastes and fills, and place them all in one pass after all queued building is done (before the lighting), so they can't run into half-built walls and spill.</summary>
        public bool LiquidsLast = true;

        /// <summary>Hold back sand, gravel and other blocks that fall, and place them after all queued building (before the liquids), so they land on finished ground.</summary>
        public bool GravityBlocksLast = true;

        /// <summary>Sand, gravel and other falling blocks that VAWE places stay where they are put, even with nothing under them (floating islands). They can still fall later if a player disturbs them.</summary>
        public bool GravityBlocksStayPut = true;

        /// <summary>Relighting one chunk column stalls the server for about a second; wait this long between columns.</summary>
        public double SecondsBetweenRelights = 1;

        /// <summary>Before each lighting column VAWE lets the game finish its own light updates (waiting up to this long), then pauses the game's lighting thread while it relights, so the two never write light at once.</summary>
        public double MaxSecondsWaitingForGameLighting = 120;

        /// <summary>Do the lighting on a background thread of VAWE's own, so the server does not stall during the lighting stage. Off: light on the main thread, one 3x3 chunk tile every SecondsBetweenRelights (laggy).</summary>
        public bool LightingInBackground = true;

        /// <summary>With background lighting: rest this long between tiles, so the game catches up on its own light updates and players' changes.</summary>
        public double SecondsBetweenBackgroundLighting = 0.25;
        /// <summary>No-freeze mode: with players online, rest this long between background lighting tiles instead (slower lighting, smoother play).</summary>
        public double SecondsBetweenBackgroundLightingWithPlayers = 1;

        /// <summary>Easter egg: the WorldEdit magic wand looks like a wooden builder's axe, and //therealwand hands one out (needs the worldedit privilege). Server-side only; players need nothing installed.</summary>
        public bool EnableTheRealWand = true;

        /// <summary>Look of the WorldEdit magic wand when EnableTheRealWand is on: "axe" (the wooden builder's axe), "staff" (a wizard staff with a glowing blue gem and sparks) or "vanilla" (the game's own wand). Players need nothing installed.</summary>
        public string WandStyle = "axe";

        /// <summary>Top speed (ms per tick) players without the controlserver privilege may set with /vawe speed. 0 = no cap.</summary>
        public int MaxSpeedMs = 60;

        /// <summary>Allow /vawe preview (show a job's box and wait for /vawe confirm).</summary>
        public bool PreviewEnabled = true;

        /// <summary>Light up the box of a running job, and the piece being printed, for the player who started it.</summary>
        public bool HighlightRunningJob = true;

        /// <summary>Extra lines in the server log, for bug reports.</summary>
        public bool DebugLog = false;

        /// <summary>Place the creatures, armor stands and boats saved in a schematic when its paste finishes (undo removes them again).</summary>
        public bool PasteEntities = true;

        /// <summary>Liquids in pasted files: "all", "nolava", "nowater" or "none". A paste can say otherwise with -liquids, -nolava, -nowater or -noliquids.</summary>
        /// <summary>How many queued pastes have their file read into memory ahead of time (a big batch or script reads the rest as it goes).</summary>
        public int ReadAheadPastes = 2;

        /// <summary>Read-ahead stops once the pastes already in memory add up to this many MB of files (a 30 MB file takes about 20 times that in memory while it is read). The next paste is always read.</summary>
        public int ReadAheadMaxMB = 40;

        /// <summary>Which saved texts of a block tell what it is made of or which kind it is, for blocks that keep that inside them
        /// instead of in their code. Each value gets its own number in //distr and can be typed as block[material=...].</summary>
        public string LookAttributes = "type,material,stone,wood,mat,of,colour,color";

        /// <summary>Undo pieces waiting to be written to disk before a job pauses for the disk to catch up (each holds its blocks in memory).</summary>
        public int MaxPendingUndoWrites = 48;

        public string PasteLiquids = "all";

        /// <summary>When pasted liquids flow: "now" (placed still with the late pass, as before), "afterlighting" (held back,
        /// placed and woken once all building and lighting is done) or "manual" (held until /vawe flow). -flownow, -flowlater, -flowmanual on a paste.</summary>
        public string LiquidFlow = "now";

        /// <summary>After /vawe flow, undo also clears that liquid where it ran out of the build: up to this many blocks around it, down to the ground. 0 = off.</summary>
        public int FlowUndoMargin = 8;

        /// <summary>Keep the game's support beam map right: after VAWE pastes and undoes, and whenever a chunk loads
        /// (that also fixes beams that came in with vanilla /we paste or worldgen structures). The map is what stops cave-ins.</summary>
        public bool KeepBeamSupportMap = true;

        /// <summary>Talk to the optional VAWE CUI client add-on (HUD, panels, outlines). Only players whose client has it get anything.</summary>
        public bool CuiEnabled = true;

        /// <summary>Tell a builder once (per VAWE version) how to get the on-screen menus when their game does not have this exact VAWE version installed.</summary>
        public bool CuiHint = true;

        /// <summary>How often VAWE CUI players get an update, in milliseconds (only sent when something changed).</summary>
        public int CuiUpdateMs = 500;

        /// <summary>How many queued jobs VAWE CUI players see in the queue panel.</summary>
        public int CuiQueueShown = 12;

        /// <summary>Old VAWE CUI (before 1.3) only: at most this many surface blocks are sent for the ghost of a held paste preview. CUI 1.3+ gets the whole surface in parts.</summary>
        public int CuiGhostMaxBlocks = 30000;

        /// <summary>Who may use /vawe ghost and /vawe materials (they place nothing, so survival players may too). Default chat = everyone.</summary>
        public string GhostPrivilege = "chat";

        /// <summary>Largest build a ghost may hold (blocks). About 13 bytes each on the server while its owner is online.</summary>
        public int GhostMaxBlocks = 4000000;

        /// <summary>How often ghosts are compared with the world, in milliseconds.</summary>
        public int GhostTickMs = 250;

        /// <summary>Blocks compared per ghost per check, for the layer being built and again for the slow pass over the whole build.</summary>
        public int GhostChecksPerTick = 20000;

        /// <summary>Players without VAWE CUI: at most this many missing and wrong spots are highlighted (nearest first).</summary>
        public int GhostHighlightMax = 4000;

        /// <summary>Kinds of block listed by /vawe materials.</summary>
        public int MaterialsShown = 15;

        /// <summary>VAWE CUI 1.3+: ghost blocks per packet (big ghosts go in parts, nearest the player first).</summary>
        public int CuiGhostPartBlocks = 40000;

        /// <summary>Most kilobytes one see-through ghost may add for blocks whose look is stored with them (carved stone, roof shingles, window glass). The same look counts once. Past it the rest show plain. 0 = never send them.</summary>
        public int CuiGhostLooksKB = 4096;

        /// <summary>VAWE CUI 1.3+: ghost packets per player per CUI update.</summary>
        public int CuiGhostPartsPerUpdate = 1;

        /// <summary>
        /// Blocks with no upside down piece, by code (* for any text). Turned upside down, such pieces standing on each other, a
        /// window or a pillar, stay whole and the right way up. A block of a mod can also say so itself: attributes: { "vaweUpright": true }.
        /// </summary>
        public string[] KeepUpright = { "djmb:gothic*", "djmb:pillar*", "djmb:steep*", "djmb:woodsteep*", "djmb:roof45*", "djmb:slope*", "djmb:battlement*", "djmb:machicolation*" };

        /// <summary>//tie: the most blocks one lever can make vanish, for players who may edit the world.</summary>
        public int TieMaxBlocks = 20000;

        /// <summary>Players with this privilege may tie blocks to levers without being world editors, within the limits below and
        /// only on land they have claimed. Other mods can let players in too (a skill, a building realm).</summary>
        public string TiePrivilege = "vawetie";
        public int TieLimitBlocks = 64;
        public int TieLimitCount = 5;
        public int TieLimitDistance = 32;
    }
}







