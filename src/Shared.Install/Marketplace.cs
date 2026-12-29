// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Pawns.Install;

/// <summary>
/// The marketplace reads a plain JSON list of free mods from an https address:
/// { "loader": { "version", "page": "https://…" },
///   "testBuild": "https://…/file",
///   "banned": [ { "id", "name", "reason" } ],
///   "mods": [ { "id", "name", "author", "version", "description", "kind": "code" | "game",
///               "download": "https://…/mod.spacemod", "sha256": "…", "icon": "https://…/icon.png" } ] }
/// "download" and "icon" may also be paths beside the list. "loader" is the newest Pawns Mod Loader
/// and "banned" holds mods that were taken off; the manager and the loader only listen to those two on the official list.
/// "testBuild" is a locked file for testers that isn't one of the mods, see TestBuild in the manager.
/// The phone loader reads the banned mods from it too.
/// Every download is checked against its sha256 before it is installed, and code mods still need the user's OK.
/// </summary>
public static class Marketplace
{
    /// <summary>The marketplace everyone gets unless they load another list.</summary>
    public const string Official = "https://raw.githubusercontent.com/bananabatch/pawns-marketplace/main/mods.json";

    /// <summary>The form where people send in their own mods. Somebody looks at each one before it gets on the list.</summary>
    public const string SendIn = "https://github.com/bananabatch/pawns-marketplace/issues/new?template=mod.yml";

