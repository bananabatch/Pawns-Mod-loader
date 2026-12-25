// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Builder;

/// <summary>The game's official site, and Microsoft's for the .NET a phone needs.</summary>
static class Site
{
    const string Game = "https://api.rocketfoundry.net/download/";

    /// <summary>
    /// The .NET versions this patcher knows, with the checksum and size of Microsoft's package for 64-bit phones. The game's
    /// DLLs must run on the very version they were made for, so a new one has to be tried and added here first.
    /// </summary>
    static readonly (string Version, string Sha256, long Bytes)[] Runtimes =
    [
        ("9.0.23", "1c2a65da2cffce28d159d5f26533d7305b6be27bdd084a1db6b0b9ee12ae2542", 26110844),
    ];

    /// <summary>About how much of the PC version's ZIP is the game's own code. Only for telling how much there is to download.</summary>
    public static long GuessPcPart(GameOffer offer) => offer.PcBytes / 6;
    public static long GuessRuntime => Runtimes[^1].Bytes;

    public static async Task<GameOffer> LookUp(Web web, CancellationToken cancel)
    {
        byte[] json = await web.Get(Game + "latest.json", 4 << 20, cancel);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement, phone = root.GetProperty("platforms").GetProperty("android"), pc = root.GetProperty("platforms").GetProperty("windows");
            string commit = Text(phone, "commit", "^[0-9a-f]{40}$");
            if (Text(pc, "commit", "^[0-9a-f]{40}$") != commit)
                throw new PatcherException("The phone version and the PC version on the game's site are not the same build right now, and the patcher needs both.", "The site is probably being updated. Try again later.");
            Text(phone, "fileName", @"arm64.*\.apk$");
            return new GameOffer(Text(root, "version", @"^[0-9A-Za-z][0-9A-Za-z.+-]{0,40}$"), commit,
                Game + "android", Size(phone), Text(phone, "sha256", "^[0-9a-f]{64}$"),
                Game + "windows", Size(pc));
        }
        catch (Exception e) when (e is not PatcherException)
        {
            throw new PatcherException("The game's site describes its downloads in a way this patcher doesn't understand.", "Try again later. If it stays like this, look for a newer version of the patcher.", e);
        }

        // Some of these end up in names of files, so they must look the way they should.
        static string Text(JsonElement from, string name, string pattern)
        {
            string text = from.GetProperty(name).GetString() ?? "";
            return Regex.IsMatch(text, pattern) ? text : throw new InvalidDataException($"{name} is \"{text}\"");
        }
        static long Size(JsonElement from) => from.GetProperty("sizeBytes").GetInt64() is var n and > 1 << 20 and < int.MaxValue ? n : throw new InvalidDataException("odd size");
    }

    /// <summary>Where Microsoft's .NET for phones is, for the version the game was made for.</summary>
    public static (string Url, string Sha256, long Bytes) Runtime(string version)
    {
        foreach (var known in Runtimes)
            if (known.Version == version)
            {
                const string name = "microsoft.netcore.app.runtime.mono.android-arm64";
                return ($"https://api.nuget.org/v3-flatcontainer/{name}/{version}/{name}.{version}.nupkg", known.Sha256, known.Bytes);
            }
        throw new PatcherException($"This version of the game was made with .NET {version}, and this patcher doesn't know that one yet.", "Look for a newer version of the patcher. Until there is one, keep playing the modded game you have.");
    }
}
