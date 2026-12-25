// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>The list of texts at the start of Android's packed XML files and of resources.arsc. Everything else points into it by number.</summary>
sealed class StringPool
{
    public const ushort ChunkType = 0x0001;
    const uint Utf8 = 0x100;

    public List<string> Texts { get; } = new();
    /// <summary>How many bytes the list takes up where it was read.</summary>
    public int Length { get; }

    public StringPool(ReadOnlySpan<byte> chunk)
    {
        if (ReadUInt16LittleEndian(chunk) != ChunkType) throw new InvalidDataException("a list of texts is not where it should be");
        Length = ReadInt32LittleEndian(chunk[4..]);
        int count = ReadInt32LittleEndian(chunk[8..]), header = ReadUInt16LittleEndian(chunk[2..]), start = ReadInt32LittleEndian(chunk[20..]);
        HasStyles = ReadInt32LittleEndian(chunk[12..]) != 0;
        bool utf8 = (ReadUInt32LittleEndian(chunk[16..]) & Utf8) != 0;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> s = chunk[(start + ReadInt32LittleEndian(chunk[(header + 4 * i)..]))..];
            if (utf8)
            {
                s = s[(s[0] < 0x80 ? 1 : 2)..]; // the length in letters, not needed
                int length = s[0] < 0x80 ? s[0] : (s[0] & 0x7f) << 8 | s[1];
                Texts.Add(Encoding.UTF8.GetString(s.Slice(s[0] < 0x80 ? 1 : 2, length)));
            }
            else
            {
                int length = ReadUInt16LittleEndian(s), at = 2;
                if ((length & 0x8000) != 0) (length, at) = ((length & 0x7fff) << 16 | ReadUInt16LittleEndian(s[2..]), 4);
                Texts.Add(Encoding.Unicode.GetString(s.Slice(at, length * 2)));
            }
        }
    }

    /// <summary>Bold and such inside texts. The manifest has none, and <see cref="Write"/> would lose them.</summary>
    public bool HasStyles { get; }

    public byte[] Write()
    {
        if (HasStyles) throw new NotSupportedException("this list of texts has styles in it");
        var texts = new MemoryStream();
        var chunk = new List<byte>();
        void Number(uint n)
        {
            Span<byte> b = stackalloc byte[4];
            WriteUInt32LittleEndian(b, n);
            chunk.AddRange(b);
        }

        const int header = 28;
        int start = header + 4 * Texts.Count;
        var offsets = new List<uint>();
        foreach (string text in Texts)
        {
            if (text.Length > 0x7fff) throw new NotSupportedException("a text is too long");
            offsets.Add((uint)texts.Length);
            texts.WriteByte((byte)text.Length);
            texts.WriteByte((byte)(text.Length >> 8));
            texts.Write(Encoding.Unicode.GetBytes(text + "\0"));
        }
        while (texts.Length % 4 != 0) texts.WriteByte(0);

        Number(ChunkType | header << 16);
        Number((uint)(start + texts.Length));
        Number((uint)Texts.Count);
        Number(0); // styles
        Number(0); // UTF-16, and not sorted any more
        Number((uint)start);
        Number(0);
        foreach (uint offset in offsets) Number(offset);
        chunk.AddRange(texts.ToArray());
        return chunk.ToArray();
    }
}