    const long MaxDownload = 256L * 1024 * 1024;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };

    static Marketplace() => http.DefaultRequestHeaders.UserAgent.ParseAdd("PawnsModLoader/0.1");

    public sealed record Listing(string Id, string Name, string Author, string Version, string Description,
        bool IsCode, string Download, string Sha256, string? IconUrl)
    {
        /// <summary>From the game's community hangar and not from the marketplace. Nobody checks code there.</summary>
        public bool FromHangar { get; init; }

        /// <summary>One line under the name, such as "Code mod by Somebody, version 1.2.0".</summary>
        public string Byline => $"{(IsCode ? "Code mod" : "Game mod")}{(string.IsNullOrWhiteSpace(Author) ? "" : " by " + Author)}, version {Version}";

        /// <summary>The start of the description. Some makers write a whole page, and on a phone that would push everything else away.</summary>
        public string Beginning
        {
            get
            {
                const int most = 180;
                if (Description.Length <= most + 60) return Description;
                int end = Description.LastIndexOf(' ', most);
                return Description[..(end > 0 ? end : most)].TrimEnd(',', '.', ':', ';', ' ') + "…";
            }
        }
    }

    public static async Task<List<Listing>> Fetch(string url)
    {
        var root = await Read(url);
        var home = new Uri(url);
        var list = new List<Listing>();
        foreach (var node in (root["mods"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            string? id = S(node, "id"), download = S(node, "download"), sha = S(node, "sha256");
            if (id == null || download == null || sha == null) continue;
            download = Beside(home, download);
            list.Add(new Listing(id, S(node, "name") ?? id, S(node, "author") ?? "", S(node, "version") ?? "",
                S(node, "description") ?? "", S(node, "kind") == "code", download, sha.ToLowerInvariant(),
                S(node, "icon") is { } icon ? Beside(home, icon) : null));
        }
        return list;
    }

    /// <summary>What the official list says to everyone: the banned mods (id and reason), and a newer loader than ours if there is one.</summary>
    public static async Task<(Dictionary<string, string> Bans, (string Version, string Page)? NewerLoader)> News(string ourVersion)
    {
        var root = await Read(Official);
        var bans = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ban in (root["banned"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            if (S(ban, "id") is { } id) bans[id] = S(ban, "reason") ?? "";
        return (bans, NewerLoader(root, ourVersion));
    }

    /// <summary>A newer Pawns Mod Loader than this one and where to get it, or null.</summary>
    static (string Version, string Page)? NewerLoader(JsonObject root, string ourVersion)
    {
        var loader = root["loader"] as JsonObject;
        if (loader == null || S(loader, "version") is not { } version || S(loader, "page") is not { } page) return null;
        if (!Uri.TryCreate(page, UriKind.Absolute, out var address) || !IsAllowed(address)) return null;
        return System.Version.TryParse(version, out var newest) && System.Version.TryParse(ourVersion, out var mine) && newest > mine
            ? (version, page) : null;
    }

    /// <param name="url">The list in use.</param>
    /// <summary>Where the locked test build is, or null when there is none. Only the official list counts, or one on this computer to try things out.</summary>
    public static async Task<string?> TestBuildAddress(string url)
    {
        string list = Uri.TryCreate(url, UriKind.Absolute, out var own) && own.IsLoopback ? url : Official;
        return S(await Read(list), "testBuild") is { } address ? Beside(new Uri(list), address) : null;
    }

    /// <summary>Starts a download. Reading only its beginning and closing it leaves the rest where it is.</summary>
    public static async Task<Stream> Open(string address, IProgress<Arrived>? progress = null)
    {
        RequireHttps(address);
        var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead);
        try
        {
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxDownload) throw new InvalidDataException("the download is too large");
            return new DownloadStream(response, await response.Content.ReadAsStreamAsync(), progress);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>What is left of a download.</summary>
    public static async Task<byte[]> ReadRest(Stream source)
    {
        var rest = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            if (rest.Length + read > MaxDownload) throw new InvalidDataException("the download is too large");
            rest.Write(buffer, 0, read);
        }
        return rest.ToArray();
    }

    static async Task<JsonObject> Read(string url)
    {
        RequireHttps(url);
        return JsonNode.Parse(await http.GetStringAsync(url)) as JsonObject ?? throw new InvalidDataException("the mod list is not a JSON object");
    }

    internal static Task<string> GetText(string url, System.Threading.CancellationToken cancel)
    {
        RequireHttps(url);
        return http.GetStringAsync(url, cancel);
    }

    /// <summary>A mod's picture from the list, or null when it can't be had.</summary>
    public static async Task<byte[]?> Picture(string? url)
    {
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowed(uri)) return null;
        try { return await http.GetByteArrayAsync(uri); }
        catch { return null; }   // the initials stay when it can't load
    }

    static string Beside(Uri list, string address) => Uri.TryCreate(list, address, out var uri) ? uri.AbsoluteUri : address;

    /// <summary>Downloads a mod into a temporary file and checks its hash. The caller installs and deletes it.</summary>
    public static async Task<string> Download(Listing listing, IProgress<Arrived>? progress = null)
    {
        string temp = Path.Combine(Path.GetTempPath(), "pawns-" + Guid.NewGuid().ToString("N") + ".spacemod");
        try
        {
            await using (var source = await Open(listing.Download, progress))
            await using (var file = File.Create(temp))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    if (file.Length + read > MaxDownload) throw new InvalidDataException("the download is too large");
                    await file.WriteAsync(buffer.AsMemory(0, read));
                }
            }

            string actual;
            await using (var check = File.OpenRead(temp))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(check)).ToLowerInvariant();
            RequireFingerprint(listing, actual);
            return temp;
        }
        catch (Exception e)
        {
            try { File.Delete(temp); } catch { }
            throw Clearer(e);
        }
    }

    /// <summary>The same without a file, for a phone. Its hash is checked here, too.</summary>
    public static async Task<byte[]> Get(Listing listing, IProgress<Arrived>? progress = null)
    {
        try
        {
            await using var source = await Open(listing.Download, progress);
            byte[] bytes = await ReadRest(source);
            RequireFingerprint(listing, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            return bytes;
        }
        catch (Exception e)
        {
            throw Clearer(e);
        }
    }

    static void RequireFingerprint(Listing listing, string actual)
    {
        if (actual != listing.Sha256)
            throw new InvalidDataException("the download does not match its fingerprint in the list, so it was not installed. If the mod was just updated, reload the list and try again");
    }

    static Exception Clearer(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } code } => new IOException($"The server doesn't have the file right now (error {(int)code}). Try again later.", e),
        HttpRequestException or TaskCanceledException => new IOException("The server didn't answer. Check your internet connection and try again.", e),
        _ => e,
    };

    /// <summary>The file has to be the mod the list says it is, or it could replace another one.</summary>
    public static void RequireSameMod(Listing listing, string file) => RequireSameMod(listing, ModInstaller.ReadArchive(file));

    public static void RequireSameMod(Listing listing, IReadOnlyDictionary<string, byte[]> files)
    {
        var mod = files.TryGetValue("mod.json", out var bytes) ? JsonNode.Parse(bytes) as JsonObject : null;
        if (mod == null || S(mod, "id") != listing.Id || S(mod, "version") != listing.Version)
            throw new InvalidDataException("the download is not the mod from the list, so it was not installed");
    }

    /// <summary>https everywhere, except for a list on this computer, so one can be tried out before it goes online. Not on a phone,
    /// where any other app can answer on that address.</summary>
    public static bool IsAllowed(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback && !OperatingSystem.IsAndroid());

    static void RequireHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowed(uri))
            throw new InvalidDataException("marketplace addresses must start with https://");
    }

    static string? S(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
