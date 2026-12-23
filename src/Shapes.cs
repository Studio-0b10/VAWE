using System;

namespace Vawe
{
    public enum ShapeKind { Sphere, Cylinder, Pyramid, Box, Custom }

    /// <summary>
    /// A sphere, cylinder or pyramid, solid or hollow. Hollow shells are watertight:
    /// a block belongs to the shell when it is inside the shape and one of its
    /// neighbours is outside the shape shrunk by (thickness - 1).
    /// </summary>
    public class Shape
    {
        public ShapeKind Kind;
        public int CX, CY, CZ;      // sphere: centre. cylinder / pyramid: centre of the bottom layer
        public int Radius;          // sphere / cylinder radius, pyramid: size (half-width of the base + 1)
        public double RX, RY, RZ;   // radii per axis (x, y, z) for ovals and part-block radii; 0 = round, use Radius
        public bool Caps;           // hollow cylinder: closed at the top and bottom
        public int Height;          // cylinder only
        public int Thickness;       // 0 = solid
        public int Half;            // 0 = whole, 1 = top half only (y >= centre), -1 = bottom half only (y < centre)
        public int X1, Y1, Z1, X2, Y2, Z2; // box only, inclusive
        public bool Faces;          // box only: true = all six sides (faces/outline), false = the four walls
        // Custom: a shape another mod added (see ShapeApi.cs). Offsets are from CX CY CZ.
        public string CustomName;
        public int[] Nums;
        public int[] CustomBox;                            // x1 y1 z1 x2 y2 z2, offsets, inclusive
        public Func<int, int, int, int> Classify;          // dx dy dz -> 0 outside, 1 plain block, 2+ a spot the mod finishes
        public bool Plain;                                 // -stepped: never ask the mod to finish spots

        public string Describe() => Kind switch
        {
            ShapeKind.Sphere => $"{(Thickness > 0 ? "hollow " : "")}{(Half > 0 ? "top half " : Half < 0 ? "bottom half " : "")}sphere radius {RadiusText()}",
            ShapeKind.Cylinder => $"{(Thickness > 0 ? "hollow " : "")}cylinder radius {RadiusText()} height {Height}",
            ShapeKind.Box => Faces ? "outline" : "walls",
            ShapeKind.Custom => CustomName + " " + string.Join(" ", Nums ?? new int[0]),
            _ => $"{(Thickness > 0 ? "hollow " : "")}pyramid size {Radius}",
        };

        /// <summary>Bounding box, inclusive.</summary>
        public void Bounds(out int x1, out int y1, out int z1, out int x2, out int y2, out int z2)
        {
            switch (Kind)
            {
                case ShapeKind.Sphere when RX > 0:
                    { int rx = (int)Math.Ceiling(RX), ry = (int)Math.Ceiling(RY), rz = (int)Math.Ceiling(RZ); x1 = CX - rx; x2 = CX + rx; y1 = CY - ry; y2 = CY + ry; z1 = CZ - rz; z2 = CZ + rz; return; }
                case ShapeKind.Cylinder when RX > 0:
                    { int rx = (int)Math.Ceiling(RX), rz = (int)Math.Ceiling(RZ); x1 = CX - rx; x2 = CX + rx; y1 = CY; y2 = CY + Height - 1; z1 = CZ - rz; z2 = CZ + rz; return; }
                case ShapeKind.Sphere:
                    x1 = CX - Radius; x2 = CX + Radius; y1 = CY - Radius; y2 = CY + Radius; z1 = CZ - Radius; z2 = CZ + Radius; return;
                case ShapeKind.Custom:
                    x1 = CX + CustomBox[0]; y1 = CY + CustomBox[1]; z1 = CZ + CustomBox[2]; x2 = CX + CustomBox[3]; y2 = CY + CustomBox[4]; z2 = CZ + CustomBox[5]; return;
                case ShapeKind.Box:
                    x1 = X1; y1 = Y1; z1 = Z1; x2 = X2; y2 = Y2; z2 = Z2; return;
                case ShapeKind.Cylinder:
                    x1 = CX - Radius; x2 = CX + Radius; y1 = CY; y2 = CY + Height - 1; z1 = CZ - Radius; z2 = CZ + Radius; return;
                default:
                    int h = Radius - 1;
                    x1 = CX - h; x2 = CX + h; y1 = CY; y2 = CY + h; z1 = CZ - h; z2 = CZ + h; return;
            }
        }

        static double Oval(double d, double r) => (r += 0.5) <= 0 ? 2 : d * d / (r * r);

