// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Linq;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Services;

/// <summary>What the window says about a backup. Looked up when it was made, because the player may move or rename the folder after that.</summary>
/// <param name="HasUploadKey">The game keeps the key to the player's Community uploads beside the worlds.</param>
sealed record MadeBackup(string Folder, int Worlds, bool Kept, bool HasUploadKey)
{
    public static MadeBackup From(string folder) =>
        new(folder, Backups.WorldsIn(folder).Count, Backups.IsKept(folder), Directory.EnumerateFiles(folder, "community_identity*").Any());

    /// <summary>To go right after the folder's name.</summary>
    public string WhatIsInIt => Worlds switch
    {
        0 => ". There are no worlds in it. If you have played in this app, they are somewhere the patcher can't reach, so don't remove the app.",
        1 => ", with one world in it.",
        _ => $", with {Worlds} worlds in it.",
    };

    /// <summary>Worlds only come back by hand. The app has to make its folder itself, or Android may not let it write there.</summary>
    public string More(string package) =>
        (Kept ? "The patcher never deletes this one. "
            : "The patcher keeps the last three backups from before updates, and older ones with a world that the newer ones don't have. Give this one another name if you want to keep it for good. ") +
        $"If you ever need the worlds back: start the app once, close it, and copy what is in the backup to Android\\media\\{package} on the phone." +
        (HasUploadKey ? " The backup also holds the key to your Community uploads, in the file community_identity.json. Don't give that file to anyone." : "");
}
