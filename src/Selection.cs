using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    public enum RegionKind { Box, Cylinder, Ball }

    /// <summary>An area of the world: a box, an upright cylinder or a ball (both may be oval). Internal y, corners inclusive.</summary>
    public class Region
    {
        public RegionKind Kind;
        public BlockPos Min, Max;          // the box around it
        public double CX, CY, CZ;          // cylinder, ball: the middle block
        public double RX, RY, RZ;
        public List<Region> Parts;         // several areas (copies of //stack) inside the box Min to Max

        public static Region Box(BlockPos a, BlockPos b) => new Region
        {
            Min = new BlockPos(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z), 0),
            Max = new BlockPos(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z), 0),
        };

        public int W => Max.X - Min.X + 1;
        public int H => Max.Y - Min.Y + 1;
        public int L => Max.Z - Min.Z + 1;
        public long BoxVolume => (long)W * H * L;

        static double Oval(double d, double r) => d * d / ((r + 0.5) * (r + 0.5));

        public bool Contains(int x, int y, int z)
        {
            if (x < Min.X || x > Max.X || y < Min.Y || y > Max.Y || z < Min.Z || z > Max.Z) return false;
            if (Parts != null) { foreach (var p in Parts) if (p.Contains(x, y, z)) return true; return false; }
            return Kind switch
            {
                RegionKind.Cylinder => Oval(x - CX, RX) + Oval(z - CZ, RZ) < 1,
                RegionKind.Ball => Oval(x - CX, RX) + Oval(y - CY, RY) + Oval(z - CZ, RZ) < 1,
                _ => true,
            };
        }

        public Region Moved(int dx, int dy, int dz) => new Region { Kind = Kind, Min = new BlockPos(Min.X + dx, Min.Y + dy, Min.Z + dz, 0), Max = new BlockPos(Max.X + dx, Max.Y + dy, Max.Z + dz, 0), CX = CX + dx, CY = CY + dy, CZ = CZ + dz, RX = RX, RY = RY, RZ = RZ };

        public long Volume()
        {
            if (Kind == RegionKind.Box) return BoxVolume;
            long n = 0;
            if (Kind == RegionKind.Cylinder)
            {
                for (int x = Min.X; x <= Max.X; x++) for (int z = Min.Z; z <= Max.Z; z++) if (Contains(x, Min.Y, z)) n++;
                return n * H;
            }
            for (int x = Min.X; x <= Max.X; x++) for (int y = Min.Y; y <= Max.Y; y++) for (int z = Min.Z; z <= Max.Z; z++) if (Contains(x, y, z)) n++;
            return n;
        }

        /// <summary>The region as a shape to fill. mode 0 = solid, 1 = the sides only, 2 = the whole skin.</summary>
        public Shape ToShape(int mode)
        {
            var s = new Shape { CX = (int)CX, CY = Kind == RegionKind.Ball ? (int)CY : Min.Y, CZ = (int)CZ, Radius = (int)Math.Ceiling(Math.Max(RX, RZ)), Thickness = mode > 0 ? 1 : 0, Height = H };
            s.Kind = Kind == RegionKind.Ball ? ShapeKind.Sphere : ShapeKind.Cylinder;
            if (RX != RZ || Kind == RegionKind.Ball && RY != RX || RX != Math.Floor(RX)) { s.RX = Math.Max(RX, 0.01); s.RY = Math.Max(RY, 0.01); s.RZ = Math.Max(RZ, 0.01); }
            s.Caps = mode == 2 && Kind == RegionKind.Cylinder;
            return s;
        }

        /// <summary>Mirrored along x and/or y and then turned clockwise around 0,0,0 (block positions).</summary>
        public Region Turned(bool flipX, bool flipY, int rot)
        {
            var a = TurnPoint(Min.X, Min.Y, Min.Z, flipX, flipY, rot);
            var b = TurnPoint(Max.X, Max.Y, Max.Z, flipX, flipY, rot);
            var r = Box(new BlockPos(a.x, a.y, a.z, 0), new BlockPos(b.x, b.y, b.z, 0));
            r.Kind = Kind;
            var c = TurnPoint((int)CX, (int)CY, (int)CZ, flipX, flipY, rot);
            r.CX = c.x; r.CY = c.y; r.CZ = c.z;
            bool swap = rot % 180 != 0;
            r.RX = swap ? RZ : RX; r.RZ = swap ? RX : RZ; r.RY = RY;
            return r;
        }

        public static (int x, int y, int z) TurnPoint(int x, int y, int z, bool flipX, bool flipY, int rot)
        {
            if (flipX) x = -x;
            if (flipY) y = -y;
            return rot switch { 90 => (-z, y, x), 180 => (-x, y, -z), 270 => (z, y, -x), _ => (x, y, z) };
        }
    }

    public enum SelKind { Cuboid, Extend, Cylinder, Sphere, Ellipsoid, Points }

    /// <summary>What one player has marked.</summary>
    public class Selection
    {
        public SelKind Kind;
        public BlockPos P1, P2;                       // cuboid corners; round ones: P1 = the middle
        public int RX, RY, RZ;                        // round ones
        public int Y1, Y2;                            // cylinder
        public bool Sized;                            // round ones: the second click was made
        public List<BlockPos> Points = new List<BlockPos>();
        public string BuiltInSeen;                    // the built-in editor's marks when they last matched ours

        public Region Region()
        {
            switch (Kind)
            {
                case SelKind.Cuboid:
                case SelKind.Extend:
                    return P1 == null || P2 == null ? null : Vawe.Region.Box(P1, P2);
                case SelKind.Points:
                    if (Points.Count < 2) return null;
                    return Vawe.Region.Box(new BlockPos(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Min(p => p.Z), 0), new BlockPos(Points.Max(p => p.X), Points.Max(p => p.Y), Points.Max(p => p.Z), 0));
                case SelKind.Cylinder:
                    if (P1 == null || !Sized) return null;
                    return new Region { Kind = RegionKind.Cylinder, CX = P1.X, CY = P1.Y, CZ = P1.Z, RX = RX, RZ = RZ, Min = new BlockPos(P1.X - RX, Y1, P1.Z - RZ, 0), Max = new BlockPos(P1.X + RX, Y2, P1.Z + RZ, 0) };
                default:
                    if (P1 == null || !Sized) return null;
                    return new Region { Kind = RegionKind.Ball, CX = P1.X, CY = P1.Y, CZ = P1.Z, RX = RX, RY = RY, RZ = RZ, Min = new BlockPos(P1.X - RX, P1.Y - RY, P1.Z - RZ, 0), Max = new BlockPos(P1.X + RX, P1.Y + RY, P1.Z + RZ, 0) };
            }
        }

        public string Name => Kind switch { SelKind.Cuboid => "cuboid", SelKind.Extend => "extending cuboid", SelKind.Cylinder => "cylinder", SelKind.Sphere => "sphere", SelKind.Ellipsoid => "ellipsoid", _ => "points" };
    }

    /// <summary>
    /// VAWE's own selection: //pos1, //pos2, //sel cyl and the wand. The built-in editor keeps its own pair of marks; a box
    /// selected here is passed on to it, and a box marked there (its wand tool, /we start, scrolling) is picked up here, so
    /// both editors always work on the same area. Round selections are VAWE's alone.
    /// </summary>
    public partial class VaweSystem
    {
        const int SlotSelection = 9704;
        readonly Dictionary<string, Selection> selections = new Dictionary<string, Selection>();

        static string MarksText((BlockPos start, BlockPos min, BlockPos max) m) => m.min == null || m.max == null ? "" : $"{m.min.X},{m.min.Y},{m.min.Z},{m.max.X},{m.max.Y},{m.max.Z}";

        /// <summary>The player's selection as it is now, or null. Takes over what was marked with the built-in editor since.</summary>
        Selection Selected(string uid)
        {
            selections.TryGetValue(uid, out var sel);
            var bi = BuiltInMarks(uid);
            string text = MarksText(bi);
            if (text.Length > 0 && text != (sel?.BuiltInSeen ?? ""))
            {
                sel = new Selection { P1 = bi.min.Copy(), P2 = bi.max.AddCopy(-1, -1, -1), BuiltInSeen = text };
                sel.P2.X = Math.Max(sel.P2.X, sel.P1.X); sel.P2.Y = Math.Max(sel.P2.Y, sel.P1.Y); sel.P2.Z = Math.Max(sel.P2.Z, sel.P1.Z);
                bool drawn = selections.ContainsKey(uid);
                selections[uid] = sel;
                if (drawn) ClearBox(sapi.World.PlayerByUid(uid), SlotSelection);
            }
            else if (sel == null && bi.start != null) return new Selection { P1 = bi.start }; // only a start mark: enough to paste at
            return sel;
        }

        Region SelectedRegion(string uid) => Selected(uid)?.Region();

        Selection SelectionOf(string uid)
        {
            var s = Selected(uid);
            if (s == null || !selections.ContainsKey(uid)) selections[uid] = s = new Selection { BuiltInSeen = MarksText(BuiltInMarks(uid)) };
            return s;
        }

        /// <summary>After every change of a selection: tell the built-in editor, and draw it for players without the VAWE screen overlay.</summary>
        void SelectionChanged(string uid, Selection sel)
        {
            var r = sel.Region();
            bool box = (sel.Kind == SelKind.Cuboid || sel.Kind == SelKind.Extend) && (sel.P1 != null || sel.P2 != null);
            var a = sel.P1 ?? sel.P2; var b = sel.P2 ?? sel.P1;
            // the built-in editor squeezes marks into the main map: past its edge (big realms) it would show the wrong place
            if (box && (Math.Max(a.X, b.X) >= sapi.WorldManager.MapSizeX - 1 || Math.Max(a.Z, b.Z) >= sapi.WorldManager.MapSizeZ - 1)) box = false;
            var pl = sapi.World.PlayerByUid(uid) as IServerPlayer;
            // someone who may only tie blocks to levers gets nothing of the built-in editor
            bool passed = (pl == null || pl.HasPrivilege(cfg.RequiredPrivilege)) && SetBuiltInMarks(uid, box ? a : null, box ? b : null);
            sel.BuiltInSeen = MarksText(BuiltInMarks(uid));
            if (pl == null) return;
            if (r == null || CuiDrawsBoxes(pl) || box && passed) { ClearBox(pl, SlotSelection); return; }
            DrawRegion(pl, SlotSelection, r, Rgba(255, 170, 60, 60));
        }

        /// <summary>A round selection as its real outline, in blocks: the rim of every few layers (all of them when it is small).</summary>
        void DrawRegion(IServerPlayer pl, int slot, Region r, int color)
        {
            if (r.Kind == RegionKind.Box) { Box(pl, slot, Dims.Real(r.Min), Dims.Real(r.Max), color); return; }
            if (Dims.Of(r.Min.Y) != (pl.Entity?.Pos?.Dimension ?? 0)) { ClearBox(pl, slot); return; }
            var list = new List<BlockPos>();
            int step = 1;
            while ((long)r.H / step * (r.W + r.L) * 2 > 12000) step *= 2;
            for (int y = r.Min.Y; y <= r.Max.Y; y = y == r.Max.Y ? y + 1 : Math.Min(r.Max.Y, y + step))
                for (int x = r.Min.X; x <= r.Max.X; x++)
                    for (int z = r.Min.Z; z <= r.Max.Z; z++)
                        if (r.Contains(x, y, z) && !(r.Contains(x - 1, y, z) && r.Contains(x + 1, y, z) && r.Contains(x, y, z - 1) && r.Contains(x, y, z + 1))) list.Add(new BlockPos(x, y, z));
            try { sapi.World.HighlightBlocks(pl, slot, list, new List<int> { color }); } catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning("[vawe] highlight failed: " + e.Message); }
        }

        object BuiltInWorkspace(string uid, bool create)
        {
            var we = sapi.ModLoader.GetModSystem("Vintagestory.ServerMods.WorldEdit.WorldEdit");
            if (we == null) return null;
            var ws = we.GetType().GetMethod("GetWorkSpace")?.Invoke(we, new object[] { uid });
            var pl = sapi.World.PlayerByUid(uid);
            if (ws == null && create && pl != null)
                ws = we.GetType().GetMethod("GetOrCreateWorkSpace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.Invoke(we, new object[] { pl });
            return ws;
        }

        /// <summary>Put these corners (or none) into the built-in editor. False when it is not there.</summary>
        bool SetBuiltInMarks(string uid, BlockPos a, BlockPos b)
        {
            try
            {
                var ws = BuiltInWorkspace(uid, a != null);
                if (ws == null) return false;
                var t = ws.GetType();
                if (a == null)
                {
                    foreach (var n in new[] { "StartMarker", "EndMarker", "StartMarkerExact", "EndMarkerExact" }) SetMember(ws, n, null);
                    t.GetMethod("HighlightSelectedArea")?.Invoke(ws, null);
                    return true;
                }
                SetMember(ws, "EndMarkerExact", new Vec3d(b.X + 0.5, b.Y + 0.5, b.Z + 0.5));
                t.GetMethod("SetStartPos")?.Invoke(ws, new object[] { new Vec3d(a.X + 0.5, a.Y + 0.5, a.Z + 0.5), true });
                return true;
            }
            catch (Exception e) { if (cfg.DebugLog) sapi.Logger.Warning("[vawe] built-in marks not set: " + (e.InnerException ?? e).Message); return false; }
        }

        static void SetMember(object o, string name, object value)
        {
            var f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var p = o.GetType().GetProperty(name, f);
            if (p != null && p.CanWrite) { p.SetValue(o, value); return; }
            o.GetType().GetField(name, f)?.SetValue(o, value);
        }

        // ------------------------------------------------------------------ marking

        /// <summary>First or second mark, as the selection's kind takes it (typed, looked at or clicked with the wand).</summary>
        string Mark(string uid, BlockPos at, bool first)
        {
            var sel = SelectionOf(uid);
            at = Dims.Flat(at);
            // a mark in another world starts over: one selection never spans two
            if (sel.P1 != null && Dims.Of(sel.P1.Y) != Dims.Of(at.Y) || sel.P2 != null && Dims.Of(sel.P2.Y) != Dims.Of(at.Y)) { sel.P1 = sel.P2 = null; sel.Sized = false; sel.Points.Clear(); }
            string text;
            switch (sel.Kind)
            {
                case SelKind.Cuboid:
                    if (first) sel.P1 = at; else sel.P2 = at;
                    text = (first ? "First" : "Second") + $" position set to {Show(at)}";
                    break;
                case SelKind.Extend:
                    if (first || sel.P1 == null) { sel.P1 = at; sel.P2 = at.Copy(); text = $"Started a selection at {Show(at)}"; }
                    else
                    {
                        var r = Region.Box(Region.Box(sel.P1, sel.P2) is var o ? new BlockPos(Math.Min(o.Min.X, at.X), Math.Min(o.Min.Y, at.Y), Math.Min(o.Min.Z, at.Z), 0) : at, new BlockPos(Math.Max(Math.Max(sel.P1.X, sel.P2.X), at.X), Math.Max(Math.Max(sel.P1.Y, sel.P2.Y), at.Y), Math.Max(Math.Max(sel.P1.Z, sel.P2.Z), at.Z), 0));
                        sel.P1 = r.Min; sel.P2 = r.Max;
                        text = $"Extended the selection to {Show(at)}";
                    }
                    break;
                case SelKind.Points:
                    if (first) sel.Points.Clear();
                    sel.Points.Add(at);
                    sel.P1 = sel.Points[0];
                    text = $"Point {sel.Points.Count} set to {Show(at)}";
                    break;
                default:
                    if (first)
                    {
                        sel.P1 = at; sel.Sized = false; sel.RX = sel.RY = sel.RZ = 0; sel.Y1 = sel.Y2 = at.Y;
                        text = $"Middle of the {sel.Name} set to {Show(at)}";
                    }
                    else
                    {
                        if (sel.P1 == null) return "Set the middle first (//pos1, or left click with the wand).";
                        int dx = at.X - sel.P1.X, dy = at.Y - sel.P1.Y, dz = at.Z - sel.P1.Z;
                        if (sel.Kind == SelKind.Cylinder)
                        {
                            sel.RX = sel.RZ = (int)Math.Round(Math.Sqrt((double)dx * dx + (double)dz * dz));
                            sel.Y1 = Math.Min(sel.P1.Y, at.Y); sel.Y2 = Math.Max(sel.P1.Y, at.Y);
                            text = $"Radius {sel.RX}, height {sel.Y2 - sel.Y1 + 1}";
                        }
                        else if (sel.Kind == SelKind.Sphere)
                        {
                            sel.RX = sel.RY = sel.RZ = (int)Math.Ceiling(Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz));
                            text = $"Radius {sel.RX}";
                        }
                        else
                        {
                            sel.RX = Math.Max(sel.RX, Math.Abs(dx)); sel.RY = Math.Max(sel.RY, Math.Abs(dy)); sel.RZ = Math.Max(sel.RZ, Math.Abs(dz));
                            text = $"Radii {sel.RX}, {sel.RY}, {sel.RZ}";
                        }
                        sel.Sized = true;
                    }
                    break;
            }
            SelectionChanged(uid, sel);
            var reg = sel.Region();
            return text + (reg != null && sel.Kind != SelKind.Points ? $" ({reg.Volume():N0})" : "") + ".";
        }

        /// <summary>Grow (or with minus numbers shrink) the selection: "plus" blocks towards d and "minus" blocks the other way.</summary>
        string Stretch(Selection sel, Vec3i d, int plus, int minus)
        {
            int axis = d.X != 0 ? 0 : d.Y != 0 ? 1 : 2;
            int sign = d.X + d.Y + d.Z;
            int worldLo = Dims.Base(sel.P1?.Y ?? 0), worldHi = worldLo + sapi.WorldManager.MapSizeY - 1;
            switch (sel.Kind)
            {
                case SelKind.Cylinder when axis == 1:
                    {
                        int up = sign > 0 ? plus : minus, down = sign > 0 ? minus : plus;
                        int y1 = Math.Max(worldLo, sel.Y1 - down), y2 = Math.Min(worldHi, sel.Y2 + up);
                        if (y1 > y2) return "That is more than its height.";
                        sel.Y1 = y1; sel.Y2 = y2;
                        return null;
                    }
                case SelKind.Cylinder:
                case SelKind.Sphere:
                case SelKind.Ellipsoid:
                    {
                        // round ones keep their middle: any sideways direction changes the radius all round
                        int by = Math.Max(plus, minus) > 0 ? Math.Max(plus, minus) : Math.Min(plus, minus);
                        if (sel.Kind == SelKind.Ellipsoid) { if (axis == 0) sel.RX = Math.Max(0, sel.RX + by); else if (axis == 1) sel.RY = Math.Max(0, sel.RY + by); else sel.RZ = Math.Max(0, sel.RZ + by); return null; }
                        if (sel.RX + by < 0) return "That is more than its radius.";
                        sel.RX += by; sel.RZ += by; if (sel.Kind == SelKind.Sphere) sel.RY += by;
                        return null;
                    }
                case SelKind.Points: return "Not for a list of points.";
            }
            var r = sel.Region();
            int[] lo = { r.Min.X, r.Min.Y, r.Min.Z }, hi = { r.Max.X, r.Max.Y, r.Max.Z };
            if (sign > 0) { hi[axis] += plus; lo[axis] -= minus; } else { lo[axis] -= plus; hi[axis] += minus; }
            if (axis == 1) { lo[1] = Math.Max(lo[1], worldLo); hi[1] = Math.Min(hi[1], worldHi); }
            if (lo[axis] > hi[axis]) return "That is more than its size.";
            // keep which corner is which
            BlockPos Corner(BlockPos p) => new BlockPos(p.X == r.Min.X ? lo[0] : hi[0], p.Y == r.Min.Y ? lo[1] : hi[1], p.Z == r.Min.Z ? lo[2] : hi[2], 0);
            var n1 = Corner(sel.P1); var n2 = new BlockPos(n1.X == lo[0] ? hi[0] : lo[0], n1.Y == lo[1] ? hi[1] : lo[1], n1.Z == lo[2] ? hi[2] : lo[2], 0);
            sel.P1 = n1; sel.P2 = n2;
            return null;
        }

        static void Shift(Selection sel, int dx, int dy, int dz)
        {
            BlockPos M(BlockPos p) => p == null ? null : new BlockPos(p.X + dx, p.Y + dy, p.Z + dz, 0);
            sel.P1 = M(sel.P1); sel.P2 = M(sel.P2); sel.Y1 += dy; sel.Y2 += dy;
            sel.Points = sel.Points.Select(M).ToList();
        }

        void SelectRegion(string uid, Region r)
        {
            var sel = new Selection { BuiltInSeen = MarksText(BuiltInMarks(uid)) };
            if (r.Kind == RegionKind.Box) { sel.P1 = r.Min.Copy(); sel.P2 = r.Max.Copy(); }
            else
            {
                bool round = r.RX == r.RZ && r.RX == r.RY;
                sel.Kind = r.Kind == RegionKind.Cylinder ? SelKind.Cylinder : round ? SelKind.Sphere : SelKind.Ellipsoid;
                sel.P1 = new BlockPos((int)r.CX, r.Kind == RegionKind.Ball ? (int)r.CY : r.Min.Y, (int)r.CZ, 0); sel.RX = (int)r.RX; sel.RY = (int)r.RY; sel.RZ = (int)r.RZ; sel.Y1 = r.Min.Y; sel.Y2 = r.Max.Y; sel.Sized = true;
            }
            selections[uid] = sel;
            SelectionChanged(uid, sel);
        }

        // ------------------------------------------------------------------ looking

        static readonly Vec3i[] Cardinals = { new Vec3i(0, 0, -1), new Vec3i(1, 0, 0), new Vec3i(0, 0, 1), new Vec3i(-1, 0, 0) }; // north east south west

        /// <summary>Directions as WorldEdit takes them: me (default), north, n, up, u, back, left, right, ... several with commas.</summary>
        List<Vec3i> Directions(string text, IServerPlayer pl, out string error)
        {
            error = null;
            var list = new List<Vec3i>();
            foreach (var raw in (string.IsNullOrEmpty(text) ? "me" : text).ToLowerInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                int turn = -1;
                switch (raw)
                {
                    case "n": case "north": list.Add(Cardinals[0]); continue;
                    case "e": case "east": list.Add(Cardinals[1]); continue;
                    case "s": case "south": list.Add(Cardinals[2]); continue;
                    case "w": case "west": list.Add(Cardinals[3]); continue;
                    case "u": case "up": list.Add(new Vec3i(0, 1, 0)); continue;
                    case "d": case "down": list.Add(new Vec3i(0, -1, 0)); continue;
                    case "m": case "me": case "f": case "forward": turn = 0; break;
                    case "r": case "right": turn = 1; break;
                    case "b": case "back": turn = 2; break;
                    case "l": case "left": turn = 3; break;
                    default: error = $"'{raw}' is not a direction. Use north, south, east, west, up, down, left, right, back or nothing (where you look)."; return null;
                }
                if (pl?.Entity == null) { error = "From the console, say which way: north, south, east, west, up or down."; return null; }
                var v = pl.Entity.Pos.GetViewVector();
                double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
                if (turn == 0 && Math.Abs(v.Y) > 0.924 * len) { list.Add(new Vec3i(0, v.Y > 0 ? 1 : -1, 0)); continue; } // steeper than 67.5 degrees, as in WorldEdit
                int c = Math.Abs(v.X) > Math.Abs(v.Z) ? (v.X > 0 ? 1 : 3) : (v.Z > 0 ? 2 : 0);
                list.Add(Cardinals[(c + turn) % 4]);
            }
            return list;
        }

        /// <summary>The first block on the player's line of sight, up to "range" away (liquids and thin air are looked through), or null.</summary>
        BlockPos LookedAt(IServerPlayer pl, double range)
        {
            var e = pl?.Entity;
            if (e == null) return null;
            var from = e.Pos.XYZ.Add(e.LocalEyePos.X, e.LocalEyePos.Y, e.LocalEyePos.Z);
            var v = e.Pos.GetViewVector();
            double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            if (len < 1e-6) return null;
            double dx = v.X / len, dy = v.Y / len, dz = v.Z / len;
            int x = (int)Math.Floor(from.X), y = (int)Math.Floor(from.Y), z = (int)Math.Floor(from.Z);
            int sx = Math.Sign(dx), sy = Math.Sign(dy), sz = Math.Sign(dz);
            double T(double p, double d) => d > 0 ? (Math.Floor(p) + 1 - p) / d : d < 0 ? (p - Math.Floor(p)) / -d : double.PositiveInfinity;
            double tx = T(from.X, dx), ty = T(from.Y, dy), tz = T(from.Z, dz);
            double ix = Math.Abs(1 / dx), iy = Math.Abs(1 / dy), iz = Math.Abs(1 / dz);
            int lo = Dims.Base((int)from.Y), hi = lo + sapi.WorldManager.MapSizeY;
            for (double t = 0; t <= range;)
            {
                if (y >= lo && y < hi)
                {
                    var b = SolidAt(x, y, z);
                    if (b != null && b.BlockId != 0) return new BlockPos(x, y, z, 0);
                }
                if (tx <= ty && tx <= tz) { x += sx; t = tx; tx += ix; }
                else if (ty <= tz) { y += sy; t = ty; ty += iy; }
                else { z += sz; t = tz; tz += iz; }
            }
            return null;
        }
    }
}
