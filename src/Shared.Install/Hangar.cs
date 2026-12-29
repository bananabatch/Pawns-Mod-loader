// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Shared;

namespace Pawns.Install;

/// <summary>
/// The game's own community hangar, where players share game mods. This only looks through it and downloads, the way the game
/// does it, with the OK of the game's maker. It needs no account and sends nothing about the player.
/// </summary>
public static class Hangar
{
    public const string Website = "https://rocketfoundry.net/community/";
    const string Address = "https://api.rocketfoundry.net";
    const int BiggestPicture = 256 * 1024;

    /// <summary>The same orders and categories as in the game.</summary>
    public static readonly (string Name, string Code)[] Orders = { ("Top", "downloads"), ("New", "new"), ("Featured", "featured") };
    public static readonly (string Name, string? Code)[] Categories =
    {
        ("All", null), ("Parts", "parts"), ("Planets", "planets"), ("Star systems", "systems"), ("Structures", "structures"), ("Visuals", "visuals"),
        ("HUD", "hud"), ("Overhaul", "overhaul"), ("Gameplay", "gameplay"), ("Experimental", "experimental"),
    };

    /// <param name="Number">What the hangar calls it. It stays the same when there is a new version.</param>
    /// <summary>One mod in the hangar. The listing is what the marketplace has for its mods, so both are downloaded the same way.</summary>
    public sealed record Mod(string Number, Marketplace.Listing Listing, string Facts, string PictureSha256);

    /// <summary>Some mods, and what to ask for to get the ones after them. Null: these were the last.</summary>
    public sealed record Batch(List<Mod> Mods, string? Next);

