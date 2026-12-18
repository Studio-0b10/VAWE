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
        public const int Version = 1;
        // Features (CuiState.Features): what the server understands beyond version 1
        public const int FeatureRequests = 1;   // CuiRequest / CuiInfo (build list, settings): VAWE 1.8+
        public const int FeatureBatchPreview = 2;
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
