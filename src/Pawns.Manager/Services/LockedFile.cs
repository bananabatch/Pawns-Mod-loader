// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Pawns.Manager.Services;

/// <summary>
/// A file that anyone may download but only people with the password can read. The password is the key to it, so nothing
/// in this program or its source has to be kept secret. dev/LockTestBuild makes these files.
/// It starts with the part that isn't secret: "PAWNLOCK", a format number, how many rounds turn the password into the
/// key, and a salt. Then come two locked parts: a short text about the build, so its version can be read without
/// downloading the rest, and the build itself. Each is a nonce, the AES-GCM text and its tag; both are tied to the
/// start of the file and to each other, so a changed or mixed-up file doesn't open.
/// </summary>
public static class LockedFile
{
    public const int SaltSize = 16, KeySize = 32, NonceSize = 12, TagSize = 16, HeaderSize = 8 + 1 + 4 + SaltSize;
    public const byte Format = 1;
    public static ReadOnlySpan<byte> Magic => "PAWNLOCK"u8;
    const int MaxRounds = 5_000_000, MaxAbout = 64 * 1024;

    /// <summary>The password doesn't fit, or the file was changed: the two look the same from outside.</summary>
    public sealed class WrongPassword : Exception
    {
        public WrongPassword() : base("That's not the right password.") { }
    }

    public static byte[] KeyFrom(string password, ReadOnlySpan<byte> salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, rounds, HashAlgorithmName.SHA256, KeySize);

    /// <summary>The start of the file: what is needed to turn the password into the key.</summary>
    public static byte[] ReadHeader(Stream file)
    {
        var header = ReadExactly(file, HeaderSize);
        if (!header.AsSpan(0, 8).SequenceEqual(Magic)) throw new InvalidDataException("The test build on the server is damaged.");
        if (header[8] != Format) throw new InvalidDataException("This test build needs a newer Pawns Mod Loader.");
        if (Rounds(header) is < 1 or > MaxRounds) throw new InvalidDataException("The test build on the server is damaged.");
        return header;
    }

    public static int Rounds(byte[] header) => BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9));
    public static byte[] Salt(byte[] header) => header[13..];

    /// <summary>The short text about the build, and the tag that the build itself is tied to.</summary>
    public static (byte[] About, byte[] Tag) ReadAbout(Stream file, byte[] header, byte[] key)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(ReadExactly(file, 4));
        if (size is < 0 or > MaxAbout) throw new InvalidDataException("The test build on the server is damaged.");
        var part = ReadExactly(file, NonceSize + size + TagSize);
        return (Open(part, key, header), part[^TagSize..]);
    }

    /// <summary>Everything after the short text: the build.</summary>
    public static byte[] ReadBuild(byte[] rest, byte[] header, byte[] key, byte[] aboutTag)
    {
        if (rest.Length < NonceSize + TagSize) throw new InvalidDataException("The download is incomplete. Try again.");
        try { return Open(rest, key, Tie(header, aboutTag)); }
        catch (WrongPassword) { throw new InvalidDataException("The download is damaged or incomplete. Try again."); }   // the text before it did open
    }

    /// <summary>What ties the build to the start of the file and to the text about it.</summary>
    public static byte[] Tie(byte[] header, byte[] aboutTag)
    {
        var tie = new byte[header.Length + aboutTag.Length];
        header.CopyTo(tie, 0);
        aboutTag.CopyTo(tie, header.Length);
        return tie;
    }

    static byte[] Open(byte[] part, byte[] key, byte[] tie)
    {
        var plain = new byte[part.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        try { aes.Decrypt(part.AsSpan(0, NonceSize), part.AsSpan(NonceSize, plain.Length), part.AsSpan(part.Length - TagSize), plain, tie); }
        catch (AuthenticationTagMismatchException) { throw new WrongPassword(); }
        return plain;
    }

    static byte[] ReadExactly(Stream file, int count)
    {
        var bytes = new byte[count];
        try { file.ReadExactly(bytes); }
        catch (EndOfStreamException) { throw new InvalidDataException("The download is incomplete. Try again."); }
        return bytes;
    }
}
