using Vintagestory.GameContent;
using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Vawe
{
    public partial class VaweSystem
    {
        readonly List<(BlockPos pos, Look look, ITreeAttribute keep)> looksToSet = new List<(BlockPos, Look, ITreeAttribute)>();

        /// <summary>
        /// Stages a block with a look. The same block already there keeps all else it has saved (contents, size, turn) and only
        /// changes its look. So does another block of the same sort (its size and place in a thicker pillar), but not its contents.
        /// </summary>
        void PutLook(IBulkBlockAccessor ba, IBlockAccessor acc, BlockPos pos, Block block, Look look)
        {
            if (look.Change != null) { Put(ba, acc, pos, -1, -1); looksToSet.Add((pos.Copy(), look, null)); return; }
            var old = acc.GetBlock(pos, BlockLayersAccess.Solid);
            var tree = Look.TreeAt(acc, pos, old);
            if (old.BlockId == block.BlockId && tree != null)
            {
                if (look.Fits(tree)) { Put(ba, acc, pos, -1, 0); return; }
                long before = changedNow;
                Put(ba, acc, pos, -1, 0);
                changedNow = before + 1;
            }
            else
            {
                Put(ba, acc, pos, block.BlockId, 0);
                if (ba.StagedBlocks.TryGetValue(pos, out var staged)) staged.ByStack = look.On(block);
                if (tree != null && (old.EntityClass != block.EntityClass || acc.GetBlockEntity(pos) is IBlockEntityContainer)) tree = null;
            }
            looksToSet.Add((pos.Copy(), look, tree));
        }

        /// <summary>Counts the blocks an undo leaves in place but gives their old stone, metal or kind back.</summary>
        int LooksPutBack(IBulkBlockAccessor ba, List<(BlockPos pos, string data, BlockSchematic schem)> saved)
        {
            var acc = sapi.World.BlockAccessor;
            int n = 0;
            foreach (var (pos, data, schem) in saved)
            {
                var now = acc.GetBlock(pos, BlockLayersAccess.Solid);
                if (ba.StagedBlocks.TryGetValue(pos, out var staged) && staged.NewSolidBlockId >= 0 && staged.NewSolidBlockId != now.BlockId) continue;
                try
                {
                    var was = schem.DecodeBlockEntityData(data);
                    bool chiseled = acc.GetBlockEntity(pos) is BlockEntityMicroBlock;
                    if (Look.MayHave(now) && Look.At(acc, pos, now) != Look.Of(was) || SavedAt(acc, pos) is ITreeAttribute tree && StonesIn(tree, chiseled) != StonesIn(was, chiseled)) n++;
                }
                catch { } // unreadable: ApplyBlockEntities says so
            }
            return n;
        }

        int restoned; // spots //restone changed in this piece

        /// <summary>Right after the blocks are in: whoever did not take the look from the item gets it now.</summary>
        void ApplyLooks()
        {
            restoned = 0;
            var acc = sapi.World.BlockAccessor;
            foreach (var (pos, look, keep) in looksToSet)
            {
                try
                {
                    if (look.Change != null) { if (RestoneAt(look.Change, pos, true)) restoned++; continue; }
                    var be = acc.GetBlockEntity(pos);
                    if (be == null) continue;
                    var tree = keep;
                    if (tree == null)
                    {
                        be.ToTreeAttributes(tree = new TreeAttribute());
                        if (look.Fits(tree)) continue;
                    }
                    look.Write(tree);
                    tree.SetString("blockCode", be.Block.Code.ToShortString());
                    be.FromTreeAttributes(tree, sapi.World);
                    be.Pos = pos.Copy();
                    be.MarkDirty(true);
                }
                catch (Exception e) { sapi.Logger.Warning($"[vawe] {look.Text} at {pos} not set: {e.Message}"); }
            }
            looksToSet.Clear();
        }
    }
}
