using System;
using System.Reflection;
using Vintagestory.API.Common;

namespace Vawe
{
    /// <summary>
    /// The game doesn't look at the light of a chunk that holds nothing but air: whatever borders on one is drawn as if in full
    /// daylight (ClientWorldMap.GetNeighbouringChunks, game 1.22.7 and 1.22.8). In the open that is right. In a closed hall so big
    /// that a whole chunk of 32 x 32 x 32 fits inside, one piece of wall or floor stood in the sun, whatever its light said.
    ///
    /// The game calls a chunk empty when no cell points into its list of blocks. So one cell of such a chunk is pointed at a second
    /// entry that is air as well. No block is there, nothing else changes, and it is saved like any other chunk, also without VAWE.
    /// </summary>
    static class AirMark
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        static bool tried;
        static FieldInfo blocksField, poolField, bitsField, paletteField, countField;
        static MethodInfo populate;

        /// <summary>Why it can't be done with this game version, or null.</summary>
        public static string Problem { get; private set; }

        /// <summary>For a chunk of air only. True when it was marked just now, false when it already was or can't be.</summary>
        public static bool Set(IWorldChunk chunk)
        {
            var data = chunk.Data;
            if (data == null || !Find(data)) return false;
            var layer = blocksField.GetValue(data);
            if (layer != null && paletteField.GetValue(layer) is int[] && bitsField.GetValue(layer) is int[][] had && had[0] != null && (had[0][0] & 1) != 0) return false;
            // A new list, finished before it is put in place: other threads may be reading the old one
            var fresh = Activator.CreateInstance(blocksField.FieldType, poolField.GetValue(data));
            populate.Invoke(fresh, null);
            countField.SetValue(fresh, 2);
            ((int[][])bitsField.GetValue(fresh))[0][0] |= 1;
            blocksField.SetValue(data, fresh);
            return true;
        }

        static bool Find(object data)
        {
            if (tried) return Problem == null;
            tried = true;
            try
            {
                for (var t = data.GetType(); t != null && (blocksField == null || poolField == null); t = t.BaseType)
                {
                    blocksField ??= t.GetField("blocksLayer", All);
                    poolField ??= t.GetField("pool", All);
                }
                for (var t = blocksField?.FieldType; t != null; t = t.BaseType)
                {
                    bitsField ??= t.GetField("dataBits", All);
                    paletteField ??= t.GetField("palette", All);
                    countField ??= t.GetField("paletteCount", All);
                    populate ??= t.GetMethod("PopulateWithAir", All, null, Type.EmptyTypes, null);
                }
                if (poolField == null || bitsField == null || paletteField == null || countField == null || populate == null) Problem = "the game's chunk storage has changed";
            }
            catch (Exception e) { Problem = e.Message; }
            return Problem == null;
        }
    }
}
