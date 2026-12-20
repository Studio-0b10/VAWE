using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Vawe
{
    /// <summary>
    /// WorldEdit CUI style boxes, drawn by the server with the game's own block highlights (players need no mod):
    /// - /vawe preview on: your next paste, fill or shape waits at the head of the queue and shows its box until /vawe confirm (or /vawe cancel)
    /// - while a job of yours runs, its whole box (blue) and the piece being printed (yellow) are lit up
    /// - /vawe size: width, height, length and block count of your WorldEdit selection
    /// </summary>
    public partial class VaweSystem
    {
        // Highlight slots well away from the ones vanilla WorldEdit uses (0-10)
        const int SlotJobBox = 9701, SlotJobPiece = 9702, SlotPreview = 9703;
        readonly HashSet<string> previewPlayers = new HashSet<string>();
        int lastPieceShown = -1;
        double lastPieceShownMs;

        static int Rgba(int r, int g, int b, int a) => ColorUtil.ColorFromRgba(r, g, b, a);

        IServerPlayer OwnerOf(Job job)
        {
            if (job?.OwnerUid == null) return null;
            var pl = sapi.World.PlayerByUid(job.OwnerUid) as IServerPlayer;
            return pl?.ConnectionState == EnumClientState.Playing ? pl : null;
        }

        /// <summary>The box a job touches, from its pieces (min inclusive, max inclusive).</summary>
        static bool JobBounds(Job job, out BlockPos min, out BlockPos max)
        {
            min = max = null;
            if (job?.Cells == null || job.Cells.Count == 0) return false;
            int x1 = int.MaxValue, y1 = int.MaxValue, z1 = int.MaxValue, x2 = int.MinValue, y2 = int.MinValue, z2 = int.MinValue;
            foreach (var c in job.Cells)
            {
                x1 = Math.Min(x1, c.MinX); y1 = Math.Min(y1, c.MinY); z1 = Math.Min(z1, c.MinZ);
                x2 = Math.Max(x2, c.MaxX - 1); y2 = Math.Max(y2, c.MaxY - 1); z2 = Math.Max(z2, c.MaxZ - 1);
            }
            min = new BlockPos(x1, y1, z1); max = new BlockPos(x2, y2, z2);
            return true;
        }

        void Box(IPlayer pl, int slot, BlockPos min, BlockPos max, int color)
        {
            if (CuiDrawsBoxes(pl)) return; // VAWE CUI draws its own (nicer) boxes for this player
            // a box in another world must not show in the world this player is in (the game draws it at the same x, y, z)
            if (Dims.Of(min.InternalY) != (pl?.Entity?.Pos?.Dimension ?? 0)) { ClearBox(pl, slot); return; }
            try
            {
                // Cube mode takes the start block and the block past the end corner
                sapi.World.HighlightBlocks(pl, slot, new List<BlockPos> { min.Copy(), max.AddCopy(1, 1, 1) }, new List<int> { color }, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
            }
            catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning("[vawe] highlight failed: " + e.Message); }
        }

        void ClearBox(IPlayer pl, int slot)
        {
            if (pl == null) return;
            try { sapi.World.HighlightBlocks(pl, slot, new List<BlockPos>()); } catch { }
        }

        static string SizeText(BlockPos min, BlockPos max)
        {
            long w = max.X - min.X + 1, h = max.Y - min.Y + 1, l = max.Z - min.Z + 1;
            return $"{w} wide x {h} high x {l} long = {w * h * l:N0} blocks";
        }

        // ---------------------------------------------------------------- preview before building

        /// <summary>Called when a job reaches the head of the queue. True = hold it there until /vawe confirm.</summary>
        bool HoldForPreview(Job job)
        {
            if (!job.HoldChecked)
            {
                job.HoldChecked = true;
                job.Held = cfg.PreviewEnabled && job.OwnerUid != null && previewPlayers.Contains(job.OwnerUid)
                           && (job.Group == 0 || job.BatchBox != null) && job.ResumeAt == 0
                           && (job.Kind == JobKind.Paste || job.Kind == JobKind.Fill);
                if (job.Held)
                {
                    var pl = OwnerOf(job);
                    if (pl != null && HeldBounds(job, out var min, out var max))
                    {
                        Box(pl, SlotPreview, min, max, Rgba(80, 255, 120, 70));
                        if (job.BatchBox != null) Tell(job, $"Preview of {job.GroupLabel ?? "the batch"} ({job.BatchPieces} pieces): {SizeText(min, max)}, from {Show(min)} to {Show(max)}. /vawe confirm builds all of it, /vawe cancel drops it.");
                        else Tell(job, $"Preview of job #{job.Id} ({job.Label}): {SizeText(min, max)}, from {Show(min)} to {Show(max)}.{LiquidText(job)}{FlowText(job)} /vawe confirm to build it, /vawe cancel to drop it.");
                    }
                    else Tell(job, $"Job #{job.Id} ({job.Label}) is waiting for /vawe confirm.");
                }
            }
            return job.Held;
        }

        TextCommandResult OnPreview(TextCommandCallingArgs args)
        {
            string uid = args.Caller.Player?.PlayerUID;
            if (uid == null) return TextCommandResult.Error("Previews are for players in game.");
            if (!cfg.PreviewEnabled) return TextCommandResult.Error("Previews are turned off on this server (PreviewEnabled in vawe.json).");
            string w = args.Parsers[0].IsMissing ? "" : ((string)args[0]).Trim().ToLowerInvariant();
            bool on = w == "" ? !previewPlayers.Contains(uid) : w == "on" || w == "true" || w == "1";
            if (on) previewPlayers.Add(uid); else previewPlayers.Remove(uid);
            return TextCommandResult.Success(on
                ? "Preview on: your next paste, fill or shape shows its box first and waits for /vawe confirm. (A batch shows its whole box; scripts are not held.) /vawe preview off to stop."
                : "Preview off: your jobs start right away again.");
        }

        TextCommandResult OnConfirm(TextCommandCallingArgs args)
        {
            var job = queue.Count > 0 ? queue.Peek() : null;
            if (job == null || !job.Held) return TextCommandResult.Success("Nothing is waiting for confirmation.");
            job.Held = false;
            ClearBox(OwnerOf(job), SlotPreview);
            return TextCommandResult.Success($"Building job #{job.Id} ({job.Label}).");
        }

        /// <summary>/vawe cancel on a held job: take its preview box away.</summary>
        void ClearHeldPreview()
        {
            if (current == null && queue.Count > 0 && queue.Peek().Held) ClearBox(OwnerOf(queue.Peek()), SlotPreview);
        }

        // ---------------------------------------------------------------- running job area

        void ShowJobArea(Job job)
        {
            lastPieceShown = -1;
            if (!cfg.HighlightRunningJob || job.Kind == JobKind.Relight || job.Kind == JobKind.Liquids) return;
            var pl = OwnerOf(job);
            if (pl != null && JobBounds(job, out var min, out var max)) Box(pl, SlotJobBox, min, max, Rgba(80, 160, 255, 40));
        }

        void UpdateJobPiece(Job job, double now)
        {
            if (!cfg.HighlightRunningJob || job.Kind == JobKind.Relight || job.Kind == JobKind.Liquids) return;
            if (job.Next == lastPieceShown || now - lastPieceShownMs < 500 || job.Cells == null || job.Next >= job.Cells.Count) return;
            var pl = OwnerOf(job);
            if (pl == null) return;
            lastPieceShown = job.Next; lastPieceShownMs = now;
            var c = job.Cells[job.Next];
            Box(pl, SlotJobPiece, new BlockPos(c.MinX, c.MinY, c.MinZ), new BlockPos(c.MaxX - 1, c.MaxY - 1, c.MaxZ - 1), Rgba(255, 220, 60, 70));
        }

        void ClearJobArea(Job job)
        {
            var pl = OwnerOf(job);
            ClearBox(pl, SlotJobBox);
            ClearBox(pl, SlotJobPiece);
        }

        // ---------------------------------------------------------------- selection size

        TextCommandResult OnSize(TextCommandCallingArgs args)
        {
            string corners = args.Parsers[0].IsMissing ? null : (string)args[0];
            if (!GetArea(args, corners, out BlockPos c1, out BlockPos c2, out string err)) return TextCommandResult.Error(err);
            var min = new BlockPos(Math.Min(c1.X, c2.X), Math.Min(c1.Y, c2.Y), Math.Min(c1.Z, c2.Z));
            var max = new BlockPos(Math.Max(c1.X, c2.X), Math.Max(c1.Y, c2.Y), Math.Max(c1.Z, c2.Z));
            return TextCommandResult.Success($"Selection: {SizeText(min, max)}, from {Show(min)} to {Show(max)}.");
        }
    }
}
