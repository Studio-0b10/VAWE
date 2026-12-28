using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Works out the light of a tile of chunk columns from its blocks alone, by the game's own rules, and writes it.
    ///
    /// Why not the game's FullRelight: it takes in whatever light the chunks next to its box hold at that moment. After a big paste
    /// that is still the daylight from before the paste, which then ran back into closed halls and stayed. It also leaves the ground
    /// far below a new roof lit, and it computes a wrong position for every lamp, so all lamps in the box went dark (game 1.22.7, 1.22.8).
    ///
    /// Here nothing old is read. The tile is worked out together with one chunk column all round, over the full height of the world;
    /// light reaches at most 31 blocks, so nothing further away can matter. The columns around the tile get light that shines out of
    /// it, and lose daylight only as far as it is certain (see Border).
    /// Runs on VAWE's lighting thread while LightGuard keeps the game's own lighting asleep. Not for use by two threads at once.
    /// </summary>
    public class LightPass
    {
        const int CS = 32, Volume = CS * CS * CS;
        const int MaxLight = 31;
        /// <summary>More lamps than this in one tile: their colours are no longer mixed where they meet, the brightest one counts.</summary>
        const int MaxMixedLamps = 20000;

        readonly ICoreServerAPI sapi;
        readonly IBlockAccessor reader;
        readonly bool[] asksAbsorb, asksLight; // blocks that answer for themselves (chiseled blocks, lanterns): ask them, others have one fixed value
        readonly int sun;

        // The work area: X * Z columns, H high, index (y * Z + z) * X + x. Kept from tile to tile.
        int X, Z, H;
        byte[] absorb = Array.Empty<byte>(), day = Array.Empty<byte>(), glow = Array.Empty<byte>(), tint = Array.Empty<byte>();
        readonly Bucket[] buckets = new Bucket[MaxLight + 1];
        bool[] air = Array.Empty<bool>(); // chunks without a single block, index (j * nz + k) * nx + i
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly int[] seen = new int[63 * 63 * 63];
        int seenRound;
        int[] walk = new int[4096];

        struct Lamp { public int At; public byte Hue, Sat, Level; }

        /// <summary>A growing list of cells waiting at one light level.</summary>
        class Bucket
        {
            public int[] Items = new int[1024];
            public int Count;
            public void Add(int i) { if (Count == Items.Length) Array.Resize(ref Items, Count * 2); Items[Count++] = i; }
        }

        public LightPass(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            reader = sapi.World.GetBlockAccessor(false, false, false);
            sun = Math.Min(MaxLight, sapi.World.SunBrightness);
            var blocks = sapi.World.Blocks;
            asksAbsorb = new bool[blocks.Count];
            asksLight = new bool[blocks.Count];
            var byType = new Dictionary<Type, (bool absorb, bool light)>();
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i] == null) continue;
                var type = blocks[i].GetType();
                if (!byType.TryGetValue(type, out var asks))
                    byType[type] = asks = (Overrides(type, "GetLightAbsorption", typeof(IWorldChunk), typeof(BlockPos)), Overrides(type, "GetLightHsv", typeof(IBlockAccessor), typeof(BlockPos), typeof(ItemStack)));
                asksAbsorb[i] = asks.absorb;
                asksLight[i] = asks.light || blocks[i].LightHsv[2] > 0;
            }
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new Bucket();
        }

        static bool Overrides(Type type, string name, params Type[] args)
        {
            var m = type.GetMethod(name, args);
            return m == null || m.DeclaringType != typeof(Block) && m.DeclaringType != typeof(CollectibleObject);
        }

        /// <summary>Lights the chunk columns cx1..cx2, cz1..cz2 of one dimension. Returns the chunks whose light changed (y = the internal chunk y).</summary>
        public List<Vec3i> Run(int cx1, int cz1, int cx2, int cz2, int dim)
        {
            int mapX = Dims.Width(dim * Dims.Boundary, sapi.WorldManager.MapSizeX) / CS, mapZ = Dims.Width(dim * Dims.Boundary, sapi.WorldManager.MapSizeZ) / CS;
            int high = sapi.WorldManager.MapSizeY / CS, baseY = dim * Dims.Boundary / CS;
            int ax = Math.Max(0, cx1 - 1), az = Math.Max(0, cz1 - 1), bx = Math.Min(mapX - 1, cx2 + 1), bz = Math.Min(mapZ - 1, cz2 + 1);
            int nx = bx - ax + 1, nz = bz - az + 1;
            X = nx * CS; Z = nz * CS;

            // A column with a chunk missing isn't loaded (or not made yet): no light comes from there, and none is written there
            var chunks = new IWorldChunk[nx, nz][];
            bool whole = true;
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    var column = new IWorldChunk[high];
                    for (int j = 0; j < high && column != null; j++)
                    {
                        column[j] = sapi.WorldManager.GetChunk(ax + i, baseY + j, az + k);
                        if (column[j] == null || column[j].Disposed) column = null;
                    }
                    chunks[i, k] = column;
                    whole &= column != null;
                }

            ReadBlocks(chunks, nx, nz, high, ax, az, dim);
            Daylight(chunks);
            Flood(day, null);
            Lamplight();
            var mixed = MixColours(cx1 - ax, cz1 - az, cx2 - ax, cz2 - az);

            var changed = new List<Vec3i>();
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    if (chunks[i, k] == null) continue;
                    bool mine = ax + i >= cx1 && ax + i <= cx2 && az + k >= cz1 && az + k <= cz2;
                    for (int j = 0; j < high; j++)
                    {
                        var chunk = chunks[i, k][j];
                        if (chunk.Disposed) continue;
                        bool diff = mine ? WriteTile(chunk, i, j, k, mixed) : j * CS < H && WriteBorder(chunk, i, j, k, (cx1 - ax) * CS, (cz1 - az) * CS, (cx2 - ax + 1) * CS, (cz2 - az + 1) * CS, whole);
                        // A chunk of air that isn't in full daylight has to say so, or the walls next to it are drawn as if they stood in the sun
                        if (j * CS < H && air[(j * nz + k) * nx + i] && (mine || diff) && !Sunny(chunk)) diff |= AirMark.Set(chunk);
                        if (!diff) continue;
                        // The game may have packed this chunk to send it while it was being written, and would then keep that half-written
                        // copy. Unpack says once more that there is something new in it.
                        chunk.Unpack();
                        chunk.MarkModified();
                        changed.Add(new Vec3i(ax + i, baseY + j, az + k));
                    }
                }
            return changed;
        }

        /// <summary>Give the memory back (about 80 MB in a world 800 high) once a lighting job is over. Only while no tile is being worked on.</summary>
        public void Rest()
        {
            absorb = day = glow = tint = Array.Empty<byte>();
            walk = new int[4096];
            foreach (var b in buckets) { b.Items = new int[1024]; b.Count = 0; }
            lamps.Clear(); lamps.TrimExcess();
        }

        /// <summary>How much light each block takes, and where the lamps are.</summary>
        void ReadBlocks(IWorldChunk[,][] chunks, int nx, int nz, int high, int ax, int az, int dim)
        {
            // Everything above the highest block is open sky; one chunk more, for lamplight that shines up there
            var blocks = sapi.World.Blocks;
            int top = -1;
            for (int j = high - 1; j >= 0 && top < 0; j--)
                for (int i = 0; i < nx && top < 0; i++)
                    for (int k = 0; k < nz && top < 0; k++)
                        if (chunks[i, k] != null && HasBlocks(chunks[i, k][j])) top = j;
            H = Math.Min(high, top + 2) * CS;
            int size = X * Z * H;
            if (absorb.Length < size) { absorb = new byte[size]; day = new byte[size]; glow = new byte[size]; tint = new byte[size]; }
            else { Array.Clear(absorb, 0, size); Array.Clear(day, 0, size); Array.Clear(glow, 0, size); Array.Clear(tint, 0, size); }
            air = new bool[nx * nz * (H / CS)];
            lamps.Clear();
            foreach (var b in buckets) b.Count = 0; // left over if a tile broke off

            var pos = new BlockPos(0, 0, 0, dim);
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    if (chunks[i, k] == null) { Shut(i, k); continue; }
                    for (int j = 0; j < H / CS; j++)
                    {
                        var chunk = chunks[i, k][j];
                        chunk.Unpack();
                        var data = chunk.Data;
                        HashSet<int> lit = null;
                        bool blocksHere = false;
                        for (int n = 0; n < Volume; n++)
                        {
                            int solid = data.GetBlockId(n, BlockLayersAccess.SolidBlocks), fluid = data.GetBlockId(n, BlockLayersAccess.Fluid);
                            if ((solid | fluid) == 0) continue;
                            blocksHere = true;
                            int x = n % CS, z = n / CS % CS, y = n / (CS * CS);
                            int at = ((j * CS + y) * Z + k * CS + z) * X + i * CS + x;
                            int takes = fluid == 0 ? 0 : blocks[fluid].LightAbsorption;
                            if (solid != 0) takes = Math.Max(takes, asksAbsorb[solid] ? blocks[solid].GetLightAbsorption(chunk, pos.Set((ax + i) * CS + x, j * CS + y, (az + k) * CS + z)) : blocks[solid].LightAbsorption);
                            absorb[at] = (byte)Math.Clamp(takes, 0, 32);
                            int lamp = solid != 0 ? solid : fluid;
                            if (!asksLight[lamp]) continue;
                            var hsv = blocks[lamp].GetLightHsv(reader, pos.Set((ax + i) * CS + x, j * CS + y, (az + k) * CS + z));
                            if (hsv == null || hsv.Length < 3 || hsv[2] == 0) continue;
                            lamps.Add(new Lamp { At = at, Hue = hsv[0], Sat = hsv[1], Level = Math.Min(hsv[2], (byte)MaxLight) });
                            (lit ??= new HashSet<int>()).Add(n);
                        }
                        air[(j * nz + k) * nx + i] = !blocksHere;
                        // The game keeps a list of each chunk's lamps and mixes their light from it when something changes near them.
                        // Blocks placed without lighting aren't on it yet.
                        if (lit != null ? chunk.LightPositions == null || !lit.SetEquals(chunk.LightPositions) : chunk.LightPositions is { Count: > 0 })
                            chunk.LightPositions = lit ?? new HashSet<int>();
                    }
                }
        }

        static bool HasBlocks(IWorldChunk chunk)
        {
            chunk.Unpack();
            var data = chunk.Data;
            for (int n = 0; n < Volume; n++) if (data.GetBlockId(n, BlockLayersAccess.MostSolid) != 0 || data.GetBlockId(n, BlockLayersAccess.Fluid) != 0) return true;
            return false;
        }

        /// <summary>Full daylight in every cell, and no lamplight.</summary>
        bool Sunny(IWorldChunk chunk)
        {
            var light = chunk.Lighting;
            for (int n = 0; n < Volume; n++) if (light.GetSunlight(n) != sun || light.GetBlocklight(n) != 0) return false;
            return true;
        }

        /// <summary>A column that isn't loaded lets nothing through.</summary>
        void Shut(int i, int k)
        {
            for (int y = 0; y < H; y++) for (int z = k * CS; z < k * CS + CS; z++) Array.Fill(absorb, (byte)32, (y * Z + z) * X + i * CS, CS);
        }

        /// <summary>Straight down from the sky, each block takes its share. Then the edges of the light are queued for Flood.</summary>
        void Daylight(IWorldChunk[,][] chunks)
        {
            int layer = X * Z;
            for (int z = 0; z < Z; z++)
                for (int x = 0; x < X; x++)
                {
                    if (chunks[x / CS, z / CS] == null) continue;
                    int light = sun;
                    for (int at = (H - 1) * layer + z * X + x; at >= 0; at -= layer)
                    {
                        day[at] = (byte)light;
                        if (absorb[at] > light) break;
                        light -= absorb[at];
                    }
                }
            for (int y = 0; y < H; y++)
                for (int z = 0; z < Z; z++)
                {
                    int at = (y * Z + z) * X;
                    for (int x = 0; x < X; x++, at++)
                    {
                        int next = day[at] - absorb[at] - 1;
                        if (next <= 0) continue;
                        if (x > 0 && day[at - 1] < next || x < X - 1 && day[at + 1] < next || z > 0 && day[at - X] < next || z < Z - 1 && day[at + X] < next) buckets[day[at]].Add(at);
                    }
                }
        }

        /// <summary>Spreads what is queued, brightest first: one less for each block of the way, and what the block itself takes. colours: carried along.</summary>
        void Flood(byte[] light, byte[] colours)
        {
            int layer = X * Z;
            for (int level = MaxLight; level > 0; level--)
            {
                var b = buckets[level];
                for (int n = 0; n < b.Count; n++) // new cells only ever land in lower buckets
                {
                    int at = b.Items[n];
                    if (light[at] != level) continue;
                    int next = level - absorb[at] - 1;
                    if (next <= 0) continue;
                    int x = at % X, z = at / X % Z, y = at / layer;
                    if (x > 0) To(at - 1);
                    if (x < X - 1) To(at + 1);
                    if (z > 0) To(at - X);
                    if (z < Z - 1) To(at + X);
                    if (y > 0) To(at - layer);
                    if (y < H - 1) To(at + layer);

                    void To(int to)
                    {
                        if (light[to] >= next) return;
                        light[to] = (byte)next;
                        if (colours != null) colours[to] = colours[at];
                        buckets[next].Add(to);
                    }
                }
                b.Count = 0;
            }
        }

        void Lamplight()
        {
            if (lamps.Count == 0) return;
            foreach (var l in lamps)
            {
                if (glow[l.At] >= l.Level) continue;
                glow[l.At] = l.Level;
                tint[l.At] = (byte)(l.Hue & 63);
                buckets[l.Level].Add(l.At);
            }
            sats.Clear();
            foreach (var l in lamps) sats[(byte)(l.Hue & 63)] = l.Sat;
            Flood(glow, tint);
        }

        readonly Dictionary<byte, byte> sats = new Dictionary<byte, byte>(); // a hue's saturation (lamps of one hue nearly always share it)

        /// <summary>
        /// Where the light of differently coloured lamps meets, the game mixes the colours by strength. Per chunk of the tile, for each cell:
        /// red, green, blue and the sum of the strengths. Null when there is one colour only.
        /// </summary>
        Dictionary<(int, int, int), float[]> MixColours(int i1, int k1, int i2, int k2)
        {
            if (lamps.Count < 2 || lamps.Count > MaxMixedLamps) return null;
            bool same = true;
            foreach (var l in lamps) if (l.Hue != lamps[0].Hue || l.Sat != lamps[0].Sat) { same = false; break; }
            if (same) return null;

            var mixed = new Dictionary<(int, int, int), float[]>();
            int layer = X * Z;
            foreach (var l in lamps)
            {
                int lx = l.At % X, lz = l.At / X % Z, ly = l.At / layer;
                int round = ++seenRound, head = 0, tail = 0;
                Visit(lx, ly, lz, l.Level);
                while (head < tail)
                {
                    int at = walk[head++], level = walk[head++];
                    int next = level - absorb[at] - 1;
                    if (next <= 0) continue;
                    int x = at % X, z = at / X % Z, y = at / layer;
                    Visit(x - 1, y, z, next); Visit(x + 1, y, z, next); Visit(x, y - 1, z, next); Visit(x, y + 1, z, next); Visit(x, y, z - 1, next); Visit(x, y, z + 1, next);
                }

                void Visit(int x, int y, int z, int level)
                {
                    if (x < 0 || y < 0 || z < 0 || x >= X || y >= H || z >= Z) return;
                    int s = ((y - ly + 31) * 63 + z - lz + 31) * 63 + x - lx + 31;
                    if (seen[s] == round) return;
                    seen[s] = round;
                    if (tail + 2 > walk.Length) Array.Resize(ref walk, walk.Length * 2);
                    walk[tail++] = (y * Z + z) * X + x; walk[tail++] = level;
                    int i = x / CS, k = z / CS;
                    if (i < i1 || i > i2 || k < k1 || k > k2) return;
                    if (!mixed.TryGetValue((i, y / CS, k), out var sum)) mixed[(i, y / CS, k)] = sum = new float[Volume * 4];
                    int n = ((y % CS * CS + z % CS) * CS + x % CS) * 4;
                    int rgb = ColorUtil.HsvToRgb(l.Hue * 4, l.Sat * 32, level * 8);
                    sum[n] += (rgb >> 16 & 0xFF) * level; sum[n + 1] += (rgb >> 8 & 0xFF) * level; sum[n + 2] += (rgb & 0xFF) * level; sum[n + 3] += level;
                }
            }
            return mixed;
        }

        /// <summary>A chunk of the tile itself: write what differs. True when any light level did.</summary>
        bool WriteTile(IWorldChunk chunk, int i, int j, int k, Dictionary<(int, int, int), float[]> mixed)
        {
            chunk.Unpack();
            var light = chunk.Lighting;
            bool diff = false, lost = false, sky = j * CS >= H;
            float[] sum = null;
            if (!sky) mixed?.TryGetValue((i, j, k), out sum);
            for (int n = 0; n < Volume; n++)
            {
                int wantDay = sun, wantGlow = 0, at = 0;
                if (!sky) { at = ((j * CS + n / (CS * CS)) * Z + k * CS + n / CS % CS) * X + i * CS + n % CS; wantDay = day[at]; wantGlow = glow[at]; }
                if (light.GetSunlight(n) != wantDay) { light.SetSunlight(n, wantDay); diff = true; }
                bool other = light.GetBlocklight(n) != wantGlow;
                diff |= other;
                if (wantGlow > 0) light.SetBlocklight(n, sum == null ? Code(at) : Code(wantGlow, sum, n * 4)); // the colour can differ when the level doesn't
                else if (other) light.SetBlocklight(n, 0);
                if (diff && wantDay == 0 && wantGlow == 0) lost |= light.GetSunlight(n) != 0 || light.GetBlocklight(n) != 0;
            }
            if (lost)
            {
                for (int n = 0; n < Volume; n++)
                {
                    int at = sky ? 0 : ((j * CS + n / (CS * CS)) * Z + k * CS + n / CS % CS) * X + i * CS + n % CS;
                    fresh[n] = sky ? sun : day[at] | (glow[at] == 0 ? 0 : sum == null ? Code(at) : Code(glow[at], sum, n * 4));
                }
                Rewrite(light);
            }
            return diff;
        }

        readonly int[] fresh = new int[Volume]; // one chunk's light, sunlight and lamplight together, as the game stores it

        /// <summary>
        /// The game stores a chunk's light as numbers into a list of the values in use. When many lamps fill that list (over 128 values),
        /// it throws out unused values, "no light" too if no cell is dark at that moment. From then on every cell set to dark gets some
        /// other value instead. A new list, which starts with everything dark, never loses it: here only the lit cells are written.
        /// </summary>
        void Rewrite(IChunkLight light)
        {
            light.ClearLight();
            for (int n = 0; n < Volume; n++)
            {
                if ((fresh[n] & 31) != 0) light.SetSunlight(n, fresh[n] & 31);
                if (fresh[n] >> 5 != 0) light.SetBlocklight(n, fresh[n] & ~31);
            }
        }

        int Code(int at) => glow[at] << 5 | tint[at] << 10 | (sats.TryGetValue(tint[at], out byte s) ? s : 0) << 16;

        /// <summary>The game's own sum for mixed colours.</summary>
        static int Code(int level, float[] sum, int n)
        {
            float all = sum[n + 3];
            int hsv = ColorUtil.Rgb2Hsv(.5f + sum[n] / all, .5f + sum[n + 1] / all, .5f + sum[n + 2] / all);
            int hue = Math.Min((int)((hsv & 0xFF) / 4f + .5f), ColorUtil.HueQuantities - 1), sat = Math.Min((int)((hsv >> 8 & 0xFF) / 32f + .5f), ColorUtil.SatQuantities - 1);
            return level << 5 | hue << 10 | sat << 16;
        }

        /// <summary>
        /// A chunk around the tile. What was worked out here lacks light from further out, so it is never too bright: brighter light is
        /// always right to write. Daylight that is too bright is only taken away where daylight from beyond this column can't reach.
        /// </summary>
        bool WriteBorder(IWorldChunk chunk, int i, int j, int k, int x1, int z1, int x2, int z2, bool whole)
        {
            chunk.Unpack();
            var light = chunk.Lighting;
            bool diff = false, lost = false;
            int sure = whole ? CS - sun : 0;
            Array.Fill(fresh, -1);
            for (int n = 0; n < Volume; n++)
            {
                int x = i * CS + n % CS, z = k * CS + n / CS % CS;
                int off = Math.Max(Math.Max(x1 - x, x - x2 + 1), Math.Max(z1 - z, z - z2 + 1));
                if (off > MaxLight) continue;
                int at = ((j * CS + n / (CS * CS)) * Z + z) * X + x;
                int was = light.GetSunlight(n);
                bool sunlight = day[at] > was || day[at] < was && off <= sure, lamplight = glow[at] > light.GetBlocklight(n);
                if (!sunlight && !lamplight) continue;
                int want = chunk.Unpack_AndReadLight(n, out int sat) | sat << 16;
                if (sunlight) { want = want & ~31 | day[at]; light.SetSunlight(n, day[at]); }
                if (lamplight) { want = want & 31 | Code(at); light.SetBlocklight(n, Code(at)); }
                fresh[n] = want;
                lost |= want == 0 && (light.GetSunlight(n) != 0 || light.GetBlocklight(n) != 0);
                diff = true;
            }
            if (lost)
            {
                for (int n = 0; n < Volume; n++) if (fresh[n] < 0) fresh[n] = chunk.Unpack_AndReadLight(n, out int sat) | sat << 16;
                Rewrite(light);
            }
            return diff;
        }
    }
}
