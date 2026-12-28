using System.Collections.Generic;
using ProtoBuf;

// Shared by VAWE (server) and VAWE CUI (client): the "vawecui" network channel.
// Both sides register the message types in the same order (see CuiProtocol.Register).
// Vanilla clients never get these packets: the server only sends to players whose client said Hello.
namespace Vawe.Cui
{
    public static class CuiProtocol
    {
        public const string Channel = "vawecui";
        public const int Version = 2;           // 2: the client takes ghosts in parts and CuiPlan (VAWE CUI 1.3+)
        // Features (CuiState.Features): what the server understands beyond version 1
        public const int FeatureRequests = 1;   // CuiRequest / CuiInfo (build list, settings): VAWE 1.8+
        public const int FeatureBatchPreview = 2;
        public const int FeatureUpload = 8;     // CuiUpload / CuiUploadReply: VAWE 1.23+
        public const int UploadPart = 24 * 1024;     // bytes in one CuiUpload (the server drops anyone in survival who sends far bigger packets)
        public const int UploadAhead = 10;           // parts sent before the server has said it got the first
        public const int FeatureGhostPlan = 4;  // /vawe ghost (CuiPlan) and ghosts in parts: VAWE 1.9+
    }

    /// <summary>Client to server, on join (and again if the client wants a fresh copy of everything).</summary>
    [ProtoContract]
    public class CuiHello
    {
        [ProtoMember(1)] public int Version;
        /// <summary>The client draws the job box, printed piece and preview itself, so the server skips its own highlight boxes for this player.</summary>
        [ProtoMember(2)] public bool DrawsBoxes;
    }

    /// <summary>A box, min and max inclusive.</summary>
    [ProtoContract]
    public class CuiBox
    {
        [ProtoMember(1)] public int X1;
        [ProtoMember(2)] public int Y1;
        [ProtoMember(3)] public int Z1;
        [ProtoMember(4)] public int X2;
        [ProtoMember(5)] public int Y2;
        [ProtoMember(6)] public int Z2;

        public CuiBox() { }
        public CuiBox(int x1, int y1, int z1, int x2, int y2, int z2) { X1 = x1; Y1 = y1; Z1 = z1; X2 = x2; Y2 = y2; Z2 = z2; }
        public long Width => X2 - X1 + 1;
        public long Height => Y2 - Y1 + 1;
        public long Length => Z2 - Z1 + 1;
        public long Volume => Width * Height * Length;
    }

    [ProtoContract]
    public class CuiJob
    {
        [ProtoMember(1)] public int Id;
        [ProtoMember(2)] public string Label;
        [ProtoMember(3)] public string Kind;          // Paste, Fill, Undo, Count, Relight, Liquids
        [ProtoMember(4)] public float Percent;
        [ProtoMember(5)] public float BlocksPerSecond;
        [ProtoMember(6)] public float SecondsLeft = -1; // -1 = not known yet
        [ProtoMember(7)] public bool Paused;
        [ProtoMember(8)] public bool WaitingForChunks;
        [ProtoMember(9)] public long Done;
        [ProtoMember(10)] public long Total;
        [ProtoMember(11)] public CuiBox Box;         // whole job
        [ProtoMember(12)] public CuiBox Piece;       // the piece being printed now
        [ProtoMember(13)] public bool Held;          // queued: waiting for /vawe confirm
        [ProtoMember(14)] public bool Ready = true;  // queued: false while the file is still being read
        [ProtoMember(15)] public bool Mine;          // started by this player
        [ProtoMember(16)] public int Group;          // batch or script it belongs to (0 = none)
        [ProtoMember(17)] public int PieceIndex;
        [ProtoMember(18)] public int Pieces;
        [ProtoMember(19)] public int ClipTop;        // paste: block layers above world height that will be cut off (0 = fits)
        [ProtoMember(20)] public string LightWait;   // lighting: what the next column waits for (null = not waiting)
        [ProtoMember(21)] public string WaitNote;    // running job: why it is not placing blocks right now (null = working)
    }