    public static async Task<Batch> Search(string order, string? category, string text, string? next, CancellationToken cancel)
    {
        int layout = Layout();
        string url = $"{Address}/v1/mods?sort={order}&modLayout={layout}" + (category == null ? "" : "&tag=" + category)
            + (text.Trim().Length == 0 ? "" : "&q=" + Uri.EscapeDataString(text.Trim())) + (next == null ? "" : "&cursor=" + Uri.EscapeDataString(next));
        var root = JsonNode.Parse(await Marketplace.GetText(url, cancel)) as JsonObject ?? throw new InvalidDataException("the hangar sent something that isn't a list of mods");
        var mods = new List<Mod>();
        foreach (var node in (root["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            if (Read(node, layout) is { } mod) mods.Add(mod);
        return new Batch(mods, S(root, "nextCursor"));
    }

    /// <summary>One mod by its number, as it is now. Null: there is none with this number that the game could use.</summary>
    public static async Task<Mod?> Get(string number, CancellationToken cancel = default)
    {
        try { return JsonNode.Parse(await Marketplace.GetText($"{Address}/v1/mods/{Uri.EscapeDataString(number)}", cancel)) is JsonObject o ? Read(o, Layout()) : null; }
        catch (System.Net.Http.HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone) { return null; }
    }

    static Mod? Read(JsonObject o, int layout)
    {
        if (S(o, "id") is not { } id || S(o, "packageId") is not { } package || S(o, "version") is not { } version || S(o, "archiveSha256") is not { } sha) return null;
        if (package.Length > 64 || !Regex.IsMatch(package, @"^[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)+\z") || !Regex.IsMatch(version, @"^\d{1,9}\.\d{1,9}\.\d{1,9}\z")) return null;   // the game's own rules: it couldn't use anything else
        // By number, and not by an address from the list: everything comes from the hangar itself.
        string mod = $"{Address}/v1/mods/{Uri.EscapeDataString(id)}";
        string author = Line(S(o, "authorName") ?? ""), maker = Line(S(o, "packageAuthor") ?? "");
        if (maker.Length > 0 && !string.Equals(maker, author, StringComparison.OrdinalIgnoreCase)) author = $"{author}, made by {maker}";
        var listing = new Marketplace.Listing(package, Line(S(o, "title") ?? package), author, version, Line(S(o, "summary") ?? ""), IsCode: false,
            $"{mod}/download?modLayout={layout}", sha.ToLowerInvariant(), S(o, "previewUrl") == null ? null : mod + "/preview") { FromHangar = true };

        var facts = new List<string> { $"version {version}" };
        if (Contents(o["contents"] as JsonObject) is { Length: > 0 } contents) facts.Add(contents);
        long downloads = N(o, "downloads"), bytes = N(o, "archiveBytes");
        facts.Add(downloads == 1 ? "1 download" : $"{downloads:#,0} downloads");
        if (bytes > 0) facts.Add(bytes < 100_000 ? $"{Math.Max(1, bytes / 1000)} KB" : $"{bytes / 1e6:0.0} MB");
        return new Mod(id, listing, (author.Length > 0 ? $"By {author}, " : "") + string.Join(", ", facts), (S(o, "previewSha256") ?? "").ToLowerInvariant());
    }

    /// <summary>What is in it, the most important first: "12 parts and 2 planets".</summary>
    static string Contents(JsonObject? o)
    {
        if (o == null) return "";
        var found = new List<string>();
        void Add(string one, string many, params string[] keys)
        {
            long n = keys.Sum(k => N(o, k));
            if (n > 0) found.Add(n == 1 ? "1 " + one : $"{n:#,0} {many}");
        }
        Add("part", "parts", "parts");
        Add("planet", "planets", "bodies");
        Add("star system", "star systems", "systems");
        Add("structure", "structures", "structures", "presets");
        Add("skin", "skins", "skins");
        Add("style", "styles", "styles");
        Add("asteroid", "asteroids", "asteroids");
        Add("HUD window", "HUD windows", "hud");
        Add("shader", "shaders", "shaders");
        return string.Join(" and ", found.Take(2));
    }

    static readonly SemaphoreSlim few = new(4);
    static readonly Dictionary<string, byte[]?> pictures = new();

    /// <summary>A mod's picture, or null when it can't be had.</summary>
    public static async Task<byte[]?> Picture(Mod mod, CancellationToken cancel)
    {
        if (mod.Listing.IconUrl == null) return null;
        string key = mod.Listing.IconUrl + mod.PictureSha256;
        lock (pictures) if (pictures.TryGetValue(key, out var known)) return known;
        await few.WaitAsync(cancel);
        try
        {
            var bytes = await Marketplace.Picture(mod.Listing.IconUrl);
            if (bytes == null) return null;   // perhaps later
            // A picture of a few KB can be billions of pixels large. The game's limit is the same.
            if (bytes.Length > BiggestPicture || Size(bytes) is not { Width: > 0 and <= 768, Height: > 0 and <= 768 } || Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() != mod.PictureSha256) bytes = null;
            lock (pictures) return pictures[key] = bytes;
        }
        finally { few.Release(); }
    }

    /// <summary>How large a PNG or WebP picture is, from its first bytes. Null: it is something else.</summary>
    static (int Width, int Height)? Size(ReadOnlySpan<byte> b)
    {
        static int Three(ReadOnlySpan<byte> at) => at[0] | at[1] << 8 | at[2] << 16;
        if (b.Length < 30) return null;
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10])) return (BinaryPrimitives.ReadInt32BigEndian(b[16..]), BinaryPrimitives.ReadInt32BigEndian(b[20..]));
        if (!b.StartsWith("RIFF"u8) || !b[8..].StartsWith("WEBP"u8)) return null;
        var kind = b.Slice(12, 4);
        if (kind.SequenceEqual("VP8X"u8)) return (Three(b[24..]) + 1, Three(b[27..]) + 1);
        if (kind.SequenceEqual("VP8 "u8)) return (BinaryPrimitives.ReadUInt16LittleEndian(b[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b[28..]) & 0x3FFF);
        if (!kind.SequenceEqual("VP8L"u8)) return null;
        uint bits = BinaryPrimitives.ReadUInt32LittleEndian(b[21..]);
        return ((int)(bits & 0x3FFF) + 1, (int)(bits >> 14 & 0x3FFF) + 1);
    }

    // ---- what is installed

    /// <summary>
    /// Nobody checks code in the hangar, so a mod from there is only ever a game mod: what looks like code is taken out. And it
    /// never replaces a mod with code, because that one didn't come from the hangar.
    /// </summary>
    /// <returns>True when something was taken out.</returns>
    public static bool OnlyGameFiles(Dictionary<string, byte[]> files, string modsRoot)
    {
        bool code = false;
        foreach (string file in files.Keys.Where(f => f.Split('/')[0].Equals(PawnsPackage.CodeFolder, StringComparison.OrdinalIgnoreCase)).ToList()) code |= files.Remove(file);
        if (ModInstaller.IdOf(files) is { } id && Directory.Exists(Path.Combine(modsRoot, id))
            && Directory.GetDirectories(Path.Combine(modsRoot, id)).Any(v => File.Exists(Path.Combine(v, PawnsPackage.CodeFolder, PawnsPackage.CodeManifest))))
            throw new InvalidOperationException($"The {id} you have contains code, so it didn't come from the hangar. The one from there would replace it, so it was not installed.");
        return code;
    }


    /// <summary>Whether a mod is installed, and whether the hangar has a newer one. A mod with code didn't come from here, so nothing here may replace it.</summary>
    public static (bool Installed, bool Newer) Compare(Marketplace.Listing listing, Dictionary<string, PawnsPackage> installed)
    {
        if (!installed.TryGetValue(listing.Id, out var have)) return (false, false);
        bool newer = !have.HasCode && (Version.TryParse(have.Version, out var mine) && Version.TryParse(listing.Version, out var theirs) ? theirs > mine : have.Version != listing.Version);
        return (true, newer);
    }

    // ---- which mods the game can read

    /// <summary>The newest make-up of mods when this was written: Rocket Foundry 0.8.20 to 0.9.1.</summary>
    public const int NewestLayout = 2;

    /// <summary>The game tells the hangar which make-up of mods it understands, so that it gets no newer ones. Whoever knows the player's game says it here.</summary>
    public static Func<int> Layout { get; set; } = () => NewestLayout;

    // ---- reading

    /// <summary>On one line. Names and texts come from players.</summary>
    static string Line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static string? S(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
    static long N(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<double>(out var n) && n is >= 0 and < 1e15 ? (long)n : 0;
}
