// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Pawns.Shared;

/// <summary>
/// Reads the game's version (such as 0.8.17) out of its .pck without starting the game. The exe doesn't say: it is always
/// stamped 1.0.0.0. The version sits in project.binary, the project settings Godot packs with every game.
/// </summary>
public static class GameVersion
{
    static readonly byte[] Key = Encoding.ASCII.GetBytes("application/config/version");
    /// <summary>Beside the game, or inside the app on a Mac. The loader looks from the folder the pack is in.</summary>
    static readonly string[] Packs = { "RocketFoundry.pck", "Rocket Foundry.pck", Path.Combine("Contents", "Resources", "Rocket Foundry.pck") };
    static (string Path, DateTime Written, string? Version) last;

    /// <summary>The version, or null if the file isn't there or is laid out in a way this doesn't know.</summary>
    public static string? Read(string gameDir)
    {
        try
        {
            string? path = Packs.Select(p => Path.Combine(gameDir, p)).FirstOrDefault(File.Exists);
            if (path == null) return null;
            DateTime written = File.GetLastWriteTimeUtc(path);
            if (last.Path == path && last.Written == written) return last.Version;
            string? version = FromSettings(ProjectSettings(path));
            last = (path, written, version);
            return version;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>True when both are known and differ.</summary>
    public static bool Differs(string? madeFor, string? installed) =>
        !string.IsNullOrWhiteSpace(madeFor) && !string.IsNullOrWhiteSpace(installed) && madeFor.Trim() != installed.Trim();

    /// <summary>Walks the pack's file list to project.binary and returns its bytes.</summary>
    static byte[]? ProjectSettings(string path)
    {
        using var reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8);
        if (reader.ReadUInt32() != 0x43504447) return null;             // "GDPC"
        uint format = reader.ReadUInt32();
        if (format is < 2 or > 4) return null;
        reader.BaseStream.Seek(12, SeekOrigin.Current);                  // the engine's own version
        uint flags = reader.ReadUInt32();
        if ((flags & 1) != 0) return null;                               // encrypted file list
        long filesStart = reader.ReadInt64();
        if (format >= 3) reader.BaseStream.Seek(reader.ReadInt64(), SeekOrigin.Begin);
        else reader.BaseStream.Seek(64, SeekOrigin.Current);

        uint count = reader.ReadUInt32();
        for (uint i = 0; i < count; i++)
        {
            int length = reader.ReadInt32();
            if (length is < 0 or > 4096) return null;
            string name = Encoding.UTF8.GetString(reader.ReadBytes(length)).TrimEnd('\0');
            long offset = reader.ReadInt64(), size = reader.ReadInt64();
            reader.BaseStream.Seek(20, SeekOrigin.Current);              // checksum and flags
            if (name is not ("project.binary" or "res://project.binary")) continue;
            if (size is <= 0 or > 16 * 1024 * 1024) return null;
            reader.BaseStream.Seek(filesStart + offset, SeekOrigin.Begin);
            return reader.ReadBytes((int)size);
        }
        return null;
    }

    /// <summary>A setting is its name, then the length of its value, then the value: a type (4 is text), a length and the text.</summary>
    static string? FromSettings(byte[]? settings)
    {
        if (settings == null) return null;
        int at = settings.AsSpan().IndexOf(Key);
        if (at < 0) return null;
        int value = at + Key.Length + 4;
        if (value + 8 > settings.Length || BitConverter.ToInt32(settings, value) != 4) return null;
        int length = BitConverter.ToInt32(settings, value + 4);
        if (length is <= 0 or > 64 || value + 8 + length > settings.Length) return null;
        string text = Encoding.UTF8.GetString(settings, value + 8, length);
        return text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+') ? text : null;
    }
}
