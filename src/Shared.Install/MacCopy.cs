// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Pawns.Shared;

namespace Pawns.Install;

/// <summary>
/// On a Mac the game is one signed app, and macOS doesn't want other programs to change it. So the player's own app stays
/// as it is, and the loader goes into a copy of it in ~/Library/Application Support/PawnsModLoader/game. Copies on the same
/// disk share their files, so this takes a moment and almost no space. The game's own updates keep working on the
/// original, and the copy is made again after one.
/// </summary>
public sealed class MacCopy
{
    const string AppName = "Rocket Foundry";
    const string DataFolder = "data_RocketFoundry_macos_arm64";

    /// <summary>Signed by a developer Apple knows, and checked by Apple. That is what macOS itself asks of a download.</summary>
    const string FromApple = "=anchor apple generic and certificate 1[field.1.2.840.113635.100.6.2.6] exists and certificate leaf[field.1.2.840.113635.100.6.1.13] exists and notarized";

    static string Folder => Path.Combine(Path.GetDirectoryName(LoaderFiles.MacHome)!, "game");
    static string Note => Path.Combine(Folder, "copy.json");
    /// <summary>The copy while it is being made. Not called .app, so macOS doesn't take it for an app that somebody is changing.</summary>
    static string Unfinished => Path.Combine(Folder, "new");

    /// <summary>The player's own Rocket Foundry.app. Never a link to it, or making a copy would copy the link and change the game.</summary>
    public string App { get; }

    public MacCopy(string dir) => App = FindApp(dir) ?? throw new DirectoryNotFoundException($"No Rocket Foundry app in \"{dir}\".");

    /// <summary>The copy, or null when there is none.</summary>
    public string? Copy => Noted("app") is { } name && Path.Combine(Folder, name) is var app && DataIn(app) != null ? app : null;

    /// <summary>The copy's data folder. Without a copy it is the game's own, which is only ever read. While the game is being
    /// updated or was moved away there may be nothing at that place.</summary>
    public string DataDir => (Copy is { } copy ? DataIn(copy) : DataIn(App)) ?? Path.Combine(App, "Contents", "Resources", DataFolder);

    /// <summary>Where the copy's data folder is or will be, for building mods.</summary>
    public string BuildDir => Path.Combine(Copy ?? Path.Combine(Folder, AppName + ".app"), "Contents", "Resources");

    /// <summary>The loader was switched on before, even if it is off now.</summary>
    public bool WasMade => Directory.Exists(Folder);

    /// <summary>There is a copy, and the game it was made from hasn't been updated since. The first test version didn't sign its copies.</summary>
    public bool IsCurrent => Copy != null && Mark(App) is { } mark && Noted("madeFrom") == mark && Noted("signed") != null;

    public static bool IsCopy(string path) => Path.GetFullPath(path) is var full
        && (full.StartsWith(Folder + "/", StringComparison.Ordinal) || full.StartsWith(Real(Folder) + "/", StringComparison.Ordinal));

    /// <summary>The new version the game's updater has unpacked and runs from while it replaces the player's app.</summary>
    public static bool IsUpdate(string path) => path.Contains("/update/unpacked/", StringComparison.Ordinal);

    /// <summary>The game's app at, around or directly in a folder, or null.</summary>
    public static string? FindApp(string dir)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        for (string? up = full; up != null; up = Path.GetDirectoryName(up))
            if (up.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return Usable(up);
        return Directory.Exists(full) ? Directory.EnumerateDirectories(full, "*.app").Select(Usable).FirstOrDefault(app => app != null) : null;
    }

    static string? Usable(string app) => Real(app) is var real && DataIn(real) != null && !IsCopy(real) && !IsUpdate(real) ? real : null;

    static string? DataIn(string app)
    {
        string resources = Path.Combine(app, "Contents", "Resources");
        try
        {
            return Directory.Exists(resources)
                ? Directory.EnumerateDirectories(resources, "data_RocketFoundry_*").FirstOrDefault(d => File.Exists(Path.Combine(d, Injector.TargetDll)))
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }   // taken away just now
    }

    /// <summary>Changes when the game is updated. Null while the app isn't there.</summary>
    static string? Mark(string app) => DataIn(app) is not { } data ? null : string.Join(" ", new[] { Path.Combine(data, Injector.TargetDll), Path.Combine(data, "RocketFoundry.dll"), Path.Combine(app, "Contents", "Resources", AppName + ".pck") }
        .Select(f => new FileInfo(f)).Select(f => f.Exists ? $"{f.Length}-{f.LastWriteTimeUtc.Ticks}" : "none"));

