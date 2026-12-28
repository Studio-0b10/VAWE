using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Buildport.Core
{
    /// <summary>
    /// Vintage Story's block entity data as it sits in a schematic: a "tree attribute" written in binary,
    /// then turned into text with Ascii85. Values: int, long, double, float, string, tree (Dictionary), item stack (read only),
    /// byte[], bool, string[], int[], float[], double[], long[], bool[].
    /// </summary>
    public static class VsTree
    {
        public static Dictionary<string, object> Decode(string text) => Read(Ascii85Decode(text));
        public static string Encode(Dictionary<string, object> tree) => Ascii85Encode(Write(tree));

        // ------------------------------------------------------------------ binary tree

        public static Dictionary<string, object> Read(byte[] bytes)
        {
            using var r = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            return ReadTree(r, 0);
        }

        static Dictionary<string, object> ReadTree(BinaryReader r, int depth)
        {
            if (depth > 30) throw new InvalidDataException("Block entity data nested too deep.");
            var d = new Dictionary<string, object>();
            while (r.BaseStream.Position < r.BaseStream.Length)
            {
                byte id = r.ReadByte();
                if (id == 0) break;
                string key = r.ReadString();
                d[key] = id switch
                {
                    1 => r.ReadInt32(),
                    2 => r.ReadInt64(),
                    3 => r.ReadDouble(),
                    4 => r.ReadSingle(),
                    5 => r.ReadString(),
                    6 => ReadTree(r, depth + 1),
                    7 => ReadStack(r, depth + 1),
                    8 => r.ReadBytes(r.ReadUInt16()),
                    9 => r.ReadBoolean(),
                    10 => Arr(r, () => r.ReadString()),
                    11 => Arr(r, () => r.ReadInt32()),
                    12 => Arr(r, () => r.ReadSingle()),
                    13 => Arr(r, () => r.ReadDouble()),
                    15 => Arr(r, () => r.ReadInt64()),
                    16 => Arr(r, () => r.ReadBoolean()),
                    _ => throw new NotSupportedException("Block entity value type " + id + " is not read by MC2VS."),
                };
            }
            return d;
        }

        /// <summary>An item or block in a chest, shelf or crate. Null = an empty slot. Read only, so the rest of the block's data can be used.</summary>
        static Dictionary<string, object> ReadStack(BinaryReader r, int depth)
        {
            if (r.ReadBoolean()) return null;
            return new Dictionary<string, object> { ["class"] = r.ReadInt32(), ["id"] = r.ReadInt32(), ["stacksize"] = r.ReadInt32(), ["attributes"] = ReadTree(r, depth) };
        }

        static T[] Arr<T>(BinaryReader r, Func<T> one)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 10_000_000) throw new InvalidDataException("Bad array length in block entity data.");
            var a = new T[n];
            for (int i = 0; i < n; i++) a[i] = one();
            return a;
        }

        public static byte[] Write(Dictionary<string, object> tree)
        {
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) WriteTree(w, tree);
            return ms.ToArray();
        }

        static void WriteTree(BinaryWriter w, Dictionary<string, object> tree)
        {
            foreach (var kv in tree)
            {
                switch (kv.Value)
                {
                    case int v: Head(w, 1, kv.Key); w.Write(v); break;
                    case long v: Head(w, 2, kv.Key); w.Write(v); break;
                    case double v: Head(w, 3, kv.Key); w.Write(v); break;
                    case float v: Head(w, 4, kv.Key); w.Write(v); break;
                    case string v: Head(w, 5, kv.Key); w.Write(v); break;
                    case Dictionary<string, object> v: Head(w, 6, kv.Key); WriteTree(w, v); break;
                    case byte[] v: Head(w, 8, kv.Key); w.Write((ushort)v.Length); w.Write(v); break;
                    case bool v: Head(w, 9, kv.Key); w.Write(v); break;
                    case string[] v: Head(w, 10, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case int[] v: Head(w, 11, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case float[] v: Head(w, 12, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case double[] v: Head(w, 13, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case long[] v: Head(w, 15, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case bool[] v: Head(w, 16, kv.Key); w.Write(v.Length); foreach (var x in v) w.Write(x); break;
                    case null: break;
                    default: throw new NotSupportedException("Can't write a " + kv.Value.GetType().Name + " into block entity data.");
                }
            }
            w.Write((byte)0);
        }

        static void Head(BinaryWriter w, byte id, string key) { w.Write(id); w.Write(key); }

        // ------------------------------------------------------------------ Ascii85, as Vintage Story writes it (no <~ ~>, 'z' for four zero bytes)

        public static string Ascii85Encode(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 5 / 4 + 8);
            var t = new char[5];
            int i = 0;
            for (; i <= b.Length - 4; i += 4)
            {
                uint v = (uint)b[i] << 24 | (uint)b[i + 1] << 16 | (uint)b[i + 2] << 8 | b[i + 3];
                if (v == 0) { sb.Append('z'); continue; }
                for (int k = 4; k >= 0; k--) { t[k] = (char)('!' + v % 85); v /= 85; }
                sb.Append(t);
            }
            int rem = b.Length - i;
            if (rem > 0)
            {
                uint v = 0;
                for (int j = 0; j < rem; j++) v |= (uint)b[i + j] << (24 - 8 * j);
                for (int k = 4; k >= 0; k--) { t[k] = (char)('!' + v % 85); v /= 85; }
                sb.Append(t, 0, rem + 1);
            }
            return sb.ToString();
        }

        public static byte[] Ascii85Decode(string s)
        {
            var o = new List<byte>(s.Length * 4 / 5 + 4);
            int count = 0;
            long v = 0;
            foreach (char c in s)
            {
                if (c == 'z' && count == 0) { o.Add(0); o.Add(0); o.Add(0); o.Add(0); continue; }
                if (c < '!' || c > 'u') throw new FormatException("Not Ascii85 block entity data.");
                v = v * 85 + (c - '!');
                if (++count == 5)
                {
                    if (v > uint.MaxValue) throw new FormatException("Bad Ascii85 group.");
                    o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v);
                    v = 0; count = 0;
                }
            }
            if (count > 0)
            {
                if (count == 1) throw new FormatException("Bad Ascii85 ending.");
                int n = count - 1;
                for (; count < 5; count++) v = v * 85 + 84;
                o.Add((byte)(v >> 24));
                if (n > 1) o.Add((byte)(v >> 16));
                if (n > 2) o.Add((byte)(v >> 8));
            }
            return o.ToArray();
        }
    }
}