        /// <summary>"5" or, for an oval, the radii: "5,7".</summary>
        string RadiusText() => RX <= 0 ? Radius.ToString() : Kind == ShapeKind.Sphere ? FormattableString.Invariant($"{RX},{RY},{RZ}") : FormattableString.Invariant($"{RX},{RZ}");

        bool Inside(int x, int y, int z, int shrink)
        {
            long dx = x - CX, dy = y - CY, dz = z - CZ;
            switch (Kind)
            {
                case ShapeKind.Sphere when RX > 0:
                    return Oval(dx, RX - shrink) + Oval(dy, RY - shrink) + Oval(dz, RZ - shrink) < 1;
                case ShapeKind.Cylinder when RX > 0:
                    return dy >= 0 && dy < Height && Oval(dx, RX - shrink) + Oval(dz, RZ - shrink) < 1;
                case ShapeKind.Sphere:
                    {
                        double r = Radius - shrink + 0.5;
                        return r > 0 && dx * dx + dy * dy + dz * dz < r * r;
                    }
                case ShapeKind.Cylinder:
                    {
                        if (dy < 0 || dy >= Height) return false;
                        double r = Radius - shrink + 0.5;
                        return r > 0 && dx * dx + dz * dz < r * r;
                    }
                default:
                    {
                        if (dy < shrink) return false;
                        long half = Radius - 1 - dy - shrink;
                        return half >= 0 && Math.Abs(dx) <= half && Math.Abs(dz) <= half;
                    }
            }
        }

        public bool Contains(int x, int y, int z)
        {
            if (Kind == ShapeKind.Custom) return Classify != null && Classify(x - CX, y - CY, z - CZ) > 0;
            if (Kind == ShapeKind.Box)
            {
                int t = Math.Max(1, Thickness);
                if (x < X1 || x > X2 || y < Y1 || y > Y2 || z < Z1 || z > Z2) return false;
                if (x < X1 + t || x > X2 - t || z < Z1 + t || z > Z2 - t) return true;
                return Faces && (y < Y1 + t || y > Y2 - t);
            }
            if (Half > 0 && y < CY) return false;
            if (Half < 0 && y >= CY) return false;
            if (!Inside(x, y, z, 0)) return false;
            if (Thickness <= 0) return true;
            int s = Thickness - 1;
            // Hollow cylinders are open at top and bottom: only look sideways
            if (!Inside(x + 1, y, z, s) || !Inside(x - 1, y, z, s) || !Inside(x, y, z + 1, s) || !Inside(x, y, z - 1, s)) return true;
            if (Kind == ShapeKind.Cylinder) return Caps && (y < CY + Thickness || y >= CY + Height - Thickness);
            return !Inside(x, y + 1, z, s) || !Inside(x, y - 1, z, s);
        }

        /// <summary>Quick test whether a box (min inclusive, max exclusive) can hold any block of the shape.</summary>
        public bool BoxMayContain(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            if (Kind == ShapeKind.Pyramid || Kind == ShapeKind.Custom) return true;
            if (Kind == ShapeKind.Box)
            {
                int t = Math.Max(1, Thickness);
                bool inner = minX >= X1 + t && maxX - 1 <= X2 - t && minZ >= Z1 + t && maxZ - 1 <= Z2 - t;
                if (!inner) return true;
                return Faces && (minY < Y1 + t || maxY - 1 > Y2 - t);
            }
            // nearest and farthest point of the box from the axis / centre
            double nx = Near(CX, minX, maxX - 1), nz = Near(CZ, minZ, maxZ - 1);
            double fx = Far(CX, minX, maxX - 1), fz = Far(CZ, minZ, maxZ - 1);
            double near2, far2;
            if (Kind == ShapeKind.Sphere)
            {
                double ny = Near(CY, minY, maxY - 1), fy = Far(CY, minY, maxY - 1);
                near2 = nx * nx + ny * ny + nz * nz; far2 = fx * fx + fy * fy + fz * fz;
            }
            else { near2 = nx * nx + nz * nz; far2 = fx * fx + fz * fz; }
            if (RX > 0 || Caps)
            {
                double big = Math.Max(Math.Max(RX, RZ), Math.Max(Kind == ShapeKind.Sphere ? RY : 0, RX > 0 ? 0 : Radius)) + 1.5;
                return near2 <= big * big;
            }
            double outer = Radius + 1.5;
            if (near2 > outer * outer) return false;
            if (Thickness > 0)
            {
                double inner = Radius - Thickness - 1.5;
                if (inner > 0 && far2 < inner * inner) return false;
            }
            return true;
        }

        static double Near(int c, int lo, int hi) => c < lo ? lo - c : c > hi ? c - hi : 0;
        static double Far(int c, int lo, int hi) => Math.Max(Math.Abs(c - lo), Math.Abs(hi - c));
    }
}
