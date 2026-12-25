// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;

namespace Pawns.Android.Patcher.Services;

/// <summary>Where the patcher keeps its things.</summary>
/// <param name="Home">Downloads, the log and what was made last. All of it can be made again.</param>
/// <param name="KeyFile">The player's own key. It has a folder of its own, so that nothing that cleans up can take it along.</param>
/// <param name="Backups">Worlds copied from the phone. They belong to the player, so they are where people look for their files.</param>
/// <param name="Payload">Our files for the app, which come with this program.</param>
sealed record Folders(string Home, string KeyFile, string Backups, string Payload)
{
    public static Folders Real()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return new Folders(
            Path.Combine(local, "PawnsAndroidPatcher"),
            Path.Combine(roaming, "PawnsModLoaderKey", "phone-key.pfx"),
            Path.Combine(documents, "Modded Rocket Foundry backups"),
            Path.Combine(AppContext.BaseDirectory, "app"));
    }

    /// <summary>What "Free up space" empties.</summary>
    public string Cache => Path.Combine(Home, "cache");
    /// <summary>adb. Not in the cache, because it is small and stays in use for a while after it was used.</summary>
    public string Tools => Path.Combine(Home, "tools");
    public string Log => Path.Combine(Home, "patcher.log");
    public string LastApp => Path.Combine(Home, "last-app.json");
}
