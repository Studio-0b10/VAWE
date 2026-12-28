using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Vawe.Cui;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// What the VAWE CUI wizard asks for (1.8): the list of saved builds with their size and block count, and the
    /// settings. Also the box a whole batch covers, for its preview. Counting reads every file once, on a
    /// background thread, and keeps the answer until the file changes.
    /// </summary>
    public partial class VaweSystem
    {
        class BuildFacts { public long Bytes; public DateTime Written; public int SX, SY, SZ; public long Blocks = -1; public bool Counted; }
        readonly ConcurrentDictionary<string, BuildFacts> buildFacts = new ConcurrentDictionary<string, BuildFacts>(StringComparer.OrdinalIgnoreCase);
        volatile bool countingBuilds;

        static readonly Regex SizeRx = new Regex("\"Size([XYZ])\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);

        /// <summary>A schematic's size from the start of its file (the game writes SizeX/Y/Z first).</summary>
        static bool ReadSchematicSize(string path, out int sx, out int sy, out int sz)
        {
            sx = sy = sz = 0;
            try
            {
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
                var buf = new char[1024];
                int n;
                using (var r = new StreamReader(path)) n = r.ReadBlock(buf, 0, buf.Length);
                foreach (Match m in SizeRx.Matches(new string(buf, 0, n)))
                {
                    int v = int.Parse(m.Groups[2].Value);
                    switch (m.Groups[1].Value) { case "X": sx = v; break; case "Y": sy = v; break; default: sz = v; break; }
                }
                return sx > 0 && sy > 0 && sz > 0;
            }
            catch { return false; }
        }

        /// <summary>Blocks in a schematic: the entries of its "BlockIds" list, counted without loading the file.</summary>
        static long CountSchematicBlocks(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                byte[] key = Encoding.ASCII.GetBytes("\"BlockIds\":[");
                var buf = new byte[1 << 16];
                int matched = 0; bool inList = false, any = false; long commas = 0;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        byte b = buf[i];
                        if (!inList)
                        {
                            matched = b == key[matched] ? matched + 1 : (b == key[0] ? 1 : 0);
                            if (matched == key.Length) { inList = true; matched = 0; }
                        }
                        else if (b == ']') return any ? commas + 1 : 0;
                        else if (b == ',') commas++;
                        else if (b > ' ') any = true;
                    }
                }
                return -1;
            }
            catch { return -1; }
        }

        BuildFacts FactsOf(string path, bool count)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            if (buildFacts.TryGetValue(path, out var f) && f.Bytes == fi.Length && f.Written == fi.LastWriteTimeUtc && (!count || f.Counted)) return f;
            f = new BuildFacts { Bytes = fi.Length, Written = fi.LastWriteTimeUtc };
            ReadSchematicSize(path, out f.SX, out f.SY, out f.SZ);
            if (count)
            {
                f.Counted = true;
                if (!Mc.McImport.IsMinecraftFile(path)) f.Blocks = CountSchematicBlocks(path);
                else if (fi.Length <= 4 << 20) // a Minecraft file has to be unpacked whole for its size; big ones are shown without
                    try { (f.SX, f.SY, f.SZ, f.Blocks) = Mc.McImport.Measure(path, cfg.MaxImportSize); } catch { }
            }
            buildFacts[path] = f;
            return f;
        }

        // ------------------------------------------------------------------ batch preview box

        /// <summary>The box of a whole batch, from the pieces' file sizes, on the batch's first job (for /vawe preview).</summary>
        void SetBatchBox(int firstJobId, List<(string file, BlockPos at, int rot)> pieces)
        {
            var head = queue.FirstOrDefault(j => j.Id == firstJobId);
            if (head == null || pieces.Count < 2) return;
            int x1 = int.MaxValue, y1 = int.MaxValue, z1 = int.MaxValue, x2 = int.MinValue, y2 = int.MinValue, z2 = int.MinValue;
            foreach (var pc in pieces)
            {
                string path = ResolveSchematic(pc.file, out _);
                if (path == null || !ReadSchematicSize(path, out int sx, out int sy, out int sz)) return; // unknown size: no batch preview
                if (pc.rot == 90 || pc.rot == 270) (sx, sz) = (sz, sx);
                x1 = Math.Min(x1, pc.at.X); y1 = Math.Min(y1, pc.at.Y); z1 = Math.Min(z1, pc.at.Z);
                x2 = Math.Max(x2, pc.at.X + sx - 1); y2 = Math.Max(y2, pc.at.Y + sy - 1); z2 = Math.Max(z2, pc.at.Z + sz - 1);
            }
            head.BatchBox = new[] { x1, y1, z1, x2, Math.Min(y2, Dims.Base(y1) + sapi.WorldManager.MapSizeY - 1), z2 };
            head.BatchPieces = pieces.Count;
        }

        /// <summary>The box a held preview shows: the whole batch for a batch's first job, else the job itself.</summary>
        static bool HeldBounds(Job job, out BlockPos min, out BlockPos max)
        {
            if (job?.Held == true && job.BatchBox != null)
            {
                var b = job.BatchBox;
                min = new BlockPos(b[0], b[1], b[2]); max = new BlockPos(b[3], b[4], b[5]);
                return true;
            }
            return JobBounds(job, out min, out max);
        }

        // ------------------------------------------------------------------ requests from VAWE CUI

        void OnCuiRequest(IServerPlayer pl, CuiRequest req)
        {
            if (!pl.HasPrivilege(cfg.RequiredPrivilege) || req?.What == null) return;
            if (req.What == "settings") { cuiChannel.SendPacket(new CuiInfo { What = "settings", Settings = SettingsLines() }, pl); return; }
            if (req.What != "builds") return;

            // What is known already goes at once; the counting carries on in the background and sends again
            cuiChannel.SendPacket(BuildList(false, out bool missing), pl);
            if (!missing || countingBuilds) return;
            countingBuilds = true;
            string uid = pl.PlayerUID;
            Task.Run(() =>
            {
                try { BuildList(true, out _); }
                catch (Exception e) { sapi.Logger.Warning("[vawe] counting the saved builds failed: " + e.Message); }
                finally { countingBuilds = false; }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (sapi.World.PlayerByUid(uid) is IServerPlayer p && p.ConnectionState == EnumClientState.Playing && cuiClients.ContainsKey(uid))
                        cuiChannel.SendPacket(BuildList(false, out _), p);
                }, "vawe-builds");
            });
        }

        CuiInfo BuildList(bool count, out bool missing)
        {
            missing = false;
            var info = new CuiInfo { What = "builds" };
            string dir = WorldEditFolder();
            var single = new Dictionary<string, BuildFacts>(StringComparer.OrdinalIgnoreCase);
            var partOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(dir, "*.json"))
            {
                BuildFacts f = count ? FactsOf(path, true) : (buildFacts.TryGetValue(path, out var known) ? known : FactsOf(path, false));
                if (f == null) continue;
                if (!f.Counted) missing = true;
                string name = Path.GetFileNameWithoutExtension(path);
                single[name] = f;
                info.Builds.Add(new CuiBuild { Name = name, SizeX = f.SX, SizeY = f.SY, SizeZ = f.SZ, Blocks = f.Blocks, Bytes = f.Bytes });
            }
            // Minecraft builds: beside the others, and the ones players sent from their own PC
            foreach (var path in Directory.EnumerateFiles(dir).Concat(Directory.Exists(UploadFolder()) ? Directory.EnumerateFiles(UploadFolder(), "*.*", SearchOption.AllDirectories) : new string[0]).Where(Mc.McImport.IsMinecraftFile))
            {
                BuildFacts f = count ? FactsOf(path, true) : (buildFacts.TryGetValue(path, out var known) ? known : FactsOf(path, false));
                if (f == null) continue;
                if (!f.Counted) missing = true;
                info.Builds.Add(new CuiBuild { Name = Path.GetRelativePath(dir, path).Replace('\\', '/'), SizeX = f.SX, SizeY = f.SY, SizeZ = f.SZ, Blocks = f.Blocks, Bytes = f.Bytes });
            }
            // batch lists: the pieces' total and the box they cover together
            foreach (var path in Directory.EnumerateFiles(dir, "*.txt"))
            {
                int pieces = 0; long blocks = 0; bool known = true;
                int x1 = int.MaxValue, y1 = int.MaxValue, z1 = int.MaxValue, x2 = int.MinValue, y2 = int.MinValue, z2 = int.MinValue;
                try
                {
                    foreach (string raw in File.ReadLines(path))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        var t = line.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (t.Length < 4 || !int.TryParse(t[1], out int dx) || !int.TryParse(t[2], out int dy) || !int.TryParse(t[3], out int dz)) continue;
                        string nm = t[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? t[0][..^5] : t[0];
                        if (!single.TryGetValue(nm, out var f)) { known = false; continue; }
                        partOf[nm] = Path.GetFileName(path);
                        int rot = t.Length > 4 && int.TryParse(t[4], out int r) ? ((r % 360) + 360) % 360 : 0;
                        int sx = f.SX, sz = f.SZ; if (rot == 90 || rot == 270) (sx, sz) = (sz, sx);
                        pieces++;
                        if (f.Blocks >= 0) blocks += f.Blocks; else known = false;
                        x1 = Math.Min(x1, dx); y1 = Math.Min(y1, dy); z1 = Math.Min(z1, dz);
                        x2 = Math.Max(x2, dx + sx); y2 = Math.Max(y2, dy + f.SY); z2 = Math.Max(z2, dz + sz);
                    }
                }
                catch { continue; }
                if (pieces == 0) { foreach (var k in partOf.Where(kv => kv.Value == Path.GetFileName(path)).Select(kv => kv.Key).ToList()) partOf.Remove(k); continue; } // not a piece list
                info.Builds.Add(new CuiBuild { Name = Path.GetFileName(path), Pieces = pieces, SizeX = x2 - x1, SizeY = y2 - y1, SizeZ = z2 - z1, Blocks = known ? blocks : -1, Bytes = new FileInfo(path).Length });
            }
            foreach (var b in info.Builds) if (b.Pieces == 0 && partOf.TryGetValue(b.Name, out var list)) b.PartOf = list;
            info.Builds = info.Builds.OrderByDescending(b => b.Pieces > 0).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
            info.Partial = missing && !count;
            return info;
        }

        List<string> SettingsLines()
        {
            var lines = new List<string>();
            try
            {
                foreach (var p in JObject.FromObject(cfg).Properties())
                    lines.Add($"{p.Name} = {(p.Value.Type == JTokenType.String ? "\"" + p.Value + "\"" : p.Value.ToString(Newtonsoft.Json.Formatting.None))}");
            }
            catch (Exception e) { lines.Add("(could not read the settings: " + e.Message + ")"); }
            return lines;
        }
    }
}
