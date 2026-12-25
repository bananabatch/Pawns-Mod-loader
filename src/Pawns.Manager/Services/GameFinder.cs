// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pawns.Manager.Services;

/// <summary>Finds the folder the game is in, so most people never have to choose it.</summary>
public static class GameFinder
{
    /// <summary>The quick places: a running game, the manager's own folder and those around it.</summary>
    public static string? Nearby(string? managerDir = null)
    {
        if (Game.RunningDir() is { } running) return running;
        var dir = new DirectoryInfo(managerDir ?? AppContext.BaseDirectory);
        // In the game's folder, or any folder above.
        for (var up = dir; up != null; up = up.Parent)
            if (Game.Validate(up.FullName) is { } found) return found;
        // Unzipped side by side: look one level into the two folders around the manager's.
        foreach (var around in new[] { dir.Parent, dir.Parent?.Parent })
            if (around?.Parent != null && Search(around.FullName, 1, DateTime.UtcNow.AddSeconds(2)) is { Count: > 0 } beside) return Newest(beside);
        return null;
    }

    /// <summary>Everywhere people tend to unzip or install games. Gives up when the time is over.</summary>
    public static string? Everywhere(TimeSpan limit)
    {
        DateTime end = DateTime.UtcNow + limit;
        foreach (var (root, depth) in Places())
        {
            var found = Search(root, depth, end);
            if (found.Count > 0) return Newest(found);
            if (DateTime.UtcNow > end) return null;
        }
        return OperatingSystem.IsMacOS() && Spotlight() is { Count: > 0 } known ? Newest(known) : null;
    }

    /// <summary>Asks a Mac's own search for the game's app.</summary>
    static List<string> Spotlight()
    {
        var info = new System.Diagnostics.ProcessStartInfo("/usr/bin/mdfind", new[] { "kMDItemContentType == 'com.apple.application-bundle' && kMDItemFSName == 'Rocket Foundry*.app'" }) { RedirectStandardOutput = true };
        using var search = System.Diagnostics.Process.Start(info)!;
        return search.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(app => !app.Contains("/.Trash/")).Select(Game.Validate).OfType<string>().ToList();
    }

    static IEnumerable<(string Root, int Depth)> Places()
    {
        static string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string home = Special(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
        {
            // Not Downloads, Desktop or Documents: macOS asks the player about each of them. Spotlight knows what is in there.
            yield return ("/Applications", 2);
            yield return (Path.Combine(home, "Applications"), 2);
            yield return (Path.Combine(home, "Games"), 3);
            yield break;
        }
        yield return (Path.Combine(home, "Downloads"), 3);
        yield return (Special(Environment.SpecialFolder.DesktopDirectory), 3);
        yield return (Special(Environment.SpecialFolder.MyDocuments), 3);
        yield return (Path.Combine(home, "Games"), 3);
        if (OperatingSystem.IsLinux())
        {
            yield return (Path.Combine(home, ".local", "share", "Steam", "steamapps", "common"), 1);
            yield return (Path.Combine(home, ".config", "itch", "apps"), 3);
            yield return (home, 3);
            foreach (string disks in new[] { "/run/media", "/media", "/mnt" }) yield return (disks, 5);
            yield break;
        }
        yield return (Path.Combine(Special(Environment.SpecialFolder.ApplicationData), "itch", "apps"), 3);
        yield return (Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs"), 2);
        yield return (Special(Environment.SpecialFolder.ProgramFiles), 2);
        yield return (Special(Environment.SpecialFolder.ProgramFilesX86), 2);
        foreach (string drive in Drives())
        {
            yield return (Path.Combine(drive, "Program Files (x86)", "Steam", "steamapps", "common"), 1);
            yield return (Path.Combine(drive, "SteamLibrary", "steamapps", "common"), 1);
            yield return (Path.Combine(drive, "Games"), 3);
        }
        yield return (home, 3);
        foreach (string drive in Drives()) yield return (drive, 3);
    }

    static List<string> Drives()
    {
        try { return DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.RootDirectory.FullName).ToList(); }
        catch { return new List<string>(); }
    }

    /// <summary>Every game folder under <paramref name="root"/>, at most <paramref name="depth"/> folders down.</summary>
    static List<string> Search(string root, int depth, DateTime end)
    {
        var found = new List<string>();
        var level = new List<string> { root };
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        for (int d = 0; d <= depth && level.Count > 0; d++)
        {
            var next = new List<string>();
            foreach (string dir in level)
            {
                if (DateTime.UtcNow > end) return found;
                try
                {
                    if (File.Exists(Path.Combine(dir, Game.ExeName)) && Game.Validate(dir) is { } game) { found.Add(game); continue; }
                    if (d < depth && !dir.EndsWith(".app")) next.AddRange(Directory.EnumerateDirectories(dir, "*", options).Where(Worthwhile));
                }
                catch { }   // a folder that can't be read is no reason to stop
            }
            level = next;
        }
        return found;
    }

    static bool Worthwhile(string dir) =>
        Path.GetFileName(dir) is var name && !name.StartsWith('.') && !name.StartsWith('$') && name is not ("Windows" or "node_modules" or "AppData");

    /// <summary>With several copies around, the one most recently put there.</summary>
    static string Newest(List<string> found) => found.OrderByDescending(d => Directory.GetCreationTimeUtc(d)).First();
}
