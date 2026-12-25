// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Pawns.Android.Phone;

/// <summary>The few things about an app file that matter before it goes to the phone.</summary>
static class ApkFile
{
    /// <summary>
    /// The number Android shows for the certificate an app was signed with: Java's hash of its bytes. Null when the file
    /// has no signature of the kind every Android from 7 on understands, or when it holds more than one signer.
    /// </summary>
    public static uint? KeyNumber(string apk)
    {
        try
        {
            using FileStream file = File.OpenRead(apk);
            byte[]? certificate = Certificate(file);
            if (certificate == null) return null;
            int hash = 1;
            foreach (byte b in certificate) hash = unchecked(31 * hash + (sbyte)b);
            return unchecked((uint)hash);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentOutOfRangeException or OverflowException) { return null; }
    }

    /// <summary>
    /// The signatures sit in a block of their own right before the zip's list of files: pairs of a length and a number for
    /// the kind, with a copy of the length and a known text at the end.
    /// </summary>
    internal static byte[]? Certificate(Stream file)
    {
        // The zip's last record, which says where its list of files starts. A comment of up to 64 KB may follow it.
        int tailLength = (int)Math.Min(file.Length, 22 + 65535);
        byte[] tail = At(file, file.Length - tailLength, tailLength);
        int end = tail.AsSpan().LastIndexOf("PK\x05\x06"u8);
        if (end < 0 || end + 22 > tail.Length) return null;
        long list = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (list < 32 || list > file.Length) return null;

        byte[] foot = At(file, list - 24, 24);
        if (!foot.AsSpan(8).SequenceEqual("APK Sig Block 42"u8)) return null;
        long length = BinaryPrimitives.ReadInt64LittleEndian(foot);
        if (length is < 24 or > 64_000_000 || length + 8 > list) return null;
        byte[] block = At(file, list - length, (int)length - 24);

        byte[]? older = null;
        for (int at = 0; at + 12 <= block.Length;)
        {
            long size = BinaryPrimitives.ReadInt64LittleEndian(block.AsSpan(at));
            if (size < 4 || at + 8 + size > block.Length) return null;
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at + 8));
            var value = block.AsSpan(at + 12, (int)size - 4);
            // Android goes by version 3 when there is one, else by version 2. The first parts of both are the same.
            if (kind == 0xf05368c0) return OnlyCertificate(value);
            if (kind == 0x7109871a) older = OnlyCertificate(value);
            at += 8 + (int)size;
        }
        return older;
    }

    static byte[]? OnlyCertificate(ReadOnlySpan<byte> value)
    {
        ReadOnlySpan<byte> signers = Part(ref value);
        ReadOnlySpan<byte> signer = Part(ref signers);
        if (signers.Length > 0) return null;
        ReadOnlySpan<byte> signed = Part(ref signer);
        Part(ref signed); // checksums of the file
        ReadOnlySpan<byte> certificates = Part(ref signed);
        return Part(ref certificates).ToArray();
    }

    /// <summary>Takes the next piece off: four bytes for its length, then the piece.</summary>
    static ReadOnlySpan<byte> Part(ref ReadOnlySpan<byte> from)
    {
        int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(from));
        ReadOnlySpan<byte> part = from.Slice(4, length);
        from = from[(4 + length)..];
        return part;
    }

    static byte[] At(Stream file, long position, int length)
    {
        var bytes = new byte[length];
        file.Position = position;
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Whether this really is the app that is meant, so no other one on the phone can be replaced by mistake.</summary>
    public static bool IsPackage(string apk, string package)
    {
        using ZipArchive zip = ZipFile.OpenRead(apk);
        if (zip.GetEntry("AndroidManifest.xml") is not { Length: < 10_000_000 } entry) return false;
        using var bytes = new MemoryStream();
        using (Stream from = entry.Open()) from.CopyTo(bytes);
        // Texts in there have their end marked with a zero, in either of two encodings.
        ReadOnlySpan<byte> all = bytes.GetBuffer().AsSpan(0, (int)bytes.Length);
        return all.IndexOf(Encoding.Unicode.GetBytes(package + "\0")) >= 0 || all.IndexOf(Encoding.UTF8.GetBytes(package + "\0")) >= 0;
    }

    /// <summary>How much an app takes on the phone: the file, and its libraries once more, because Android unpacks them.</summary>
    public static long SizeOnPhone(string apk)
    {
        using ZipArchive zip = ZipFile.OpenRead(apk);
        return new FileInfo(apk).Length + zip.Entries.Where(e => e.FullName.StartsWith("lib/") && e.CompressedLength < e.Length).Sum(e => e.Length);
    }
}