    /// <summary>Makes the copy. <paramref name="change"/> puts the loader into the copy's data folder.</summary>
    public void Make(Action<string> change, Action<string> report)
    {
        string mark = Mark(App) ?? throw new InvalidOperationException("Rocket Foundry isn't where it was. If it is being updated right now, wait a moment and try again.");
        Directory.CreateDirectory(Folder);
        try
        {
            // Only what is in the app. macOS can put a mark on the app's own folder that keeps others from changing it, and a copy
            // of that folder would have the mark too.
            string from = Path.Combine(App, "Contents"), to = Path.Combine(Unfinished, "Contents");
            Delete(Unfinished);
            Directory.CreateDirectory(Unfinished);
            if (MacProgram.Run("/bin/cp", "-c", "-R", from, to) != 0)
            {
                // Another disk, or one that can't share files: a real copy.
                Delete(Unfinished);
                Directory.CreateDirectory(Unfinished);
                if (MacProgram.Run("/bin/cp", "-R", from, to) != 0) throw new IOException("Rocket Foundry could not be copied. It needs about 1.2 GB of free space.");
            }
            if (new DirectoryInfo(to).LinkTarget != null) throw new IOException("Rocket Foundry could not be copied, because it is only a link to another place.");

            // The copy starts without macOS asking about a download, so it has to be exactly what its makers signed.
            if (MacProgram.Run("/usr/bin/codesign", "--verify", "--deep", "--strict", "-R", FromApple, Unfinished) != 0)
                throw new InvalidOperationException("The files of this Rocket Foundry aren't the way its makers signed them. If it is being updated right now, wait a moment and try again. Otherwise something changed them, or the download is damaged: download the game again.");
            report("Copied the game");
            var original = MacSeal.Look(Unfinished);
            change(DataIn(Unfinished)!);

            // macOS calls an app damaged when its files don't fit its signature, so the copy gets one that fits.
            MacSeal.Renew(Unfinished, AppName, original);

            // The mark of a download goes last: the loader's files bring it along, and macOS may put it on what this app writes.
            MacProgram.Run("/usr/bin/xattr", "-d", "-r", "-s", "com.apple.quarantine", Unfinished);
            if (MacProgram.Read("/usr/bin/xattr", "-r", "-s", Unfinished).Contains("com.apple.quarantine"))
                throw new InvalidOperationException("macOS still takes the modded copy of the game for a download, so it wouldn't open. Your own Rocket Foundry is fine. Please report this.");
            if (MacProgram.Run("/usr/bin/codesign", "--verify", "--deep", "--strict", Unfinished) != 0)
                throw new InvalidOperationException("The modded copy of the game could not be signed, and without that macOS would call it damaged. Your own Rocket Foundry is fine. Please report this.");

            Clear(keepUnfinished: true);
            string name = AppName + ".app";
            for (int i = 2; Directory.Exists(Path.Combine(Folder, name)); i++) name = $"{AppName} {i}.app";   // an old one that couldn't be deleted
            Directory.Move(Unfinished, Path.Combine(Folder, name));
            LoaderFiles.WriteJson(Note, new JsonObject { ["app"] = name, ["madeFrom"] = mark, ["signed"] = "ad hoc" });
            report("The copy with the loader is ready");
        }
        catch
        {
            try { Delete(Unfinished); } catch { }   // half a copy only takes space
            throw;
        }
    }

    /// <summary>Takes the copy away. The note goes first: without it a copy that can't be deleted doesn't count any more.</summary>
    public void Clear(bool keepUnfinished = false)
    {
        if (!Directory.Exists(Folder)) return;
        File.Delete(Note);
        foreach (string old in Directory.GetDirectories(Folder).Where(d => !keepUnfinished || d != Unfinished))
        {
            string there = old;
            try
            {
                // Out of the way first, so the new copy can have its place even when macOS doesn't let this app delete the old one.
                string aside = Path.Combine(Folder, "old-" + Guid.NewGuid().ToString("N")[..8]);
                if (old.EndsWith(".app", StringComparison.Ordinal)) Directory.Move(old, there = aside);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { there = old; }
            try { Delete(there); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Takes away everything there is of the loader.</summary>
    public void Remove()
    {
        Clear();
        if (Directory.Exists(LoaderFiles.MacHome)) Directory.Delete(LoaderFiles.MacHome, recursive: true);
        try { Delete(Folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"macOS didn't let this app delete the modded copy of the game. The rest is gone. To delete the copy too, choose Go, Go to Folder in the Finder, paste this and drag the folder to the Trash:\n\n{Folder}", e);
        }
    }

    static void Delete(string dir)
    {
        if (new DirectoryInfo(dir).LinkTarget != null) File.Delete(dir);
        else if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    /// <summary>What the note says about the copy, or null.</summary>
    static string? Noted(string key) => LoaderFiles.ReadJson(Note)[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>The path without any links in it, as macOS gives it for a running program.</summary>
    static string Real(string path)
    {
        var buffer = new byte[4096];
        return realpath(Encoding.UTF8.GetBytes(path + "\0"), buffer) == IntPtr.Zero ? path : Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
    }

    [DllImport("/usr/lib/libSystem.B.dylib")] static extern IntPtr realpath(byte[] path, [Out] byte[] resolved);
}
