// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pawns.Android.Patcher.Services;

/// <summary>The app that was made last, remembered for the next time the patcher is opened.</summary>
sealed record LastApp
{
    public string Apk { get; init; } = "";
    public string GameVersion { get; init; } = "";
    public string Commit { get; init; } = "";
    public string LoaderVersion { get; init; } = "";
    /// <summary>The version of the patcher that made it.</summary>
    public string Patcher { get; init; } = "";
    public string Package { get; init; } = "";
    /// <summary>The normal game's package, to copy worlds from.</summary>
    public string OfficialPackage { get; init; } = "";
    /// <summary>It was put on a phone or saved as a file, so the last step makes sense.</summary>
    public bool HandedOver { get; init; }

    /// <summary>False once "Free up space" took the file away.</summary>
    [JsonIgnore]
    public bool FileIsHere => Apk.Length > 0 && File.Exists(Apk);

    /// <summary>One side may have the short form of a commit's id.</summary>
    public bool IsCommit(string other) => Commit.Length >= 7 && other.Length >= 7 &&
        (Commit.StartsWith(other, StringComparison.OrdinalIgnoreCase) || other.StartsWith(Commit, StringComparison.OrdinalIgnoreCase));

    public static LastApp? Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<LastApp>(File.ReadAllText(file)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("The last app's record could not be read: " + e.Message);
            return null;
        }
    }

    public void Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The app itself is fine. The patcher only won't know about it next time.
            Log.Write("The app's record could not be saved: " + e.Message);
        }
    }
}
