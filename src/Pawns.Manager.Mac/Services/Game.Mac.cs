// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AppKit;
using Pawns.Install;

namespace Pawns.Manager.Services;

public sealed partial class Game
{
    public const string ExeName = "Contents/MacOS/Rocket Foundry";
    public const string AppName = "Rocket Foundry.app";

    static readonly object gate = new();
    static List<(int Id, string Path)> seen = new();
    static long seenAt = long.MinValue / 2;

    /// <summary>Every open copy of the game. The answer is used again for a short while.</summary>
    static List<(int Id, string Path)> Look(int maxAge)
    {
        lock (gate)
        {
            if (Environment.TickCount64 - seenAt <= maxAge) return seen;
            var found = new List<(int, string)>();
            var ids = new int[proc_listallpids(null, 0) + 64];
            int count = Math.Min(proc_listallpids(ids, ids.Length * sizeof(int)), ids.Length);
            var path = new byte[4096];
            for (int i = 0; i < count; i++)
            {
                int length = proc_pidpath(ids[i], path, (uint)path.Length);   // 0 for programs of other people
                if (length > 0 && Encoding.UTF8.GetString(path, 0, length) is var text && text.EndsWith("/" + ExeName, StringComparison.Ordinal))
                    found.Add((ids[i], text));
            }
            seen = found;
            seenAt = Environment.TickCount64;
            return found;
        }
    }

    public static void LookAgain() => Look(1000);

    /// <summary>The app a running game was started from.</summary>
    static string AppOf(string exe) => exe[..^(ExeName.Length + 1)];

    /// <summary>The player's own game or the copy with the loader. macOS shows an app that was never moved out of Downloads
    /// at a made-up place, which can't be told apart, so that counts too.</summary>
    bool IsMine(string exe) => AppOf(exe) == GameDir || Pawns.Install.MacCopy.IsCopy(exe) || exe.Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>The game's updater is replacing the player's app. It isn't one of the running games, or "Kill game" would stop it halfway.</summary>
    public static bool IsUpdating => Look(1000).Any(p => Pawns.Install.MacCopy.IsUpdate(p.Path));

    List<int> ProcessIds() => Look(3000).Where(p => IsMine(p.Path)).Select(p => p.Id).ToList();

    /// <summary>Like a double click in the Finder. -n because the game and its copy count as the same app.</summary>
    public Opening Launch()
    {
        seenAt = long.MinValue / 2;
        string app = Injector.StartDir;
        var open = MacProgram.Begin("/usr/bin/open", "-n", app);
        opening = open;
        Ui.Run(() => Shell.WasOpened(app, open));
        return new Opening();
    }

    static Task? opening;

    /// <summary>macOS is still opening the game, or has a message about it for the player. The game's program is already there then.</summary>
    public static bool IsOpening => opening is { IsCompleted: false };

    /// <summary>What starting the game gives back on other systems. On a Mac Shell.WasOpened looks after a start that fails.</summary>
    public sealed class Opening : IDisposable
    {
        public bool HasExited => false;
        public int ExitCode => 0;
        public void Dispose() { }
    }

    int KillProcesses()
    {
        int killed = 0;
        foreach (int id in Look(0).Where(p => IsMine(p.Path)).Select(p => p.Id))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill();
                killed++;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }   // already gone
        }
        for (int i = 0; i < 25 && Look(0).Any(p => IsMine(p.Path)); i++) Thread.Sleep(200);
        return killed;
    }

    /// <summary>Brings the game's window to the front.</summary>
    public void Focus()
    {
        foreach (int id in ProcessIds())
            NSRunningApplication.GetRunningApplication(id)?.Activate(NSApplicationActivationOptions.ActivateAllWindows);
    }

    /// <summary>The player's own game that is open right now, or null.</summary>
    public static string? RunningDir() => Look(3000).Select(p => Validate(AppOf(p.Path))).FirstOrDefault(d => d != null && !d.Contains("/AppTranslocation/", StringComparison.Ordinal));

    [DllImport("/usr/lib/libSystem.B.dylib")] static extern int proc_listallpids([Out] int[]? buffer, int size);
    [DllImport("/usr/lib/libSystem.B.dylib")] static extern int proc_pidpath(int id, [Out] byte[] buffer, uint size);
}
