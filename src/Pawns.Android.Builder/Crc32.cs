// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;

namespace Pawns.Android.Builder;

/// <summary>The checksum ZIP files use. .NET has it only in a separate package, and this one is quick enough: eight bytes at a time.</summary>
static class Crc32
{
    static readonly uint[] Table = MakeTable();

    /// <param name="crc">0 to start with, then what the call before returned.</param>
    public static uint Add(uint crc, ReadOnlySpan<byte> data)
    {
        uint[] t = Table;
        crc = ~crc;
        while (data.Length >= 8)
        {
            uint a = crc ^ BinaryPrimitives.ReadUInt32LittleEndian(data), b = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            crc = t[1792 + (a & 255)] ^ t[1536 + ((a >> 8) & 255)] ^ t[1280 + ((a >> 16) & 255)] ^ t[1024 + (a >> 24)]
                ^ t[768 + (b & 255)] ^ t[512 + ((b >> 8) & 255)] ^ t[256 + ((b >> 16) & 255)] ^ t[b >> 24];
            data = data[8..];
        }
        foreach (byte x in data) crc = t[(crc ^ x) & 255] ^ (crc >> 8);
        return ~crc;
    }

    static uint[] MakeTable()
    {
        var t = new uint[8 * 256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        for (int i = 256; i < t.Length; i++) t[i] = t[t[i - 256] & 255] ^ (t[i - 256] >> 8);
        return t;
    }
}
