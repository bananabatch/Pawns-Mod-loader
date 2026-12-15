// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Pawns.Manager.Services;

/// <summary>
/// The marketplace reads a plain JSON list of free mods from an https address:
/// { "mods": [ { "id", "name", "author", "version", "description", "kind": "code" | "game",
///               "download": "https://…/mod.spacemod", "sha256": "…", "icon": "https://…/icon.png" } ] }
/// Every download is checked against its sha256 before it is installed, and code mods still need the user's OK.
/// </summary>
public static class Marketplace
{
    const long MaxDownload = 256L * 1024 * 1024;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };

    static Marketplace() => http.DefaultRequestHeaders.UserAgent.ParseAdd("PawnsModLoader/0.1");

    public sealed record Listing(string Id, string Name, string Author, string Version, string Description,
        bool IsCode, string Download, string Sha256, string? IconUrl);

    public static async Task<List<Listing>> Fetch(string url)
    {
        RequireHttps(url);
        string text = await http.GetStringAsync(url);
        var root = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("the mod list is not a JSON object");
        var list = new List<Listing>();
        foreach (var node in (root["mods"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            string? id = S(node, "id"), download = S(node, "download"), sha = S(node, "sha256");
            if (id == null || download == null || sha == null) continue;
            list.Add(new Listing(id, S(node, "name") ?? id, S(node, "author") ?? "", S(node, "version") ?? "",
                S(node, "description") ?? "", S(node, "kind") == "code", download, sha.ToLowerInvariant(), S(node, "icon")));
        }
        return list;
    }

    /// <summary>Downloads a mod into a temporary file and checks its hash. The caller installs and deletes it.</summary>
    public static async Task<string> Download(Listing listing)
    {
        RequireHttps(listing.Download);
        using var response = await http.GetAsync(listing.Download, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxDownload) throw new InvalidDataException("the download is too large");

        string temp = Path.Combine(Path.GetTempPath(), "pawns-" + Guid.NewGuid().ToString("N") + ".spacemod");
        await using (var source = await response.Content.ReadAsStreamAsync())
        await using (var file = File.Create(temp))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                total += read;
                if (total > MaxDownload) throw new InvalidDataException("the download is too large");
                await file.WriteAsync(buffer.AsMemory(0, read));
            }
        }

        string actual;
        await using (var check = File.OpenRead(temp))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(check)).ToLowerInvariant();
        if (actual != listing.Sha256)
        {
            File.Delete(temp);
            throw new InvalidDataException("the download does not match the marketplace's fingerprint, so it was not installed");
        }
        return temp;
    }

    static void RequireHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("marketplace addresses must start with https://");
    }

    static string? S(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
