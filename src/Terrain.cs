using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>The // commands that look at what is there before they change it: overlay, hollow, naturalize, smooth, water and snow
    /// tools, regen, and lines. Each works its blocks out as a plan (SlashEngine.cs) and then goes in like any other edit.</summary>
    public partial class VaweSystem
    {
        void AddTerrainCommands()
        {
            Add("smooth", "[times] [mask]", "Smooth the ground in the selection.", "", OnSmooth);
            Add("naturalize", "", "Grass on top, 3 layers of dirt, rock below.", "", (a, w) => OnSelected(a, "naturalize", "Naturalized", PlanNaturalize));
            Add("drain", "<radius>", "Take away the water or lava you stand at.", "", (a, w) => Around(a, w[0], "drain", "Drained", PlanDrain));
            Add("fixwater", "<radius>", "Level the water you stand at.", "", (a, w) => Around(a, w[0], "fixwater", "Water levelled", (j, at, r) => PlanFixLiquid(j, at, r, false)));
            Add("fixlava", "<radius>", "Level the lava you stand at.", "", (a, w) => Around(a, w[0], "fixlava", "Lava levelled", (j, at, r) => PlanFixLiquid(j, at, r, true)));
            Add("fill", "<pattern> <radius> [depth]", "Fill the hole you stand in, straight down.", "", (a, w) => OnFillHole(a, w, false));
            Add("fillr", "<pattern> <radius> [depth]", "Fill the hole you stand in, under overhangs too.", "", (a, w) => OnFillHole(a, w, true));
            Add("snow", "[-s] [radius] [height]", "Cover the ground around you with snow, freeze water. -s piles it up.", "s", (a, w) => OnWeather(a, w, true));
            Add("thaw", "[radius] [height]", "Melt snow and ice around you.", "", (a, w) => OnWeather(a, w, false));
            Add("regen", "[-o]", "Bring the selection back to how the world made it. Mined ore and felled trees stay gone unless you add -o.", "o", OnRegen);
        }

        /// <summary>Queues an edit that is worked out when its turn comes.</summary>
        TextCommandResult Planned(TextCommandCallingArgs a, string label, string done, System.Func<Job, IEnumerable<bool>> plan)
        {
            string err = QueueLimitError(a);
            if (err != null) return No(err);
            int first = nextJobId;
            QueuePlan(a, label, plan).DoneText = done;
            return Queued(first);
        }

        TextCommandResult OnSelected(TextCommandCallingArgs a, string label, string done, System.Func<Job, Region, IEnumerable<bool>> plan)
        {
            var r = SelectedRegion(Uid(a));
            if (r == null) return No(MarkFirst);
            string err = BlockLimitError(Unlimited(a.Caller), r.BoxVolume, "That area");
            return err != null ? No(err) : Planned(a, label, done, j => plan(j, r));
        }

        TextCommandResult Around(TextCommandCallingArgs a, string radius, string label, string done, System.Func<Job, BlockPos, double, IEnumerable<bool>> plan)
        {
            if (!double.TryParse(radius, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) || !(r >= 0)) return null;
            string err = RadiusError(a, r);
            if (err != null) return No(err);
            var at = FeetOrSelection(a);
            return at == null ? No(MarkFirst) : Planned(a, label, done, j => plan(j, at, r));
        }

        string RadiusError(TextCommandCallingArgs a, double r)
        {
            int most = Unlimited(a.Caller) ? 256 : 64;
            return r <= most ? null : $"The radius can be at most {most}.";
        }

        /// <summary>The parts of an area chunk column by chunk column, so only one has to be loaded at a time.</summary>
        IEnumerable<(int x1, int z1, int x2, int z2)> Columns(Region r)
        {
            for (int cx = Math.Max(0, r.Min.X) / CS; cx <= r.Max.X / CS; cx++)
                for (int cz = Math.Max(0, r.Min.Z) / CS; cz <= r.Max.Z / CS; cz++)
                    yield return (Math.Max(r.Min.X, cx * CS), Math.Max(r.Min.Z, cz * CS), Math.Min(r.Max.X, cx * CS + CS - 1), Math.Min(r.Max.Z, cz * CS + CS - 1));
        }

        Block BlockNamed(params string[] codes) => codes.Select(ByCode).FirstOrDefault(b => b != null);

        // ------------------------------------------------------------------ what counts as ground

        static bool IsPlantLike(Block b) => b.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves || IsSnowLayer(b);
        static bool IsSnowLayer(Block b) => b.Code != null && b.Code.Path.StartsWith("snowlayer");
        static bool IsGrownLog(Block b) => b.Code != null && b.Code.Path.StartsWith("log-grown");
        static bool IsGrown(Block b) => b.Code != null && (IsGrownLog(b) || b.BlockMaterial == EnumBlockMaterial.Leaves || b.Code.Path.StartsWith("bamboo-"));

        /// <summary>Solid ground: anything but air, plants, leaves, tree trunks and snow cover.</summary>
        static bool IsGround(Block b) => b.BlockId != 0 && !IsPlantLike(b) && !IsGrownLog(b);

        // ------------------------------------------------------------------ overlay, naturalize, center, hollow

        TextCommandResult OnOverlay(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count != 1) return null;
            var p = Pattern(a, w[0], out var err);
            return p == null ? err : OnSelected(a, "overlay", "Overlaid with " + Short(p), (j, r) => PlanOverlay(j, r, BlockPattern.Parse(sapi.World, p, out _)));
        }

        IEnumerable<bool> PlanOverlay(Job job, Region r, BlockPattern pattern)
        {
            foreach (var (x1, z1, x2, z2) in Columns(r))
            {
                while (!AreaReady(x1, z1, x2, z2, r.Min.Y)) yield return false;
                for (int x = x1; x <= x2; x++)
                {
                    for (int z = z1; z <= z2; z++)
                        for (int y = r.Max.Y; y >= r.Min.Y; y--)
                        {
                            if (!r.Contains(x, y, z) || !IsGround(SolidAt(x, y, z))) continue;
                            if (!IsGround(SolidAt(x, y + 1, z)) && FluidAt(x, y + 1, z).BlockId == 0) Plan(job, x, y + 1, z, pattern.Pick(job.Rand));
                            break;
                        }
                    yield return true;
                }
            }
        }

        IEnumerable<bool> PlanNaturalize(Job job, Region r)
        {
            var grass = BlockNamed("soil-medium-normal"); var dirt = BlockNamed("soil-medium-none"); var plain = BlockNamed("rock-granite");
            if (grass == null || dirt == null || plain == null) { job.PlanError = "This game has no soil or rock blocks VAWE knows."; yield break; }
            foreach (var (x1, z1, x2, z2) in Columns(r))
            {
                while (!AreaReady(x1, z1, x2, z2, r.Min.Y)) yield return false;
                var rocks = Dims.Of(r.Min.Y) == 0 ? sapi.WorldManager.GetMapChunk(x1 / CS, z1 / CS)?.TopRockIdMap : null;
                for (int x = x1; x <= x2; x++)
                {
                    for (int z = z1; z <= z2; z++)
                    {
                        int id = rocks != null && rocks.Length == CS * CS ? rocks[z % CS * CS + x % CS] : 0;
                        var rock = id > 0 ? sapi.World.GetBlock(id) ?? plain : plain;
                        int depth = -1;
                        for (int y = r.Max.Y; y >= r.Min.Y; y--)
                        {
                            if (!r.Contains(x, y, z)) continue;
                            var b = SolidAt(x, y, z);
                            bool natural = b.BlockId != 0 && (b.Code.Path.StartsWith("soil-") || b.Code.Path.StartsWith("rock-") || b.Code.Path.StartsWith("forestfloor"));
                            if (depth < 0 && !IsGround(b)) continue; // not at the ground yet
                            depth++;
                            if (natural) Plan(job, x, y, z, (depth == 0 ? grass : depth <= 3 ? dirt : rock).BlockId, -1);
                        }
                    }
                    yield return true;
                }
            }
        }

        TextCommandResult OnCenter(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count != 1) return null;
            var p = Pattern(a, w[0], out var err);
            return p == null ? err : OnSelected(a, "center", "Centre set to " + Short(p), (j, r) => PlanCenter(j, r, BlockPattern.Parse(sapi.World, p, out _)));
        }

        /// <summary>One block, or two each way where the selection has an even number.</summary>
        IEnumerable<bool> PlanCenter(Job job, Region r, BlockPattern pattern)
        {
            for (int x = (r.Min.X + r.Max.X) / 2; x <= (r.Min.X + r.Max.X + 1) / 2; x++)
                for (int y = (r.Min.Y + r.Max.Y) / 2; y <= (r.Min.Y + r.Max.Y + 1) / 2; y++)
                    for (int z = (r.Min.Z + r.Max.Z) / 2; z <= (r.Min.Z + r.Max.Z + 1) / 2; z++) Plan(job, x, y, z, pattern.Pick(job.Rand));
            yield return true;
        }

        TextCommandResult OnHollow(TextCommandCallingArgs a, SlashArgs w)
        {
            int t = 0;
            if (w.Count > 2 || w.Count > 0 && (!Int(w[0], out t) || t < 0)) return null;
            TextCommandResult err = null;
            string p = w.Count > 1 ? Pattern(a, w[1], out err) : "air";
            if (p == null) return err;
            var r = SelectedRegion(Uid(a));
            if (r != null && r.BoxVolume > 30000000) return No("That area is too big for //hollow (30 million blocks).");
            return OnSelected(a, "hollow", "Hollowed", (j, q) => PlanHollow(j, q, t, BlockPattern.Parse(sapi.World, p, out _)));
        }

        /// <summary>WorldEdit's way: air that reaches the edge of the selection is outside. The outermost "thickness" layers (at least one) stay.</summary>
        IEnumerable<bool> PlanHollow(Job job, Region r, int thickness, BlockPattern pattern)
        {
            while (!AreaReady(r.Min.X, r.Min.Z, r.Max.X, r.Max.Z, r.Min.Y)) yield return false;
            int w = r.W, h = r.H, l = r.L;
            var outside = new bool[(long)w * h * l];
            int At(int x, int y, int z) => (y * l + z) * w + x;
            var open = new Queue<int>();
            bool Open(int x, int y, int z) { var b = SolidAt(r.Min.X + x, r.Min.Y + y, r.Min.Z + z); return b.BlockId == 0 || b.CollisionBoxes == null || b.CollisionBoxes.Length == 0; }
            bool Edge(int x, int y, int z) => x == 0 || y == 0 || z == 0 || x == w - 1 || y == h - 1 || z == l - 1 || r.Kind != RegionKind.Box
                && (!r.Contains(r.Min.X + x - 1, r.Min.Y + y, r.Min.Z + z) || !r.Contains(r.Min.X + x + 1, r.Min.Y + y, r.Min.Z + z) || !r.Contains(r.Min.X + x, r.Min.Y + y, r.Min.Z + z - 1) || !r.Contains(r.Min.X + x, r.Min.Y + y, r.Min.Z + z + 1));
            for (int y = 0; y < h; y++)
            {
                for (int z = 0; z < l; z++)
                    for (int x = 0; x < w; x++)
                        if (Edge(x, y, z) && r.Contains(r.Min.X + x, r.Min.Y + y, r.Min.Z + z) && Open(x, y, z)) { outside[At(x, y, z)] = true; open.Enqueue(At(x, y, z)); }
                yield return true;
            }
            int n = 0;
            while (open.Count > 0)
            {
                int i = open.Dequeue(), x = i % w, z = i / w % l, y = i / w / l;
                foreach (var f in BlockFacing.ALLFACES)
                {
                    int nx = x + f.Normali.X, ny = y + f.Normali.Y, nz = z + f.Normali.Z;
                    if (nx < 0 || ny < 0 || nz < 0 || nx >= w || ny >= h || nz >= l) continue;
                    int j = At(nx, ny, nz);
                    if (outside[j] || !r.Contains(r.Min.X + nx, r.Min.Y + ny, r.Min.Z + nz) || !Open(nx, ny, nz)) continue;
                    outside[j] = true; open.Enqueue(j);
                }
                if ((++n & 511) == 0) yield return true;
            }
            bool Touches(bool[] set, int x, int y, int z)
            {
                foreach (var f in BlockFacing.ALLFACES)
                {
                    int nx = x + f.Normali.X, ny = y + f.Normali.Y, nz = z + f.Normali.Z;
                    if (nx < 0 || ny < 0 || nz < 0 || nx >= w || ny >= h || nz >= l || !r.Contains(r.Min.X + nx, r.Min.Y + ny, r.Min.Z + nz) || set[At(nx, ny, nz)]) return true;
                }
                return false;
            }
            for (int t = 1; t < thickness; t++)
            {
                var grown = (bool[])outside.Clone();
                for (int y = 0; y < h; y++)
                {
                    for (int z = 0; z < l; z++) for (int x = 0; x < w; x++) if (!grown[At(x, y, z)] && Touches(outside, x, y, z)) grown[At(x, y, z)] = true;
                    yield return true;
                }
                outside = grown;
            }
            for (int y = 0; y < h; y++)
            {
                for (int z = 0; z < l; z++)
                    for (int x = 0; x < w; x++)
                    {
                        if (outside[At(x, y, z)] || !r.Contains(r.Min.X + x, r.Min.Y + y, r.Min.Z + z) || Touches(outside, x, y, z)) continue;
                        var b = pattern.Pick(job.Rand);
                        if (b.Block.BlockId == 0 && SolidAt(r.Min.X + x, r.Min.Y + y, r.Min.Z + z).BlockId == 0) continue;
                        Plan(job, r.Min.X + x, r.Min.Y + y, r.Min.Z + z, b);
                    }
                yield return true;
            }
        }

        // ------------------------------------------------------------------ smooth

        TextCommandResult OnSmooth(TextCommandCallingArgs a, SlashArgs w)
        {
            int n = 1, at = 0;
            if (w.Count > 0 && Int(w[0], out n)) at = 1; else n = 1;
            if (n < 1 || n > 100) return No("1 to 100 times.");
            BlockMask mask = null;
            if (w.Count > at && (mask = MaskOf(a.Caller.Player, string.Join(" ", w.Words.Skip(at)), out string e)) == null) return No(e);
            var r = SelectedRegion(Uid(a));
            if (r != null && (long)r.W * r.L > 1000000) return No("That area is too wide to smooth in one go (at most 1,000,000 columns).");
            return OnSelected(a, "smooth", "Smoothed", (j, q) => PlanSmooth(j, q, n, mask));
        }

        static readonly double[] Gauss = MakeGauss();
        static double[] MakeGauss()
        {
            var k = new double[25]; double sum = 0;
            for (int z = -2; z <= 2; z++) for (int x = -2; x <= 2; x++) sum += k[(z + 2) * 5 + x + 2] = Math.Exp(-(x * x + z * z) / 2.0);
            for (int i = 0; i < 25; i++) k[i] /= sum;
            return k;
        }

        /// <summary>
        /// WorldEdit's height map smoothing: the heights are blurred, then every column is stretched or squeezed to its new
        /// height so its layers stay in order. Plants ride along on top. Blocks with contents are never doubled.
        /// </summary>
        IEnumerable<bool> PlanSmooth(Job job, Region r, int times, BlockMask mask)
        {
            while (!AreaReady(r.Min.X, r.Min.Z, r.Max.X, r.Max.Z, r.Min.Y)) yield return false;
            int w = r.W, l = r.L, lo = r.Min.Y;
            var height = new double[w * l]; // NaN = no ground in this column
            var acc = sapi.World.BlockAccessor;
            for (int z = 0; z < l; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    height[z * w + x] = double.NaN;
                    for (int y = r.Max.Y; y >= lo; y--)
                    {
                        if (!r.Contains(r.Min.X + x, y, r.Min.Z + z)) continue;
                        var b = SolidAt(r.Min.X + x, y, r.Min.Z + z);
                        if (!(mask != null ? mask.Matches(acc, new BlockPos(r.Min.X + x, y, r.Min.Z + z), b) : IsGround(b))) continue;
                        height[z * w + x] = y; break;
                    }
                }
                yield return true;
            }
            var now = height;
            for (int t = 0; t < times; t++)
            {
                var next = new double[now.Length];
                for (int z = 0; z < l; z++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        double own = now[z * w + x], sum = 0;
                        if (double.IsNaN(own)) { next[z * w + x] = own; continue; }
                        for (int k = 0; k < 25; k++)
                        {
                            int nx = Math.Clamp(x + k % 5 - 2, 0, w - 1), nz = Math.Clamp(z + k / 5 - 2, 0, l - 1);
                            double v = now[nz * w + nx];
                            sum += Gauss[k] * (double.IsNaN(v) ? own : v);
                        }
                        next[z * w + x] = sum;
                    }
                    if ((z & 7) == 7) yield return true;
                }
                now = next;
            }
            for (int z = 0; z < l; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (double.IsNaN(height[z * w + x])) continue;
                    MoveColumn(job, r, r.Min.X + x, r.Min.Z + z, (int)height[z * w + x], Math.Min((int)Math.Floor(now[z * w + x] + 0.5), r.Max.Y));
                }
                yield return true;
            }
        }

        void MoveColumn(Job job, Region r, int x, int z, int from, int to)
        {
            if (from == to || to < r.Min.Y) return;
            int lo = r.Min.Y;
            // the block to repeat, never one with contents (a chest under the grass)
            Block Layer(int y) { for (; y > lo; y--) { var b = SolidAt(x, y, z); if (string.IsNullOrEmpty(b.EntityClass)) return b; } return SolidAt(x, lo, z); }
            var top = Layer(from);
            var plants = new List<Block>();
            for (int y = from + 1; y <= from + 3 && y < Dims.Base(y) + sapi.WorldManager.MapSizeY; y++) { var b = SolidAt(x, y, z); if (b.BlockId == 0 || !IsPlantLike(b) || b.BlockMaterial == EnumBlockMaterial.Leaves) break; plants.Add(b); }
            double scale = to == lo ? 0 : (double)(from - lo) / (to - lo);
            for (int y = lo; y < to; y++)
            {
                var here = SolidAt(x, y, z);
                if (!string.IsNullOrEmpty(here.EntityClass)) continue;
                var b = Layer(lo + (int)((y - lo) * scale));
                if (b.BlockId != here.BlockId) Plan(job, x, y, z, b.BlockId, b.BlockId != 0 ? 0 : -1);
            }
            Plan(job, x, to, z, top.BlockId, 0);
            for (int y = to + 1; y <= from + plants.Count; y++) Plan(job, x, y, z, 0, -1);
            for (int i = 0; i < plants.Count; i++) if (SolidAt(x, to + 1 + i, z) is Block b && (b.BlockId == 0 || to + 1 + i <= from + plants.Count)) Plan(job, x, to + 1 + i, z, plants[i].BlockId, -1);
        }

        // ------------------------------------------------------------------ water

        static bool IsWaterLike(Block b) => b.BlockId != 0 && b.IsLiquid() && !b.Code.Path.StartsWith("lava");

        /// <summary>Spreads from the liquid at (or next to) a spot through whatever "goes" says, inside a ball. Calls "visit" for each spot.</summary>
        IEnumerable<bool> Flood(BlockPos at, double radius, System.Func<int, int, int, bool> starts, System.Func<int, int, int, bool> goes, bool rises, Action<int, int, int> visit)
        {
            int R = (int)Math.Ceiling(radius) + 1;
            while (!AreaReady(at.X - R, at.Z - R, at.X + R, at.Z + R, at.Y)) yield return false;
            int lo = Dims.Base(at.Y), hi = lo + sapi.WorldManager.MapSizeY - 1;
            var seen = new HashSet<(int, int, int)>();
            var open = new Queue<(int x, int y, int z)>();
            bool In(int x, int y, int z) => y >= lo && y <= hi && x >= 0 && z >= 0 && Math.Pow(x - at.X, 2) + Math.Pow(y - at.Y, 2) + Math.Pow(z - at.Z, 2) <= radius * radius;
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                        if (In(at.X + dx, at.Y + dy, at.Z + dz) && starts(at.X + dx, at.Y + dy, at.Z + dz) && seen.Add((at.X + dx, at.Y + dy, at.Z + dz))) open.Enqueue((at.X + dx, at.Y + dy, at.Z + dz));
            int n = 0;
            while (open.Count > 0)
            {
                var (x, y, z) = open.Dequeue();
                visit(x, y, z);
                foreach (var f in BlockFacing.ALLFACES)
                {
                    if (!rises && f == BlockFacing.UP) continue;
                    int nx = x + f.Normali.X, ny = y + f.Normali.Y, nz = z + f.Normali.Z;
                    if (In(nx, ny, nz) && !seen.Contains((nx, ny, nz)) && goes(nx, ny, nz)) { seen.Add((nx, ny, nz)); open.Enqueue((nx, ny, nz)); }
                }
                if ((++n & 255) == 0) yield return true;
            }
        }

        IEnumerable<bool> PlanDrain(Job job, BlockPos at, double radius)
        {
            bool Wet(int x, int y, int z) => FluidAt(x, y, z).IsLiquid();
            return Flood(at, radius, Wet, Wet, true, (x, y, z) => Plan(job, x, y, z, -1, 0));
        }

        IEnumerable<bool> PlanFixLiquid(Job job, BlockPos at, double radius, bool lava)
        {
            bool Mine(Block b) => b.BlockId != 0 && b.IsLiquid() && IsWaterLike(b) != lava;
            Block full = null;
            bool Start(int x, int y, int z)
            {
                var b = FluidAt(x, y, z);
                if (!Mine(b)) return false;
                full ??= ByCode(b.Code.Domain + ":" + b.Code.Path.Split('-')[0] + "-still-7") ?? b;
                return true;
            }
            bool Goes(int x, int y, int z) => SolidAt(x, y, z).BlockId == 0 && FluidAt(x, y, z) is Block f && (f.BlockId == 0 || Mine(f)) || Mine(FluidAt(x, y, z));
            return Flood(at, radius, Start, Goes, false, (x, y, z) => { if (FluidAt(x, y, z).BlockId != full.BlockId) Plan(job, x, y, z, -1, full.BlockId); });
        }

        TextCommandResult OnFillHole(TextCommandCallingArgs a, SlashArgs w, bool everywhere)
        {
            int depth = everywhere ? int.MaxValue / 4 : 1;
            if (w.Count is < 2 or > 3 || !double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double radius) || !(radius >= 1) || w.Count == 3 && (!Int(w[2], out depth) || depth < 1)) return null;
            var p = Pattern(a, w[0], out var err);
            if (p == null) return err;
            string e = RadiusError(a, radius);
            if (e != null) return No(e);
            var at = FeetOrSelection(a);
            return at == null ? No(MarkFirst) : Planned(a, "fill", "Filled with " + Short(p), j => PlanFillHole(j, at, radius, depth, everywhere, BlockPattern.Parse(sapi.World, p, out _)));
        }

        /// <summary>From the player's level down: along that level, and below it straight down (//fill) or everywhere the air reaches (//fillr).</summary>
        IEnumerable<bool> PlanFillHole(Job job, BlockPos at, double radius, int depth, bool everywhere, BlockPattern pattern)
        {
            int R = (int)Math.Ceiling(radius);
            while (!AreaReady(at.X - R, at.Z - R, at.X + R, at.Z + R, at.Y)) yield return false;
            int lo = Math.Max(Dims.Base(at.Y), at.Y - depth + 1);
            var seen = new HashSet<(int, int, int)>();
            var open = new Queue<(int x, int y, int z)>();
            void Try(int x, int y, int z)
            {
                if (y < lo || y > at.Y || x < 0 || z < 0 || (double)(x - at.X) * (x - at.X) + (double)(z - at.Z) * (z - at.Z) > radius * radius || everywhere && at.Y - y > radius) return;
                if (seen.Contains((x, y, z)) || IsGround(SolidAt(x, y, z)) || SolidAt(x, y, z).CollisionBoxes?.Length > 0) return;
                seen.Add((x, y, z)); open.Enqueue((x, y, z));
            }
            Try(at.X, at.Y, at.Z);
            int n = 0;
            while (open.Count > 0)
            {
                var (x, y, z) = open.Dequeue();
                Plan(job, x, y, z, pattern.Pick(job.Rand));
                Try(x, y - 1, z);
                if (everywhere || y == at.Y) foreach (var f in BlockFacing.HORIZONTALS) Try(x + f.Normali.X, y, z + f.Normali.Z);
                if (everywhere) Try(x, y + 1, z);
                if ((++n & 255) == 0) yield return true;
            }
        }

        // ------------------------------------------------------------------ snow and ice

        TextCommandResult OnWeather(TextCommandCallingArgs a, SlashArgs w, bool snow)
        {
            double radius = 10; int height = 64;
            if (w.Count > 0 && (!double.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) || !(radius >= 1)) || w.Count > 1 && (!Int(w[1], out height) || height < 1)) return null;
            string e = RadiusError(a, radius);
            if (e != null) return No(e);
            var at = FeetOrSelection(a);
            return at == null ? No(MarkFirst) : Planned(a, snow ? "snow" : "thaw", snow ? "Snowed in" : "Thawed", j => PlanWeather(j, at, radius, height, snow, w.Has('s')));
        }

        IEnumerable<bool> PlanWeather(Job job, BlockPos at, double radius, int height, bool snow, bool pile)
        {
            var thin = BlockNamed("snowlayer-1"); var ice = BlockNamed("lakeice"); var water = BlockNamed("water-still-7");
            int R = (int)Math.Ceiling(radius), lo = Math.Max(Dims.Base(at.Y), at.Y - height), hi = Math.Min(Dims.Base(at.Y) + sapi.WorldManager.MapSizeY - 1, at.Y + height);
            var area = Region.Box(new BlockPos(Math.Max(0, at.X - R), lo, Math.Max(0, at.Z - R), 0), new BlockPos(at.X + R, hi, at.Z + R, 0));
            foreach (var (x1, z1, x2, z2) in Columns(area))
            {
                while (!AreaReady(x1, z1, x2, z2, at.Y)) yield return false;
                for (int x = x1; x <= x2; x++)
                {
                    for (int z = z1; z <= z2; z++)
                    {
                        if ((double)(x - at.X) * (x - at.X) + (double)(z - at.Z) * (z - at.Z) > (radius + 0.5) * (radius + 0.5)) continue;
                        for (int y = hi; y >= lo; y--)
                        {
                            var b = SolidAt(x, y, z);
                            var f = FluidAt(x, y, z);
                            if (b.BlockId == 0 && f.BlockId == 0) continue;
                            if (snow) Snow(job, x, y, z, b, f, thin, ice, pile, hi);
                            else
                            {
                                if (IsSnowLayer(b)) { Plan(job, x, y, z, 0, -1); continue; } // what lies under it can be snowy or frozen too
                                if (b.notSnowCovered != null && b.notSnowCovered != b && b.Code.Path.Contains("snow")) { Plan(job, x, y, z, b.notSnowCovered.BlockId, -1); if (IsPlantLike(b)) continue; }
                                else if (water != null && f.Code.Path is "lakeice") Plan(job, x, y, z, -1, water.BlockId);
                                else if (water != null && b.Code.Path is "lakeice" or "snowblock") Plan(job, x, y, z, 0, b.Code.Path == "lakeice" ? water.BlockId : -1);
                                else if (IsPlantLike(b) && f.BlockId == 0) continue;
                            }
                            break;
                        }
                    }
                    yield return true;
                }
            }
        }

        void Snow(Job job, int x, int y, int z, Block b, Block f, Block thin, Block ice, bool pile, int top)
        {
            if (IsSnowLayer(b))
            {
                if (pile && int.TryParse(b.Code.EndVariant(), out int n) && (ByCode("snowlayer-" + (n + 1)) ?? BlockNamed("snowblock")) is Block more) Plan(job, x, y, z, more.BlockId, -1);
                return;
            }
            if (b.BlockId == 0) { if (ice != null && IsWaterLike(f)) Plan(job, x, y, z, ice.ForFluidsLayer ? -1 : ice.BlockId, ice.ForFluidsLayer ? ice.BlockId : 0); return; }
            if (b.snowCovered1 != null) { if (b.snowCovered1 != b) Plan(job, x, y, z, b.snowCovered1.BlockId, -1); return; }
            if (thin != null && y < top && b.SideSolid[BlockFacing.UP.Index] && f.BlockId == 0) Plan(job, x, y + 1, z, thin.BlockId, -1);
        }

        // ------------------------------------------------------------------ regen

        TextCommandResult OnRegen(TextCommandCallingArgs a, SlashArgs w)
        {
            var r = SelectedRegion(Uid(a));
            if (r != null && Dims.Of(r.Min.Y) != 0) return No("//regen only works in the main world: other worlds are made by their own mod.");
            if (r != null && (long)(r.W / CS + 2) * (r.L / CS + 2) > 400) return No("That area is too wide for //regen (about 600 x 600 blocks at most).");
            bool all = w.Has('o');
            return OnSelected(a, "regen", all ? "Regenerated" : "Regenerated (mined ore and felled trees stay gone, //regen -o brings those back too)", (j, q) => PlanRegen(j, q, all));
        }

        /// <summary>The world generator makes each chunk column again on the side, and what differs is put back. Without "all" nothing
        /// worth taking comes back twice: ore that is gone becomes plain rock, felled trees and emptied loot containers stay away.</summary>
        IEnumerable<bool> PlanRegen(Job job, Region r, bool all)
        {
            foreach (var (x1, z1, x2, z2) in Columns(r))
            {
                while (!AreaReady(x1, z1, x2, z2, 0)) yield return false;
                IServerChunk[] made = null; bool back = false;
                int cx = x1 / CS, cz = z1 / CS;
                sapi.WorldManager.PeekChunkColumn(cx, cz, new ChunkPeekOptions
                {
                    UntilPass = EnumWorldGenPass.Done,
                    OnGenerated = d => { made = d.Where(kv => kv.Key.X == cx && kv.Key.Y == cz).Select(kv => kv.Value).FirstOrDefault(); back = true; },
                });
                double since = sapi.World.ElapsedMilliseconds;
                while (!back)
                {
                    if (sapi.World.ElapsedMilliseconds - since > 120000) { job.PlanError = "The world generator did not answer, so nothing was changed."; yield break; }
                    yield return false;
                }
                if (made == null) { job.PlanError = "The world generator gave nothing back for part of that area, so nothing was changed."; yield break; }
                while (!AreaReady(x1, z1, x2, z2, 0)) yield return false; // it may have gone while waiting
                for (int y = r.Min.Y; y <= r.Max.Y; y++)
                {
                    var chunk = y / CS < made.Length ? made[y / CS] : null;
                    if (chunk == null) continue;
                    chunk.Unpack_ReadOnly();
                    for (int z = z1; z <= z2; z++)
                        for (int x = x1; x <= x2; x++)
                        {
                            if (!r.Contains(x, y, z)) continue;
                            int i = (y % CS * CS + z % CS) * CS + x % CS;
                            var was = sapi.World.GetBlock(chunk.Data.GetBlockId(i, BlockLayersAccess.Solid));
                            int fluid = chunk.Data.GetFluid(i);
                            var now = SolidAt(x, y, z);
                            // a tree that stands there stays: the generator does not grow every tree the same way twice
                            if (!all && IsGrown(now)) continue;
                            if (!all && was.BlockId != 0 && was.BlockId != now.BlockId)
                            {
                                if (was.BlockMaterial == EnumBlockMaterial.Ore) was = ByCode("rock-" + was.Code.Path.Split('-').LastOrDefault(p => ByCode("rock-" + p) != null)) ?? BlockNamed("rock-granite") ?? was;
                                else if (IsGrown(was) || !string.IsNullOrEmpty(was.EntityClass)) was = sapi.World.GetBlock(0);
                            }
                            if (was.BlockId != now.BlockId || fluid != FluidAt(x, y, z).BlockId) Plan(job, x, y, z, was.BlockId, fluid);
                        }
                    if ((y & 3) == 3) yield return true;
                }
            }
        }

        // ------------------------------------------------------------------ line and curve

        TextCommandResult OnLine(TextCommandCallingArgs a, SlashArgs w, bool curve)
        {
            double t = 0;
            if (w.Count is < 1 or > 2 || w.Count == 2 && (!double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out t) || !(t >= 0))) return null;
            if (t > 32) return No("Thickness at most 32.");
            var sel = Selected(Uid(a));
            var pts = sel?.Kind == SelKind.Points ? sel.Points.ToList() : sel?.Kind is SelKind.Cuboid or SelKind.Extend && sel.P1 != null && sel.P2 != null ? new List<BlockPos> { sel.P1, sel.P2 } : null;
            if (pts == null || pts.Count < 2) return No(curve ? "Mark the points first: //sel poly, left click the first and right click the others." : MarkFirst);
            var p = Pattern(a, w[0], out var err);
            if (p == null) return err;
            long far = 0;
            for (int i = 1; i < pts.Count; i++) far += Math.Max(Math.Abs(pts[i].X - pts[i - 1].X), Math.Max(Math.Abs(pts[i].Y - pts[i - 1].Y), Math.Abs(pts[i].Z - pts[i - 1].Z)));
            string e = far > 20000 ? "That is too long (20,000 blocks at most)." : BlockLimitError(Unlimited(a.Caller), (long)(far * Math.PI * (t + 0.5) * (t + 0.5)), "That line");
            if (e != null) return No(e);
            return Planned(a, curve ? "curve" : "line", $"{(curve ? "Curve" : "Line")} of {Short(p)}", j => PlanLine(j, pts, curve, t, w.Has('h'), BlockPattern.Parse(sapi.World, p, out _)));
        }

        IEnumerable<bool> PlanLine(Job job, List<BlockPos> pts, bool curve, double thickness, bool hollow, BlockPattern pattern)
        {
            var spine = new HashSet<(int x, int y, int z)>();
            void Straight(double ax, double ay, double az, double bx, double by, double bz)
            {
                int n = (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Max(Math.Abs(by - ay), Math.Abs(bz - az))));
                for (int i = 0; i <= n; i++) { double f = n == 0 ? 0 : (double)i / n; spine.Add(((int)Math.Floor(ax + (bx - ax) * f + 0.5), (int)Math.Floor(ay + (by - ay) * f + 0.5), (int)Math.Floor(az + (bz - az) * f + 0.5))); }
            }
            if (!curve || pts.Count == 2) for (int i = 1; i < pts.Count; i++) Straight(pts[i - 1].X, pts[i - 1].Y, pts[i - 1].Z, pts[i].X, pts[i].Y, pts[i].Z);
            else
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    // Catmull-Rom: passes through every point, with the end points counted twice
                    BlockPos p0 = pts[Math.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(pts.Count - 1, i + 2)];
                    double S(double a, double b, double c, double d, double t) => 0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
                    int steps = Math.Max(2, (int)Math.Sqrt(p1.DistanceSqTo(p2.X, p2.Y, p2.Z)));
                    double lx = p1.X, ly = p1.Y, lz = p1.Z;
                    for (int k = 1; k <= steps; k++)
                    {
                        double t = (double)k / steps, x = S(p0.X, p1.X, p2.X, p3.X, t), y = S(p0.Y, p1.Y, p2.Y, p3.Y, t), z = S(p0.Z, p1.Z, p2.Z, p3.Z, t);
                        Straight(lx, ly, lz, x, y, z);
                        (lx, ly, lz) = (x, y, z);
                    }
                    yield return true;
                }
            var full = spine;
            if (thickness > 0)
            {
                full = new HashSet<(int x, int y, int z)>();
                int R = (int)Math.Ceiling(thickness), n = 0;
                foreach (var (x, y, z) in spine)
                {
                    for (int dx = -R; dx <= R; dx++) for (int dy = -R; dy <= R; dy++) for (int dz = -R; dz <= R; dz++) if (dx * dx + dy * dy + dz * dz <= thickness * thickness) full.Add((x + dx, y + dy, z + dz));
                    if (full.Count > 20000000) { job.PlanError = "That is too many blocks for one line."; yield break; }
                    if ((++n & 3) == 0) yield return true;
                }
            }
            int m = 0;
            int lo = Dims.Base(pts[0].Y);
            foreach (var (x, y, z) in full)
            {
                if (hollow && full.Contains((x + 1, y, z)) && full.Contains((x - 1, y, z)) && full.Contains((x, y + 1, z)) && full.Contains((x, y - 1, z)) && full.Contains((x, y, z + 1)) && full.Contains((x, y, z - 1))) continue;
                if (y >= lo && Dims.Of(y) == Dims.Of(lo))
                {
                    if (job.Mask != null) while (!AreaReady(x, z, x, z, y)) yield return false; // the mask looks at what is there
                    Plan(job, x, y, z, pattern.Pick(job.Rand));
                }
                if ((++m & 255) == 0) yield return true;
            }
        }
    }
}
