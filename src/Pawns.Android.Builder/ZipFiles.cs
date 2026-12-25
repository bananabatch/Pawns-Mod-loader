// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>One file in a ZIP, as the list at the end of the ZIP describes it.</summary>
/// <param name="Method">0 is stored as it is, 8 is compressed.</param>
/// <param name="Header">Where the file's own header starts. Its data comes after that.</param>
sealed record ZipItem(string Name, int Method, uint Crc, long Packed, long Size, long Header, ushort MadeBy = 0, uint Time = 0, uint Attributes = 0);

delegate void Piece(ReadOnlySpan<byte> data);

/// <summary>
/// Reads ZIP files, which is what an APK and a NuGet package are too. .NET's own ZIP reader can't hand out the compressed
/// bytes, and those are what gets copied from the official app into ours.
/// </summary>
sealed class ZipFiles : IDisposable
{
    /// <summary>The end record is 22 bytes and may have a comment of up to 65535 behind it.</summary>
    public const int MostTail = 22 + 65535;

    /// <summary>Unpacked files are handed on in pieces of at most this.</summary>
    public const int MostPiece = 1 << 17;

    readonly SafeFileHandle file;
    readonly Dictionary<string, ZipItem> byName;

    public IReadOnlyList<ZipItem> Items { get; }

    public ZipFiles(string path)
    {
        file = File.OpenHandle(path);
        try
        {
            long length = RandomAccess.GetLength(file), tailStart = Math.Max(0, length - MostTail);
            var (start, size, count) = FindList(ReadAt(tailStart, (int)(length - tailStart)), tailStart);
            Items = ReadList(ReadAt(start, size), count);
            byName = new(Items.Count);
            // Android and other readers don't agree on which of two files with one name counts, so such a ZIP is not used at all.
            foreach (ZipItem item in Items)
                if (!byName.TryAdd(item.Name, item)) throw new InvalidDataException($"{item.Name} is in the file twice");
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose() => file.Dispose();

    public ZipItem? Find(string name) => byName.GetValueOrDefault(name);

    /// <summary>Where the list of files is, from the last bytes of a ZIP.</summary>
    public static (long Start, int Size, int Count) FindList(ReadOnlySpan<byte> tail, long tailStart)
    {
        for (int i = tail.Length - 22; i >= 0; i--)
        {
            if (ReadUInt32LittleEndian(tail[i..]) != 0x06054b50 || i + 22 + ReadUInt16LittleEndian(tail[(i + 20)..]) != tail.Length) continue;
            uint size = ReadUInt32LittleEndian(tail[(i + 12)..]), start = ReadUInt32LittleEndian(tail[(i + 16)..]);
            int count = ReadUInt16LittleEndian(tail[(i + 10)..]);
            if (count == 0xFFFF || size > int.MaxValue || start == uint.MaxValue || start + (long)size > tailStart + i) break;
            return (start, (int)size, count);
        }
        throw new InvalidDataException("this is not a ZIP file the patcher can read");
    }

    public static List<ZipItem> ReadList(ReadOnlySpan<byte> list, int count)
    {
        var items = new List<ZipItem>(count);
        for (int n = 0; n < count; n++)
        {
            if (ReadUInt32LittleEndian(list) != 0x02014b50) throw new InvalidDataException("the list of files in the ZIP is damaged");
            int name = ReadUInt16LittleEndian(list[28..]), more = ReadUInt16LittleEndian(list[30..]) + ReadUInt16LittleEndian(list[32..]);
            var item = new ZipItem(Encoding.UTF8.GetString(list.Slice(46, name)), ReadUInt16LittleEndian(list[10..]), ReadUInt32LittleEndian(list[16..]),
                ReadUInt32LittleEndian(list[20..]), ReadUInt32LittleEndian(list[24..]), ReadUInt32LittleEndian(list[42..]),
                ReadUInt16LittleEndian(list[4..]), ReadUInt32LittleEndian(list[12..]), ReadUInt32LittleEndian(list[38..]));
            if (item.Method is not (0 or 8) || (ReadUInt16LittleEndian(list[8..]) & 1) != 0 || item.Size > int.MaxValue || item.Packed > int.MaxValue)
                throw new InvalidDataException($"{item.Name} is stored in a way the patcher can't read");
            items.Add(item);
            list = list[(46 + name + more)..];
        }
        return items;
    }

    /// <summary>How long a file's own header is, from its first 30 bytes. The extra part there can differ from the one in the list.</summary>
    public static int HeaderLength(ReadOnlySpan<byte> header)
    {
        if (ReadUInt32LittleEndian(header) != 0x04034b50) throw new InvalidDataException("a file in the ZIP is not where it should be");
        return 30 + ReadUInt16LittleEndian(header[26..]) + ReadUInt16LittleEndian(header[28..]);
    }

    /// <summary>Where the data of a file starts.</summary>
    public long DataStart(ZipItem item) => item.Header + HeaderLength(ReadAt(item.Header, 30));

    public byte[] Read(ZipItem item)
    {
        var all = new MemoryStream((int)item.Size);
        Walk(item, piece => all.Write(piece));
        return all.GetBuffer().Length == all.Length ? all.GetBuffer() : all.ToArray();
    }

    public byte[] Read(string name) => Read(Find(name) ?? throw new InvalidDataException($"{name} is missing"));

    /// <summary>
    /// Unpacks a file piece by piece and checks it. With <paramref name="copyPacked"/> its bytes also go there as they are in
    /// the ZIP, so copying a file and checking it is one pass.
    /// </summary>
    public void Walk(ZipItem item, Piece? each = null, Stream? copyPacked = null)
    {
        using var packed = new PackedStream(file, DataStart(item), item.Packed, copyPacked);
        Walk(item, packed, each);
        packed.Finish();
    }

    /// <summary>The same for a file that comes from somewhere else, such as a download.</summary>
    public static void Walk(ZipItem item, Stream packed, Piece? each)
    {
        using Stream plain = item.Method == 0 ? packed : new DeflateStream(packed, CompressionMode.Decompress, leaveOpen: true);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MostPiece);
        try
        {
            uint crc = 0;
            long size = 0;
            for (int n; (n = plain.Read(buffer, 0, MostPiece)) > 0;)
            {
                size += n;
                if (size > item.Size) break;
                crc = Crc32.Add(crc, buffer.AsSpan(0, n));
                each?.Invoke(buffer.AsSpan(0, n));
            }
            if (size != item.Size || crc != item.Crc) throw new InvalidDataException($"{item.Name} is damaged");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    byte[] ReadAt(long at, int count)
    {
        var data = new byte[count];
        for (int have = 0; have < count;)
        {
            int n = RandomAccess.Read(file, data.AsSpan(have), at + have);
            if (n == 0) throw new InvalidDataException("the file ends too early");
            have += n;
        }
        return data;
    }

    /// <summary>The packed bytes of one file in the ZIP.</summary>
    sealed class PackedStream(SafeFileHandle file, long start, long length, Stream? copy) : Stream
    {
        long at;

        public override int Read(Span<byte> buffer)
        {
            int n = RandomAccess.Read(file, buffer[..(int)Math.Min(buffer.Length, length - at)], start + at);
            copy?.Write(buffer[..n]);
            at += n;
            return n;
        }

        /// <summary>The unpacker stops when it has everything, which can be before the last byte.</summary>
        public void Finish()
        {
            Span<byte> rest = stackalloc byte[4096];
            while (at < length)
                if (Read(rest) == 0) throw new InvalidDataException("the file ends too early");
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
