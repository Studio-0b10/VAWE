using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// See-through ghosts made of real block models: the held paste preview and the build-by-hand ghost share it.
    /// Blocks are grouped in 16x16x16 sections, each one mesh. Sections nearest you are built first, a few per frame,
    /// until the memory budget (GhostMemoryMB) is used; walk on and far ones make room for near ones. Only the outer
    /// surface of a build is sent by the server, so the inside never costs anything.
    /// </summary>
    public class GhostRenderer : IRenderer
    {
        const int SlotWrong = 9806, SlotNext = 9807, SlotTintPlan = 9808, SlotTintShell = 9809;

        class Section
        {
            public int X, Y, Z;                       // world position of the section's corner
            public List<int> Packed = new List<int>(); // x | y << 4 | z << 8 inside the section
            public List<int> Ids = new List<int>();
            public MultiTextureMeshRef Mesh;
            public long Bytes;
            public bool Dirty = true;
            public bool Empty;                         // built, nothing to draw
        }

        class GhostSet
        {
            public string Key;
            public float Alpha;
            public Vec4f Tint;
            public bool HidePlaced;                    // leave out blocks that already stand in the world (build-by-hand)
            public readonly Dictionary<long, Section> Sections = new Dictionary<long, Section>();
            public int Count;
        }

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        readonly Dictionary<string, GhostSet> sets = new Dictionary<string, GhostSet>();
        readonly Matrixf model = new Matrixf();
        long bytesUsed;
        double lastEvictMs;
        public int SectionsShown, SectionsWaiting;
        public bool OverBudget;
        string planShown = "", planLayerShown = "", shellShown = "", marksShown = "";

        public GhostRenderer(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi;
            this.sys = sys;
            sys.StateChanged += OnChanged;
            sys.PlanChanged += OnChanged;
            try { capi.Event.BlockChanged += OnBlockChanged; } catch { }
        }

        public double RenderOrder => 0.95;
        public int RenderRange => 9999;

        static long Key(int sx, int sy, int sz) => ((long)(sx & 0x1FFFFF) << 42) | ((long)(sy & 0x1FFFFF) << 21) | (long)(sz & 0x1FFFFF);

        bool Tinted => string.Equals(sys.Cfg.GhostStyle, "tint", StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ what to show

        /// <summary>Replace a set: blocks at origin + (x | z &lt;&lt; 10 | y &lt;&lt; 20).</summary>
        public void Set(string key, int ox, int oy, int oz, IList<int> rel, IList<int> ids, float alpha, Vec4f tint = null, bool hidePlaced = false)
        {
            Remove(key);
            var s = new GhostSet { Key = key, Alpha = alpha, Tint = tint ?? new Vec4f(1, 1, 1, 1), HidePlaced = hidePlaced };
            sets[key] = s;
            Add(key, ox, oy, oz, rel, ids);
        }

        /// <summary>More blocks for a set (a ghost that comes in parts).</summary>
        public void Add(string key, int ox, int oy, int oz, IList<int> rel, IList<int> ids)
        {
            if (!sets.TryGetValue(key, out var s)) return;
            for (int i = 0; i < rel.Count && i < ids.Count; i++)
            {
                int r = rel[i];
                int x = ox + (r & 0x3ff), y = oy + ((r >> 20) & 0x3ff), z = oz + ((r >> 10) & 0x3ff);
                long k = Key(x >> 4, y >> 4, z >> 4);
                if (!s.Sections.TryGetValue(k, out var sec)) s.Sections[k] = sec = new Section { X = x & ~15, Y = y & ~15, Z = z & ~15 };
                sec.Packed.Add((x & 15) | ((y & 15) << 4) | ((z & 15) << 8));
                sec.Ids.Add(ids[i]);
                sec.Dirty = true;
                s.Count++;
            }
        }

        public void Remove(string key)
        {
            if (!sets.TryGetValue(key, out var s)) return;
            foreach (var sec in s.Sections.Values) Free(sec);
            sets.Remove(key);
        }

        public bool Has(string key) => sets.ContainsKey(key);

        void Free(Section sec)
        {
            if (sec.Mesh != null) { sec.Mesh.Dispose(); sec.Mesh = null; }
            bytesUsed -= sec.Bytes; sec.Bytes = 0; sec.Dirty = true;
        }

        void OnBlockChanged(BlockPos pos, Block old)
        {
            if (pos == null) return;
            long k = Key(pos.X >> 4, pos.Y >> 4, pos.Z >> 4);
            foreach (var s in sets.Values)
                if (s.HidePlaced && s.Sections.TryGetValue(k, out var sec)) sec.Dirty = true;
        }

        /// <summary>The build-by-hand ghost from the server: the shown layer bright, the rest faint; wrong blocks red, turned ones orange, the next block yellow.</summary>
        void OnChanged()
        {
            var cfg = sys.Cfg;
            var p = sys.Plan;
            bool on = p != null && p.Active && cfg.PlanGhost;
            // the whole build, faint (bright when every layer is shown)
            var shell = sys.PlanShell;
            string sk = on && shell != null ? $"{sys.PlanShellGen}:{p.LayerAll}:{cfg.GhostAlpha}:{cfg.GhostStyle}:{cfg.PlanShowWhole}" : "";
            if (sk != shellShown)
            {
                shellShown = sk;
                Remove("planshell"); Clear(SlotTintShell);
                if (sk != "" && (cfg.PlanShowWhole || p.LayerAll))
                {
                    float a = p.LayerAll ? Alpha(cfg.GhostAlpha) : Alpha(cfg.GhostAlpha) * 0.3f;
                    if (Tinted) TintBlocks(SlotTintShell, shell.OriginX, shell.OriginY, shell.OriginZ, shell.Positions, shell.BlockIds, a);
                    else Set("planshell", shell.OriginX, shell.OriginY, shell.OriginZ, shell.Positions, shell.BlockIds, a, null, true);
                }
            }
            // the layer being built
            string lk = on && p.Layer >= 0 ? $"{p.Seq}:{p.Layer}:{p.LayerPositions.Count}:{cfg.GhostAlpha}:{cfg.GhostStyle}" : "";
            if (lk != planLayerShown)
            {
                planLayerShown = lk;
                Remove("planlayer"); Clear(SlotTintPlan);
                if (lk != "")
                {
                    var rel = new List<int>(); var ids = new List<int>();
                    for (int i = 0; i < p.LayerPositions.Count; i++)
                    {
                        int st = i < p.LayerStates.Count ? p.LayerStates[i] : 2;
                        if (st != 2 && st != 0) continue;
                        rel.Add(p.LayerPositions[i] | (p.Layer << 20)); ids.Add(p.LayerBlockIds[i]);
                    }
                    float a = Math.Min(1f, Alpha(cfg.GhostAlpha) * 1.6f);
                    if (Tinted) TintBlocks(SlotTintPlan, p.OriginX, p.OriginY, p.OriginZ, rel, ids, a);
                    else Set("planlayer", p.OriginX, p.OriginY, p.OriginZ, rel, ids, a, new Vec4f(0.85f, 0.95f, 1.2f, 1), true);
                }
            }
            // wrong blocks and the next one, as coloured boxes
            string mk = on ? $"{p.Seq}:{p.Layer}:{p.HasNext}:{p.NextX},{p.NextY},{p.NextZ}" : "";
            if (mk != marksShown)
            {
                marksShown = mk;
                var wrong = new List<BlockPos>(); var colors = new List<int>();
                if (on && p.Layer >= 0)
                    for (int i = 0; i < p.LayerPositions.Count && wrong.Count < Math.Max(0, cfg.GhostHighlightMax); i++)
                    {
                        int st = i < p.LayerStates.Count ? p.LayerStates[i] : 2;
                        if (st != 3 && st != 4) continue;
                        int r = p.LayerPositions[i];
                        wrong.Add(new BlockPos(p.OriginX + (r & 0x3ff), p.OriginY + p.Layer, p.OriginZ + ((r >> 10) & 0x3ff)));
                        colors.Add(st == 3 ? ColorUtil.ColorFromRgba(255, 50, 40, 130) : ColorUtil.ColorFromRgba(255, 160, 40, 120));
                    }
                Highlight(SlotWrong, wrong, colors);
                if (on && p.HasNext) Highlight(SlotNext, new List<BlockPos> { new BlockPos(p.NextX, p.NextY, p.NextZ) }, new List<int> { ColorUtil.ColorFromRgba(255, 230, 60, 150) });
                else Clear(SlotNext);
            }
            if (!on && planShown != "") { planShown = ""; Remove("planshell"); Remove("planlayer"); Clear(SlotTintPlan); Clear(SlotTintShell); }
            if (on) planShown = "on";
        }

        public static float Alpha(int a) => Math.Clamp(a, 10, 200) / 255f * 1.4f;

        IPlayer Me => capi.World.Player;
        void Highlight(int slot, List<BlockPos> blocks, List<int> colors)
        {
            if (blocks.Count > 0 && !sys.InMyWorld(blocks[0].InternalY)) { Clear(slot); return; }
            try { capi.World.HighlightBlocks(Me, slot, blocks, colors, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary, 1f); } catch { }
        }
        void Clear(int slot) { try { capi.World.HighlightBlocks(Me, slot, new List<BlockPos>()); } catch { } }

        /// <summary>The simple look (GhostStyle "tint"): tinted boxes in each block's colour, nearest GhostHighlightMax only.</summary>
        public void TintBlocks(int slot, int ox, int oy, int oz, IList<int> rel, IList<int> ids, float alpha)
        {
            var me = capi.World.Player?.Entity?.Pos;
            int a = (int)Math.Clamp(alpha * 255, 10, 255);
            var all = new List<(double d, BlockPos pos, int id)>(rel.Count);
            for (int i = 0; i < rel.Count && i < ids.Count; i++)
            {
                int r = rel[i];
                var pos = new BlockPos(ox + (r & 0x3ff), oy + ((r >> 20) & 0x3ff), oz + ((r >> 10) & 0x3ff));
                all.Add((me == null ? 0 : pos.DistanceSqTo(me.X, me.Y, me.Z), pos, ids[i]));
            }
            var pick = all.OrderBy(t => t.d).Take(Math.Max(0, sys.Cfg.GhostHighlightMax)).ToList();
            var colorOf = new Dictionary<int, int>();
            var colors = new List<int>(pick.Count);
            foreach (var (_, pos, id) in pick)
            {
                if (!colorOf.TryGetValue(id, out int col))
                {
                    col = ColorUtil.ColorFromRgba(120, 200, 255, a);
                    try { var b = capi.World.GetBlock(id); if (b != null && b.BlockId != 0) col = (b.GetColorWithoutTint(capi, pos) & 0xFFFFFF) | (a << 24); } catch { }
                    colorOf[id] = col;
                }
                colors.Add(col);
            }
            Highlight(slot, pick.Select(t => t.pos).ToList(), colors);
        }

        // ------------------------------------------------------------------ building meshes, nearest first, within the budget

        void BuildSome()
        {
            var me = capi.World.Player?.Entity?.CameraPos;
            if (me == null || sets.Count == 0) { SectionsShown = SectionsWaiting = 0; return; }
            long budget = (long)Math.Max(16, sys.Cfg.GhostMemoryMB) * 1024 * 1024;
            double range = Math.Max(32, sys.Cfg.GhostViewRange);
            var todo = new List<(double d, GhostSet s, Section sec)>();
            int shown = 0;
            foreach (var s in sets.Values)
                foreach (var sec in s.Sections.Values)
                {
                    double d = Dist(sec, me);
                    if (sec.Mesh != null || sec.Empty) { if (!sec.Dirty) { shown++; continue; } }
                    if (d > range * range) continue;
                    todo.Add((d, s, sec));
                }
            SectionsShown = shown;
            SectionsWaiting = todo.Count;
            OverBudget = false;
            if (todo.Count == 0) return;
            todo.Sort((a, b) => a.d.CompareTo(b.d));
            double now = capi.World.ElapsedMilliseconds;
            // make room: drop built sections further than the nearest waiting one, furthest first
            if (bytesUsed > budget * 0.9 && now - lastEvictMs > 1000)
            {
                lastEvictMs = now;
                double nearest = todo[0].d;
                var built = sets.Values.SelectMany(s => s.Sections.Values).Where(x => x.Mesh != null).Select(x => (d: Dist(x, me), x)).Where(t => t.d > nearest * 1.5 + 1024).OrderByDescending(t => t.d).ToList();
                foreach (var (_, x) in built) { if (bytesUsed < budget * 0.75) break; Free(x); x.Empty = false; }
            }
            var sw = Stopwatch.StartNew();
            foreach (var (_, s, sec) in todo)
            {
                if (sw.ElapsedMilliseconds >= Math.Max(1, sys.Cfg.GhostBuildMsPerFrame)) break;
                if (bytesUsed >= budget && sec.Mesh == null) { OverBudget = true; break; }
                Build(s, sec);
            }
        }

        /// <summary>The section's y as the camera counts it (0 at its own world's floor).</summary>
        static int LocalY(Section sec) => sec.Y - CuiSystem.DimOf(sec.Y) * 32768;

        double Dist(Section sec, Vec3d me)
        {
            if (!sys.InMyWorld(sec.Y)) return double.MaxValue; // another world: never built or drawn here
            double dx = sec.X + 8 - me.X, dy = LocalY(sec) + 8 - me.Y, dz = sec.Z + 8 - me.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        void Build(GhostSet s, Section sec)
        {
            Free(sec);
            sec.Dirty = false; sec.Empty = true;
            MeshData all = null;
            var ba = capi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            var center = new Vec3f(0.5f, 0.5f, 0.5f);
            for (int i = 0; i < sec.Packed.Count; i++)
            {
                int pk = sec.Packed[i], lx = pk & 15, ly = (pk >> 4) & 15, lz = (pk >> 8) & 15;
                int id = sec.Ids[i];
                if (s.HidePlaced)
                {
                    pos.Set(sec.X + lx, sec.Y + ly, sec.Z + lz);
                    try { if (ba.GetBlockId(pos) == id) continue; } catch { }
                }
                var block = capi.World.GetBlock(id);
                if (block == null || block.BlockId == 0) continue;
                MeshData m;
                try { m = capi.TesselatorManager.GetDefaultBlockMesh(block); } catch { m = null; }
                if (m == null || m.VerticesCount == 0) continue;
                try
                {
                    m = m.Clone();
                    m.Scale(center, 0.996f, 0.996f, 0.996f); // a hair smaller, so it never flickers against a block in the same spot
                    m.Translate(lx, ly, lz);
                    if (all == null) all = m; else all.AddMeshData(m);
                }
                catch { }
            }
            if (all == null || all.VerticesCount == 0) return;
            try
            {
                sec.Mesh = capi.Render.UploadMultiTextureMesh(all);
                sec.Bytes = (long)all.VerticesCount * 44 + (long)all.IndicesCount * 4;
                bytesUsed += sec.Bytes;
                sec.Empty = false;
            }
            catch (Exception e) { capi.Logger.Warning("[vawecui] ghost mesh upload failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ drawing

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (sets.Count == 0 || Tinted) return;
            BuildSome();
            var cam = capi.World.Player?.Entity?.CameraPos;
            if (cam == null) return;
            var rpi = capi.Render;
            double range = Math.Max(32, sys.Cfg.GhostViewRange);
            rpi.GlToggleBlend(true, EnumBlendMode.Standard);
            rpi.GLDepthMask(false);
            try
            {
                foreach (var s in sets.Values)
                {
                    var tint = new Vec4f(s.Tint.R, s.Tint.G, s.Tint.B, s.Alpha);
                    foreach (var sec in s.Sections.Values)
                    {
                        if (sec.Mesh == null) continue;
                        if (Dist(sec, cam) > range * range) continue;
                        var prog = rpi.PreparedStandardShader(sec.X + 8, sec.Y + 8, sec.Z + 8);
                        prog.ModelMatrix = model.Identity().Translate((float)(sec.X - cam.X), (float)(LocalY(sec) - cam.Y), (float)(sec.Z - cam.Z)).Values;
                        prog.ViewMatrix = rpi.CameraMatrixOriginf;
                        prog.ProjectionMatrix = rpi.CurrentProjectionMatrix;
                        prog.RgbaTint = tint;
                        prog.AlphaTest = 0.01f;
                        rpi.RenderMultiTextureMesh(sec.Mesh, "tex");
                        prog.Stop();
                    }
                }
            }
            finally
            {
                rpi.GLDepthMask(true);
            }
        }

        public void Dispose()
        {
            foreach (var k in sets.Keys.ToList()) Remove(k);
            foreach (int s in new[] { SlotWrong, SlotNext, SlotTintPlan, SlotTintShell }) Clear(s);
        }
    }
}