    /// <summary>A sphere, cylinder or pyramid waiting in a preview (same fields as Vawe.Shape).</summary>
    [ProtoContract]
    public class CuiShape
    {
        [ProtoMember(1)] public int Kind;            // Vawe.ShapeKind: 0 sphere, 1 cylinder, 2 pyramid, 3 box
        [ProtoMember(2)] public int CX;
        [ProtoMember(3)] public int CY;
        [ProtoMember(4)] public int CZ;
        [ProtoMember(5)] public int Radius;
        [ProtoMember(6)] public int Height;
        [ProtoMember(7)] public int Thickness;
        [ProtoMember(8)] public int Half;
        [ProtoMember(9)] public int X1;
        [ProtoMember(10)] public int Y1;
        [ProtoMember(11)] public int Z1;
        [ProtoMember(12)] public int X2;
        [ProtoMember(13)] public int Y2;
        [ProtoMember(14)] public int Z2;
        [ProtoMember(15)] public bool Faces;
        [ProtoMember(16)] public List<int> Skin;     // a shape from another mod (Kind 4): its outer blocks as x y z offsets from CX CY CZ (null if too big)
        [ProtoMember(17)] public string Name;        // that shape's name
        [ProtoMember(18)] public double RX;          // oval sphere or cylinder: half widths (0 = round, use Radius)
        [ProtoMember(19)] public double RY;
        [ProtoMember(20)] public double RZ;
    }

    /// <summary>Server to client, about twice a second while anything changes (and every few seconds anyway).</summary>
    [ProtoContract]
    public class CuiState
    {
        [ProtoMember(1)] public CuiJob Running;                         // null = nothing running
        [ProtoMember(2)] public List<CuiJob> Queue = new List<CuiJob>();
        [ProtoMember(3)] public int SpeedMs;
        [ProtoMember(4)] public float LoadFactor = 1;                   // 1 = full speed, less when the server is busy
        [ProtoMember(5)] public int MaxSpeedMs;                         // the top this player may set (200 for admins)
        [ProtoMember(6)] public long HeldBlocks;                        // sand, gravel, liquids waiting to go in last
        [ProtoMember(7)] public int RelightColumns;                     // chunk columns waiting for lighting
        [ProtoMember(8)] public List<string> UndoSteps = new List<string>(); // newest first
        [ProtoMember(9)] public CuiBox Selection;                       // this player's WorldEdit selection, null = none
        [ProtoMember(10)] public bool PreviewMode;                      // /vawe preview is on for this player
        [ProtoMember(11)] public CuiShape HeldShape;                    // shape of this player's held preview
        [ProtoMember(12)] public int GhostJobId;                        // a CuiGhost for this job id is (or was) sent
        [ProtoMember(13)] public bool Paused;
        [ProtoMember(14)] public string ServerVersion;
        [ProtoMember(15)] public bool Lighting;                         // the lighting stage runs, is queued or was pushed back by new building
        [ProtoMember(16)] public List<int> UndoJobIds = new List<int>(); // a job id in each undo step, same order (for /vawe undo #id)
        [ProtoMember(17)] public int Features;                          // CuiProtocol.Feature* flags this server understands
        [ProtoMember(18)] public List<string> ExtraShapes = new List<string>(); // shapes other mods added: "name|usage|help"
        [ProtoMember(21)] public long UploadMaxBytes;                    // largest build file this player may send from their own PC (0 = none)
        [ProtoMember(20)] public CuiShape SelectionShape;               // the selection is round: its real outline (Selection is the box around it)
        [ProtoMember(19)] public bool GhostOnly;                         // this player may use ghosts only (not the building commands)
    }

    /// <summary>Server to client, once per held paste preview: the outer surface blocks of the build, for the ghost.</summary>
    [ProtoContract]
    public class CuiGhost
    {
        [ProtoMember(1)] public int JobId;
        [ProtoMember(2)] public int OriginX;
        [ProtoMember(3)] public int OriginY;
        [ProtoMember(4)] public int OriginZ;
        /// <summary>Positions relative to the origin, packed x | z &lt;&lt; 10 | y &lt;&lt; 20 (like a BlockSchematic index).</summary>
        [ProtoMember(5)] public List<int> Positions = new List<int>();
        [ProtoMember(6)] public List<int> BlockIds = new List<int>();
        [ProtoMember(7)] public int SurfaceTotal;                        // surface blocks before the cap
        [ProtoMember(8)] public int Part;                                // VAWE 1.9+: big ghosts come in parts, nearest the player first
        [ProtoMember(9)] public int Parts = 1;
        /// <summary>VAWE 1.22.2+: blocks whose look is stored with them (carved stone, a roof's shingles, a window's glass):
        /// entry LookAt[i] of this part looks as Looks[LookOf[i]] says, a block entity's tree without its place.</summary>
        [ProtoMember(10)] public List<int> LookAt = new List<int>();
        [ProtoMember(11)] public List<int> LookOf = new List<int>();
        [ProtoMember(12)] public List<byte[]> Looks = new List<byte[]>();

