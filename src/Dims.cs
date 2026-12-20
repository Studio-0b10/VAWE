using Vintagestory.API.MathTools;

namespace Vawe
{
    /// <summary>
    /// Other worlds on the same save (the game's dimensions, used by Manifold and mods built on it such as DonJon's Realms).
    /// The game keeps dimension d at block heights d * 32768 and up ("internal" y). VAWE does all its sums in that internal y,
    /// so a job knows which world it is in from its own numbers, and converts back only where it talks to the game.
    /// Dimension 0 (the main world) is unchanged.
    /// </summary>
    public static class Dims
    {
        public const int Boundary = BlockPos.DimensionBoundary; // 32768

        /// <summary>The dimension an internal y lies in.</summary>
        public static int Of(int y) => y >= Boundary ? y / Boundary : 0;
        /// <summary>The internal y of block layer 0 of that dimension.</summary>
        public static int Base(int y) => Of(y) * Boundary;
        /// <summary>The y a player sees (0 at the world's floor), whatever the dimension.</summary>
        public static int Local(int y) => y - Base(y);

        /// <summary>VAWE's form: dimension folded into Y (internal y), dimension field 0. Safe to do sums on.</summary>
        public static BlockPos Flat(BlockPos p) => p == null ? null : new BlockPos(p.X, p.InternalY, p.Z, 0);
        /// <summary>The game's form (Y as seen, dimension set), for anything the game looks up by position (block entities, decor, creatures).</summary>
        public static BlockPos Real(BlockPos p) => p == null ? null : new BlockPos(p.X, p.InternalY, p.Z);

        /// <summary>A chunk column of one dimension. Main world keys are the same numbers VAWE always used (saved queues still read).</summary>
        public static long ColKey(int cx, int cz, int dim) => ((long)(cx + (dim << 20)) << 32) | (uint)cz;
        public static (int cx, int cz, int dim) FromColKey(long key) { int hi = (int)(key >> 32); return (hi & 0xFFFFF, (int)(uint)key, hi >> 20); }
    }
}
