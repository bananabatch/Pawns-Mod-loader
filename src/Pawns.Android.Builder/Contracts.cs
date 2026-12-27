// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Builder;

/// <summary>What to build and where things go.</summary>
public sealed record BuildOptions
{
    /// <summary>The app's identity on the phone. Final after the first release: another name is another app with empty saves.</summary>
    public string Package { get; init; } = "io.github.bananabatch.pawnsmodloader.game";
    public string Label { get; init; } = "Modded RF (Pawns)";
    /// <summary>The app that makes the game on the phone itself. Android hides other apps, so the game's manifest has to name the one it talks to.</summary>
    public const string PhonePatcher = "io.github.bananabatch.pawnsmodloader";
    /// <summary>Marks the app as a test build, which also runs a loader from shared storage. Never for players.</summary>
    public bool TestBuild { get; init; }
    /// <summary>Downloads and finished parts are kept here, so the next build is quick.</summary>
    public required string Cache { get; init; }
    /// <summary>Our own files for the app: Pawns.Loader.dll, Pawns.Android.dll, the Android 0Harmony.dll, Mono.Cecil.dll and icon\.</summary>
    public required string Payload { get; init; }
    /// <summary>The key the app is signed with, made on the first build. Losing it means no more updates over the installed app.</summary>
    public required string KeyFile { get; init; }
    /// <summary>An official arm64 APK the player already has, or null to download it.</summary>
    public string? OfficialApk { get; init; }
}

/// <param name="Title">What is happening, as a short sentence for the player.</param>
/// <param name="Fraction">0 to 1 over the whole build.</param>
/// <param name="Detail">For example "120 of 380 MB", or null.</param>
public sealed record BuildStep(string Title, double Fraction, string? Detail = null);

/// <param name="OfficialPackage">The normal game's package, read from its APK, for copying worlds from it.</param>
/// <param name="AlreadyThere">Nothing had changed since the last build, so that one is used again.</param>
public sealed record BuildResult(string Apk, string GameVersion, string Commit, string LoaderVersion, string Package, string OfficialPackage, bool AlreadyThere);

/// <summary>What the official site offers right now.</summary>
public sealed record GameOffer(string Version, string Commit, string ApkUrl, long ApkBytes, string ApkSha256, string PcUrl, long PcBytes);

/// <summary>Something the player can be told: what happened (Message) and what to do about it (WhatToDo).</summary>
public sealed class PatcherException : Exception
{
    public PatcherException(string message, string whatToDo, Exception? inner = null) : base(message, inner) => WhatToDo = whatToDo;
    public string WhatToDo { get; }
}

/// <summary>Makes the modded app out of the official one. Works on any system, needs no Java, Android tools or installed game.</summary>
public interface IAppBuilder
{
    Task<GameOffer> LookUp(CancellationToken cancel);
    /// <summary>About how many bytes a build would still have to download, given what is in the cache.</summary>
    long StillToDownload(GameOffer offer, BuildOptions options);
    Task<BuildResult> Build(BuildOptions options, IProgress<BuildStep> progress, CancellationToken cancel);
}