        /// <summary>Client: the stored looks by position, over all parts so far.</summary>
        [ProtoIgnore] public Dictionary<int, byte[]> LookOfPosition = new Dictionary<int, byte[]>();
        public void ReadLooks()
        {
            for (int i = 0; i < LookAt.Count && i < LookOf.Count; i++)
                if (LookAt[i] < Positions.Count && LookOf[i] < Looks.Count) LookOfPosition[Positions[LookAt[i]]] = Looks[LookOf[i]];
            LookAt.Clear(); LookOf.Clear(); Looks.Clear();
        }
    }


    /// <summary>Server to client (VAWE 1.9+, CUI 1.3+): the player's build-by-hand ghost, on each change. Active false = removed.</summary>
    [ProtoContract]
    public class CuiPlan
    {
        [ProtoMember(1)] public bool Active;
        [ProtoMember(2)] public string Label;
        [ProtoMember(3)] public int OriginX;
        [ProtoMember(4)] public int OriginY;
        [ProtoMember(5)] public int OriginZ;
        [ProtoMember(6)] public int SizeX;
        [ProtoMember(7)] public int SizeY;
        [ProtoMember(8)] public int SizeZ;
        [ProtoMember(9)] public int Total;
        [ProtoMember(10)] public int Placed;
        [ProtoMember(11)] public int Missing;
        [ProtoMember(12)] public int Wrong;
        [ProtoMember(13)] public int Turned;                             // the right block, turned the wrong way
        [ProtoMember(14)] public int Unknown;                            // not checked yet (too far to be loaded)
        [ProtoMember(15)] public int Layer = -1;                         // shown layer from the bottom (0 = lowest), -1 = all
        [ProtoMember(16)] public bool LayerAuto;
        [ProtoMember(17)] public bool LayerAll;
        [ProtoMember(18)] public int LayerTotal;
        [ProtoMember(19)] public int LayerLeft;
        [ProtoMember(20)] public bool HasNext;
        [ProtoMember(21)] public int NextX;
        [ProtoMember(22)] public int NextY;
        [ProtoMember(23)] public int NextZ;
        [ProtoMember(24)] public int NextBlockId;
        [ProtoMember(25)] public string NextName;
        [ProtoMember(26)] public List<CuiMaterial> Materials = new List<CuiMaterial>(); // what is still missing, most first
        /// <summary>The shown layer's blocks that are not done yet: x | z &lt;&lt; 10 from the origin, the block wanted, and its state (0 not checked, 2 missing, 3 wrong block, 4 turned).</summary>
        [ProtoMember(27)] public List<int> LayerPositions = new List<int>();
        [ProtoMember(28)] public List<int> LayerBlockIds = new List<int>();
        [ProtoMember(29)] public List<int> LayerStates = new List<int>();
        [ProtoMember(30)] public int Seq;
        [ProtoMember(31)] public string Error;
        [ProtoMember(32)] public int LiquidsSkipped;
    }

    [ProtoContract]
    public class CuiMaterial
    {
        [ProtoMember(1)] public string Code;     // the item you place it with
        [ProtoMember(2)] public string Name;
        [ProtoMember(3)] public int Need;        // the whole build
        [ProtoMember(4)] public int Missing;     // still to place
        [ProtoMember(5)] public int Have;        // in your hotbar and backpack (when sent)
    }
    /// <summary>Client to server (VAWE 1.8+, see CuiState.Features): ask for the build list or the settings.</summary>
    [ProtoContract]
    public class CuiRequest
    {
        [ProtoMember(1)] public string What;     // "builds" or "settings"
    }

