// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Pawns.Shared;

namespace Pawns.Manager.Services;

/// <summary>
/// The locked test builds in the settings. The marketplace's list says where they are ("testBuild", "testBuilds"), but they are
/// not among the mods there. Each has a password of its own, and the password that was typed in decides which one opens.
/// After the right password this computer keeps the key made from it, never the password. A build locked with a new
/// password asks again.
/// </summary>
public static class TestBuild
{
    /// <summary>There is no test build at the moment.</summary>
    public sealed class None : Exception
    {
        public None() : base("There is no test build right now.") { }
    }

    /// <summary>A build that is open on this computer: what it is, and the salt its key belongs to.</summary>
    public sealed record Opened(Marketplace.Listing Listing, string Salt);

    static List<string> Keys => Shell.Settings.TestBuildKeys;

    public static bool Unlocked => Keys.Count > 0;

    /// <summary>Forgets the key of one build. A build that is installed stays.</summary>
    public static void Lock(Opened build)
    {
        Keys.RemoveAll(k => SaltOf(k) == build.Salt);
        Shell.Settings.Save();
    }

    /// <summary>
    /// The builds that are open here. A password that was just typed opens the ones it fits first. One that can't be
    /// reached doesn't keep the others from showing.
    /// </summary>
    public static Task<List<Opened>> Look(string? password = null) => Task.Run(async () =>
    {
        List<string> addresses = await Marketplace.TestBuildAddresses();
        if (addresses.Count == 0) throw new None();
        var open = new List<Opened>();
        var there = new HashSet<string>();                 // the salts of all builds that could be read
        bool fits = false;
        Exception? trouble = null;
        foreach (string address in addresses)
        {
            try
            {
                await using var file = await Marketplace.Open(address);
                byte[] header = LockedFile.ReadHeader(file), salt = LockedFile.Salt(header);
                there.Add(Convert.ToBase64String(salt));
                byte[]? kept = KeptKey(salt), typed = password == null ? null : LockedFile.KeyFrom(password, salt, LockedFile.Rounds(header));
                if (typed != null && (kept == null || typed.AsSpan().SequenceEqual(kept)))
                {
                    if (Read(file, header, typed, address) is not { } build) continue;
                    fits = true;
                    Keep(salt, typed);
                    open.Add(build);
                }
                else if (kept != null)
                {
                    if (Read(file, header, kept, address) is { } build) open.Add(build);
                    else Forget(salt);
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException)
            {
                trouble = e;
            }
        }
        if (password != null && !fits) throw trouble ?? new LockedFile.WrongPassword();
        if (open.Count == 0 && trouble != null) throw trouble;
        if (trouble == null && Keys.RemoveAll(k => !there.Contains(SaltOf(k))) > 0)
        {
            Shell.Settings.Save();                         // locked with a new password since then
            if (open.Count == 0) throw new LockedFile.WrongPassword();
        }
        return open;
    });

    /// <summary>Downloads and unlocks a build into a temporary file. The caller installs and deletes it.</summary>
    public static Task<(Opened Build, string File)> Download(Opened wanted) => Task.Run(async () =>
    {
        string address = wanted.Listing.Download;
        await using var file = await Marketplace.Open(address);
        byte[] header = LockedFile.ReadHeader(file);
        byte[] key = KeptKey(LockedFile.Salt(header)) ?? throw new LockedFile.WrongPassword();
        var (about, tag) = LockedFile.ReadAbout(file, header, key);
        var now = new Opened(ListingOf(about, address), Convert.ToBase64String(LockedFile.Salt(header)));
        byte[] build = LockedFile.ReadBuild(await Marketplace.ReadRest(file), header, key, tag);

        string temp = Path.Combine(Path.GetTempPath(), $"pawns-{Guid.NewGuid():N}.spacemod");
        try
        {
            await File.WriteAllBytesAsync(temp, build);
            Marketplace.RequireSameMod(now.Listing, temp);
            return (now, temp);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    });

    /// <summary>What the settings say about an open build, what its button says, and whether the button does anything.</summary>
    public static (string About, string Action, bool CanInstall) Describe(Opened opened, bool busy)
    {
        var build = opened.Listing;
        string? installed = PawnsPackage.ScanInstalled(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot)
            .FirstOrDefault(p => p.Id == build.Id)?.Version;
        string about = $"{build.Name}, version {build.Version}." + (installed != null && installed != build.Version ? $" You have {installed}." : "")
            + (build.Description.Length > 0 ? "\n" + Short(build.Description) : "");
        if (busy) return (about, "Downloading…", false);
        return (about, installed == null ? "Install" : installed != build.Version ? "Update" : "Installed", installed != build.Version);
    }

    /// <summary>A mod can have a very long description. Here only its beginning is of use.</summary>
    static string Short(string text)
    {
        const int most = 280;
        if (text.Length <= most) return text;
        int end = text.LastIndexOf(". ", most, StringComparison.Ordinal);
        return end > 80 ? text[..(end + 1)] : text[..most].TrimEnd() + "…";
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

    /// <summary>Null when the key doesn't fit.</summary>
    static Opened? Read(Stream file, byte[] header, byte[] key, string address)
    {
        try { return new Opened(ListingOf(LockedFile.ReadAbout(file, header, key).About, address), Convert.ToBase64String(LockedFile.Salt(header))); }
        catch (LockedFile.WrongPassword) { return null; }
    }

    static Marketplace.Listing ListingOf(byte[] about, string address)
    {
        var mod = JsonNode.Parse(about) as JsonObject ?? throw new InvalidDataException("The test build on the server is damaged.");
        string Text(string name) => mod[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
        return new Marketplace.Listing(Text("id"), Text("name"), Text("author"), Text("version"), Text("description"), true, address, "", null);
    }

    // ---- the keys, each kept as its salt and the key itself in one text

    static byte[]? Bytes(string kept)
    {
        try { return Convert.FromBase64String(kept) is { Length: LockedFile.SaltSize + LockedFile.KeySize } bytes ? bytes : null; }
        catch (FormatException) { return null; }
    }

    static string SaltOf(string kept) => Bytes(kept) is { } bytes ? Convert.ToBase64String(bytes[..LockedFile.SaltSize]) : "";

    static byte[]? KeptKey(byte[] salt)
    {
        string wanted = Convert.ToBase64String(salt);
        return Keys.FirstOrDefault(k => SaltOf(k) == wanted) is { } kept ? Bytes(kept)![LockedFile.SaltSize..] : null;
    }

    static void Keep(byte[] salt, byte[] key)
    {
        string mine = Convert.ToBase64String(salt);
        Keys.RemoveAll(k => SaltOf(k) == mine);
        Keys.Add(Convert.ToBase64String(salt.Concat(key).ToArray()));
        Shell.Settings.Save();
    }

    static void Forget(byte[] salt)
    {
        string gone = Convert.ToBase64String(salt);
        if (Keys.RemoveAll(k => SaltOf(k) == gone) > 0) Shell.Settings.Save();
    }
}
