// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

public enum PhoneState
{
    Ready,
    /// <summary>The phone waits for the player to tap Allow on its "Allow USB debugging?" question.</summary>
    NotAllowed,
    Offline,
    /// <summary>Android 9 or older.</summary>
    TooOld,
    /// <summary>A 32-bit phone. Code mods need a 64-bit one.</summary>
    Not64Bit,
}

/// <param name="Serial">What adb calls it. Never shown or logged in full.</param>
/// <param name="FreeBytes">-1 when the phone didn't say.</param>
public sealed record Phone(string Serial, string Model, string AndroidVersion, long FreeBytes, bool OverWifi, PhoneState State)
{
    /// <summary>What the phone calls itself, the same on a cable and over Wi-Fi. Empty when it isn't known. Never shown or logged either.</summary>
    public string Id { get; init; } = "";
    /// <summary>Whether this is the same phone, however each of the two is connected.</summary>
    public bool IsSame(Phone other) => Id.Length > 0 && other.Id.Length > 0 ? Id == other.Id : Serial == other.Serial;

    /// <summary>Without the serial number, so it doesn't end up in a log by accident.</summary>
    public override string ToString() => AndroidVersion.Length > 0 ? $"{Model}, Android {AndroidVersion}" : Model;
}

/// <param name="SameKey">False when the installed app seems to be signed with another key. Null when it can't be told. Only Android's answer to Install is certain.</param>
/// <param name="OnlyData">The app was removed, but its data was kept. Android then still remembers the key, so an app with another one doesn't go in.</param>
public sealed record InstalledApp(string Version, bool? SameKey, bool OnlyData = false);

public sealed record PhoneStep(string Title, double? Fraction = null, string? Detail = null);

/// <summary>Something the player can be told: what happened (Message) and what to do about it (WhatToDo).</summary>
public sealed class PhoneException : Exception
{
    public PhoneException(string message, string whatToDo, Exception? inner = null) : base(message, inner) => WhatToDo = whatToDo;
    public string WhatToDo { get; }
    /// <summary>The phone refused the app because the one it has was signed with another key.</summary>
    public bool OtherKey { get; init; }
}

/// <summary>Talks to the phone through adb, Google's own tool for it. Only ever touches the game's two apps.</summary>
public interface IPhoneLink
{
    /// <summary>True when adb is here already. Get downloads it from Google (about 8 MB); ask the player first.</summary>
    bool HasTool { get; }
    Task GetTool(IProgress<PhoneStep> progress, CancellationToken cancel);

    Task<IReadOnlyList<Phone>> Phones(CancellationToken cancel);
    /// <summary>Wi-Fi: the address and the six digits from "Pair device with pairing code" on the phone.</summary>
    Task Pair(string address, string code, CancellationToken cancel);
    /// <summary>Wi-Fi: connects to a paired phone that isn't found by itself, at the address on its Wireless debugging page.</summary>
    Task Connect(string address, CancellationToken cancel);

    Task<InstalledApp?> Installed(Phone phone, string package, string? apkToCompare, CancellationToken cancel);
    /// <summary>Installs or updates the app. Never uninstalls anything.</summary>
    Task Install(Phone phone, string apk, string package, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>Starts the app and waits until the loader says the game is up. Returns the loader's version, or null if it didn't in time.</summary>
    Task<string?> StartAndCheck(Phone phone, string package, IProgress<PhoneStep> progress, CancellationToken cancel);

    /// <summary>
    /// Copies the modded app's worlds and settings to a dated folder on this computer, unless the newest backup is the same
    /// already. Returns that folder. Null means that nothing was found, which can also be because adb isn't let in there.
    /// </summary>
    /// <param name="keep">It may become the only copy, so <see cref="Backups.ForgetOld"/> never deletes it.</param>
    Task<string?> BackUp(Phone phone, string package, string folder, bool keep, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>Copies worlds and craft from the normal game into the modded one, on the phone itself. Skips what is already there. Returns how many were copied and skipped.</summary>
    Task<(int Copied, int Skipped)> CopyWorlds(Phone phone, string fromPackage, string toPackage, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>The loader's log and status and the phone's own log of the game, in one zip a player can send to someone.</summary>
    Task SaveReport(Phone phone, string package, string zip, CancellationToken cancel);
}
