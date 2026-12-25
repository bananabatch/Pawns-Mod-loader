// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Text;

namespace Pawns.Shared;

/// <summary>
/// The app the game runs as on Android, and its folders:
///   Home      inside the app, nobody else can read or change it. Which mods are allowed is kept here, in PawnsModLoader.
///   files/    in there, is Godot's user://. The game copies it to shared storage once, so nothing of ours goes in it.
///   Media     Android/media/&lt;package&gt; on the phone's storage, where the game keeps worlds and mods. The player can
///             reach it with a file manager or over USB, but other apps may be able to change it too.
/// </summary>
public static class AndroidApp
{
    static readonly Lazy<string> package = new(ReadPackage);

    /// <summary>The package name of this copy of the game, such as com.example.game.</summary>
    public static string Package => package.Value;

    public static string Home => Path.Combine("/data/data", Package);

    /// <summary>The same place the game picks: shared storage if it can write there, else its private one.</summary>
    public static string GameUserData()
    {
        string storage = Environment.GetEnvironmentVariable("EXTERNAL_STORAGE") is { Length: > 0 } s ? s : "/storage/emulated/0";
        string media = Path.Combine(storage, "Android", "media", Package);
        try
        {
            Directory.CreateDirectory(media);
            string probe = Path.Combine(media, ".pawns-probe-" + Environment.ProcessId);
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return media;
        }
        catch
        {
            return Path.Combine(Home, "files");
        }
    }

    /// <summary>Android names a process after its app; a second process of the same app has ":name" behind it.</summary>
    static string ReadPackage()
    {
        string name = Encoding.UTF8.GetString(File.ReadAllBytes("/proc/self/cmdline"));
        int end = name.IndexOfAny(new[] { '\0', ':' });
        return end < 0 ? name : name[..end];
    }
}
