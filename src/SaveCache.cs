using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Keeps each chunk column's part of a save file (held late-pass blocks, liquids waiting to flow) as ready bytes,
    /// and only rebuilds the columns that changed. A save then costs the changed columns, not millions of blocks:
    /// in 1.7.6 writing 3.7 million waiting liquids every 10 seconds made 1.6-2.9 s ticks during a big paste.
    /// The file layout is unchanged: header, then per column (column, count, entries), then the block codes.
    /// </summary>
    class ColumnSaveCache
    {
        readonly Dictionary<long, byte[]> seg = new Dictionary<long, byte[]>();
        readonly HashSet<long> dirty = new HashSet<long>();
        readonly List<string> codes = new List<string>();          // only grows, so cached bytes stay valid
        readonly Dictionary<int, int> codeIndex = new Dictionary<int, int>();
        bool allDirty = true;

        public void Touch(long col) => dirty.Add(col);
        public void TouchAll() => allDirty = true;
        public void Reset() { seg.Clear(); dirty.Clear(); codes.Clear(); codeIndex.Clear(); allDirty = true; }

        public int Code(ICoreServerAPI api, int id)
        {
            if (id < 0) return -1;
            if (!codeIndex.TryGetValue(id, out int ci)) { ci = codes.Count; codeIndex[id] = ci; codes.Add(api.World.GetBlock(id)?.Code?.ToString() ?? "air"); }
            return ci;
        }

        /// <summary>Rebuild the changed columns (main thread), then write the file on a background thread.</summary>
        public void Save<T>(string file, Dictionary<long, Dictionary<int, T>> data, Action<BinaryWriter> header, Action<BinaryWriter, int, T> entry, Action<string> warn)
        {
            IEnumerable<long> todo = allDirty ? data.Keys.ToList() : dirty;
            if (allDirty) seg.Clear();
            foreach (long col in todo)
            {
                if (!data.TryGetValue(col, out var d) || d.Count == 0) { seg.Remove(col); continue; }
                var ms = new MemoryStream(d.Count * 16 + 12);
                using (var w = new BinaryWriter(ms))
                {
                    w.Write(col);
                    w.Write(d.Count);
                    foreach (var kv in d) entry(w, kv.Key, kv.Value);
                }
                seg[col] = ms.ToArray();
            }
            dirty.Clear();
            allDirty = false;

            var head = new MemoryStream();
            using (var w = new BinaryWriter(head)) { header(w); w.Write(seg.Count); }
            byte[] headBytes = head.ToArray();
            byte[][] parts = seg.Values.ToArray();   // the arrays themselves are never changed, only replaced
            string[] names = codes.ToArray();
            Task.Run(() =>
            {
                try
                {
                    using (var fs = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    using (var w = new BinaryWriter(fs))
                    {
                        w.Write(headBytes);
                        foreach (var p in parts) w.Write(p);
                        w.Write(names.Length);
                        foreach (var c in names) w.Write(c);
                    }
                    File.Copy(file + ".tmp", file, true);
                    File.Delete(file + ".tmp");
                }
                catch (Exception e) { warn(e.Message); }
            });
        }
    }
}
