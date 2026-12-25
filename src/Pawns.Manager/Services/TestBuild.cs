// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Pawns.Install;
using Pawns.Shared;

namespace Pawns.Manager.Services;

/// <summary>
/// The locked test build in the settings. The marketplace's list says where it is ("testBuild"), but it is not one of
/// the mods there. After the right password this computer keeps the key made from it, never the password. A build locked
/// with a new password asks again.
/// </summary>
public static class TestBuild
{
    /// <summary>There is no test build at the moment.</summary>
    public sealed class None : Exception
    {
        public None() : base("There is no test build right now.") { }
    }

    public static bool Unlocked => Shell.Settings.TestBuildKey.Length > 0;

    public static void Lock() => Keep("");

    /// <summary>Which build there is. With a password this also unlocks it; without one it uses the key kept from last time.</summary>
    public static Task<Marketplace.Listing> Look(string? password = null) => Task.Run(async () =>
    {
        string address = await Marketplace.TestBuildAddress(Shell.MarketplaceUrl) ?? throw new None();
        await using var file = await Marketplace.Open(address);
        var (listing, _, key, _) = Read(file, address, password);
        return listing;
    });

    /// <summary>Downloads and unlocks the build into a temporary file. The caller installs and deletes it.</summary>
    public static Task<(Marketplace.Listing Listing, string File)> Download() => Task.Run(async () =>
    {
        string address = await Marketplace.TestBuildAddress(Shell.MarketplaceUrl) ?? throw new None();
        await using var file = await Marketplace.Open(address);
        var (listing, header, key, tag) = Read(file, address, null);
        byte[] build = LockedFile.ReadBuild(await Marketplace.ReadRest(file), header, key, tag);

        string temp = Path.Combine(Path.GetTempPath(), $"pawns-{Guid.NewGuid():N}.spacemod");
        try
        {
            await File.WriteAllBytesAsync(temp, build);
            Marketplace.RequireSameMod(listing, temp);
            return (listing, temp);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    });

    /// <summary>What the settings say about an unlocked build, what its button says, and whether the button does anything.</summary>
    public static (string About, string Action, bool CanInstall) Describe(Marketplace.Listing? build, bool busy)
    {
        if (build == null) return (busy ? "Looking for the newest one…" : "It is unlocked on this computer.", "Try again", !busy);
        string? installed = PawnsPackage.ScanInstalled(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot)
            .FirstOrDefault(p => p.Id == build.Id)?.Version;
        string about = $"{build.Name}, version {build.Version}." + (installed != null && installed != build.Version ? $" You have {installed}." : "")
            + (build.Description.Length > 0 ? "\n" + build.Description : "");
        if (busy) return (about, "Downloading…", false);
        return (about, installed == null ? "Install" : installed != build.Version ? "Update" : "Installed", installed != build.Version);
    }

    /// <summary>What went wrong, in words for the settings.</summary>
    public static string Problem(Exception e, bool typed) => e switch
    {
        LockedFile.WrongPassword => typed ? e.Message : "The test build has a new password. Type it in to unlock it again.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => new None().Message,
        HttpRequestException or OperationCanceledException => "Couldn't reach the test build. Check your internet connection and try again.",
        IOException => "Couldn't download the test build: " + e.Message,
        _ => e.Message,
    };

    static (Marketplace.Listing Listing, byte[] Header, byte[] Key, byte[] Tag) Read(Stream file, string address, string? password)
    {
        byte[] header = LockedFile.ReadHeader(file), salt = LockedFile.Salt(header);
        byte[] key = password != null ? LockedFile.KeyFrom(password, salt, LockedFile.Rounds(header)) : KeptKey(salt);
        byte[] about, tag;
        try { (about, tag) = LockedFile.ReadAbout(file, header, key); }
        catch (LockedFile.WrongPassword) when (password == null) { Lock(); throw; }
        if (password != null) Keep(Convert.ToBase64String(salt.Concat(key).ToArray()));

        var mod = JsonNode.Parse(about) as JsonObject ?? throw new InvalidDataException("The test build on the server is damaged.");
        string Text(string name) => mod[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
        return (new Marketplace.Listing(Text("id"), Text("name"), Text("author"), Text("version"), Text("description"), true, address, "", null), header, key, tag);
    }

    static byte[] KeptKey(byte[] salt)
    {
        byte[] kept;
        try { kept = Convert.FromBase64String(Shell.Settings.TestBuildKey); }
        catch (FormatException) { kept = Array.Empty<byte>(); }
        if (kept.Length == LockedFile.SaltSize + LockedFile.KeySize && kept.AsSpan(0, LockedFile.SaltSize).SequenceEqual(salt)) return kept[LockedFile.SaltSize..];
        Lock();
        throw new LockedFile.WrongPassword();
    }

    static void Keep(string key)
    {
        Shell.Settings.TestBuildKey = key;
        Shell.Settings.Save();
    }
}
