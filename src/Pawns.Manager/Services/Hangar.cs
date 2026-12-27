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
using Mono.Cecil;
using Mono.Cecil.Cil;
using Pawns.Shared;

namespace Pawns.Manager.Services;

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

    /// <summary>One mod in the hangar. The listing is what the marketplace has for its mods, so both are downloaded the same way.</summary>
    public sealed record Mod(Marketplace.Listing Listing, string Facts, string PictureSha256);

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

    static Mod? Read(JsonObject o, int layout)
    {
        if (S(o, "id") is not { } id || S(o, "packageId") is not { } package || S(o, "version") is not { } version || S(o, "archiveSha256") is not { } sha) return null;
        if (package.Length > 64 || !Regex.IsMatch(package, @"^[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)+\z") || !Regex.IsMatch(version, @"^\d{1,9}\.\d{1,9}\.\d{1,9}\z")) return null;   // the game's own rules: it couldn't use anything else
        // By number, and not by an address from the list: everything comes from the hangar itself.
        string mod = $"{Address}/v1/mods/{Uri.EscapeDataString(id)}";
        string author = Line(S(o, "authorName") ?? ""), maker = Line(S(o, "packageAuthor") ?? "");
        if (maker.Length > 0 && !string.Equals(maker, author, StringComparison.OrdinalIgnoreCase)) author = $"{author}, made by {maker}";
        var listing = new Marketplace.Listing(package, Line(S(o, "title") ?? package), author, version, Line(S(o, "summary") ?? ""), IsCode: false,
            $"{mod}/download?modLayout={layout}", sha.ToLowerInvariant(), S(o, "previewUrl") == null ? null : mod + "/preview");

        var facts = new List<string> { $"version {version}" };
        if (Contents(o["contents"] as JsonObject) is { Length: > 0 } contents) facts.Add(contents);
        long downloads = N(o, "downloads"), bytes = N(o, "archiveBytes");
        facts.Add(downloads == 1 ? "1 download" : $"{downloads:#,0} downloads");
        if (bytes > 0) facts.Add(bytes < 100_000 ? $"{Math.Max(1, bytes / 1000)} KB" : $"{bytes / 1e6:0.0} MB");
        return new Mod(listing, (author.Length > 0 ? $"By {author}, " : "") + string.Join(", ", facts), (S(o, "previewSha256") ?? "").ToLowerInvariant());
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

    public static Dictionary<string, PawnsPackage> Installed() => PawnsPackage.ById(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot);

    /// <summary>Whether a mod is installed, and whether the hangar has a newer one. A mod with code didn't come from here, so nothing here may replace it.</summary>
    public static (bool Installed, bool Newer) Compare(Marketplace.Listing listing, Dictionary<string, PawnsPackage> installed)
    {
        if (!installed.TryGetValue(listing.Id, out var have)) return (false, false);
        bool newer = !have.HasCode && (Version.TryParse(have.Version, out var mine) && Version.TryParse(listing.Version, out var theirs) ? theirs > mine : have.Version != listing.Version);
        return (true, newer);
    }

    // ---- which mods this game can read

    const int Newest = 2;   // Rocket Foundry 0.8.20 to 0.9.1
    static (string Dll, DateTime Time, int Layout) read;

    /// <summary>
    /// The game tells the hangar which make-up of mods it understands, so that it gets no newer ones. The number is only inside the
    /// game's own code. When it can't be found there, the one that was current when this was written has to do.
    /// </summary>
    static int Layout()
    {
        try
        {
            if (Shell.Game == null) return Newest;
            string dll = Path.Combine(Shell.Game.Injector.DataDir, "RocketFoundry.Community.dll");
            var time = File.GetLastWriteTimeUtc(dll);
            if (read.Dll == dll && read.Time == time) return read.Layout;
            using var module = ModuleDefinition.ReadModule(dll);
            var body = module.GetType("RocketFoundry.Community.CommunityClient")?.Methods.FirstOrDefault(m => m.Name == "ModLayoutQuery")?.Body;
            var before = body?.Instructions.FirstOrDefault(i => i.Operand is MethodReference { Name: "AppendFormatted" } call && call is GenericInstanceMethod { GenericArguments: [{ FullName: "System.Int32" }] })?.Previous;
            int layout = before == null ? Newest : Constant(before) is > 0 and < 1000 and var n ? n : Newest;
            read = (dll, time, layout);
            return layout;
        }
        catch { return Newest; }
    }

    static int Constant(Instruction i) => i.OpCode.Code switch
    {
        >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 and var c => c - Code.Ldc_I4_0,
        Code.Ldc_I4_S => (sbyte)i.Operand,
        Code.Ldc_I4 => (int)i.Operand,
        _ => 0,
    };

    // ---- reading

    /// <summary>On one line. Names and texts come from players.</summary>
    static string Line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static string? S(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
    static long N(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<double>(out var n) && n is >= 0 and < 1e15 ? (long)n : 0;
}
