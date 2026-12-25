// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    /// <summary>Signed by a developer Apple knows. Which one doesn't matter here.</summary>
    const string DeveloperId = "=anchor apple generic and certificate 1[field.1.2.840.113635.100.6.2.6] exists and certificate leaf[field.1.2.840.113635.100.6.1.13] exists";

    static string Folder => Path.Combine(Path.GetDirectoryName(LoaderFiles.MacHome)!, "game");
    static string Note => Path.Combine(Folder, "copy.json");

    /// <summary>The player's own Rocket Foundry.app.</summary>
    public string App { get; }

    public MacCopy(string dir) => App = FindApp(dir) ?? throw new DirectoryNotFoundException($"No Rocket Foundry app in \"{dir}\".");

    /// <summary>The copy, or null when there is none.</summary>
    public string? Copy => LoaderFiles.ReadJson(Note)["app"]?.GetValue<string>() is { } name && Path.Combine(Folder, name) is var app && DataIn(app) != null ? app : null;

    /// <summary>The copy's data folder. Without a copy it is the game's own, which is only ever read.</summary>
    public string DataDir => DataIn(Copy ?? App)!;

    /// <summary>The loader was switched on before, even if it is off now.</summary>
    public bool WasMade => Directory.Exists(Folder);

    /// <summary>There is a copy, and the game it was made from hasn't been updated since.</summary>
    public bool IsCurrent => Copy != null && LoaderFiles.ReadJson(Note)["madeFrom"]?.GetValue<string>() == Mark(App);

    public static bool IsCopy(string path) => Path.GetFullPath(path).StartsWith(Folder + "/", StringComparison.Ordinal);

    /// <summary>The game's app at, around or directly in a folder, or null.</summary>
    public static string? FindApp(string dir)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        if (IsCopy(full)) return null;
        for (string? up = full; up != null; up = Path.GetDirectoryName(up))
            if (up.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return DataIn(up) != null ? up : null;
        return Directory.Exists(full) ? Directory.EnumerateDirectories(full, "*.app").FirstOrDefault(app => DataIn(app) != null) : null;
    }

    static string? DataIn(string app)
    {
        string resources = Path.Combine(app, "Contents", "Resources");
        return Directory.Exists(resources)
            ? Directory.EnumerateDirectories(resources, "data_RocketFoundry_*").FirstOrDefault(d => File.Exists(Path.Combine(d, Injector.TargetDll)))
            : null;
    }

    /// <summary>Changes when the game is updated.</summary>
    static string Mark(string app) => string.Join(" ", new[] { Path.Combine(DataIn(app)!, Injector.TargetDll), Path.Combine(DataIn(app)!, "RocketFoundry.dll"), Path.Combine(app, "Contents", "Resources", AppName + ".pck") }
        .Select(f => new FileInfo(f)).Select(f => f.Exists ? $"{f.Length}-{f.LastWriteTimeUtc.Ticks}" : "none"));

    /// <summary>Makes the copy. <paramref name="change"/> gets the game's own data folder and the copy's, and puts the loader into the second.</summary>
    public void Make(Action<string, string> change, Action<string> report)
    {
        // The copy starts without macOS asking about a download, so only make one of an app that is exactly as its maker signed it.
        if (Run("/usr/bin/codesign", "--verify", "--deep", "--strict", "-R", DeveloperId, App) != 0)
            throw new InvalidOperationException("The files of this Rocket Foundry aren't the way its makers signed them. Something changed them, or the download is damaged. Download the game again and try once more.");

        Directory.CreateDirectory(Folder);
        // Not called .app until it is finished, so macOS doesn't take it for an app that somebody is changing.
        string work = Path.Combine(Folder, "new");
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        if (Run("/bin/cp", "-c", "-R", App, work) != 0)
        {
            // Another disk, or one that can't share files: a real copy.
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            if (Run("/bin/cp", "-R", App, work) != 0) throw new IOException("Rocket Foundry could not be copied. It needs about 1.2 GB of free space.");
        }
        Run("/usr/bin/xattr", "-dr", "com.apple.quarantine", work);
        report("Copied the game");
        change(DataIn(App)!, DataIn(work)!);

        Clear();
        string name = AppName + ".app";
        for (int i = 2; Directory.Exists(Path.Combine(Folder, name)); i++) name = $"{AppName} {i}.app";   // an old one that couldn't be deleted
        Directory.Move(work, Path.Combine(Folder, name));
        LoaderFiles.WriteJson(Note, new JsonObject { ["app"] = name, ["madeFrom"] = Mark(App) });
        report("The copy with the loader is ready");
    }

    /// <summary>Takes the copy away. The note goes first: without it a copy that can't be deleted doesn't count any more.</summary>
    public void Clear()
    {
        if (!Directory.Exists(Folder)) return;
        File.Delete(Note);
        foreach (string app in Directory.GetDirectories(Folder, "*.app"))
            try { Directory.Delete(app, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Takes away everything there is of the loader.</summary>
    public void Remove()
    {
        Clear();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        if (Directory.Exists(LoaderFiles.MacHome)) Directory.Delete(LoaderFiles.MacHome, recursive: true);
    }

    static int Run(string program, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.OutputDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }
}
