// SPDX-License-Identifier: MPL-2.0
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Pawns.Shared;

/// <summary>
/// One installed mod as Pawns sees it: a normal Rocket Foundry mod (mods/&lt;id&gt;/&lt;version&gt;/mod.json)
/// that may also carry code in a .pawns/ folder.
///
/// Package layout (a .spacemod zip, or the installed folder):
///   mod.json, parts/..., images/...   the game's own content, loaded by the game
///   .pawns/pawns.json                 marks a code mod (optional fields below)
///   .pawns/*.dll                      code, loaded by Pawns Mod Loader
///   .pawns/icon.png                   optional icon shown in the manager
///
/// The code folder starts with a dot on purpose: the game skips hidden folders when it checks and hashes a mod.
/// So a code mod still loads as a normal content mod when the loader is off, and its content hash (which saved
/// worlds and multiplayer sessions check) is the same with or without the loader.
/// </summary>
public sealed class PawnsPackage
{
    public const string CodeFolder = ".pawns";
    public const string CodeManifest = "pawns.json";

    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Name { get; init; }
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public required string Directory { get; init; }

    public bool HasCode { get; init; }
    public IReadOnlyList<string> Assemblies { get; init; } = Array.Empty<string>();
    public string? IconPath { get; init; }
    public string MinLoaderVersion { get; init; } = "0.0.0";
    /// <summary>The Rocket Foundry version the mod was made with, if its author says.</summary>
    public string? GameVersion { get; init; }

    public string CodeDirectory => Path.Combine(Directory, CodeFolder);

    /// <summary>Every installed mod under a game "mods" folder, at its active version.</summary>
    public static List<PawnsPackage> ScanInstalled(string modsRoot, List<string>? problems = null)
    {
        var result = new List<PawnsPackage>();
        if (!System.IO.Directory.Exists(modsRoot)) return result;
        foreach (string home in System.IO.Directory.GetDirectories(modsRoot).OrderBy(d => d, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(home);
            if (name.StartsWith('.')) continue;
            try
            {
                string activeFile = Path.Combine(home, "active");
                if (!File.Exists(activeFile)) continue;
                string version = File.ReadAllText(activeFile).Trim();
                var package = TryRead(Path.Combine(home, version));
                if (package != null) result.Add(package);
            }
            catch (Exception e)
            {
                problems?.Add($"{name}: {e.Message}");
            }
        }
        return result;
    }

    /// <summary>The installed mods by id. A copy somebody made of a mod's folder has the same id: only the folder with the right name counts, as in the game.</summary>
    public static Dictionary<string, PawnsPackage> ById(string modsRoot) =>
        ScanInstalled(modsRoot).Where(p => Path.GetFileName(Path.GetDirectoryName(p.Directory)) == p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);

    public static PawnsPackage? TryRead(string versionDir)
    {
        string modJson = Path.Combine(versionDir, "mod.json");
        if (!File.Exists(modJson)) return null;
        var mod = JsonNode.Parse(File.ReadAllText(modJson)) as JsonObject ?? throw new InvalidDataException("mod.json is not an object");

        string id = Str(mod, "id") ?? throw new InvalidDataException("mod.json has no id");
        string version = Str(mod, "version") ?? "0.0.0";
        string name = Str(mod, "name") ?? id;

        string codeDir = Path.Combine(versionDir, CodeFolder);
        string codeManifest = Path.Combine(codeDir, CodeManifest);
        bool hasCode = File.Exists(codeManifest);
        JsonObject? pawns = hasCode ? JsonNode.Parse(File.ReadAllText(codeManifest)) as JsonObject : null;

        var assemblies = new List<string>();
        if (pawns?["assemblies"] is JsonArray listed)
            assemblies.AddRange(listed.Select(n => n?.GetValue<string>()).Where(s => !string.IsNullOrWhiteSpace(s))!);
        else if (hasCode)
            assemblies.AddRange(System.IO.Directory.GetFiles(codeDir, "*.dll").Select(Path.GetFileName).OrderBy(s => s, StringComparer.Ordinal)!);

        string? icon = Str(pawns, "icon") is string iconName ? Path.Combine(codeDir, iconName) : Path.Combine(codeDir, "icon.png");
        if (!File.Exists(icon)) icon = FindContentIcon(versionDir);

        return new PawnsPackage
        {
            Id = id,
            Version = version,
            Name = Str(pawns, "name") ?? name,
            Author = Str(mod, "author") ?? "",
            Description = Str(pawns, "description") ?? Str(mod, "description") ?? "",
            Directory = versionDir,
            HasCode = hasCode,
            Assemblies = assemblies,
            IconPath = icon,
            MinLoaderVersion = Str(pawns, "minLoaderVersion") ?? "0.0.0",
            GameVersion = Str(pawns, "gameVersion"),
        };
    }

    /// <summary>A data-only mod has no icon of its own: use images/icon.png, else the first part, body or image picture.</summary>
    static string? FindContentIcon(string versionDir)
    {
        string direct = Path.Combine(versionDir, "images", "icon.png");
        if (File.Exists(direct)) return direct;
        foreach (string folder in new[] { "parts", "bodies", "structures", "images" })
        {
            string dir = Path.Combine(versionDir, folder);
            if (!System.IO.Directory.Exists(dir)) continue;
            string? png = System.IO.Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
            if (png != null) return png;
        }
        return null;
    }

    /// <summary>
    /// SHA-256 over the mod's .pawns/ files. Approval in the manager is tied to this hash,
    /// so changed code has to be approved again before the loader runs it.
    /// </summary>
    public string CodeHash() => HashFiles(Directory, path => path.StartsWith(CodeFolder + "/", StringComparison.Ordinal));

    /// <summary>
    /// The game's own content hash (ModPack.ContentHashHex): every file except release.json and hidden or system files,
    /// in ordinal path order, each as UTF-8 path, a zero byte, its length as int64 little-endian, then its bytes.
    /// </summary>
    public static string ContentHash(IReadOnlyDictionary<string, byte[]> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] zero = { 0 };
        byte[] length = new byte[8];
        foreach (var (path, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path));
            hash.AppendData(zero);
            BinaryPrimitives.WriteInt64LittleEndian(length, bytes.LongLength);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static string HashFiles(string root, Func<string, bool> include)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        if (System.IO.Directory.Exists(root))
        {
            foreach (string full in System.IO.Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/');
                if (include(rel)) files[rel] = File.ReadAllBytes(full);
            }
        }
        return ContentHash(files);
    }

    /// <summary>True for a file inside the .pawns/ code folder (and not OS junk).</summary>
    public static bool IsCodeFile(string relativePath) =>
        relativePath.StartsWith(CodeFolder + "/", StringComparison.Ordinal)
        && !relativePath.Split('/').Skip(1).Any(part => part.StartsWith('.') || part is "Thumbs.db" or "desktop.ini" or "__MACOSX");

    /// <summary>True for paths the game's own mod scan skips: release.json, hidden (dot) entries and OS junk.</summary>
    public static bool IsIgnoredByGame(string relativePath)
    {
        if (relativePath == "release.json") return true;
        foreach (string part in relativePath.Split('/'))
        {
            if (part.StartsWith('.')) return true;
            if (part is "Thumbs.db" or "desktop.ini" or "__MACOSX") return true;
        }
        return false;
    }

    static string? Str(JsonObject? obj, string key) =>
        obj?[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
