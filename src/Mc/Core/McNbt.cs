using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Buildport.Core
{
    public enum NbtType : byte { End, Byte, Short, Int, Long, Float, Double, ByteArray, String, List, Compound, IntArray, LongArray }

    /// <summary>How much a build file may ask for. Files are packed, so a small one can unpack to far more than it looks.</summary>
    public class ReadLimits
    {
        public long UnpackedBytes = 4L << 30;     // all of the file, unpacked
        public long Tags = long.MaxValue;         // separate values in it
        public long Volume = 400_000_000;         // blocks in the box, air included
        public int Side = int.MaxValue;           // blocks along each side
        public string Hint = "";                  // said after "too big", such as which setting to change

        public void Check(long w, long h, long l)
        {
            if (w <= 0 || h <= 0 || l <= 0) throw new InvalidDataException("This build has no size.");
            if (w > Side || h > Side || l > Side) throw new InvalidDataException($"The build is {w}x{h}x{l}; at most {Side} blocks each way can be read here{Hint}. Split it in Minecraft first.");
            if (w * h > Volume || w * h * l > Volume) throw new InvalidDataException($"The build is {w}x{h}x{l}, too big to read at once. Split it in Minecraft first.");
        }
    }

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

        public static NbtTag ReadFile(string path, ReadLimits limits = null) => ReadBytes(File.ReadAllBytes(path), out _, limits);

        // ---------------------------------------------------------------- building and writing
        public static NbtTag Comp() => new NbtTag(NbtType.Compound, new Dictionary<string, NbtTag>());
        public static NbtTag Of(int v) => new NbtTag(NbtType.Int, v);
        public static NbtTag Of(short v) => new NbtTag(NbtType.Short, v);
        public static NbtTag Of(long v) => new NbtTag(NbtType.Long, v);
        public static NbtTag Of(float v) => new NbtTag(NbtType.Float, v);
        public static NbtTag Of(bool v) => new NbtTag(NbtType.Byte, (byte)(v ? 1 : 0));
        public static NbtTag Of(string v) => new NbtTag(NbtType.String, v);
        public static NbtTag Of(byte[] v) => new NbtTag(NbtType.ByteArray, v);
        public static NbtTag Of(int[] v) => new NbtTag(NbtType.IntArray, v);
        public static NbtTag ListOf(IEnumerable<NbtTag> v) => new NbtTag(NbtType.List, new List<NbtTag>(v));
        /// <summary>Adds a value to a compound and returns the compound, for chaining.</summary>
        public NbtTag Put(string key, NbtTag v) { Compound[key] = v; return this; }

        public byte[] ToBytes(string rootName = "")
        {
            var ms = new MemoryStream();
            var w = new BigEndianWriter(ms);
            w.U8((byte)Type); w.Str(rootName);
            WritePayload(w, this);
            return ms.ToArray();
        }

        public void WriteFile(string path, bool gzip = true, string rootName = "")
        {
            var bytes = ToBytes(rootName);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            if (!gzip) { fs.Write(bytes); return; }
            using var gz = new GZipStream(fs, CompressionLevel.Optimal);
            gz.Write(bytes);
        }

        static void WritePayload(BigEndianWriter w, NbtTag t)
        {
            switch (t.Type)
            {
                case NbtType.Byte: w.U8((byte)t.Value); break;
                case NbtType.Short: w.I16((short)t.Value); break;
                case NbtType.Int: w.I32((int)t.Value); break;
                case NbtType.Long: w.I64((long)t.Value); break;
                case NbtType.Float: w.I32(BitConverter.SingleToInt32Bits((float)t.Value)); break;
                case NbtType.Double: w.I64(BitConverter.DoubleToInt64Bits((double)t.Value)); break;
                case NbtType.ByteArray: { var a = (byte[])t.Value; w.I32(a.Length); w.Bytes(a); break; }
                case NbtType.String: w.Str((string)t.Value); break;
                case NbtType.List:
                    {
                        var l = t.List;
                        w.U8((byte)(l.Count == 0 ? NbtType.End : l[0].Type)); w.I32(l.Count);
                        foreach (var e in l) WritePayload(w, e);
                        break;
                    }
                case NbtType.Compound:
                    foreach (var kv in t.Compound) { w.U8((byte)kv.Value.Type); w.Str(kv.Key); WritePayload(w, kv.Value); }
                    w.U8(0);
                    break;
                case NbtType.IntArray: { var a = (int[])t.Value; w.I32(a.Length); foreach (var x in a) w.I32(x); break; }
                case NbtType.LongArray: { var a = (long[])t.Value; w.I32(a.Length); foreach (var x in a) w.I64(x); break; }
                default: throw new InvalidDataException("Can't write NBT tag type " + t.Type);
            }
        }

        class BigEndianWriter
        {
            readonly Stream s;
            public BigEndianWriter(Stream s) { this.s = s; }
            public void U8(byte b) => s.WriteByte(b);
            public void I16(short v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
            public void I32(int v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
            public void I64(long v) { I32((int)(v >> 32)); I32((int)v); }
            public void Bytes(byte[] a) => s.Write(a, 0, a.Length);
            public void Str(string v) { var b = Encoding.UTF8.GetBytes(v); I16((short)b.Length); Bytes(b); }
        }

        public static NbtTag ReadBytes(byte[] bytes, ReadLimits limits = null) => ReadBytes(bytes, out _, limits);

        public static NbtTag ReadBytes(byte[] bytes, out string rootName, ReadLimits limits = null)
        {
            Stream s = new MemoryStream(bytes);
            if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b) s = new GZipStream(s, CompressionMode.Decompress);
            var r = new BigEndianReader(new BufferedStream(s, 1 << 16), limits ?? new ReadLimits());
            var t = (NbtType)r.U8();
            if (t != NbtType.Compound) throw new InvalidDataException("This file is damaged, or it is not a Minecraft build.");
            rootName = r.Str();
            return ReadPayload(r, t, 0);
        }

        static NbtTag ReadPayload(BigEndianReader r, NbtType t, int depth)
        {
            if (depth > 512) throw new InvalidDataException("NBT nested too deep.");
            r.Tag();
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
                case NbtType.IntArray: { int n = r.Count(4); var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.I32(); return new NbtTag(t, a); }
                case NbtType.LongArray: { int n = r.Count(8); var a = new long[n]; for (int i = 0; i < n; i++) a[i] = r.I64(); return new NbtTag(t, a); }
            }
            throw new InvalidDataException("Bad NBT tag type " + (int)t);
        }

        class BigEndianReader
        {
            readonly Stream s; readonly byte[] b = new byte[8];
            long left, tags;
            public BigEndianReader(Stream s, ReadLimits limits) { this.s = s; left = limits.UnpackedBytes; tags = limits.Tags; }
            static Exception TooBig() => new InvalidDataException("This file holds more than can be read here. Split the build in Minecraft first.");
            void Take(long n) { if ((left -= n) < 0) throw TooBig(); }
            public void Tag() { if (--tags < 0) throw TooBig(); }
            void Fill(int n) { Take(n); s.ReadExactly(b, 0, n); }
            public byte U8() { Take(1); int x = s.ReadByte(); if (x < 0) throw new EndOfStreamException(); return (byte)x; }
            public short I16() { Fill(2); return (short)(b[0] << 8 | b[1]); }
            public int I32() { Fill(4); return b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]; }
            public long I64() { long h = (uint)I32(); long l = (uint)I32(); return h << 32 | l; }
            public int Count(int each = 1) { int n = I32(); if (n < 0 || n > 512_000_000) throw new InvalidDataException("Bad NBT length."); if ((long)n * each > left) throw TooBig(); return n; }
            public byte[] Bytes(int n) { Take(n); var a = new byte[n]; s.ReadExactly(a, 0, n); return a; }
            public string Str() { int n = (ushort)I16(); return Encoding.UTF8.GetString(Bytes(n)); }
        }
    }
}

