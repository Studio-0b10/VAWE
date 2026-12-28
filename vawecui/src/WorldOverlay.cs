using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// Everything drawn in the world: selection edges, grid and chunk borders, the running job's box, the printed
    /// piece and its trail, boxes shown from the queue, the held preview's box, true shape outlines and the paste ghost.
    /// Lines are drawn every frame; block highlights (piece, shape skin, ghost) only change when the server's data does.
    /// </summary>
    public class WorldOverlay : IRenderer
    {
        // Client-side highlight slots, away from vanilla WorldEdit (0-10) and VAWE's own server slots (9701-9703)
        const int SlotPiece = 9801, SlotGhost = 9802, SlotShape = 9803, SlotJobBox = 9804, SlotHeldBox = 9805;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        int linesLeft;

        // what the highlights currently show, so they are only rebuilt on change
        string pieceShown = "", ghostShown = "", shapeShown = "", jobBoxShown = "", heldBoxShown = "";
        string shapeWanted = "";
        int shownDim;
        List<(Vec3d a, Vec3d b)> shapeWire = new List<(Vec3d, Vec3d)>();
        List<(Vec3d, Vec3d)> selWire = new List<(Vec3d, Vec3d)>();
        string selShapeShown = "";

        // printer trail: the last pieces printed, fading out
        readonly List<(CuiBox box, double ms)> trail = new List<(CuiBox, double)>();
        string lastPiece = "";
        const double TrailMs = 3000;

        public WorldOverlay(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi;
            this.sys = sys;
            sys.StateChanged += OnStateChanged;
        }

        public double RenderOrder => 0.9;
        public int RenderRange => 9999;

        static int Col(int r, int g, int b, int a) => ColorUtil.ToRgba(a, r, g, b);
        static int Hl(int r, int g, int b, int a) => ColorUtil.ColorFromRgba(r, g, b, a);
        static string Key(CuiBox b) => b == null ? "" : $"{b.X1},{b.Y1},{b.Z1},{b.X2},{b.Y2},{b.Z2}";

        IPlayer Me => capi.World.Player;

        void Highlight(int slot, List<BlockPos> blocks, List<int> colors, EnumHighlightShape shape)
        {
            // only what is in the player's own world (the game would draw another world's blocks at the same x, y, z here)
            if (blocks.Count > 0 && !sys.InMyWorld(blocks[0].InternalY)) { Clear(slot); return; }
            try { capi.World.HighlightBlocks(Me, slot, blocks, colors, EnumHighlightBlocksMode.Absolute, shape, 1f); }
            catch (Exception e) { capi.Logger.Warning("[vawecui] highlight failed: " + e.Message); }
        }
        void Clear(int slot) { try { capi.World.HighlightBlocks(Me, slot, new List<BlockPos>()); } catch { } }
        void Cube(int slot, CuiBox b, int color) =>
            Highlight(slot, new List<BlockPos> { new BlockPos(b.X1, b.Y1, b.Z1), new BlockPos(b.X2 + 1, b.Y2 + 1, b.Z2 + 1) }, new List<int> { color }, EnumHighlightShape.Cube);

        // ------------------------------------------------------------------ highlights, on each update from the server

        void OnStateChanged()
        {
            var st = sys.State; var cfg = sys.Cfg;
            if (st == null || Me == null) return;
            double now = capi.World.ElapsedMilliseconds;

            // printed piece (and the trail it leaves)
            var piece = cfg.JobBox ? st.Running?.Piece : null;
            string pk = Key(piece);
            if (pk != lastPiece)
            {
                if (cfg.PrinterTrail && lastPiece != "" && st.Running?.Piece != null) trail.Add((ParseBox(lastPiece), now));
                lastPiece = pk;
            }
            if (st.Running == null) trail.Clear();
            if (pk != pieceShown) { pieceShown = pk; if (piece != null) Cube(SlotPiece, piece, Hl(255, 220, 60, 60)); else Clear(SlotPiece); }

            // boxes as highlighted blocks, when lines are turned off
            var jb = cfg.JobBox && cfg.BoxesInsteadOfLines ? st.Running?.Box : null;
            string jk = Key(jb);
            if (jk != jobBoxShown) { jobBoxShown = jk; if (jb != null) Cube(SlotJobBox, jb, Hl(80, 160, 255, 35)); else Clear(SlotJobBox); }
            var held = st.Queue.FirstOrDefault(j => j.Held && j.Mine);
            var hb = cfg.BoxesInsteadOfLines ? held?.Box : null;
            bool clips = held != null && held.ClipTop > 0;   // red: the top would be cut off by the world ceiling
            string hk = Key(hb) + (clips ? "!" : "");
            if (hk != heldBoxShown) { heldBoxShown = hk; if (hb != null) Cube(SlotHeldBox, hb, clips ? Hl(255, 70, 60, 55) : Hl(80, 255, 120, 45)); else Clear(SlotHeldBox); }

            // paste ghost
            var g = sys.Ghost;
            bool ghostOn = cfg.PasteGhost && held != null && g != null && st.GhostJobId == g.JobId && held.Id == g.JobId;
            // paste ghost: real block models from GhostRenderer (big ones arrive in parts, nearest first); "tint" style = coloured boxes
            bool tint = string.Equals(cfg.GhostStyle, "tint", StringComparison.OrdinalIgnoreCase);
            string gk = ghostOn ? $"{g.JobId}@{cfg.GhostAlpha}:{sys.GhostGen}:{cfg.GhostStyle}" + (tint ? ":" + g.Positions.Count : "") : "";
            if (gk != ghostShown)
            {
                ghostShown = gk;
                sys.Ghosts.Remove("preview"); Clear(SlotGhost);
                if (ghostOn && tint) ShowGhost(g);
                else if (ghostOn) sys.Ghosts.Set("preview", g.OriginX, g.OriginY, g.OriginZ, g.Positions, g.BlockIds, GhostRenderer.Alpha(cfg.GhostAlpha), looks: g.LookOfPosition);
            }

            // true shape outline
            var s = cfg.ShapeOutlines ? st.HeldShape : null;
            string sk = s == null ? "" : $"{s.Kind},{s.CX},{s.CY},{s.CZ},{s.Radius},{s.RX},{s.RY},{s.RZ},{s.Height},{s.Thickness},{s.Half},{s.X1},{s.Y1},{s.Z1},{s.X2},{s.Y2},{s.Z2},{s.Faces},{cfg.ShapeMaxBlocks},{s.Name},{s.Skin?.Count}";
            if (sk != shapeWanted) { shapeWanted = sk; BuildShape(s, sk); }

            // a cylinder or sphere selection
            var r = st.SelectionShape;
            string rk = r == null ? "" : $"{r.Kind},{r.CX},{r.CY},{r.CZ},{r.Radius},{r.RX},{r.RY},{r.RZ},{r.Height}";
            if (rk != selShapeShown) { selShapeShown = rk; selWire = r == null ? new List<(Vec3d, Vec3d)>() : Wire(ToShape(r)); }
        }

        static CuiBox ParseBox(string k)
        {
            var p = k.Split(',').Select(int.Parse).ToArray();
            return new CuiBox(p[0], p[1], p[2], p[3], p[4], p[5]);
        }

        /// <summary>GhostStyle "tint": coloured boxes, the nearest GhostHighlightMax only.</summary>
        void ShowGhost(CuiGhost g) => sys.Ghosts.TintBlocks(SlotGhost, g.OriginX, g.OriginY, g.OriginZ, g.Positions, g.BlockIds, Math.Clamp(sys.Cfg.GhostAlpha, 10, 200) / 255f);

        /// <summary>Wire rings always; the block skin too when it is small enough. Worked out off the main thread.</summary>
        void BuildShape(CuiShape s, string key)
        {
            if (s == null) { shapeWire = new List<(Vec3d, Vec3d)>(); if (shapeShown != "") { shapeShown = ""; Clear(SlotShape); } return; }
            if (s.Kind == (int)ShapeKind.Custom)
            {
                // A shape from another server mod: the server sends its outer blocks
                shapeWire = new List<(Vec3d, Vec3d)>();
                var list = new List<BlockPos>();
                if (s.Skin != null && s.Skin.Count / 3 <= Math.Max(0, sys.Cfg.ShapeMaxBlocks))
                    for (int i = 0; i + 2 < s.Skin.Count; i += 3) list.Add(new BlockPos(s.CX + s.Skin[i], s.CY + s.Skin[i + 1], s.CZ + s.Skin[i + 2]));
                shapeShown = key;
                if (list.Count == 0) Clear(SlotShape);
                else Highlight(SlotShape, list, new List<int> { Hl(80, 255, 120, 70) }, EnumHighlightShape.Arbitrary);
                return;
            }
            var shape = ToShape(s);
            shapeWire = Wire(shape);
            int cap = Math.Max(0, sys.Cfg.ShapeMaxBlocks);
            Task.Run(() =>
            {
                var skin = Skin(shape, cap);
                capi.Event.EnqueueMainThreadTask(() =>
                {
                    if (shapeWanted != key) return; // changed meanwhile
                    shapeShown = key;
                    if (skin == null || skin.Count == 0) Clear(SlotShape);
                    else Highlight(SlotShape, skin, new List<int> { Hl(80, 255, 120, 70) }, EnumHighlightShape.Arbitrary);
                }, "vawecui-shape");
            });
        }

        static Shape ToShape(CuiShape s) => new Shape
        {
            Kind = (ShapeKind)s.Kind, CX = s.CX, CY = s.CY, CZ = s.CZ, Radius = s.Radius, Height = s.Height, Thickness = s.Thickness, Half = s.Half, RX = s.RX, RY = s.RY, RZ = s.RZ,
            X1 = s.X1, Y1 = s.Y1, Z1 = s.Z1, X2 = s.X2, Y2 = s.Y2, Z2 = s.Z2, Faces = s.Faces,
        };

        /// <summary>Blocks of the shape with a neighbour outside it (null when there are more than cap).</summary>
        static List<BlockPos> Skin(Shape s, int cap)
        {
            s.Bounds(out int x1, out int y1, out int z1, out int x2, out int y2, out int z2);
            if ((long)(x2 - x1 + 1) * (y2 - y1 + 1) * (z2 - z1 + 1) > 60_000_000) return null;
            var list = new List<BlockPos>();
            for (int x = x1; x <= x2; x++)
                for (int y = y1; y <= y2; y++)
                    for (int z = z1; z <= z2; z++)
                    {
                        if (!s.Contains(x, y, z)) continue;
                        if (s.Contains(x + 1, y, z) && s.Contains(x - 1, y, z) && s.Contains(x, y + 1, z) && s.Contains(x, y - 1, z) && s.Contains(x, y, z + 1) && s.Contains(x, y, z - 1)) continue;
                        list.Add(new BlockPos(x, y, z));
                        if (list.Count > cap) return null;
                    }
            return list;
        }

        /// <summary>Line drawing of a shape: rings for spheres and cylinders, edges for pyramids and boxes.</summary>
        static List<(Vec3d, Vec3d)> Wire(Shape s)
        {
            var w = new List<(Vec3d, Vec3d)>();
            double cx = s.CX + 0.5, cy = s.CY, cz = s.CZ + 0.5;
            double R = s.Radius + 0.5;
            double rx = s.RX > 0 ? s.RX + 0.5 : s.Radius + 0.5, rz = s.RZ > 0 ? s.RZ + 0.5 : s.Radius + 0.5, ry = s.RY > 0 ? s.RY + 0.5 : s.Radius + 0.5;
            // r = the ring's size for a round shape of this radius; an oval one is stretched each way
            void Ring(double y, double r, int axis = 1)
            {
                if (r <= 0) return;
                int seg = Math.Clamp((int)(r * 4), 16, 128);
                for (int i = 0; i < seg; i++)
                {
                    double a1 = 2 * Math.PI * i / seg, a2 = 2 * Math.PI * (i + 1) / seg;
                    Vec3d P(double a) => axis switch
                    {
                        0 => new Vec3d(cx, y + Math.Sin(a) * r / R * ry, cz + Math.Cos(a) * r / R * rz),   // ring around the x axis
                        2 => new Vec3d(cx + Math.Cos(a) * r / R * rx, y + Math.Sin(a) * r / R * ry, cz),   // ring around the z axis
                        _ => new Vec3d(cx + Math.Cos(a) * r / R * rx, y, cz + Math.Sin(a) * r / R * rz),
                    };
                    w.Add((P(a1), P(a2)));
                }
            }
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    {
                        double mid = s.CY + 0.5;
                        int step = Math.Max(2, s.Radius / 4);
                        for (int dy = -s.Radius; dy <= s.Radius; dy += step)
                        {
                            if (s.Half > 0 && dy < 0 || s.Half < 0 && dy >= 0) continue;
                            Ring(mid + dy / R * ry, Math.Sqrt(Math.Max(0, R * R - dy * dy)));
                        }
                        if (s.Half == 0) { Ring(mid, R, 0); Ring(mid, R, 2); }
                        break;
                    }
                case ShapeKind.Cylinder:
                    {
                        Ring(cy, R); Ring(cy + s.Height, R);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = Math.PI * i / 4;
                            w.Add((new Vec3d(cx + Math.Cos(a) * rx, cy, cz + Math.Sin(a) * rz), new Vec3d(cx + Math.Cos(a) * rx, cy + s.Height, cz + Math.Sin(a) * rz)));
                        }
                        break;
                    }
                case ShapeKind.Pyramid:
                    {
                        double h = s.Radius - 0.5, top = cy + s.Radius;
                        var c = new[] { new Vec3d(cx - h, cy, cz - h), new Vec3d(cx + h, cy, cz - h), new Vec3d(cx + h, cy, cz + h), new Vec3d(cx - h, cy, cz + h) };
                        var apex = new Vec3d(cx, top, cz);
                        for (int i = 0; i < 4; i++) { w.Add((c[i], c[(i + 1) % 4])); w.Add((c[i], apex)); }
                        break;
                    }
            }
            return w;
        }

        // ------------------------------------------------------------------ lines, every frame

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            var st = sys.State; var cfg = sys.Cfg;
            if (st == null || Me == null) return;
            int dim = sys.MyDim;
            if (dim != shownDim)
            {
                // moved to another world: redo the highlights so only this world's show
                shownDim = dim;
                pieceShown = ghostShown = shapeShown = jobBoxShown = heldBoxShown = shapeWanted = "\u0001";
                OnStateChanged();
            }
            linesLeft = Math.Max(100, cfg.MaxLines);
            const float oldWidth = 1.6f; // the game's usual width (LineWidth can only be set)
            capi.Render.LineWidth = Math.Clamp(cfg.LineWidth, 1, 8);
            try
            {
                double now = capi.World.ElapsedMilliseconds;
                var sel = st.Selection;
                if (sel != null)
                {
                    var round = st.SelectionShape;
                    if (round != null && cfg.SelectionBox) ShapeLines(round, selWire, Col(255, 170, 60, 255)); // the cylinder or sphere itself
                    else if (cfg.SelectionBox && !cfg.BoxesInsteadOfLines) BoxLines(sel, Col(255, 255, 255, 200));
                    if (cfg.ChunkBorders) Grid(sel, 32, Col(255, 90, 200, 200), true);
                    if (cfg.SelectionGrid) Grid(sel, Math.Max(1, cfg.GridSpacing), Col(255, 255, 255, 90), cfg.ChunkBorders);
                }
                var run = st.Running;
                if (run != null && cfg.JobBox && !cfg.BoxesInsteadOfLines)
                {
                    if (run.Box != null) BoxLines(run.Box, Col(80, 160, 255, 220));
                    if (run.Piece != null) BoxLines(run.Piece, Col(255, 220, 60, 255));
                }
                if (cfg.PrinterTrail && run != null)
                {
                    trail.RemoveAll(t => now - t.ms > TrailMs);
                    foreach (var (box, ms) in trail) BoxLines(box, Col(255, 180, 40, (int)(200 * (1 - (now - ms) / TrailMs))));
                }
                var held = st.Queue.FirstOrDefault(j => j.Held && j.Mine);
                if (held?.Box != null && !cfg.BoxesInsteadOfLines) BoxLines(held.Box, held.ClipTop > 0 ? Col(255, 70, 60, 240) : Col(80, 255, 120, 230));
                foreach (var j in st.Queue) if (j.Box != null && sys.ShownJobs.Contains(j.Id)) BoxLines(j.Box, Col(230, 230, 230, 200));
                if (cfg.ShapeOutlines && st.HeldShape != null && shapeWire.Count > 0)
                    ShapeLines(st.HeldShape, shapeWire, Col(80, 255, 120, 255));
            }
            finally { capi.Render.LineWidth = oldWidth; }
        }

        void ShapeLines(CuiShape s, List<(Vec3d, Vec3d)> wire, int col)
        {
            var o = new BlockPos(s.CX, s.CY, s.CZ, 0); // y kept internal: the camera counts in internal y too
            foreach (var (a, b) in wire) Line(o, a.X - o.X, a.Y - o.Y, a.Z - o.Z, b.X - o.X, b.Y - o.Y, b.Z - o.Z, col);
        }

        void Line(BlockPos origin, double x1, double y1, double z1, double x2, double y2, double z2, int color)
        {
            if (!sys.InMyWorld(origin.Y)) return; // another world's box: not drawn here (origin.Y is internal y)
            if (linesLeft-- <= 0) return;
            capi.Render.RenderLine(origin, (float)x1, (float)y1, (float)z1, (float)x2, (float)y2, (float)z2, color);
        }

        /// <summary>The 12 edges of a box (min and max inclusive, so the far faces are at max + 1).</summary>
        void BoxLines(CuiBox b, int col)
        {
            var o = new BlockPos(b.X1, b.Y1, b.Z1, 0); // y kept internal: the game's line drawing takes origin.Y against the camera's internal y
            double w = b.Width, h = b.Height, l = b.Length;
            const double e = 0.01; // just outside the blocks, so the lines are not hidden in them
            double x0 = -e, y0 = -e, z0 = -e, x1 = w + e, y1 = h + e, z1 = l + e;
            Line(o, x0, y0, z0, x1, y0, z0, col); Line(o, x0, y1, z0, x1, y1, z0, col); Line(o, x0, y0, z1, x1, y0, z1, col); Line(o, x0, y1, z1, x1, y1, z1, col);
            Line(o, x0, y0, z0, x0, y1, z0, col); Line(o, x1, y0, z0, x1, y1, z0, col); Line(o, x0, y0, z1, x0, y1, z1, col); Line(o, x1, y0, z1, x1, y1, z1, col);
            Line(o, x0, y0, z0, x0, y0, z1, col); Line(o, x1, y0, z0, x1, y0, z1, col); Line(o, x0, y1, z0, x0, y1, z1, col); Line(o, x1, y1, z0, x1, y1, z1, col);
        }

        /// <summary>Lines on all six faces of the box at every world coordinate that is a multiple of the spacing.
        /// Spacing doubles until the grid fits in the line budget. skip32: leave out lines the chunk borders already draw.</summary>
        void Grid(CuiBox b, int spacing, int col, bool skip32)
        {
            long w = b.Width, h = b.Height, l = b.Length;
            while (spacing < 4096 && 4 * ((w + h + l) / spacing + 3) > Math.Max(50, linesLeft / 2)) spacing *= 2;
            var o = new BlockPos(b.X1, b.Y1, b.Z1, 0); // y kept internal: the game's line drawing takes origin.Y against the camera's internal y
            const double e = 0.02;
            double X = w + e, Y = h + e, Z = l + e;
            IEnumerable<long> Cuts(int from, long size)
            {
                long first = (long)Math.Ceiling((double)from / spacing) * spacing;
                for (long v = first; v <= from + size; v += spacing)
                {
                    long rel = v - from;
                    if (rel <= 0 || rel >= size) continue;               // the box edges are drawn already
                    if (skip32 && spacing < 32 && v % 32 == 0) continue;
                    yield return rel;
                }
            }
            foreach (long x in Cuts(b.X1, w))
            {   // on the y faces (bottom, top) and the z faces (front, back)
                Line(o, x, -e, -e, x, -e, Z, col); Line(o, x, Y, -e, x, Y, Z, col);
                Line(o, x, -e, -e, x, Y, -e, col); Line(o, x, -e, Z, x, Y, Z, col);
            }
            foreach (long z in Cuts(b.Z1, l))
            {
                Line(o, -e, -e, z, X, -e, z, col); Line(o, -e, Y, z, X, Y, z, col);
                Line(o, -e, -e, z, -e, Y, z, col); Line(o, X, -e, z, X, Y, z, col);
            }
            foreach (long y in Cuts(b.Y1, h))
            {
                Line(o, -e, y, -e, X, y, -e, col); Line(o, -e, y, Z, X, y, Z, col);
                Line(o, -e, y, -e, -e, y, Z, col); Line(o, X, y, -e, X, y, Z, col);
            }
        }

        public void Dispose()
        {
            foreach (int s in new[] { SlotPiece, SlotGhost, SlotShape, SlotJobBox, SlotHeldBox }) Clear(s);
        }
    }
}
