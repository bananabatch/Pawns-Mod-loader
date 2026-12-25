// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>resources.arsc, the app's list of texts, pictures and so on for every language and screen.</summary>
sealed class ResourceTable
{
    const int NameLetters = 128;

    readonly byte[] data;
    readonly StringPool values;
    readonly int package;

    public ResourceTable(byte[] data)
    {
        this.data = data;
        if (ReadUInt16LittleEndian(data) != 0x0002) throw new InvalidDataException("the app's list of resources is damaged");
        int at = ReadUInt16LittleEndian(data.AsSpan(2));
        values = new StringPool(data.AsSpan(at));
        package = at + values.Length;
        if (ReadUInt16LittleEndian(data.AsSpan(package)) != 0x0200 || ReadInt32LittleEndian(data.AsSpan(8)) != 1) throw new InvalidDataException("the app's list of resources is built in another way");
    }

    Span<byte> NameField => data.AsSpan(package + 12, NameLetters * 2);

    /// <summary>The package name has a fixed place of 128 letters, so a longer or shorter one moves nothing.</summary>
    public string Package => Encoding.Unicode.GetString(NameField).TrimEnd('\0');

    public byte[] WithPackage(string name)
    {
        if (name.Length >= NameLetters) throw new ArgumentException("too long", nameof(name));
        var changed = new ResourceTable((byte[])data.Clone());
        changed.NameField.Clear();
        Encoding.Unicode.GetBytes(name, changed.NameField);
        return changed.data;
    }

    /// <summary>
    /// The files behind the resources with these names, in every size. Files inside an APK have short made-up names, so this
    /// is the only way to find them.
    /// </summary>
    /// <param name="like">The number of any resource of the same kind.</param>
    public IEnumerable<(string Name, string File)> Files(uint like, IReadOnlyCollection<string> names)
    {
        ReadOnlySpan<byte> all = data.AsSpan(package);
        int end = ReadInt32LittleEndian(all[4..]);
        var keys = new StringPool(all[ReadInt32LittleEndian(all[276..])..]);
        var found = new List<(string, string)>();
        for (int at = ReadUInt16LittleEndian(all[2..]); at < end;)
        {
            ReadOnlySpan<byte> chunk = all[at..];
            if (ReadUInt16LittleEndian(chunk) == 0x0201 && chunk[8] == (byte)(like >> 16)) AddFrom(chunk);
            at += Math.Max(8, ReadInt32LittleEndian(chunk[4..]));
        }
        return found.Distinct();

        void AddFrom(ReadOnlySpan<byte> type)
        {
            int header = ReadUInt16LittleEndian(type[2..]), count = ReadInt32LittleEndian(type[12..]), start = ReadInt32LittleEndian(type[16..]);
            bool sparse = (type[9] & 1) != 0, small = (type[9] & 2) != 0; // two ways of making this list shorter
            for (int i = 0; i < count; i++)
            {
                long offset = sparse ? ReadUInt16LittleEndian(type[(header + 4 * i + 2)..]) * 4
                    : small ? ReadUInt16LittleEndian(type[(header + 2 * i)..]) is var o and not 0xFFFF ? o * 4 : -1
                    : ReadUInt32LittleEndian(type[(header + 4 * i)..]) is var p and not uint.MaxValue ? p : -1;
                if (offset < 0) continue;
                ReadOnlySpan<byte> entry = type[(start + (int)offset)..];
                ushort flags = ReadUInt16LittleEndian(entry[2..]);
                if ((flags & 1) != 0) continue; // a list and not a single value
                bool compact = (flags & 8) != 0;
                int size = ReadUInt16LittleEndian(entry);
                int key = compact ? size : ReadInt32LittleEndian(entry[4..]);
                int kind = compact ? flags >> 8 : entry[size + 3], value = ReadInt32LittleEndian(entry[(compact ? 4 : size + 4)..]);
                if (kind == 3 && names.Contains(keys.Texts[key])) found.Add((keys.Texts[key], values.Texts[value]));
            }
        }
    }
}
