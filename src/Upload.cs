using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Buildport.Core;
using Vawe.Cui;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// The menu's Import page: a Minecraft build from the player's own PC. It comes in small parts, is kept in memory until all of it
    /// is there, then read and converted once. Only a file that turns out to be a build is put in WorldEdit/uploads/(player)/.
    /// Nothing is placed: the player pastes it afterwards like any other build.
    /// </summary>
    public partial class VaweSystem
    {
        class Upload { public int Id; public string Name; public long Total; public MemoryStream Data; public double LastMs; public bool Checking; }
        readonly Dictionary<string, Upload> uploads = new Dictionary<string, Upload>();
        readonly SemaphoreSlim checkUpload = new SemaphoreSlim(1);
        const int MaxUploadsAtOnce = 4;
        const double UploadTimeoutMs = 60000;

        string UploadFolder() => Path.Combine(WorldEditFolder(), "uploads");

        long UploadMaxBytes(IServerPlayer pl) =>
            cfg.MaxUploadMB > 0 && !string.IsNullOrWhiteSpace(cfg.UploadPrivilege) && pl.HasPrivilege(cfg.UploadPrivilege) && pl.HasPrivilege(cfg.RequiredPrivilege) ? Math.Min(512, cfg.MaxUploadMB) * 1024L * 1024L : 0;

        void OnCuiUpload(IServerPlayer pl, CuiUpload p)
        {
            if (p == null || pl == null) return;
            string uid = pl.PlayerUID;
            void No(string why) { if (uploads.TryGetValue(uid, out var had) && had.Id == p.Id && !had.Checking) uploads.Remove(uid); cuiChannel.SendPacket(new CuiUploadReply { Id = p.Id, Error = why }, pl); }

            long max = UploadMaxBytes(pl);
            if (max <= 0) { No("This server does not take builds from your PC. Its owner can change that in ModConfig/vawe.json (UploadPrivilege)."); return; }
            uploads.TryGetValue(uid, out var up);
            double now = sapi.World.ElapsedMilliseconds;

            if (p.Stop) { if (up != null && up.Id == p.Id && !up.Checking) uploads.Remove(uid); return; }

            if (p.Data == null || p.Data.Length == 0) // asking to begin
            {
                if (up?.Checking == true) { No("Your last file is still being read. Try again in a moment."); return; }
                uploads.Remove(uid);
                foreach (var old in uploads.Where(kv => !kv.Value.Checking && now - kv.Value.LastMs > UploadTimeoutMs).Select(kv => kv.Key).ToList()) uploads.Remove(old);
                if (uploads.Count >= MaxUploadsAtOnce) { No("Other players are sending builds right now. Try again in a moment."); return; }
                string name = SafeUploadName(p.Name);
                if (name == null) { No("That is not a Minecraft build: it has to be a .schem, .schematic, .litematic or .nbt file."); return; }
                if (p.Total <= 0) { No("That file is empty."); return; }
                if (p.Total > max) { No($"That file is {p.Total / 1048576.0:0.0} MB; this server takes at most {max / 1048576} MB (MaxUploadMB in ModConfig/vawe.json)."); return; }
                uploads[uid] = new Upload { Id = p.Id, Name = name, Total = p.Total, Data = new MemoryStream(), LastMs = now };
                cuiChannel.SendPacket(new CuiUploadReply { Id = p.Id }, pl);
                return;
            }

            if (up == null || up.Id != p.Id || up.Checking) return; // parts of an upload that was refused or stopped
            if (p.Offset != up.Data.Length || p.Data.Length > CuiProtocol.UploadPart || up.Data.Length + p.Data.Length > up.Total) { No("The file did not arrive in one piece. Send it again."); return; }
            up.Data.Write(p.Data, 0, p.Data.Length);
            up.LastMs = now;
            bool all = up.Data.Length == up.Total;
            cuiChannel.SendPacket(new CuiUploadReply { Id = up.Id, Got = up.Data.Length, Checking = all }, pl);
            if (!all) return;

            up.Checking = true;
            bool free = Unlimited(uid);
            string who = pl.PlayerName;
            Task.Run(async () =>
            {
                CuiUploadReply r;
                await checkUpload.WaitAsync();
                try { r = TakeUpload(up, who, free); }
                catch (Exception e)
                {
                    bool plain = e is InvalidDataException;
                    if (!plain) sapi.Logger.Warning($"[vawe] {up.Name} from {who} could not be read: {e}");
                    r = new CuiUploadReply { Id = up.Id, Error = plain ? e.Message : "This file could not be read. The server log says why." };
                }
                finally { up.Data = null; checkUpload.Release(); }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (uploads.TryGetValue(uid, out var cur) && cur == up) uploads.Remove(uid);
                    sapi.Logger.Notification($"[vawe] {who} sent {up.Name} ({up.Total / 1024:N0} KB): " + (r.Error ?? $"saved as {r.Name}, {r.SizeX}x{r.SizeY}x{r.SizeZ}, {r.Blocks:N0} blocks"));
                    if (sapi.World.PlayerByUid(uid) is IServerPlayer p2 && p2.ConnectionState == EnumClientState.Playing && cuiClients.ContainsKey(uid))
                    {
                        cuiChannel.SendPacket(r, p2);
                        if (r.Error == null) ExpectAnomalies(uid, true, null);
                        if (r.Error == null) cuiChannel.SendPacket(BuildList(false, out _), p2);
                    }
                }, "vawe-upload");
            });
        }

        /// <summary>Reads the whole file under this player's limits, and saves it when it is good. Not on the main thread.</summary>
        CuiUploadReply TakeUpload(Upload up, string who, bool free)
        {
            byte[] bytes = up.Data.ToArray();
            string dir = Path.Combine(UploadFolder(), SafeWord(who, 40) ?? "player");
            string name = FreeUploadName(dir, up.Name, bytes);
            // Read it outside the WorldEdit folder first, so nobody can paste a file that has not been looked at
            string wait = Path.Combine(sapi.GetOrCreateDataPath("VaweImport"), "incoming");
            Directory.CreateDirectory(wait);
            string tmp = Path.Combine(wait, name);
            try
            {
                File.WriteAllBytes(tmp, bytes);
                var limits = Mc.McImport.FileLimits(cfg.MaxImportSize);
                // Players who are not admins: small files that unpack to gigabytes are turned away early
                limits.Tags = free ? 40_000_000 : 6_000_000;
                if (!free) { limits.UnpackedBytes = 256L << 20; limits.Volume = 64_000_000; }
                var f = Mc.McImport.Check(sapi, tmp, limits);
                string tooBig = BlockLimitError(free, f.Blocks, "This build");
                if (tooBig != null) throw new InvalidDataException(tooBig);

                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, name);
                if (!File.Exists(path))
                {
                    if (!free && cfg.MaxUploadsPerPlayer > 0)
                        foreach (var old in new DirectoryInfo(dir).GetFiles().OrderByDescending(x => x.LastWriteTimeUtc).Skip(cfg.MaxUploadsPerPlayer - 1)) old.Delete();
                    File.Move(tmp, path);
                }
                var fi = new FileInfo(path);
                buildFacts[path] = new BuildFacts { Bytes = fi.Length, Written = fi.LastWriteTimeUtc, SX = f.SizeX, SY = f.SizeY, SZ = f.SizeZ, Blocks = f.Blocks, Counted = true };
                return new CuiUploadReply
                {
                    Id = up.Id, Got = up.Total, Name = Path.GetRelativePath(WorldEditFolder(), path).Replace('\\', '/'),
                    SizeX = f.SizeX, SizeY = f.SizeY, SizeZ = f.SizeZ, Blocks = f.Blocks, Summary = f.Summary, Warnings = f.Warnings,
                };
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>The file's own name when it is free or holds the same build already, else with a number.</summary>
        static string FreeUploadName(string dir, string name, byte[] bytes)
        {
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int i = 1; ; i++)
            {
                string n = i == 1 ? name : $"{stem}_{i}{ext}", p = Path.Combine(dir, n);
                if (!File.Exists(p) || new FileInfo(p).Length == bytes.Length && File.ReadAllBytes(p).AsSpan().SequenceEqual(bytes)) return n;
            }
        }

        /// <summary>A name that is safe on every system and easy to type: letters, digits, - and _. Null when it is no Minecraft build.</summary>
        static string SafeUploadName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 260) return null;
            name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            int dot = name.LastIndexOf('.');
            if (dot < 0) return null;
            string ext = name.Substring(dot).ToLowerInvariant();
            return Mc.McImport.Extensions.Contains(ext) ? (SafeWord(name.Substring(0, dot), 60) ?? "build") + ext : null;
        }

        static readonly HashSet<string> WindowsWords = new HashSet<string>(new[] { "con", "prn", "aux", "nul" }.Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { "com" + i, "lpt" + i })));

        static string SafeWord(string s, int max)
        {
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
            {
                if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') sb.Append(c);
                else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
                if (sb.Length == max) break;
            }
            string r = sb.ToString().Trim('_', '-');
            return r.Length == 0 ? null : WindowsWords.Contains(r) || char.IsDigit(r[0]) ? "build_" + r : r;
        }
    }
}
