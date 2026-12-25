// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>
/// Copies of the code of mods, for phones: PawnsModLoader/code/&lt;id&gt;/&lt;fingerprint&gt;/ in the game's private folder.
/// The copy is checked each time before it is used. The player is shown what is in the copy, and only the copy ever runs, so
/// what runs is exactly what the player allowed, even if another app changes the mods folder in between.
/// </summary>
static class CodeStore
{
    static readonly object Gate = new();
    static string Root => Path.Combine(Entry.LoaderDir, "code");

    /// <summary>The protected copy of a mod's .pawns/ folder, made now if it isn't there yet or isn't right any more.</summary>
    public static string Protect(PawnsPackage package, string hash)
    {
        string home = Home(package.Id);
        string copy = Path.Combine(home, hash);
        string code = Path.Combine(copy, PawnsPackage.CodeFolder);
        lock (Gate)
        {
            if (Directory.Exists(copy))
            {
                // A mod can write into its own copy, and a phone that goes off at a bad moment can leave broken files there.
                if (HashOf(copy) == hash) return code;
                if (WasStarted(package.Id)) throw new InvalidDataException("its files were changed while it was running. Restart the game and try again.");
                Log.Warn($"{package.Id}: the copy of its code was changed or is damaged, so it is made again");
                Directory.Delete(copy, recursive: true);
            }

            string making = Path.Combine(home, "new-" + Guid.NewGuid().ToString("N"));
            try
            {
                string from = package.CodeDirectory;
                foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    string to = Path.Combine(making, PawnsPackage.CodeFolder, Path.GetRelativePath(from, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to);
                }
                if (HashOf(making) != hash) throw new InvalidDataException("its code changed while it was being copied, so it was left out");
                Directory.Move(making, copy);
                return code;
            }
            finally
            {
                try { if (Directory.Exists(making)) Directory.Delete(making, recursive: true); } catch { }
            }
        }
    }

    /// <summary>
    /// Deletes the copies nobody needs any more: older code, code that was never allowed, removed mods. Only for the start,
    /// before any mod runs, because a running mod may still load files from its copy.
    /// </summary>
    public static void CleanUp(IEnumerable<PawnsPackage> installed, LoaderSettings settings)
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            var ids = installed.Select(p => p.Id).ToHashSet();
            foreach (string home in Directory.GetDirectories(Root))
            {
                string id = Path.GetFileName(home);
                foreach (string copy in Directory.GetDirectories(home))
                    if (!ids.Contains(id) || !settings.IsApproved(id, Path.GetFileName(copy))) Directory.Delete(copy, recursive: true);
                if (!Directory.EnumerateFileSystemEntries(home).Any()) Directory.Delete(home);
            }
        }
        catch (Exception e)
        {
            Log.Warn("Could not clean up old code copies: " + e.Message);
        }
    }

    /// <summary>Deletes a removed mod's copies. If the mod was started this time, that waits for the clean-up at the next start.</summary>
    public static void Remove(string id)
    {
        string home = Home(id);
        if (WasStarted(id)) return;
        lock (Gate)
            if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
    }

    static string HashOf(string copy) => PawnsPackage.HashFiles(copy, path => path.StartsWith(PawnsPackage.CodeFolder + "/", StringComparison.Ordinal));

    /// <summary>A mod that was started this time may still load files from its copy.</summary>
    static bool WasStarted(string id) => ModHost.Entries.Any(e => e.Package.Id == id && e.Context != null);

    /// <summary>The id comes from a file other apps may be able to change, so it must not lead anywhere else.</summary>
    static string Home(string id) =>
        id.Length > 0 && id[0] != '.' && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            ? Path.Combine(Root, id) : throw new InvalidDataException($"the mod id \"{id}\" has characters that aren't allowed");
}
