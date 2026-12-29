namespace Vawe.Cui
{
    /// <summary>Stored as ModConfig/vawecui.json on the player's computer. Everything can also be changed in the settings dialog.</summary>
    public class CuiConfig
    {
        /// <summary>Show the on-screen HUD at all (the hotkey toggles this).</summary>
        public bool ShowHud = true;
        /// <summary>Classic mode: no wizard or manual (Ctrl+Shift+M and the panel's Wizard button do nothing), just the commands.</summary>
        public bool ClassicMode = false;
        /// <summary>Import tab: one more folder on this computer to look for Minecraft builds in ("" = only Minecraft's own folders, Downloads and the desktop).</summary>
        public string ImportFolder = "";
        /// <summary>The wizard and the ghost panel fold away when the preview or ghost they asked for shows up, so you can look and walk around it.</summary>
        public bool FoldForPreview = true;
        /// <summary>HUD: the running job's bar, %, blocks per second and time left.</summary>
        public bool HudJob = true;
        /// <summary>HUD: queue length, held preview, and blocks or lighting still to come.</summary>
        public bool HudQueue = true;
        /// <summary>HUD: your WorldEdit selection's size, block count and corners.</summary>
        public bool HudSelection = true;
        /// <summary>HUD: VAWE speed, how busy the server is, and the top speed you may set.</summary>
        public bool HudSpeed = true;
        /// <summary>HUD: when you hold the magic wand and have no selection, how to open WorldEdit's Select tool.</summary>
        public bool HudWandHint = true;
        /// <summary>HUD: while the lighting stage runs or waits, say that more VAWE commands are not recommended.</summary>
        public bool HudLightingWarning = true;
        /// <summary>Which screen corner the HUD sits in: topleft (default, clear of the minimap), topright, bottomleft or bottomright.</summary>
        public string HudPosition = "topleft";
        /// <summary>Move the HUD from its corner (pixels, before GUI scale; + is right and down).</summary>
        public int HudOffsetX = 0, HudOffsetY = 0;

        /// <summary>In Creative: the number to type for a block, on its tooltip and when you look at it.</summary>
        public bool BlockNumbers = true;

        /// <summary>My Creative Mode (//mcmode). In Creative or Spectator: WASD keeps your height, Tab flies twice as fast, Shift down to the ground to walk.</summary>
        public bool MyCreativeMode = false;
        /// <summary>Normal flying speed in My Creative Mode, by the numbers F1 and F2 show (//mcmode 1.3 sets it). 0: VAWE's own, about 1.03.</summary>
        public float NormalSpeed = 0;
        /// <summary>The speed Tab takes you to, in the same numbers. 0: twice the normal one. Faster than half of it, Tab doubles your own speed.</summary>
        public float FastSpeed = 0;
        /// <summary>How far you reach in My Creative Mode, in blocks from your eyes. 0: VAWE's own, 6.</summary>
        public float Reach = 0;
        /// <summary>In My Creative Mode you glide on a little when you let go of a key. true: you stop within a block instead.</summary>
        public bool StopAtOnce = false;
        /// <summary>Kept by My Creative Mode: the flying speed to give back when it goes off. 0: nothing to give back.</summary>
        public float SpeedBefore = 0;
        /// <summary>Kept by My Creative Mode: the normal flying speed it has set.</summary>
        public float SpeedSet = 0;

        /// <summary>Lines along the edges of your WorldEdit selection.</summary>
        public bool SelectionBox = true;
        /// <summary>Grid lines on the faces of your selection.</summary>
        public bool SelectionGrid = false;
        /// <summary>Grid spacing in blocks: 1, 4 or 16.</summary>
        public int GridSpacing = 4;
        /// <summary>Chunk borders (every 32 blocks) on the faces of your selection.</summary>
        public bool ChunkBorders = false;

        /// <summary>The running job's box and the piece being printed.</summary>
        public bool JobBox = true;
        /// <summary>A fading trail of the last pieces printed.</summary>
        public bool PrinterTrail = true;
        /// <summary>The real outline of a held sphere, cylinder or pyramid preview.</summary>
        public bool ShapeOutlines = true;
        /// <summary>A see-through copy of a held paste preview.</summary>
        public bool PasteGhost = true;
        /// <summary>Ghost opacity, 10-200.</summary>
        public int GhostAlpha = 90;
        /// <summary>How ghosts look: blocks (see-through copies of the real blocks) or tint (coloured boxes, for graphics cards that show nothing with blocks).</summary>
        public string GhostStyle = "blocks";
        /// <summary>Memory for ghost block models, in MB. Big builds show the part near you; walk on and the rest fills in.</summary>
        public int GhostMemoryMB = 256;
        /// <summary>Ghosts further than this many blocks are not drawn.</summary>
        public int GhostViewRange = 192;
        /// <summary>Milliseconds per frame spent making ghost models (more fills in faster, less keeps the frame rate up).</summary>
        public int GhostBuildMsPerFrame = 3;
        /// <summary>Tint style, wrong blocks: at most this many boxes, nearest first.</summary>
        public int GhostHighlightMax = 6000;
        /// <summary>Show your build-by-hand ghost (/vawe ghost).</summary>
        public bool PlanGhost = true;
        /// <summary>Build-by-hand: show the whole build faintly as well as the layer you are on.</summary>
        public bool PlanShowWhole = true;
        /// <summary>Build-by-hand: progress, layer and the next block on the HUD.</summary>
        public bool HudPlan = true;
        /// <summary>Above this many blocks a shape outline is drawn as rings of lines only.</summary>
        public int ShapeMaxBlocks = 40000;

        /// <summary>Draw boxes with highlighted blocks instead of lines (if lines do not show up on your graphics card).</summary>
        public bool BoxesInsteadOfLines = false;
        /// <summary>Line width for boxes and grids.</summary>
        public float LineWidth = 2f;
        /// <summary>Most lines drawn per frame (grids on huge selections are thinned out).</summary>
        public int MaxLines = 3000;

        /// <summary>Speed change per hotkey press, in milliseconds per tick.</summary>
        public int SpeedStep = 4;

        /// <summary>How the WorldEdit magic wand looks to you: server (what the server chose), staff (a wizard staff with a glowing gem), axe (the wooden builder's axe) or vanilla.</summary>
        public string WandLook = "server";
    }
}
