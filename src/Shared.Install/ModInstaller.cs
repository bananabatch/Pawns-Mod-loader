// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using Pawns.Shared;

namespace Pawns.Install;

/// <summary>
/// Installs a .spacemod (code or not) into the game's mods folder the same way the game does:
/// mods/&lt;id&gt;/&lt;version&gt;/ with every file, release.json holding the game's content hash, and the
/// "active" pointer set to that version. Works while the game is closed; the game picks it up on its next start.
/// </summary>
public static class ModInstaller
{
    const long MaxFileBytes = 64L * 1024 * 1024;
    const long MaxTotalBytes = 256L * 1024 * 1024;
    const int MaxFiles = 4096;

    public static string DefaultModsRoot => Path.Combine(LoaderFiles.GameUserData(), "mods");

    /// <summary>Install a .spacemod file. Returns the installed package.</summary>
    public static PawnsPackage InstallArchive(string archivePath, string modsRoot)
    {
        var files = ReadArchive(archivePath);
        return InstallFiles(files, modsRoot);
    }

    /// <summary>The id of the mod in a .spacemod file, or null.</summary>
    public static string? IdOf(string archivePath) => IdOf(ReadArchive(archivePath));

    public static string? IdOf(IReadOnlyDictionary<string, byte[]> files) =>
        files.TryGetValue("mod.json", out var bytes) && JsonNode.Parse(bytes) is JsonObject mod && mod["id"] is JsonValue id && id.TryGetValue<string>(out var text) ? text : null;

    public static Dictionary<string, byte[]> ReadArchive(string archivePath)
    {
        using var stream = File.OpenRead(archivePath);
        return ReadArchive(stream);
    }

    public static Dictionary<string, byte[]> ReadArchive(Stream archive)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // on Windows these are the same file
        long total = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue; // folder entry
            string path = entry.FullName.Replace('\\', '/');
            RequireSafePath(path);
            if (files.Count >= MaxFiles) throw new InvalidDataException($"too many files (limit {MaxFiles})");
            if (entry.Length > MaxFileBytes) throw new InvalidDataException($"\"{path}\" is too large");
            total += entry.Length;
            if (total > MaxTotalBytes) throw new InvalidDataException("the mod is too large");
            using var stream = entry.Open();
            using var memory = new MemoryStream((int)entry.Length);
            stream.CopyTo(memory);
            if (!names.Add(path) || !files.TryAdd(path, memory.ToArray())) throw new InvalidDataException($"\"{path}\" appears twice");
        }
        return files;
    }

    public static PawnsPackage InstallFiles(IReadOnlyDictionary<string, byte[]> files, string modsRoot)
    {
        if (!files.TryGetValue("mod.json", out var modJsonBytes)) throw new InvalidDataException("mod.json is missing");
        var mod = JsonNode.Parse(modJsonBytes) as JsonObject ?? throw new InvalidDataException("mod.json is not an object");
        string id = mod["id"]?.GetValue<string>() ?? throw new InvalidDataException("mod.json has no id");
        string version = mod["version"]?.GetValue<string>() ?? throw new InvalidDataException("mod.json has no version");
        RequireSafeName(id, "mod id");
        RequireSafeName(version, "mod version");

        // Write the game's content plus the .pawns/ code folder; hash only what the game itself hashes.
        var kept = files.Where(f => !PawnsPackage.IsIgnoredByGame(f.Key) || PawnsPackage.IsCodeFile(f.Key))
            .ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        string hash = PawnsPackage.ContentHash(kept.Where(f => !PawnsPackage.IsIgnoredByGame(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal));

        string home = Path.Combine(modsRoot, id);
        string target = Path.Combine(home, version);
        if (File.Exists(Path.Combine(target, "release.json")))
        {
            string? existing = LoaderFiles.ReadJson(Path.Combine(target, "release.json"))["contentHash"]?.GetValue<string>();
            if (existing != null && existing != hash)
                throw new InvalidOperationException($"{id} {version} is already installed with different content. The mod author needs to bump the version.");
        }

        Directory.CreateDirectory(modsRoot);
        string staging = Path.Combine(modsRoot, ".staging-" + Guid.NewGuid().ToString("N"));
        string? trash = null;
        try
        {
            foreach (var (path, bytes) in kept)
            {
                string full = Path.Combine(staging, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
            }
            // Windows knows some files under more than one name, so another one may have been written over it.
            if (!File.ReadAllBytes(Path.Combine(staging, "mod.json")).AsSpan().SequenceEqual(modJsonBytes)) throw new InvalidDataException("mod.json is in there twice");
            File.WriteAllText(Path.Combine(staging, "release.json"), new JsonObject { ["contentHash"] = hash }.ToJsonString());

            Directory.CreateDirectory(home);
            if (Directory.Exists(target))
            {
                trash = target + ".trash-" + Guid.NewGuid().ToString("N");
                Directory.Move(target, trash);
            }
            Directory.Move(staging, target);
            File.WriteAllText(Path.Combine(home, "active"), version);
        }
        finally
        {
            TryDelete(staging);
            if (trash != null) TryDelete(trash);
        }
        return PawnsPackage.TryRead(target) ?? throw new InvalidDataException("installed mod could not be read back");
    }

    /// <summary>Delete a mod and all its versions from the mods folder.</summary>
    public static void Uninstall(string modsRoot, string id)
    {
        RequireSafeName(id, "mod id");
        string home = Path.Combine(modsRoot, id);
        if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
    }

    static void RequireSafePath(string path)
    {
        if (path.Length == 0 || path.StartsWith('/') || path.Contains(':'))
            throw new InvalidDataException($"\"{path}\" is not a safe path");
        foreach (string part in path.Split('/'))
            if (part is "" or "." or "..") throw new InvalidDataException($"\"{path}\" is not a safe path");
    }

    static void RequireSafeName(string name, string what)
    {
        if (name.Length == 0 || name.Length > 64 || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) || name.StartsWith('.') || name.EndsWith('.'))
            throw new InvalidDataException($"{what} \"{name}\" must use only a-z, 0-9, '.', '_' or '-'");
    }

    static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }
}
