using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Buildport.Core
{
    /// <summary>A Vintage Story build read from a WorldEdit / VAWE schematic (.json).</summary>
    public class VsBuild
    {
        public VsGrid Grid;
        public string GameVersion;
        /// <summary>Water or lava sharing a cell with a block (VS keeps liquids in their own layer).</summary>
        public Dictionary<int, string> Fluids = new Dictionary<int, string>();
        /// <summary>What a block keeps in its block entity rather than its name: its type (clutter, crates), its angle, an open door.</summary>
        public Dictionary<int, VsCellData> Data = new Dictionary<int, VsCellData>();
        public int Decor, OtherEntities, BadChisels, OtherData;
    }

    public class VsCellData
    {
        public string Type;
        /// <summary>Quarter turns counter-clockwise seen from above (Vintage Story's own direction).</summary>
        public int Turns;
        public bool HasAngle;
        // Doors and trapdoors
        public bool Door, Trapdoor, Open, MirroredHinge;
        public int AttachedFace, RotDeg;

        static float F(Dictionary<string, object> t, string k) => t.TryGetValue(k, out var v) && v is float f ? f : 0;
        static bool B(Dictionary<string, object> t, string k) => t.TryGetValue(k, out var v) && v is bool b && b;
        static int I(Dictionary<string, object> t, string k) => t.TryGetValue(k, out var v) && v is int i ? i : 0;

        /// <summary>Null when the block entity holds nothing that changes which Minecraft block fits.</summary>
        public static VsCellData From(Dictionary<string, object> t)
        {
            var d = new VsCellData { Type = t.TryGetValue("type", out var ty) ? ty as string : null };
            string angle = new[] { "rotateYRad", "meshAngle", "meshAngleRad" }.FirstOrDefault(t.ContainsKey);
            if (angle != null)
            {
                d.HasAngle = true;
                d.Turns = ((int)Math.Round(F(t, angle) / (Math.PI / 2)) % 4 + 4) % 4;
            }
            if (t.ContainsKey("rotateYRad") && t.ContainsKey("invertHandles")) { d.Door = true; d.Open = B(t, "opened"); d.MirroredHinge = B(t, "invertHandles"); }
            else if (t.ContainsKey("attachedFace") && t.ContainsKey("rotDeg")) { d.Trapdoor = true; d.Open = B(t, "opened"); d.AttachedFace = I(t, "attachedFace"); d.RotDeg = I(t, "rotDeg"); }
            return d.Type == null && !d.HasAngle && !d.Trapdoor ? null : d;
        }
    }

    public static class VsReader
    {
        public static bool IsVsSchematic(string path)
        {
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
            using var fs = File.OpenRead(path);
            var buf = new byte[Math.Min(4096, (int)fs.Length)];
            int n = fs.Read(buf, 0, buf.Length);
            string head = System.Text.Encoding.UTF8.GetString(buf, 0, n);
            return head.Contains("\"BlockCodes\"") || head.Contains("\"SizeX\"");
        }

        public static VsBuild Read(string path)
        {
            using var fs = File.OpenRead(path);
            using var doc = JsonDocument.Parse(fs, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 64 });
            var root = doc.RootElement;
            int sx = Int(root, "SizeX"), sy = Int(root, "SizeY"), sz = Int(root, "SizeZ");
            if (sx <= 0 || sy <= 0 || sz <= 0 || sx > 1024 || sy > 1024 || sz > 1024) throw new InvalidDataException("This is not a Vintage Story schematic with a usable size.");
            var b = new VsBuild { Grid = new VsGrid(sx, sy, sz), GameVersion = root.TryGetProperty("GameVersion", out var gv) ? gv.GetString() : null };
            var g = b.Grid;

            var codes = new Dictionary<int, string>();
            if (root.TryGetProperty("BlockCodes", out var bc))
                foreach (var p in bc.EnumerateObject()) if (int.TryParse(p.Name, out int id)) codes[id] = VsRegistry.Full(p.Value.GetString());

            var idx = root.GetProperty("Indices").EnumerateArray().Select(e => e.GetUInt32()).ToList();
            var ids = root.GetProperty("BlockIds").EnumerateArray().Select(e => e.GetInt32()).ToList();
            for (int i = 0; i < idx.Count && i < ids.Count; i++)
            {
                uint k = idx[i];
                int x = (int)(k & 1023), z = (int)(k >> 10 & 1023), y = (int)(k >> 20 & 1023);
                if (!g.In(x, y, z) || !codes.TryGetValue(ids[i], out var code)) continue;
                int cell = g.Index(x, y, z);
                bool fluid = IsFluid(code);
                if (g.Cells[cell] != 0)
                {
                    // Second entry for a cell = the liquid layer
                    if (fluid) b.Fluids[cell] = code;
                    else if (IsFluid(g.Codes[g.Cells[cell]])) { b.Fluids[cell] = g.Codes[g.Cells[cell]]; g.Cells[cell] = g.IdOf(code); }
                    continue;
                }
                g.Cells[cell] = g.IdOf(code);
            }

            if (root.TryGetProperty("DecorIndices", out var di)) b.Decor = di.GetArrayLength();
            if (root.TryGetProperty("Entities", out var en)) b.OtherEntities = en.GetArrayLength();

            if (root.TryGetProperty("BlockEntities", out var bes))
                foreach (var p in bes.EnumerateObject())
                {
                    if (!uint.TryParse(p.Name, out uint k)) continue;
                    int x = (int)(k & 1023), z = (int)(k >> 10 & 1023), y = (int)(k >> 20 & 1023);
                    if (!g.In(x, y, z)) continue;
                    int cell = g.Index(x, y, z);
                    string code = g.Codes[g.Cells[cell]];
                    if (code == null) continue;
                    if (!IsChisel(code))
                    {
                        // A block entity we can't read only costs its angle or type, the block itself stays
                        try { if (VsCellData.From(VsTree.Decode(p.Value.GetString())) is VsCellData cd) b.Data[cell] = cd; }
                        catch (Exception) { b.OtherData++; }
                        continue;
                    }
                    try
                    {
                        var tree = VsTree.Decode(p.Value.GetString());
                        var v = Voxels.FromVsTree(tree, id => codes.TryGetValue(id, out var c) ? c : null);
                        if (v != null && v.Filled > 0) g.Chisels[cell] = v; else b.BadChisels++;
                    }
                    catch (Exception) { b.BadChisels++; }
                }
            return b;
        }

        public static bool IsChisel(string code)
        {
            string c = code.Contains(':') ? code[(code.IndexOf(':') + 1)..] : code;
            return c.StartsWith("chiseledblock") || c.StartsWith("microblock");
        }

        static bool IsFluid(string code)
        {
            string c = code.Contains(':') ? code[(code.IndexOf(':') + 1)..] : code;
            return c.StartsWith("water-") || c.StartsWith("saltwater-") || c.StartsWith("boilingwater-") || c.StartsWith("lava-");
        }

        static int Int(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetInt32() : 0;
    }
}
