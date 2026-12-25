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
public sealed record Phone(string Serial, string Model, string AndroidVersion, long FreeBytes, bool OverWifi, PhoneState State);

/// <param name="SameKey">False when the installed app was signed with another key, so it can't be updated. Null when it can't be told.</param>
public sealed record InstalledApp(string Version, bool? SameKey);

public sealed record PhoneStep(string Title, double? Fraction = null, string? Detail = null);

/// <summary>Something the player can be told: what happened (Message) and what to do about it (WhatToDo).</summary>
public sealed class PhoneException : Exception
{
    public PhoneException(string message, string whatToDo, Exception? inner = null) : base(message, inner) => WhatToDo = whatToDo;
    public string WhatToDo { get; }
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

    Task<InstalledApp?> Installed(Phone phone, string package, string? apkToCompare, CancellationToken cancel);
    /// <summary>Installs or updates the app. Never uninstalls anything.</summary>
    Task Install(Phone phone, string apk, string package, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>Starts the app and waits until the loader says the game is up. Returns the loader's version, or null if it didn't in time.</summary>
    Task<string?> StartAndCheck(Phone phone, string package, IProgress<PhoneStep> progress, CancellationToken cancel);

    /// <summary>Copies the modded app's worlds and settings to a dated folder on this computer. Returns that folder, or null when there is nothing yet.</summary>
    Task<string?> BackUp(Phone phone, string package, string folder, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>Copies worlds and craft from the normal game into the modded one, on the phone itself. Skips what is already there. Returns how many were copied and skipped.</summary>
    Task<(int Copied, int Skipped)> CopyWorlds(Phone phone, string fromPackage, string toPackage, IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>The loader's log and status and the phone's own log of the game, in one zip a player can send to someone.</summary>
    Task SaveReport(Phone phone, string package, string zip, CancellationToken cancel);
}
