// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pawns.Android.Builder;

/// <summary>
/// The key the player's app is signed with. A phone only takes an update when it is signed with the same key as the installed
/// app, so this file is made once and never replaced, not even when it can't be read.
/// </summary>
static class SigningKey
{
    /// <summary>What everyone can read in the installed app, so it says nothing about the player.</summary>
    const string Subject = "CN=Pawns Mod Loader";
    /// <summary>The file lies in the player's own folder without a password: one we made up would protect nothing.</summary>
    const string Password = "";

    public static X509Certificate2 LoadOrMake(string path)
    {
        if (!File.Exists(path)) Make(path);
        return Load(path);
    }

    public static X509Certificate2 Load(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        X509Certificate2? key = null;
        try
        {
            // The usual way of loading would leave a copy of the key in the Windows profile. macOS knows no other way.
            key = X509CertificateLoader.LoadPkcs12(data, Password, OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet);
            using RSA rsa = key.GetRSAPrivateKey() ?? throw new CryptographicException("there is no RSA key in it");
            if (rsa.KeySize < 2048) throw new CryptographicException("its key is too short");
            return key;
        }
        catch (CryptographicException e)
        {
            key?.Dispose();
            if (OperatingSystem.IsAndroid())
                throw new PatcherException("The key your modded game is signed with can't be read.",
                    "If you saved a copy of it, choose “Use a key you saved”. Without it, your phone won't take an update over the modded game you have now.", e);
            throw new PatcherException(
                $"The key your modded game is signed with can't be read. It is this file: {path}",
                "If you have a copy of that file, put it back and try again. Without it, your phone won't take an update over the modded game you have now. " +
                "If there is no copy, save your worlds from the phone first, then move the file away, build again and install the game as new.", e);
        }
    }

    static void Make(string path)
    {
        using RSA rsa = RSA.Create(3072);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        // A day back, for phones and computers whose clocks don't agree.
        DateTimeOffset from = DateTimeOffset.UtcNow.Date.AddDays(-1);
        using X509Certificate2 key = request.CreateSelfSigned(from, from.AddYears(30));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string part = path + ".part"; // so a half-written file never has the key's name
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var file = new FileStream(part, options))
        {
            file.Write(key.Export(X509ContentType.Pkcs12, Password));
            file.Flush(flushToDisk: true);
        }
        File.Move(part, path, overwrite: false);
    }

    /// <summary>What tells one key from another.</summary>
    public static string Fingerprint(ReadOnlySpan<byte> certificate) => Convert.ToHexStringLower(SHA256.HashData(certificate));
}
