// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pawns.Android.Phone;

/// <summary>
/// The backups on this computer, each in a folder named after the time it was made. "(kept)" behind it means that it is
/// never deleted here, "(not finished)" that something is missing or that the folder couldn't get its real name yet.
/// The files are as they were on the phone, only folders with names that Windows doesn't allow are packed: "world_mods" is
/// "world_mods.tar" here. The first backups that were made don't have that yet.
/// </summary>
public static partial class Backups
{
    const string KeptMark = " (kept)", HalfMark = " (not finished)";
    /// <summary>Is put in last, so it also tells a complete backup from half a one, whatever the folder is called.</summary>
    internal const string Note = "Read this before you share the backup.txt";
    internal const string Packed = ".tar";
    /// <summary>adb and most other programs on Windows stop at 260 characters, and a bit earlier for folders.</summary>
    const int LongestPath = 240;
    /// <summary>Letters and names that Windows doesn't allow. A dot or a space at the end it drops without a word.</summary>
    [GeneratedRegex(@"[\x00-\x1f<>:""|?*\\]|[. ](?=/|$)|(?<=^|/)(con|prn|aux|nul|com\d|lpt\d)(?=[./]|$)", RegexOptions.IgnoreCase)] private static partial Regex NotAllowed();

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
        These are the worlds, craft and settings of the modded Rocket Foundry on your phone. The mods you added are not in here.

        If there is a file called community_identity.json, don't give it to anyone. The same goes for files that start with
        community_identity.recovery. They hold the key to your Community uploads, and whoever has it can change or delete
        them. Take these files out before you send this folder to somebody or post it.

        To put your worlds back, start the modded app once, close it, and copy what is in this folder to
        Android\media\{package} on the phone.

        If there is a file called world_mods.tar, it holds the game's own copies of the mods your worlds were played with. Your
        worlds open without it as long as the same mods are installed; if one is gone, unpack it with Windows 11 or 7-Zip to a
        short folder like C:\Mods and copy the folder in it to the phone too. Any other .tar holds files of yours with very long
        or unusual names, so always unpack that one before you copy.

        """.ReplaceLineEndings("\r\n"));

    internal static FileInfo CopyOf(PhoneLink.PhoneFile file, string backup) => new(Path.Combine(backup, file.Path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Whether a file from the phone can have its own name and place in a backup.</summary>
    internal static bool FitsHere(PhoneLink.PhoneFile file, string backup) => CopyOf(file, backup).FullName.Length <= LongestPath && !NotAllowed().IsMatch(file.Path);

    /// <summary>The file a folder of this name is packed in. A name that is too long itself is cut.</summary>
    /// <param name="phone">What goes into the backup. A file there could have that name already.</param>
    internal static string NewTar(string backup, string name, IEnumerable<PhoneLink.PhoneFile> phone)
    {
        int room = Math.Max(40, LongestPath - Path.GetFullPath(backup).Length - 10);
        name = NotAllowed().Replace(name, "_");
        string cut = name.Length > room ? name[..room] : name, free = cut + Packed;
        for (int i = 2; File.Exists(Path.Combine(backup, free)) || phone.Any(f => f.Path.Equals(free, StringComparison.OrdinalIgnoreCase)); i++) free = $"{cut} {i}{Packed}";
        return Path.Combine(backup, free);
    }

    /// <summary>
    /// Every file in a backup, with its path as on the phone. For a .tar these are the files in it, unless the phone has one
    /// of that name itself.
    /// </summary>
    /// <exception cref="InvalidDataException">A .tar is damaged.</exception>
    internal static List<PhoneLink.PhoneFile> FilesIn(string backup, IEnumerable<PhoneLink.PhoneFile> phone)
    {
        HashSet<string> own = phone.Select(f => f.Path).Where(p => p.EndsWith(Packed, StringComparison.OrdinalIgnoreCase)).ToHashSet();
        return new DirectoryInfo(backup).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).SelectMany(file =>
        {
            string path = Path.GetRelativePath(backup, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
            return !path.Contains('/') && path.EndsWith(Packed, StringComparison.OrdinalIgnoreCase) && !own.Contains(path)
                ? InTar(file.FullName)
                : new() { new(path, file.Length, new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds()) };
        }).ToList();
    }

    /// <summary>The files in a .tar. Only looks at their names and sizes, but notices when the archive stops too early or holds something that isn't part of it.</summary>
    static List<PhoneLink.PhoneFile> InTar(string tar)
    {
        var files = new List<PhoneLink.PhoneFile>();
        using var stream = new FileStream(tar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // It is made of blocks. Text that got into the last file would show nowhere else.
        if (stream.Length % 512 != 0) throw new InvalidDataException("The archive has an odd length.");
        try
        {
            using var reader = new TarReader(stream);
            while (reader.GetNextEntry() is { } entry)
                if (entry.EntryType != TarEntryType.Directory)
                    files.Add(new(entry.Name.StartsWith("./") ? entry.Name[2..] : entry.Name, entry.Length, entry.ModificationTime.ToUnixTimeSeconds()));
        }
        catch (Exception e) when (e is EndOfStreamException or not (IOException or InvalidDataException))
        {
            throw new InvalidDataException("The archive is damaged.", e);
        }
        return files;
    }

    /// <summary>The newest backup if it is just what is on the phone now, or null.</summary>
    internal static string? Same(string folder, IReadOnlyCollection<PhoneLink.PhoneFile> files, bool keep)
    {
        if (All(folder).Where(b => b.Complete).Take(1).ToArray() is not [var newest] || (keep && !newest.Kept)) return null;
        List<PhoneLink.PhoneFile> here;
        try { here = FilesIn(newest.Path, files); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; } // a new one is better than none
        return here.Count == files.Count + 1 /* the note */ && files.All(here.ToHashSet().Contains) ? newest.Path : null;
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
    public static IReadOnlyList<string> WorldsIn(string backup) => WorldsIn(backup, out _);

    /// <param name="all">False when there may be more worlds, in a .tar that can't be read.</param>
    static IReadOnlyList<string> WorldsIn(string backup, out bool all)
    {
        string saves = Path.Combine(backup, "saves");
        List<string> files = new(Directory.Exists(saves) ? Directory.GetFiles(saves) : Array.Empty<string>());
        all = true;
        // There can be two: one that was put back on the phone as it was, and "saves 2.tar" with the folder beside it.
        foreach (string tar in Directory.GetFiles(backup, "saves*" + Packed))
            try { files.AddRange(InTar(tar).Select(f => f.Path).Where(p => p.StartsWith("saves/") && p.IndexOf('/', 6) < 0)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { all = false; }
        // Next to a world can be an attempt at a mission in it.
        return files.Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(n => !n.EndsWith(".scenario", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
                    IReadOnlyList<string> here = WorldsIn(backup.Path, out bool all);
                    if (!all) continue; // it may be the last one with some world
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
