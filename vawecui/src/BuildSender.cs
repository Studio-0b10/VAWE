using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>
    /// The Import tab's work: finds Minecraft builds on this computer and sends the one the player picks to the server, in small parts.
    /// It only looks at names, sizes and dates; a file is opened when the player presses Send, and no other file ever leaves the computer.
    /// </summary>
    public class BuildSender
    {
        public class Found { public string Path, Name, Folder; public long Bytes; public DateTime Written; }

        static readonly string[] Kinds = { ".schem", ".schematic", ".litematic", ".nbt" };
        const int MostFiles = 2000, Deep = 4;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        public List<Found> Files;              // null until looked
        public bool Looking;
        public Found Pick;
        public string Error;
        public CuiUploadReply Done;            // the last build that arrived

        byte[] data;                           // being sent now
        int id;
        long sent, got;
        bool asked, checking;
        long lastMs;
        readonly long tick;

        public BuildSender(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi; this.sys = sys;
            capi.Event.FileDrop += OnDrop;
            tick = capi.Event.RegisterGameTickListener(_ => Watch(), 1000);
        }

        public void Dispose() { capi.Event.FileDrop -= OnDrop; capi.Event.UnregisterGameTickListener(tick); }

        /// <summary>The largest file this server takes from this player, 0 = none.</summary>
        public long Max => sys.State != null && (sys.State.Features & CuiProtocol.FeatureUpload) != 0 ? sys.State.UploadMaxBytes : 0;
        public bool Sending => data != null;
        public static bool IsBuild(string path) => Kinds.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());
        public static string Size(long bytes) => bytes < 10 * 1024 ? $"{bytes / 1024.0:0.0} KB" : bytes < 1024 * 1024 ? $"{bytes / 1024:N0} KB" : $"{bytes / 1048576.0:0.0} MB";

        // What, if changed, needs the page drawn again
        public string Layout() => $"{Files?.Count}{Looking}{Pick?.Path}{Error}{Done?.Id}{Sending}{checking}{Max}";

        public string Progress() => !Sending ? "" : checking ? "The server is reading it..." : $"Sending: {Size(got)} of {Size(data.Length)}, {100.0 * got / data.Length:0}%";

        // ------------------------------------------------------------------ finding files

        static IEnumerable<string> Folders(string own)
        {
            if (!string.IsNullOrWhiteSpace(own)) yield return own;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string mc in new[] { Path.Combine(app, ".minecraft"), Path.Combine(home, ".minecraft"), Path.Combine(home, "Library", "Application Support", "minecraft") }.Distinct())
            {
                yield return Path.Combine(mc, "schematics");                      // Litematica
                yield return Path.Combine(mc, "config", "worldedit", "schematics");
                yield return Path.Combine(mc, "WorldEdit", "schematics");
            }
            yield return Path.Combine(home, "Downloads");
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        public void Look()
        {
            if (Looking) return;
            Looking = true;
            string own = sys.Cfg.ImportFolder;
            Task.Run(() =>
            {
                var found = new Dictionary<string, Found>(StringComparer.OrdinalIgnoreCase);
                var how = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = Deep, IgnoreInaccessible = true };
                foreach (string dir in Folders(own))
                    try
                    {
                        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                        foreach (string f in Directory.EnumerateFiles(dir, "*.*", how))
                        {
                            if (!IsBuild(f)) continue;
                            if (!found.ContainsKey(f)) found[f] = Make(f);
                            if (found.Count >= MostFiles) break;
                        }
                    }
                    catch { } // a folder that cannot be read is left out
                var list = found.Values.OrderByDescending(f => f.Written).ToList();
                capi.Event.EnqueueMainThreadTask(() => { Files = list; Looking = false; sys.RaiseChanged(); }, "vawe-look");
            });
        }

        static Found Make(string path)
        {
            var fi = new FileInfo(path);
            return new Found { Path = fi.FullName, Name = fi.Name, Folder = fi.Directory?.Name ?? "", Bytes = fi.Length, Written = fi.LastWriteTime };
        }

        /// <summary>A path typed in the box: a file is picked, a folder is looked through from now on.</summary>
        public void Type(string text)
        {
            text = (text ?? "").Trim().Trim('"');
            try
            {
                if (IsBuild(text) && File.Exists(text)) { Choose(Make(text)); return; }
                if (text.Length > 0 && !Directory.Exists(text)) { Error = "There is no such folder or build on your PC."; sys.RaiseChanged(); return; }
            }
            catch (Exception e) { Error = e.Message; sys.RaiseChanged(); return; }
            Error = null;
            sys.Cfg.ImportFolder = text;
            sys.SaveConfig();
            Look();
            sys.RaiseChanged();
        }

        public void Choose(Found f) { if (Sending) return; Pick = f; Error = null; Done = null; sys.RaiseChanged(); }

        /// <summary>A build dragged onto the game window: the Import tab opens with it picked. It is not sent before the player presses Send.</summary>
        void OnDrop(FileDropEvent e)
        {
            if (e.Handled || sys.State == null || sys.State.GhostOnly || sys.Cfg.ClassicMode || !IsBuild(e.Filename)) return;
            e.Handled = true;
            string path = e.Filename;
            capi.Event.EnqueueMainThreadTask(() =>
            {
                try { Choose(Make(path)); } catch (Exception x) { Error = x.Message; }
                sys.OpenWizard(WizardDialog.TImport);
            }, "vawe-drop");
        }

        // ------------------------------------------------------------------ sending

        public void Send()
        {
            if (Sending || Pick == null) return;
            Error = null; Done = null;
            try
            {
                long size = new FileInfo(Pick.Path).Length;
                if (size > Max) Error = $"This file is {Size(size)}; this server takes at most {Size(Max)}.";
                else if (size == 0) Error = "This file is empty.";
                else data = File.ReadAllBytes(Pick.Path);
            }
            catch (Exception e) { Error = "The file could not be opened: " + e.Message; }
            if (data != null)
            {
                id = Math.Max(1, Environment.TickCount & 0x7fffffff);
                sent = got = 0; asked = checking = false; lastMs = capi.World.ElapsedMilliseconds;
                sys.Send(new CuiUpload { Id = id, Name = Pick.Name, Total = data.Length });
            }
            sys.RaiseChanged();
        }

        public void Stop()
        {
            if (!Sending || checking) return;
            sys.Send(new CuiUpload { Id = id, Stop = true });
            data = null;
            sys.RaiseChanged();
        }

        public void OnReply(CuiUploadReply r)
        {
            if (data == null || r.Id != id) return;
            lastMs = capi.World.ElapsedMilliseconds;
            if (r.Error != null) { Error = r.Error; data = null; }
            else if (r.Name != null) { Done = r; data = null; Pick = null; }
            else
            {
                asked = true; got = r.Got; checking = r.Checking;
                // a few parts ahead of what the server has said it got, so the file never fills the line
                while (sent < data.Length && sent < got + (long)CuiProtocol.UploadAhead * CuiProtocol.UploadPart)
                {
                    int n = (int)Math.Min(CuiProtocol.UploadPart, data.Length - sent);
                    sys.Send(new CuiUpload { Id = id, Offset = sent, Data = data.AsSpan((int)sent, n).ToArray() });
                    sent += n;
                }
            }
            sys.RaiseChanged();
        }

        void Watch()
        {
            if (data == null || checking || capi.World.ElapsedMilliseconds - lastMs < 30000) return;
            Error = asked ? "The server stopped answering. Send it again." : "The server did not answer.";
            data = null;
            sys.RaiseChanged();
        }
    }
}