    /// <summary>One saved build in the server's WorldEdit folder, or a batch list (.txt) of pieces.</summary>
    [ProtoContract]
    public class CuiBuild
    {
        [ProtoMember(1)] public string Name;     // file name without .json (or the .txt list's name with .txt)
        [ProtoMember(2)] public int SizeX;
        [ProtoMember(3)] public int SizeY;
        [ProtoMember(4)] public int SizeZ;
        [ProtoMember(5)] public long Blocks;     // non-air blocks (-1 = not counted)
        [ProtoMember(6)] public int Pieces;      // a batch list: how many pieces (0 = a single file)
        [ProtoMember(7)] public long Bytes;
        [ProtoMember(8)] public string PartOf;   // a piece of this batch list (the wizard shows it under Batch, not Paste)
    }

    /// <summary>Server to client: a yes/no question. The answer is typed as one of the two commands.</summary>
    [ProtoContract]
    public class CuiAsk
    {
        [ProtoMember(1)] public string Text;
        [ProtoMember(2)] public string Yes;
        [ProtoMember(3)] public string No;
    }

    /// <summary>Server to client: the numbers to show on blocks. All of them after Hello, then the ones that changed.</summary>
    [ProtoContract]
    public class CuiNumbers
    {
        [ProtoMember(1)] public byte[] All;      // zipped: two ints per block id, number (0 = air, -1 = none) and variant (0 = no variants). null = only the changes below
        [ProtoMember(2)] public List<int> Ids = new List<int>();
        [ProtoMember(3)] public List<int> Numbers = new List<int>(); // variants never change
        // blocks in a look of their own (a material inside them): any one block of the family, the look and its number. Always added to what is known
        [ProtoMember(4)] public List<int> LookIds = new List<int>();
        [ProtoMember(5)] public List<string> Looks = new List<string>();
        [ProtoMember(6)] public List<int> LookNumbers = new List<int>();
        [ProtoMember(7)] public List<string> LookKeys = new List<string>(); // which saved texts count as a look on this server
    }

    /// <summary>Server to client: the //blocklist file, for the player's own computer.</summary>
    [ProtoContract]
    public class CuiBlockList
    {
        [ProtoMember(1)] public string World;
        [ProtoMember(2)] public byte[] Data;     // zipped csv
    }

    /// <summary>Client to server: a part of a Minecraft build file from the player's own PC. The first has no Data and only asks.</summary>
    [ProtoContract]
    public class CuiUpload
    {
        [ProtoMember(1)] public int Id;
        [ProtoMember(2)] public string Name;     // file name, no folder
        [ProtoMember(3)] public long Total;      // bytes
        [ProtoMember(4)] public long Offset;
        [ProtoMember(5)] public byte[] Data;
        [ProtoMember(6)] public bool Stop;       // the player changed their mind
    }

    /// <summary>Server to client: how far an upload is, and at the end what the build is.</summary>
    [ProtoContract]
    public class CuiUploadReply
    {
        [ProtoMember(1)] public int Id;
        [ProtoMember(2)] public long Got;
        [ProtoMember(3)] public string Error;    // not taken, and why
        [ProtoMember(4)] public bool Checking;   // all of it is in, the server is reading it
        [ProtoMember(5)] public string Name;     // done: the name to paste
        [ProtoMember(6)] public int SizeX;
        [ProtoMember(7)] public int SizeY;
        [ProtoMember(8)] public int SizeZ;
        [ProtoMember(9)] public long Blocks;
        [ProtoMember(10)] public string Summary;
        [ProtoMember(11)] public List<string> Warnings = new List<string>();
    }

    /// <summary>Server to client: the answer to a CuiRequest.</summary>
    [ProtoContract]
    public class CuiInfo
    {
        [ProtoMember(1)] public string What;
        [ProtoMember(2)] public List<CuiBuild> Builds = new List<CuiBuild>();
        [ProtoMember(3)] public List<string> Settings = new List<string>(); // "Name = value" lines of ModConfig/vawe.json
        [ProtoMember(4)] public bool Partial;    // more is still being counted; another CuiInfo follows
    }
}
