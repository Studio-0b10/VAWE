using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Vawe.Mc
{
    public enum NbtType : byte { End, Byte, Short, Int, Long, Float, Double, ByteArray, String, List, Compound, IntArray, LongArray }

    /// <summary>Minimal reader for Minecraft's NBT format (gzip or plain).</summary>
    public class NbtTag
    {
        public NbtType Type;
        public object Value;

        public NbtTag(NbtType t, object v) { Type = t; Value = v; }

        public Dictionary<string, NbtTag> Compound => Value as Dictionary<string, NbtTag>;
        public List<NbtTag> List => Value as List<NbtTag>;
        public NbtTag this[string key] => Compound != null && Compound.TryGetValue(key, out var t) ? t : null;
        public string String => Value as string;
        public long Long => Type switch
        {
            NbtType.Byte => (sbyte)(byte)Value,
            NbtType.Short => (short)Value,
            NbtType.Int => (int)Value,
            NbtType.Long => (long)Value,
            NbtType.Float => (long)(float)Value,
            NbtType.Double => (long)(double)Value,
            _ => throw new InvalidDataException("Not a number: " + Type),
        };
        public int Int => (int)Long;

        public static NbtTag ReadFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            Stream s = new MemoryStream(bytes);
            if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b) s = new GZipStream(s, CompressionMode.Decompress);
            var r = new BigEndianReader(new BufferedStream(s, 1 << 16));
            var t = (NbtType)r.U8();
            if (t != NbtType.Compound) throw new InvalidDataException("Not an NBT file.");
            r.Str();
            return ReadPayload(r, t, 0);
        }

        static NbtTag ReadPayload(BigEndianReader r, NbtType t, int depth)
        {
            if (depth > 512) throw new InvalidDataException("NBT nested too deep.");
            switch (t)
            {
                case NbtType.Byte: return new NbtTag(t, r.U8());
                case NbtType.Short: return new NbtTag(t, r.I16());
                case NbtType.Int: return new NbtTag(t, r.I32());
                case NbtType.Long: return new NbtTag(t, r.I64());
                case NbtType.Float: return new NbtTag(t, BitConverter.Int32BitsToSingle(r.I32()));
                case NbtType.Double: return new NbtTag(t, BitConverter.Int64BitsToDouble(r.I64()));
                case NbtType.ByteArray: return new NbtTag(t, r.Bytes(r.Count()));
                case NbtType.String: return new NbtTag(t, r.Str());
                case NbtType.List:
                    {
                        var lt = (NbtType)r.U8(); int n = r.Count();
                        var l = new List<NbtTag>(Math.Min(n, 1 << 16));
                        for (int i = 0; i < n; i++) l.Add(ReadPayload(r, lt, depth + 1));
                        return new NbtTag(t, l);
                    }
                case NbtType.Compound:
                    {
                        var d = new Dictionary<string, NbtTag>();
                        while (true)
                        {
                            var ct = (NbtType)r.U8();
                            if (ct == NbtType.End) break;
                            string k = r.Str();
                            d[k] = ReadPayload(r, ct, depth + 1);
                        }
                        return new NbtTag(t, d);
                    }
                case NbtType.IntArray: { int n = r.Count(); var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.I32(); return new NbtTag(t, a); }
                case NbtType.LongArray: { int n = r.Count(); var a = new long[n]; for (int i = 0; i < n; i++) a[i] = r.I64(); return new NbtTag(t, a); }
            }
            throw new InvalidDataException("Bad NBT tag type " + (int)t);
        }

        class BigEndianReader
        {
            readonly Stream s; readonly byte[] b = new byte[8];
            public BigEndianReader(Stream s) { this.s = s; }
            void Fill(int n) { s.ReadExactly(b, 0, n); }
            public byte U8() { int x = s.ReadByte(); if (x < 0) throw new EndOfStreamException(); return (byte)x; }
            public short I16() { Fill(2); return (short)(b[0] << 8 | b[1]); }
            public int I32() { Fill(4); return b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]; }
            public long I64() { long h = (uint)I32(); long l = (uint)I32(); return h << 32 | l; }
            public int Count() { int n = I32(); if (n < 0 || n > 512_000_000) throw new InvalidDataException("Bad NBT length."); return n; }
            public byte[] Bytes(int n) { var a = new byte[n]; s.ReadExactly(a, 0, n); return a; }
            public string Str() { int n = (ushort)I16(); return Encoding.UTF8.GetString(Bytes(n)); }
        }
    }
}
