// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pawns.Android.Patcher.Services;

/// <summary>Copies of the player's key: out of the patcher to keep, and back in on another computer.</summary>
static class Keys
{
    const string Filter = "Key file (*.pfx)|*.pfx";

    /// <returns>Where the copy is, or null if the player changed their mind.</returns>
    public static string? SaveCopy(Folders folders)
    {
        if (Ask.SaveFile("Save a copy of your key", Filter, "Modded Rocket Foundry key.pfx") is not { } place) return null;
        File.Copy(folders.KeyFile, place, overwrite: true);
        Log.Write("Saved a copy of the key");
        return place;
    }

    /// <summary>Takes over a key the player saved earlier. The one that was in use is kept beside it, because an installed app may need it.</summary>
    /// <returns>True if there is another key now, so the app has to be made again. False if the player changed their mind.</returns>
    public static bool UseSaved(Session session)
    {
        if (Ask.OpenFile("Choose the copy of your key", Filter) is not { } chosen) return false;
        string key = session.Folders.KeyFile;
        if (!IsKey(chosen)) throw new InvalidKeyException("That file isn't a key the patcher can use.", "Choose the .pfx file you saved with “Save a copy of my key”.");
        if (File.Exists(key))
        {
            if (File.ReadAllBytes(key).AsSpan().SequenceEqual(File.ReadAllBytes(chosen)))
                throw new InvalidKeyException("That is the key this computer uses already.", "If the app on your phone was signed with another one, look for a copy of that key.");
            File.Copy(key, Path.Combine(Path.GetDirectoryName(key)!, $"phone-key before {DateTime.Now:yyyy-MM-dd HH.mm.ss}.pfx"));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(key)!);
        File.Copy(chosen, key, overwrite: true);
        Log.Write("Took over a saved key");
        // The app from before is signed with the other key.
        if (session.Last is { } last) session.Remember(last with { Apk = "" });
        return true;
    }

    /// <summary>Opened for real, because a file that can't be used must not take the place of a key that works.</summary>
    static bool IsKey(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 100_000) return false;
            // Without the flag, Windows would keep a copy of the key in the player's profile.
            using X509Certificate2 key = X509CertificateLoader.LoadPkcs12FromFile(file, "", X509KeyStorageFlags.EphemeralKeySet);
            using RSA? rsa = key.GetRSAPrivateKey();
            return rsa is { KeySize: >= 2048 };
        }
        catch (CryptographicException) { return false; }
    }

    public sealed class InvalidKeyException : Exception
    {
        public InvalidKeyException(string message, string whatToDo) : base(message) => WhatToDo = whatToDo;
        public string WhatToDo { get; }
    }
}
