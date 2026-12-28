using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Buildport.Core
{
    /// <summary>
    /// Chisels &amp; Bits block data. Reads 1.12.2 (zlib "X" blob) and 1.18.2-1.21 (LZ4 "data" storage);
    /// writes the 1.20.1 format. Bits come back as <see cref="Voxels"/> whose materials are Minecraft block states
    /// ("minecraft:oak_planks" or "minecraft:oak_log[axis=y]").
    /// </summary>
    public static class ChiselsAndBits
    {
        public const string Block120 = "chiselsandbits:chiseled";
        public const string BlockEntity120 = "chiselsandbits:chiseled_block";

        /// <summary>Does this block entity hold C&amp;B bits?</summary>
        public static bool Holds(NbtTag be) =>
            be?.Compound != null && (be["X"]?.Type == NbtType.ByteArray || (be["data"]?.Type == NbtType.Compound && (be["data"]["compressed"] != null || be["data"]["chiseledData"] != null)));

        /// <summary>Reads the bits of a C&amp;B block entity, or null if it isn't one. legacyName turns a 1.12 id + meta into a modern state.</summary>
        public static Voxels Read(NbtTag be, Func<int, int, string> legacyName)
        {
            if (be?.Compound == null) return null;
            if (be["X"]?.Type == NbtType.ByteArray) return Read112((byte[])be["X"].Value, legacyName);
            if (be["data"]?.Type == NbtType.Compound) return ReadModern(be["data"]);
            return null;
        }

        // ================================================================== 1.18.2 - 1.21 (LZ4 storage)

        static Voxels ReadModern(NbtTag data)
        {
            NbtTag inner = data;
            if (data["compressed"] != null && data["data"] != null)
            {
                if (data["compressed"].Long != 0) inner = NbtTag.ReadBytes(Lz4.DecodeFrame((byte[])data["data"].Value), new ReadLimits { UnpackedBytes = Lz4.MaxDecoded });
                else inner = data["data"];
            }
            var storage = inner["chiseledData"] ?? throw new InvalidDataException("Chisels & Bits data has no bits.");
            var pal = storage["palette"]?.List ?? throw new InvalidDataException("Chisels & Bits data has no palette.");
            var raw = (byte[])storage["data"]?.Value ?? Array.Empty<byte>();
            var v = new Voxels();
            var map = new ushort[pal.Count];
            for (int i = 0; i < pal.Count; i++)
            {
                string st = StateFromEntry(pal[i]);
                map[i] = st == null || McImportHelpers.IsAir(st) ? (ushort)0 : (ushort)v.MaterialIndex(st);
            }
            int width = pal.Count <= 1 ? 0 : (int)Math.Ceiling(Math.Log2(pal.Count));
            for (int i = 0; i < Voxels.Count; i++)
            {
                int val = 0;
                for (int b = 0; b < width; b++)
                {
                    int bit = i * width + b;
                    if ((bit >> 3) < raw.Length && (raw[bit >> 3] >> (bit & 7) & 1) != 0) val |= 1 << b;
                }
                // C&B order: x*256 + y*16 + z
                int x = i >> 8, y = i >> 4 & 15, z = i & 15;
                v.Bits[Voxels.I(x, y, z)] = val < map.Length ? map[val] : (ushort)0;
            }
            v.Compact();
            return v;
        }

        static string StateFromEntry(NbtTag e)
        {
            var st = e["state"] ?? e["blockState"] ?? e["block_information"]?["state"];
            if (st?.Type == NbtType.String) return StateFromJson(st.String);
            if (st?.Type == NbtType.Compound) return McState.FromTag(st);
            if (e["Name"] != null || e["id"]?.Type == NbtType.String && e["properties"] != null) return McState.FromTag(e);
            return null;
        }


        public static string StateFromJson(string json)
        {
            try
            {
                using var d = JsonDocument.Parse(json);
                string name = (d.RootElement.TryGetProperty("Name", out var nm) ? nm : d.RootElement.GetProperty("id")).GetString();
                if (!d.RootElement.TryGetProperty("Properties", out var p) && !d.RootElement.TryGetProperty("properties", out p) || p.ValueKind != JsonValueKind.Object) return name;
                var kv = p.EnumerateObject().Select(o => o.Name + "=" + (o.Value.ValueKind == JsonValueKind.String ? o.Value.GetString() : o.Value.ToString())).OrderBy(s => s, StringComparer.Ordinal).ToList();
                return kv.Count == 0 ? name : name + "[" + string.Join(",", kv) + "]";
            }
            catch (Exception) { return null; }
        }

        public static string StateToJson(string state)
        {
            int b = state.IndexOf('[');
            string name = b >= 0 ? state[..b] : state;
            if (!name.Contains(':')) name = "minecraft:" + name;
            var sb = new StringBuilder("{\"Name\":").Append(JsonSerializer.Serialize(name));
            if (b >= 0)
            {
                var props = state[(b + 1)..].TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(kv => kv.Split('=')).Where(a => a.Length == 2).ToList();
                if (props.Count > 0)
                    sb.Append(",\"Properties\":{").Append(string.Join(",", props.Select(a => JsonSerializer.Serialize(a[0]) + ":" + JsonSerializer.Serialize(a[1])))).Append('}');
            }
            return sb.Append('}').ToString();
        }

        /// <summary>Block entity data for C&amp;B 1.20.1 (without id and position). Materials must be Minecraft states.</summary>
        public static NbtTag Write120(Voxels v)
        {
            v.Compact();
            var palette = new List<string> { "minecraft:air" };
            palette.AddRange(v.Materials);
            int width = palette.Count <= 1 ? 0 : (int)Math.Ceiling(Math.Log2(palette.Count));
            var raw = new byte[(Voxels.Count * width + 7) / 8];
            for (int i = 0; i < Voxels.Count; i++)
            {
                int x = i >> 8, y = i >> 4 & 15, z = i & 15;
                int val = v.Bits[Voxels.I(x, y, z)];
                for (int b = 0; b < width; b++)
                    if ((val >> b & 1) != 0) { int bit = i * width + b; raw[bit >> 3] |= (byte)(1 << (bit & 7)); }
            }
            NbtTag Info(string st) => NbtTag.Comp().Put("state", NbtTag.Of(StateToJson(st)));

            var storage = NbtTag.Comp()
                .Put("palette", NbtTag.ListOf(palette.Select(Info)))
                .Put("data", NbtTag.Of(raw));
            var counts = v.Counts();
            string main = v.Main() ?? "minecraft:air";
            // Statistics: the counts C&B needs to start; it works out light, collision and columns itself
            // (leaving those out makes it recalculate them on load).
            var stats = NbtTag.Comp()
                .Put("primary_block_information", Info(main))
                .Put("blockStates", NbtTag.ListOf(v.Materials.Select((m, i) => NbtTag.Comp().Put("block_information", Info(m)).Put("count", NbtTag.Of(counts[i + 1])))))
                .Put("blockCount", NbtTag.Of(v.Filled))
                .Put("blockShouldCheckWeakPowerCount", NbtTag.Of(0))
                .Put("totalLightLevel", NbtTag.Of(0));
            var inner = NbtTag.Comp().Put("chiseledData", storage).Put("statistics", stats);
            var payload = Lz4.EncodeFrame(inner.ToBytes());
            return NbtTag.Comp()
                .Put("version", NbtTag.Of(0))
                .Put("data", NbtTag.Comp().Put("compressed", NbtTag.Of(true)).Put("data", NbtTag.Of(payload)));
        }

        // ================================================================== 1.12.2 (zlib "X" blob)

        static Voxels Read112(byte[] blob, Func<int, int, string> legacyName)
        {
            byte[] buf;
            using (var z = new ZLibStream(new MemoryStream(blob), CompressionMode.Decompress))
            using (var ms = new MemoryStream()) { z.CopyTo(ms); buf = ms.ToArray(); }
            int p = 0;
            int VarInt()
            {
                int v = 0, shift = 0; byte b;
                do { if (p >= buf.Length) throw new InvalidDataException("Chisels & Bits data ended early."); b = buf[p++]; v |= (b & 0x7f) << shift; shift += 7; } while ((b & 0x80) != 0 && shift < 35);
                return v;
            }
            string Str() { int n = VarInt(); var s = Encoding.UTF8.GetString(buf, p, n); p += n; return s; }

            int version = VarInt();
            int types = VarInt();
            if (types <= 0 || types > 4096) throw new InvalidDataException("Chisels & Bits palette is not usable.");
            var states = new string[types];
            for (int i = 0; i < types; i++)
            {
                if (version == 0)
                {
                    int id = VarInt();
                    states[i] = id == 0 ? null : legacyName(id & 0xfff, id >> 12 & 0xf);
                }
                else if (version == 2)
                {
                    string name = Str(); Str();
                    states[i] = Name112(name);
                }
                else throw new InvalidDataException("Chisels & Bits blob version " + version + " is not read by MC2VS.");
            }
            int bits = Math.Max(1, 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(types - 1)));
            int byteOffset = VarInt();
            int bytesOfInterest = VarInt();
            int start = p, intOffset = byteOffset / 4;
            int IntAt(int k)
            {
                int j = k - intOffset;
                if (j < 0 || j * 4 + 3 >= bytesOfInterest || start + j * 4 + 3 >= buf.Length) return 0;
                int o = start + j * 4;
                return buf[o] << 24 | buf[o + 1] << 16 | buf[o + 2] << 8 | buf[o + 3];
            }

            var v = new Voxels();
            var map = states.Select(s => s == null || McImportHelpers.IsAir(s) ? (ushort)0 : (ushort)v.MaterialIndex(s)).ToArray();
            int offset = 0, bit = 0, cur = IntAt(0);
            for (int i = 0; i < Voxels.Count; i++)
            {
                int index = 0;
                for (int x = bits - 1; x >= 0; --x)
                {
                    if ((cur & 1 << bit) != 0) index |= 1 << x;
                    if (++bit >= 32) { offset++; bit = 0; cur = IntAt(offset); }
                }
                v.Bits[i] = index < map.Length ? map[index] : (ushort)0;   // 1.12 order is x | y << 4 | z << 8, the same as ours
            }
            v.Compact();
            return v;
        }

        /// <summary>"minecraft%3Astone?variant=granite" → a modern-ish state (the block name; properties dropped).</summary>
        static string Name112(string s)
        {
            string name = Uri.UnescapeDataString(s.Split('?', '&')[0]);
            return string.IsNullOrEmpty(name) || name == "air" || name == "minecraft:air" ? null : name;
        }
    }

    /// <summary>Just enough LZ4 for C&amp;B: reads LZ4 frames, writes them with stored (uncompressed) blocks.</summary>
    public static class Lz4
    {
        public static byte[] EncodeFrame(byte[] data)
        {
            var o = new MemoryStream();
            o.Write(new byte[] { 0x04, 0x22, 0x4D, 0x18 });
            byte flg = 0x60, bd = 0x70;   // version 01, independent blocks; 4 MB blocks
            o.WriteByte(flg); o.WriteByte(bd);
            o.WriteByte((byte)(XxHash32(new[] { flg, bd }, 0) >> 8 & 0xff));
            const int max = 4 << 20;
            for (int i = 0; i < data.Length; i += max)
            {
                int n = Math.Min(max, data.Length - i);
                uint size = (uint)n | 0x80000000u;
                o.Write(BitConverter.GetBytes(size));
                o.Write(data, i, n);
            }
            o.Write(new byte[4]);
            return o.ToArray();
        }

        public const int MaxDecoded = 4 << 20; // one block's carving is far smaller

        public static byte[] DecodeFrame(byte[] f)
        {
            if (f.Length < 7 || f[0] != 0x04 || f[1] != 0x22 || f[2] != 0x4D || f[3] != 0x18) throw new InvalidDataException("Not LZ4 data.");
            int p = 4;
            byte flg = f[p++]; p++; // BD
            bool blockSum = (flg & 0x10) != 0, contentSize = (flg & 0x08) != 0, contentSum = (flg & 0x04) != 0, dict = (flg & 0x01) != 0;
            if (contentSize) p += 8;
            if (dict) p += 4;
            p++; // header checksum
            var o = new MemoryStream();
            while (p + 4 <= f.Length)
            {
                uint size = BitConverter.ToUInt32(f, p); p += 4;
                if (size == 0) break;
                int n = (int)(size & 0x7fffffff);
                if (n > f.Length - p) throw new InvalidDataException("LZ4 data ended early.");
                if ((size & 0x80000000u) != 0) o.Write(f, p, n);
                else DecodeBlock(f, p, n, o);
                p += n;
                if (blockSum) p += 4;
            }
            return o.ToArray();
        }

        static void DecodeBlock(byte[] s, int p, int n, MemoryStream o)
        {
            int end = p + n;
            byte[] prior = o.ToArray();
            var dst = new List<byte>(prior);
            while (p < end)
            {
                int token = s[p++];
                int lit = token >> 4;
                if (lit == 15) { int b; do { b = s[p++]; lit += b; } while (b == 255); }
                for (int i = 0; i < lit; i++) dst.Add(s[p++]);
                if (p >= end) break;
                int off = s[p] | s[p + 1] << 8; p += 2;
                int len = token & 15;
                if (len == 15) { int b; do { b = s[p++]; len += b; } while (b == 255); }
                len += 4;
                if (dst.Count + (long)len > MaxDecoded) throw new InvalidDataException("LZ4 data unpacks to too much.");
                int from = dst.Count - off;
                if (off == 0 || from < 0) throw new InvalidDataException("Bad LZ4 data.");
                for (int i = 0; i < len; i++) dst.Add(dst[from + i]);
            }
            o.SetLength(0);
            o.Write(dst.ToArray());
        }

        public static uint XxHash32(byte[] d, uint seed)
        {
            const uint P1 = 2654435761u, P2 = 2246822519u, P3 = 3266489917u, P4 = 668265263u, P5 = 374761393u;
            static uint Rot(uint x, int r) => x << r | x >> (32 - r);
            int i = 0, n = d.Length;
            uint h;
            if (n >= 16)
            {
                uint v1 = seed + P1 + P2, v2 = seed + P2, v3 = seed, v4 = seed - P1;
                for (; i <= n - 16; i += 16)
                {
                    v1 = Rot(v1 + BitConverter.ToUInt32(d, i) * P2, 13) * P1;
                    v2 = Rot(v2 + BitConverter.ToUInt32(d, i + 4) * P2, 13) * P1;
                    v3 = Rot(v3 + BitConverter.ToUInt32(d, i + 8) * P2, 13) * P1;
                    v4 = Rot(v4 + BitConverter.ToUInt32(d, i + 12) * P2, 13) * P1;
                }
                h = Rot(v1, 1) + Rot(v2, 7) + Rot(v3, 12) + Rot(v4, 18);
            }
            else h = seed + P5;
            h += (uint)n;
            for (; i + 4 <= n; i += 4) h = Rot(h + BitConverter.ToUInt32(d, i) * P3, 17) * P4;
            for (; i < n; i++) h = Rot(h + d[i] * P5, 11) * P1;
            h ^= h >> 15; h *= P2; h ^= h >> 13; h *= P3; h ^= h >> 16;
            return h;
        }
    }
}
