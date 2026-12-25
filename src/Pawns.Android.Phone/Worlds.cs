// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Pawns.Android.Phone;

/// <summary>
/// Which files belong to a world, as the game keeps them in its data folder (0.8.20):
///   saves/&lt;name&gt;.json              the world itself; &lt;name&gt;.scenario.json next to it is an attempt at a mission in it
///   previews/&lt;name&gt;.png            its picture
///   manual_saves/.worlds/&lt;key&gt;/    saves the player made, and the one from before a launch. Older games: manual_saves/&lt;name&gt;/
///   workbench/&lt;key&gt;/              what is being built in it
///   session_rockets/&lt;key&gt;/        craft that friends shared in it
///   scenario_runs/&lt;key&gt;.json      an attempt at a mission in it
///   world_mods/&lt;hash&gt;/            the parts and planets a world was saved with. The game won't open a world without them, and
///                                 it checks them against the hash. The loader never runs code from there.
/// The key is the SHA-256 of the world's name. Craft are in blueprints/, with their own pictures inside, and part_groups/.
/// </summary>
static partial class Worlds
{
    /// <summary>The only folders that are looked at when worlds are copied.</summary>
    public static readonly string[] Folders =
        { "saves", "previews", "manual_saves", "workbench", "session_rockets", "scenario_runs", "world_mods", "blueprints", "part_groups" };

    /// <param name="Path">A file or folder that is copied as a whole or not at all, so two versions never mix.</param>
    /// <param name="For">The world it is part of, when it is not one itself.</param>
    public sealed record Piece(string Path, long Bytes, int Files, string? For);

    /// <param name="Companions">Copied first, so a world never shows up without what belongs to it.</param>
    /// <param name="Main">The worlds and craft, which is what the player counts.</param>
    public sealed record Plan(IReadOnlyList<Piece> Companions, IReadOnlyList<Piece> Main, int Skipped)
    {
        public long Bytes => Companions.Concat(Main).Sum(p => p.Bytes);
    }

    public static string Key(string world) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(world.Trim()))).ToLowerInvariant();

    [GeneratedRegex(@"^saves/([^/]+)\.json$", RegexOptions.IgnoreCase)] private static partial Regex WorldFile();
    [GeneratedRegex(@"^(blueprints/.+|part_groups/[^/]+)\.json$", RegexOptions.IgnoreCase)] private static partial Regex CraftFile();
    [GeneratedRegex(@"^world_mods/[0-9a-f]{64}$")] private static partial Regex KeptMod();

    /// <param name="names">A world file's path and the name written in it, which can hold characters a file name can't.</param>
    public static Plan Make(IEnumerable<(string Path, long Size)> from, IEnumerable<string> to, IReadOnlyDictionary<string, string> names)
    {
        List<(string Path, long Size)> files = from.ToList();
        // Every file and every folder on the way to one. The phone's storage doesn't tell big and small letters apart.
        var sizes = new Dictionary<string, (long Bytes, int Files)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, size) in files)
            foreach (string part in Parts(path)) sizes[part] = sizes.TryGetValue(part, out var sum) ? (sum.Bytes + size, sum.Files + 1) : (size, 1);
        var there = new HashSet<string>(to.SelectMany(Parts), StringComparer.OrdinalIgnoreCase);

        var companions = new List<Piece>();
        var main = new List<Piece>();
        int skipped = 0;
        void Add(List<Piece> list, string path, string? world)
        {
            if (sizes.TryGetValue(path, out var sum) && !there.Contains(path)) list.Add(new Piece(path, sum.Bytes, sum.Files, world));
        }

        bool anyWorld = false;
        foreach (var (path, _) in files)
        {
            if (CraftFile().IsMatch(path))
            {
                if (there.Contains(path)) skipped++; else Add(main, path, null);
                continue;
            }
            if (WorldFile().Match(path) is not { Success: true } m) continue;
            string file = m.Groups[1].Value;
            const string attempt = ".scenario";
            if (file.EndsWith(attempt, StringComparison.OrdinalIgnoreCase) && sizes.ContainsKey($"saves/{file[..^attempt.Length]}.json")) continue;
            // A world that is there already stays as it is, with everything that belongs to it.
            if (there.Contains(path)) { skipped++; continue; }
            anyWorld = true;
            string key = Key(names.GetValueOrDefault(path, file));
            foreach (string part in new[]
            {
                $"saves/{file}{attempt}.json", $"previews/{file}.png", $"manual_saves/.worlds/{key}", $"manual_saves/{file}",
                $"workbench/{key}", $"session_rockets/{key}", $"scenario_runs/{key}.json",
            }) Add(companions, part, path);
            Add(main, path, null);
        }
        if (anyWorld)
            foreach (string mod in sizes.Keys.Where(p => KeptMod().IsMatch(p)).ToList()) Add(companions, mod, null);
        return new Plan(companions, main, skipped);
    }

    static IEnumerable<string> Parts(string path)
    {
        for (int at = path.IndexOf('/'); at > 0; at = path.IndexOf('/', at + 1)) yield return path[..at];
        yield return path;
    }
}
