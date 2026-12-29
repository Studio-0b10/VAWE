using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe
{
    public enum JobKind { Paste, Fill, Undo, Count, Relight, Liquids, Copy }

    /// <summary>One slice of work: a piece of one chunk column (x/z = one chunk, y = CellHeight blocks).</summary>
    public class Cell
    {
        public int CX, CZ, Slice;
        public bool Skipped; // a fill found nothing to change here: no undo piece, no lighting
        // World box of this cell, min inclusive, max exclusive
        public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        // Paste: indexes into the schematic's Indices/BlockIds lists
        public List<int> Entries;
        // Terrain tools, lines and curves (// commands): the spots worked out beforehand. Key = local x | z << 5 | y << 10, value = solid and liquid block (-1 = leave)
        public Dictionary<int, (int solid, int fluid, Look look)> Spots;
        public bool NoSnapshot;   // the undo check putting a piece back again: already recorded
        public int Tries;         // pieces whose chunk was gone are tried again at the end of the job
        public double PutBackMs;  // undo: when this piece was put back
        // Undo: snapshot file for this cell
        public string UndoFile;
        public bool Sparse; public int SparseCount; // undo: the snapshot holds only the spots its fill wrote (hollow shapes, masks): put back just those
        // Paste: support beams anchored in this cell (world coordinates), put on the game's support map ahead of the blocks
        public List<(Vec3d start, Vec3d end)> Beams;
        // Paste: VS Siding panels that share a block with another block, world coordinates
        public List<SidingGuest> Guests;
        // Lighting: the chunk columns this 3x3 tile covers (null for other jobs)
        public List<(int cx, int cz)> Members;

        public long ColumnKey => Dims.ColKey(CX, CZ, Dims.Of(MinY));
        public long Volume => (long)(MaxX - MinX) * (MaxY - MinY) * (MaxZ - MinZ);
    }

    public class Job
    {
        public int Id;
        public JobKind Kind;
        public string Label;
        public string OwnerUid;       // null = console
        public bool Ready;            // false while loading in the background
        public Action PrepareStart;   // paste: starts reading the file; run by PumpPrepare when the job is near the head of the queue
        public SpreadCleanup Spread;  // liquids job, slice 3: liquid that spread from undone pastes
        public int[] BatchBox;        // first job of a batch: the whole batch's box (x1 y1 z1 x2 y2 z2), for its preview
        public int BatchPieces;
        public string LoadError;
        public double EtaFromMs; public long EtaFromDone; public int EtaFromNext; // pace for the time-left estimate

        public List<Cell> Cells = new List<Cell>();
        public int Next;
        public Dictionary<long, int> ColumnCellsLeft = new Dictionary<long, int>();
        public long Total, Done;

        // Paste
        public BlockSchematic Schem;
        public Dictionary<int, Block> Map;
        public BlockPos Origin;
        public long CutOff;           // blocks outside the world (e.g. above world height)
        public List<string> MissingCodes = new List<string>();
        public List<string> Replaced = new List<string>();

        // Fill / clear
        public BlockPattern Pattern;  // air for clear
        public long Counted, CountedFluid;
        public Dictionary<(int id, string look), long> Distr; // block and its look -> count, for /vawe distr
        public bool SkipAir;                  // paste: leave the world alone where the file has air
        public int Liquids;                   // paste: SkipLava / SkipWater bits (-nolava, -nowater, -noliquids)
        public long WaterInFile, LavaInFile, LiquidsSkipped;
        public int Flow;                      // paste: 0 liquids go in with the late pass, 1 flow after lighting, 2 on /vawe flow
        public string Replay;                 // the /vawe command (absolute coords) that recreates this job after a restart
        public int ResumeAt;                  // after a restart: pieces already done
        public BlockMask Mask;        // null = every block
        public Shape Shape;           // null = the whole box
        public List<int> SkinCache;   // a held mod shape's outline for the CUI, worked out once
        public long VerifyFixed;     // undo: blocks the check pass found wrong and put back
        public bool Minecraft;        // read from a Minecraft file
        public List<Cell> Wet;        // undo: pieces that had liquid in them, to let what ran out of them drain at the end
        public string McNote;         // Minecraft import summary
        public EnumAxis? Mirror;      // paste: mirror the file along this axis before turning it
        public Random Rand = new Random();

        // The // commands (SlashCommands.cs and its neighbours)
        public bool Slash;            // short answers in chat, like WorldEdit
        public bool Silent;           // no chat at all (brush strokes, the inner steps of //move)
        public bool Brush;
        public string DoneText;       // said instead of the usual "Finished job" line
        public IEnumerator<bool> Plan; // worked out at the head of the queue, before the job starts. Yields true = go on, false = waiting for chunks
        public Dictionary<(int, int, int), Cell> PlanCells;
        public string PlanError;      // the plan found nothing to do (or could not): said once, then the job is dropped
        public Clip Clip;             // Copy: where it goes. Paste: where it comes from
        public Region Region;         // clipboard paste: the area it covers (its empty spots clear the world there), null with -a
        public bool Exact;            // clipboard paste: write every spot of the region, both layers
        public string CreaturesText; // undo of //butcher: how many came back
        public bool WantEntities;     // clipboard: -e
        public bool Redo;             // an undo job that replays a redo record
        public long Changed;          // blocks that really became something else
        public HashSet<BlockPos> QuietWasWet; // the ones of those that held liquid before
        public List<BlockPos> Quiet;  // small // edits: changed spots the game and the players are told about at the end
        public List<(BlockSchematic, BlockPos)> QuietDecors; // decor an undo puts back after that
        public List<string> Failed;   // pieces that could not be written, even after trying again

        // Undo data being recorded for this job
        public UndoRecord Undo;
        public List<Task> PendingWrites = new List<Task>();
        public long FileBytes;        // paste: size of its file, for the read-ahead memory budget

        // Undo job: which record it replays
        public UndoRecord Replays;

        // A /vawe batch or /vawe run: its jobs are undone (and can be cancelled) as one unit. 0 = on its own.
        public int Group;
        public string GroupLabel;
        // A /vawe run script around it: the whole script undoes as one step; /vawe cancel batch still stops just the batch. 0 = none.
        public int Script;
        public string ScriptLabel;
        public List<UndoRecord> ReplaysAll;   // undo of a whole group

        public bool Held, HoldChecked;   // /vawe preview: waiting aside for /vawe confirm (VaweSystem.previews)
        public long AskedMs;             // undo: when it was asked for
        public double StartedMs, LastMessageMs, LastSaveMs, WaitingSinceMs;
        public double LightWaitSinceMs;   // relight: since when the next column waits for the game's own lighting
        public string LightWaitNote;      // relight: what it waits for (progress lines and the HUD)
        public bool Started;
    }

    /// <summary>Written as manifest.json in each undo folder.</summary>
    public class UndoRecord
    {
        public int JobId;
        public string Label;
        public string Created;
        public bool Complete;
        public int Group;
        public string GroupLabel;
        public int Script;
        public string ScriptLabel;
        public List<UndoCell> Cells = new List<UndoCell>();
        public List<long> Entities;   // creatures/armor stands this paste spawned (older undo folders have none)
        public List<string> Gone;     // creatures this step took away, whole: they come back when it is turned round
        public VaweSystem.ButcherZone ZoneSet, ZoneEnd; // //butcher with a time: the place it set, or (redo) sets again
        public List<int[]> Fillers;     // multiblock filler spots this paste caused (the game adds them): cleared on undo
        public List<string> FillersBack; // "x,y,z,code" fillers this job cleared next to a controller it overwrote: put back on undo
        public List<long> FlowColumns;  // chunk columns where /vawe flow let this paste's liquids run: undo also clears what spread from them
        public List<string> FlowKinds;  // their liquid codes (water, lava, ...)
        public int FlowMaxY;
        public string OwnerUid;         // whose edit it was (null = console, or a record from before 1.12)
        public bool IsRedo;             // recorded while undoing: puts the edit back
        public long Bytes;              // what its folder takes on disk
        public long Blocks;             // size, to keep more steps of small edits than of huge ones
        public List<int[]> CarryFillers; // redo: the filler spots its edit had, for the undo record after a redo
        [Newtonsoft.Json.JsonIgnore] public string Dir;
    }

    public class UndoCell
    {
        public int CX, CZ, Slice;
        public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public string File;
        public bool Sparse;  // only the spots the fill wrote are in the file (air spots listed as air)
        public int Count;    // entries in a sparse file
    }
}





