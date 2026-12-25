// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PhoneTest;

/// <summary>A tiny file that is built like an app: a zip with a manifest and, before its list of files, a block with a certificate.</summary>
static class TestApk
{
    public static string Make(string path, string package, byte[]? certificate, bool version3 = false)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (Stream to = archive.CreateEntry("AndroidManifest.xml").Open()) to.Write(Encoding.Unicode.GetBytes("\u0007package\0" + package + "\0label\0"));
            using (Stream to = archive.CreateEntry("lib/arm64-v8a/libgame.so").Open()) to.Write(new byte[2_000_000]);
        }
        byte[] all = zip.ToArray();
        if (certificate != null)
        {
            int end = all.AsSpan().LastIndexOf("PK\x05\x06"u8);
            int list = BitConverter.ToInt32(all, end + 16);
            byte[] signed = Join(Piece(new byte[40]), Piece(Piece(certificate)), Piece(Array.Empty<byte>()));
            byte[] value = Piece(Piece(Join(Piece(signed), Piece(new byte[12]), Piece(new byte[8]))));
            // Something this program doesn't know comes first, as in real ones.
            byte[] pairs = Join(Pair(0x504b4453, new byte[9]), Pair(version3 ? 0xf05368c0 : 0x7109871a, value), Pair(0x42726577, new byte[100]));
            byte[] length = BitConverter.GetBytes((long)pairs.Length + 24);
            byte[] block = Join(length, pairs, length, "APK Sig Block 42"u8.ToArray());
            all = Join(all[..list], block, all[list..]);
            BitConverter.GetBytes(list + block.Length).CopyTo(all, end + block.Length + 16);
        }
        File.WriteAllBytes(path, all);
        return path;
    }

    /// <summary>What Java's Arrays.hashCode makes of it, written the way Android prints it.</summary>
    public static string Number(byte[] certificate) => certificate.Aggregate(1, (h, b) => unchecked(31 * h + (sbyte)b)).ToString("x");

    static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    static byte[] Piece(byte[] bytes) => Join(BitConverter.GetBytes(bytes.Length), bytes);
    static byte[] Pair(uint kind, byte[] value) => Join(BitConverter.GetBytes((long)value.Length + 4), BitConverter.GetBytes(kind), value);
}
