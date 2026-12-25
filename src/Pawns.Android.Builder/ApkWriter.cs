// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>
/// Writes an APK: a ZIP in which files that are not compressed start at a multiple of 4 bytes, and libraries at a multiple of
/// 16384, because Android reads those straight from the APK. The same input always gives the same bytes.
/// </summary>
sealed class ApkWriter : IDisposable
{
    /// <summary>1 January 1981, 01:01:02: what Android's own tools give every file.</summary>
    const uint FixedTime = 0x02210821;
    /// <summary>Android's mark for an extra part that only fills up space.</summary>
    const ushort FillerId = 0xD935;

    readonly FileStream file;
    readonly HashSet<string> names = new();
    readonly MemoryStream list = new();

    public ApkWriter(string path) => file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20);

    public void Dispose() => file.Dispose();

    /// <summary>Takes a file over as it is, without packing it again, and checks it on the way.</summary>
    public void Copy(ZipFiles from, ZipItem item)
    {
        WriteHeader(item);
        from.Walk(item, copyPacked: file);
    }

    public void Add(string name, byte[] data, bool compress)
    {
        byte[] packed = data;
        if (compress)
        {
            var small = new MemoryStream();
            using (var deflate = new DeflateStream(small, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
            packed = small.ToArray();
        }
        WriteHeader(new ZipItem(name, compress ? 8 : 0, Crc32.Add(0, data), packed.Length, data.Length, 0, Time: FixedTime));
        file.Write(packed);
    }

    void WriteHeader(ZipItem item)
    {
        if (!names.Add(item.Name)) throw new InvalidDataException($"{item.Name} would be in the app twice");
        byte[] name = Encoding.UTF8.GetBytes(item.Name);
        long at = file.Position;
        int filler = 0;
        if (item.Method == 0)
        {
            int step = item.Name.EndsWith(".so", StringComparison.Ordinal) ? 16384 : 4;
            long data = at + 30 + name.Length;
            // The filler has 6 bytes of its own: mark, length and step.
            if (data % step != 0) filler = 6 + (int)((step - (data + 6) % step) % step);
        }
        ushort flags = name.Length == item.Name.Length ? (ushort)0 : (ushort)0x800; // the name has letters outside ASCII

        Span<byte> h = stackalloc byte[30];
        WriteUInt32LittleEndian(h, 0x04034b50);
        WriteUInt16LittleEndian(h[4..], 20);
        WriteUInt16LittleEndian(h[6..], flags);
        WriteUInt16LittleEndian(h[8..], (ushort)item.Method);
        WriteUInt32LittleEndian(h[10..], item.Time);
        WriteUInt32LittleEndian(h[14..], item.Crc);
        WriteUInt32LittleEndian(h[18..], (uint)item.Packed);
        WriteUInt32LittleEndian(h[22..], (uint)item.Size);
        WriteUInt16LittleEndian(h[26..], (ushort)name.Length);
        WriteUInt16LittleEndian(h[28..], (ushort)filler);
        file.Write(h);
        file.Write(name);
        if (filler > 0)
        {
            var extra = new byte[filler];
            WriteUInt16LittleEndian(extra, FillerId);
            WriteUInt16LittleEndian(extra.AsSpan(2), (ushort)(filler - 4));
            WriteUInt16LittleEndian(extra.AsSpan(4), item.Name.EndsWith(".so", StringComparison.Ordinal) ? (ushort)16384 : (ushort)4);
            file.Write(extra);
        }

        Span<byte> l = stackalloc byte[46];
        WriteUInt32LittleEndian(l, 0x02014b50);
        WriteUInt16LittleEndian(l[4..], item.MadeBy);
        h[4..28].CopyTo(l[6..]); // from the version up to the length of the name both headers are the same
        WriteUInt32LittleEndian(l[38..], item.Attributes);
        WriteUInt32LittleEndian(l[42..], checked((uint)at));
        list.Write(l);
        list.Write(name);
    }

    /// <summary>Writes the list of files. Without it the file is no ZIP yet.</summary>
    public void Finish()
    {
        long start = file.Position;
        if (names.Count >= 0xFFFF || start + list.Length > uint.MaxValue - (1 << 20)) throw new InvalidDataException("the app got too big");
        file.Write(list.GetBuffer(), 0, (int)list.Length);
        Span<byte> end = stackalloc byte[22];
        end.Clear();
        WriteUInt32LittleEndian(end, 0x06054b50);
        WriteUInt16LittleEndian(end[8..], (ushort)names.Count);
        WriteUInt16LittleEndian(end[10..], (ushort)names.Count);
        WriteUInt32LittleEndian(end[12..], (uint)list.Length);
        WriteUInt32LittleEndian(end[16..], (uint)start);
        file.Write(end);
        file.Flush(flushToDisk: true);
    }
}
