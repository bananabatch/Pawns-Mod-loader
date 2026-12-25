// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>
/// Android's "APK Signature Scheme v2", which every phone the game runs on understands: a block between the files and the
/// list of files, with a checksum over everything else, signed with the player's key.
/// See https://source.android.com/docs/security/features/apksigning/v2
/// </summary>
static class ApkSignature
{
    const uint SchemeV2 = 0x7109871A;
    /// <summary>RSA (PKCS #1 v1.5) with SHA-256.</summary>
    const uint RsaSha256 = 0x0103;
    const int ChunkSize = 1 << 20;
    static ReadOnlySpan<byte> Magic => "APK Sig Block 42"u8;

    /// <summary>Signs a finished, unsigned APK.</summary>
    public static void Sign(string apk, X509Certificate2 key, CancellationToken cancel)
    {
        using var file = new FileStream(apk, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (listStart, end) = FindParts(file.SafeFileHandle);
        byte[] rest = ReadAt(file.SafeFileHandle, listStart, (int)(file.Length - listStart));
        byte[] digest = Digest(file.SafeFileHandle, listStart, rest, end, cancel);

        byte[] signed = Join(
            Sized(Sized(Number(RsaSha256), Sized(digest))),
            Sized(Sized(key.RawData)),
            Sized()); // no extra attributes
        using RSA rsa = key.GetRSAPrivateKey() ?? throw new CryptographicException("the key file has no RSA key");
        byte[] signature = rsa.SignData(signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] signer = Join(
            Sized(signed),
            Sized(Sized(Number(RsaSha256), Sized(signature))),
            Sized(key.PublicKey.ExportSubjectPublicKeyInfo()));
        byte[] value = Sized(Sized(signer));

        // length, pairs of (length, id, value), the length again, magic. The length doesn't count its first copy.
        byte[] pair = Join(LongNumber(4 + value.Length), Number(SchemeV2), value);
        byte[] length = LongNumber(pair.Length + 8 + 16);
        byte[] block = Join(length, pair, length, Magic.ToArray());

        WriteUInt32LittleEndian(rest.AsSpan(end + 16), checked((uint)(listStart + block.Length)));
        file.Position = listStart;
        file.Write(block);
        file.Write(rest);
        file.Flush(flushToDisk: true);
    }

    /// <summary>Checks a signed APK the way a phone does and returns the certificate it was signed with. Throws when something is wrong.</summary>
    public static byte[] Verify(string apk, CancellationToken cancel)
    {
        using SafeFileHandle file = File.OpenHandle(apk);
        long length = RandomAccess.GetLength(file);
        var (listStart, end) = FindParts(file);
        byte[] rest = ReadAt(file, listStart, (int)(length - listStart));

        byte[] foot = ReadAt(file, listStart - 24, 24);
        if (!foot.AsSpan(8).SequenceEqual(Magic)) throw new InvalidDataException("the app is not signed");
        long blockSize = ReadInt64LittleEndian(foot);
        if (blockSize is < 32 or > 1 << 24 || blockSize + 8 > listStart) throw new InvalidDataException("the app's signature is damaged");
        long blockStart = listStart - blockSize - 8;
        byte[] block = ReadAt(file, blockStart, (int)blockSize + 8);
        if (ReadInt64LittleEndian(block) != blockSize) throw new InvalidDataException("the app's signature is damaged");

        ReadOnlySpan<byte> pairs = block.AsSpan(8, block.Length - 8 - 24), value = default;
        while (pairs.Length > 0)
        {
            int size = checked((int)ReadInt64LittleEndian(pairs));
            if (ReadUInt32LittleEndian(pairs[8..]) == SchemeV2) value = pairs.Slice(12, size - 4);
            pairs = pairs[(8 + size)..];
        }
        if (value.IsEmpty) throw new InvalidDataException("the app has no signature of the kind phones ask for");

        ReadOnlySpan<byte> signers = Take(ref value), signer = Take(ref signers);
        if (!signers.IsEmpty) throw new InvalidDataException("the app is signed more than once");
        ReadOnlySpan<byte> signed = Take(ref signer), signatures = Take(ref signer), publicKey = Take(ref signer);
        ReadOnlySpan<byte> signature = Take(ref signatures);
        ReadOnlySpan<byte> all = signed, digests = Take(ref all), certificates = Take(ref all), digest = Take(ref digests);
        byte[] certificate = Take(ref certificates).ToArray();
        if (ReadUInt32LittleEndian(signature) != RsaSha256 || ReadUInt32LittleEndian(digest) != RsaSha256) throw new InvalidDataException("the app's signature is of another kind");
        signature = signature[4..];
        digest = digest[4..];

        using X509Certificate2 owner = X509CertificateLoader.LoadCertificate(certificate);
        if (!owner.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(publicKey)) throw new InvalidDataException("the app's signature doesn't belong to its certificate");
        using RSA rsa = owner.GetRSAPublicKey() ?? throw new InvalidDataException("the app's certificate has no RSA key");
        if (!rsa.VerifyData(signed, Take(ref signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new InvalidDataException("the app's signature is wrong");

        // The checksum is over the APK as if the block weren't there.
        WriteUInt32LittleEndian(rest.AsSpan(end + 16), (uint)blockStart);
        if (!Digest(file, blockStart, rest, end, cancel).AsSpan().SequenceEqual(Take(ref digest))) throw new InvalidDataException("the app was changed or damaged after it was signed");
        return certificate;
    }

    /// <summary>Where the list of files starts, and where the end record starts within what follows.</summary>
    static (long ListStart, int End) FindParts(SafeFileHandle file)
    {
        long length = RandomAccess.GetLength(file), tailStart = Math.Max(0, length - ZipFiles.MostTail);
        var (start, size, _) = ZipFiles.FindList(ReadAt(file, tailStart, (int)(length - tailStart)), tailStart);
        return (start, size);
    }

    /// <summary>
    /// A SHA-256 for every megabyte of the files, of the list of files and of the end record (each starts a new chunk), and
    /// then one over all of those.
    /// </summary>
    static byte[] Digest(SafeFileHandle file, long filesLength, byte[] rest, int end, CancellationToken cancel)
    {
        int inFiles = Chunks(filesLength), inList = Chunks(end), inEnd = Chunks(rest.Length - end), count = inFiles + inList + inEnd;
        var all = new byte[5 + count * 32];
        all[0] = 0x5a;
        WriteInt32LittleEndian(all.AsSpan(1), count);
        Parallel.For(0, count, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            byte[] chunk;
            if (i < inFiles) chunk = ReadAt(file, (long)i * ChunkSize, (int)Math.Min(ChunkSize, filesLength - (long)i * ChunkSize), room: 5);
            else
            {
                bool list = i < inFiles + inList;
                int at = list ? (i - inFiles) * ChunkSize : end + (i - inFiles - inList) * ChunkSize;
                byte[] piece = rest[at..Math.Min(at + ChunkSize, list ? end : rest.Length)];
                chunk = new byte[5 + piece.Length];
                piece.CopyTo(chunk, 5);
            }
            chunk[0] = 0xa5;
            WriteInt32LittleEndian(chunk.AsSpan(1), chunk.Length - 5);
            SHA256.HashData(chunk, all.AsSpan(5 + i * 32, 32));
        });
        return SHA256.HashData(all);

        static int Chunks(long length) => (int)((length + ChunkSize - 1) / ChunkSize);
    }

    /// <param name="room">Bytes to leave free in front.</param>
    static byte[] ReadAt(SafeFileHandle file, long at, int count, int room = 0)
    {
        if (at < 0) throw new InvalidDataException("the app is damaged");
        var data = new byte[room + count];
        for (int have = 0; have < count;)
        {
            int n = RandomAccess.Read(file, data.AsSpan(room + have), at + have);
            if (n == 0) throw new InvalidDataException("the app ends too early");
            have += n;
        }
        return data;
    }

    static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>The parts together with their length in front, which is how the block marks everything in it.</summary>
    static byte[] Sized(params byte[][] parts) => Join(Number((uint)parts.Sum(p => p.Length)), Join(parts));

    static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> from)
    {
        int size = ReadInt32LittleEndian(from);
        ReadOnlySpan<byte> part = from.Slice(4, size);
        from = from[(4 + size)..];
        return part;
    }

    static byte[] Number(uint n)
    {
        var b = new byte[4];
        WriteUInt32LittleEndian(b, n);
        return b;
    }

    static byte[] LongNumber(long n)
    {
        var b = new byte[8];
        WriteInt64LittleEndian(b, n);
        return b;
    }
}
