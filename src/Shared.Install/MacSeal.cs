// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Pawns.Install;

/// <summary>
/// Gives the modded copy of the game a valid signature of its own. Every Mac app has a list of what is in its files, and macOS
/// calls an app damaged when a file isn't what the list says. The copy has changed files, so the list is brought up to date and
/// signed again. Such a signature names nobody ("ad hoc"), like the one of an app somebody builds on their own Mac.
/// Apple's codesign does the same, but on some versions of macOS only with Apple's developer tools.
/// </summary>
static class MacSeal
{
    const uint SuperBlob = 0xfade0cc0, CodeDirectory = 0xfade0c02, Requirements = 0xfade0c01, Cms = 0xfade0b01;
    const int HashSize = 32;

    /// <summary>What a file looked like, to find out later which ones changed. The Finder's own .DS_Store files don't belong in the list.</summary>
    public static Dictionary<string, (long, DateTime)> Look(string app) =>
        Directory.EnumerateFiles(Path.Combine(app, "Contents"), "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != ".DS_Store").Select(f => new FileInfo(f)).ToDictionary(f => f.FullName, f => (f.Length, f.LastWriteTimeUtc));

    /// <summary>Signs an app again whose files differ from <paramref name="before"/>, when its signature was still right.</summary>
    public static void Renew(string app, string program, Dictionary<string, (long, DateTime)> before)
    {
        string contents = Path.Combine(app, "Contents"), list = Path.Combine(contents, "_CodeSignature", "CodeResources");
        var now = Look(app);
        UpdateList(list, contents, now.Where(f => !before.TryGetValue(f.Key, out var was) || was != f.Value).Select(f => f.Key).Order(StringComparer.Ordinal), before.Keys.Where(f => !now.ContainsKey(f)));

        // Apple's own check mark for the original. It doesn't fit the copy.
        string ticket = Path.Combine(contents, "CodeResources");
        if (File.Exists(ticket)) File.Delete(ticket);

        string info = Path.Combine(contents, "Info.plist");
        SignProgram(Path.Combine(contents, "MacOS", program), File.ReadAllBytes(info), File.ReadAllBytes(list));
    }

    /// <summary>Puts the new hashes in the list of the app's files.</summary>
    static void UpdateList(string list, string contents, IEnumerable<string> changed, IEnumerable<string> gone)
    {
        XDocument plist;
        using (var reader = XmlReader.Create(list, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore })) plist = XDocument.Load(reader);
        var root = plist.Root!.Element("dict")!;
        XElement old = Value(root, "files")!, files = Value(root, "files2")!;   // the old list is for ancient versions of macOS, but codesign still writes both
        string Name(string file) => Path.GetRelativePath(contents, file).Replace('\\', '/');
        foreach (string file in changed)
        {
            byte[] data = File.ReadAllBytes(file);
            if (Name(file).StartsWith("Resources/", StringComparison.Ordinal)) Set(old, Name(file), Data(SHA1.HashData(data)));
            Set(files, Name(file), new XElement("dict", new XElement("key", "hash2"), Data(SHA256.HashData(data))));
        }
        foreach (string file in gone)
            foreach (var dict in new[] { old, files })
                if (Value(dict, Name(file)) is { } value) { value.PreviousNode!.Remove(); value.Remove(); }
        File.WriteAllText(list, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" + plist.Root + "\n");
    }

    static XElement Data(byte[] hash) => new("data", Convert.ToBase64String(hash));

    static XElement? Value(XElement dict, string key) =>
        dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().First();

    static void Set(XElement dict, string key, XElement value)
    {
        if (Value(dict, key) is { } old) old.ReplaceWith(value);
        else dict.Add(new XElement("key", key), value);
    }

    /// <summary>Writes a new signature over the old one in the app's program. It is shorter, so nothing else in the file moves.</summary>
    static void SignProgram(string program, byte[] info, byte[] list)
    {
        byte[] file = File.ReadAllBytes(program);
        uint Read(int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));
        if (Read(0) != 0xfeedfacf) throw new InvalidDataException("the game's program isn't a kind this version of the loader knows");
        int place = 0, room = 0, at = 32;
        long textAt = 0, textSize = 0;
        for (uint i = 0; i < Read(16); i++, at += (int)Read(at + 4))
        {
            if (Read(at) == 0x1d) (place, room) = ((int)Read(at + 8), (int)Read(at + 12));   // LC_CODE_SIGNATURE
            if (Read(at) == 0x19 && Encoding.ASCII.GetString(file, at + 8, 16).TrimEnd('\0') == "__TEXT")   // LC_SEGMENT_64
                (textAt, textSize) = (BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(at + 40)), BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(at + 48)));
        }
        if (place == 0 || place + room != file.Length) throw new InvalidDataException("the game's program isn't signed the way this version of the loader knows");

        var (name, pageBits) = Present(file.AsSpan(place));
        byte[] rules = Blob(Requirements, new byte[4]);
        int pages = (place + (1 << pageBits) - 1) >> pageBits, nameAt = 88, hashesAt = nameAt + name.Length + 3 * HashSize;
        byte[] directory = new byte[hashesAt + pages * HashSize];
        void Write(int to, uint value) => BinaryPrimitives.WriteUInt32BigEndian(directory.AsSpan(to), value);
        void WriteLong(int to, long value) => BinaryPrimitives.WriteInt64BigEndian(directory.AsSpan(to), value);
        Write(0, CodeDirectory);
        Write(4, (uint)directory.Length);
        Write(8, 0x20400);              // the version of this format
        Write(12, 2);                   // ad hoc. Without "hardened runtime" the game needs no special rights to run .NET.
        Write(16, (uint)hashesAt);
        Write(20, (uint)nameAt);
        Write(24, 3);                   // hashes of other things, in front of those of the program's pages
        Write(28, (uint)pages);
        Write(32, (uint)place);         // the signature itself isn't part of what is signed
        directory[36] = HashSize;
        directory[37] = 2;              // SHA-256
        directory[39] = pageBits;
        WriteLong(64, textAt);
        WriteLong(72, textSize);
        WriteLong(80, 1);               // the app's main program
        name.CopyTo(directory, nameAt);
        SHA256.HashData(info, directory.AsSpan(hashesAt - HashSize));
        SHA256.HashData(rules, directory.AsSpan(hashesAt - 2 * HashSize));
        SHA256.HashData(list, directory.AsSpan(hashesAt - 3 * HashSize));
        for (int page = 0; page < pages; page++)
        {
            int from = page << pageBits;
            SHA256.HashData(file.AsSpan(from, Math.Min(1 << pageBits, place - from)), directory.AsSpan(hashesAt + page * HashSize));
        }

        byte[] signature = Together((0, directory), (2, rules), (0x10000, Blob(Cms, Array.Empty<byte>())));
        if (signature.Length > room) throw new InvalidDataException("the new signature doesn't fit in the game's program");
        file.AsSpan(place).Clear();
        signature.CopyTo(file, place);

        // As a new file: macOS remembers the signature of a program it has seen, and would stop one that changed in place.
        string fresh = program + ".new";
        File.WriteAllBytes(fresh, file);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(fresh, File.GetUnixFileMode(program));
        File.Move(fresh, program, overwrite: true);
    }

    /// <summary>What stays from the present signature: the app's name in it, with the zero at its end, and the size of its pages.</summary>
    static (byte[] Name, byte PageBits) Present(ReadOnlySpan<byte> signature)
    {
        uint Read(ReadOnlySpan<byte> from, int at) => BinaryPrimitives.ReadUInt32BigEndian(from[at..]);
        if (Read(signature, 0) == SuperBlob)
            for (int i = 0; i < Read(signature, 8); i++)
            {
                var blob = signature[(int)Read(signature, 16 + i * 8)..];
                if (Read(blob, 0) != CodeDirectory) continue;
                var name = blob[(int)Read(blob, 20)..];
                return (name[..(name.IndexOf((byte)0) + 1)].ToArray(), blob[39]);
            }
        throw new InvalidDataException("the game's program has no signature this version of the loader knows");
    }

    static byte[] Blob(uint kind, byte[] content)
    {
        byte[] blob = new byte[8 + content.Length];
        BinaryPrimitives.WriteUInt32BigEndian(blob, kind);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(4), (uint)blob.Length);
        content.CopyTo(blob, 8);
        return blob;
    }

    static byte[] Together(params (uint Slot, byte[] Blob)[] parts)
    {
        byte[] content = new byte[4 + parts.Length * 8 + parts.Sum(p => p.Blob.Length)];
        BinaryPrimitives.WriteUInt32BigEndian(content, (uint)parts.Length);
        int at = 4 + parts.Length * 8;
        for (int i = 0; i < parts.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(content.AsSpan(4 + i * 8), parts[i].Slot);
            BinaryPrimitives.WriteUInt32BigEndian(content.AsSpan(8 + i * 8), (uint)(at + 8));
            parts[i].Blob.CopyTo(content, at);
            at += parts[i].Blob.Length;
        }
        return Blob(SuperBlob, content);
    }
}
