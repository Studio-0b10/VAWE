namespace Vawe.Cui
{
    /// <summary>Stored as ModConfig/vawecui.json on the player's computer. Everything can also be changed in the settings dialog.</summary>
    public class CuiConfig
    {
        /// <summary>Show the on-screen HUD at all (the hotkey toggles this).</summary>
        public bool ShowHud = true;
        /// <summary>Classic mode: no wizard or manual (Ctrl+Shift+M and the panel's Wizard button do nothing), just the commands.</summary>
        public bool ClassicMode = false;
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
