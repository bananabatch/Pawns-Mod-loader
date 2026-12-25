// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pawns.Android.Phone;

/// <summary>
/// The backups on this computer, each in a folder named after the time it was made. "(kept)" behind it means that it is
/// never deleted here, "(not finished)" that something is missing or that the folder couldn't get its real name yet.
/// </summary>
public static partial class Backups
{
    const string KeptMark = " (kept)", HalfMark = " (not finished)";
    /// <summary>Is put in last, so it also tells a complete backup from half a one, whatever the folder is called.</summary>
    internal const string Note = "Read this before you share the backup.txt";

    [GeneratedRegex(@"^(?<time>\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d)(?<kept> \(kept\))?(?<half> \(not finished\))?$")] private static partial Regex Name();

    readonly record struct Backup(string Path, string Time, bool Kept, bool Complete);

    /// <summary>The newest first. Only folders with a name this class gives, so one the player renamed is left alone.</summary>
    static List<Backup> All(string folder) => !Directory.Exists(folder) ? new() : Directory.GetDirectories(folder)
        .Select(path => (Path: path, Name: Name().Match(Path.GetFileName(path)))).Where(d => d.Name.Success)
        .Select(d => new Backup(d.Path, d.Name.Groups["time"].Value, d.Name.Groups["kept"].Success, !d.Name.Groups["half"].Success || File.Exists(Path.Combine(d.Path, Note))))
        .OrderByDescending(b => b.Time, StringComparer.Ordinal).ToList();

    /// <summary>A folder for a new backup. It gets its real name only when it is complete, so half a backup is never taken for a whole one.</summary>
    internal static string NewFolder(string folder, bool keep)
    {
        DateTime now = DateTime.Now;
        string done;
        while (Directory.Exists(done = Path.Combine(folder, now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + (keep ? KeptMark : "")))) now = now.AddSeconds(1);
        Directory.CreateDirectory(done + HalfMark);
        return done + HalfMark;
    }

    internal static string FinalName(string backup) => backup.EndsWith(HalfMark, StringComparison.Ordinal) ? backup[..^HalfMark.Length] : backup;

    /// <summary>Everything is there and was compared. What a player should know about it goes with it, because the folder may be sent to somebody.</summary>
    internal static void Complete(string backup, string package) => File.WriteAllText(Path.Combine(backup, Note), $"""
        These are the worlds, craft and settings of the modded Rocket Foundry on your phone. The mods are not in here.

        If there is a file called community_identity.json, don't give it to anyone. The same goes for files that start with
        community_identity.recovery. They hold the key to your Community uploads, and whoever has it can change or delete
        them. Take these files out before you send this folder to somebody or post it.

        To put your worlds back, start the modded app once, close it, and copy what is in this folder to
        Android\media\{package} on the phone.

        """.ReplaceLineEndings("\r\n"));

    internal static FileInfo CopyOf(PhoneLink.PhoneFile file, string backup) => new(Path.Combine(backup, file.Path.Replace('/', Path.DirectorySeparatorChar)));
    internal static int CountFiles(string backup) => Directory.EnumerateFiles(backup, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Count();

    /// <summary>The newest backup if it is just what is on the phone now, or null.</summary>
    internal static string? Same(string folder, IReadOnlyCollection<PhoneLink.PhoneFile> files, bool keep)
    {
        if (All(folder).Where(b => b.Complete).Take(1).ToArray() is not [var newest] || (keep && !newest.Kept)) return null;
        bool same = CountFiles(newest.Path) == files.Count + 1 // the note
            && files.All(f => CopyOf(f, newest.Path) is { Exists: true } copy && copy.Length == f.Size && new DateTimeOffset(copy.LastWriteTimeUtc).ToUnixTimeSeconds() == f.Time);
        return same ? newest.Path : null;
    }

    /// <summary>
    /// Marks a backup as one that is never deleted here, because the app it came from has to go. Returns its new folder, or
    /// the old one when another program is in the way.
    /// </summary>
    public static string Keep(string backup)
    {
        if (IsKept(backup)) return backup;
        try { Directory.Move(backup, backup + KeptMark); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return backup; }
        return backup + KeptMark;
    }

    /// <summary>Whether this one is never deleted here, going by its folder's name.</summary>
    public static bool IsKept(string backup) => Name().Match(Path.GetFileName(backup)).Groups["kept"].Success;

    /// <summary>The names of the worlds in a backup.</summary>
    public static IReadOnlyList<string> WorldsIn(string backup)
    {
        string saves = Path.Combine(backup, "saves");
        if (!Directory.Exists(saves)) return Array.Empty<string>();
        // Next to a world can be an attempt at a mission in it.
        return Directory.GetFiles(saves, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => !n.EndsWith(".scenario", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Keeps the last three backups that were made before an update and deletes older ones. One with a world that the ones
    /// that stay don't have is kept as well, because it may be the last copy of it. To be called after an update that went
    /// well, so tries that fail use nothing up.
    /// </summary>
    /// <param name="made">The one that was just made. It stays, even if this computer's clock was wrong and others look newer.</param>
    public static void ForgetOld(string folder, string made)
    {
        var worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (Backup backup in All(folder))
            try
            {
                if (backup.Complete)
                {
                    IReadOnlyList<string> here = WorldsIn(backup.Path);
                    if (backup.Kept || backup.Path == made || count < 3 || !here.All(worlds.Contains))
                    {
                        worlds.UnionWith(here);
                        if (!backup.Kept) count++;
                        continue;
                    }
                }
                Directory.Delete(backup.Path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // tried again after the next update
    }
}
