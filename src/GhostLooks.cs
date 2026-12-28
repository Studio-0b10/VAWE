using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// Many blocks keep their look with them instead of in their code: carved stone, a roof's shingles, a window's glass, a chest's wood.
    /// A see-through ghost needs that too, or it shows a plain block. Works for any mod: the block's own code reads and writes it.
    /// </summary>
    public partial class VaweSystem
    {
        sealed class SameBytes : IEqualityComparer<byte[]>
        {
            public bool Equals(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
            public int GetHashCode(byte[] a) { var h = new HashCode(); h.AddBytes(a); return h.ToHashCode(); }
        }

        /// <summary>The stored looks of these blocks, by place. Blocks that look the same share one array. Safe off the main thread.</summary>
        Dictionary<uint, byte[]> GhostLooks(BlockSchematic schem, IEnumerable<(uint rel, int id)> blocks)
        {
            var looks = new Dictionary<uint, byte[]>();
            long left = cfg.CuiGhostLooksKB * 1024L;
            if (left <= 0 || schem?.BlockEntities == null || schem.BlockEntities.Count == 0) return looks;
            var known = new Dictionary<int, Dictionary<byte[], byte[]>>(); // block id: as stored in the file -> as sent
            foreach (var (rel, id) in blocks)
            {
                var block = sapi.World.Blocks[id];
                if (block.EntityClass == null || !schem.BlockEntities.TryGetValue(rel, out string data)) continue;
                try
                {
                    var tree = schem.DecodeBlockEntityData(data);
                    var raw = Bare(tree);
                    if (!known.TryGetValue(id, out var of)) known[id] = of = new Dictionary<byte[], byte[]>(new SameBytes());
                    if (!of.TryGetValue(raw, out var look))
                    {
                        look = InThisWorld(schem, block, tree) ?? raw;
                        if (look.Length > left) look = null; // too much: this one shows plain
                        else left -= look.Length;
                        of[raw] = look;
                    }
                    if (look != null) looks[rel] = look;
                }
                catch { } // unreadable: the block shows plain, and the paste itself says so
            }
            return looks;
        }

        /// <summary>The data without what differs from block to block but never shows: its place and its name.</summary>
        static byte[] Bare(ITreeAttribute tree)
        {
            foreach (var key in new[] { "posx", "posy", "posz", "blockCode" }) tree.RemoveAttribute(key);
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) tree.ToBytes(w);
            return ms.ToArray();
        }

        /// <summary>A file holds the block and item numbers of the world it came from; the block's own code turns them into this world's.</summary>
        byte[] InThisWorld(BlockSchematic schem, Block block, ITreeAttribute tree)
        {
            try
            {
                var be = sapi.World.ClassRegistry.CreateBlockEntity(block.EntityClass);
                be.Pos = new BlockPos(0, 0, 0, 0);
                be.CreateBehaviors(block, sapi.World);
                tree.SetInt("posx", 0); tree.SetInt("posy", 0); tree.SetInt("posz", 0);
                be.FromTreeAttributes(tree, sapi.World);
                be.OnLoadCollectibleMappings(sapi.World, schem.BlockCodes, schem.ItemCodes, 0, false);
                var now = new TreeAttribute();
                be.ToTreeAttributes(now);
                return Bare(now);
            }
            catch { return null; }
        }
    }
}
