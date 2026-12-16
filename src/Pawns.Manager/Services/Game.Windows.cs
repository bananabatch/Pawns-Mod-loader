// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Pawns.Manager.Services;

public sealed partial class Game
{
    public const string ExeName = "RocketFoundry.exe";

    /// <summary>Game processes started from this game folder.</summary>
    List<Process> Processes()
    {
        var mine = new List<Process>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            try
            {
                string? path = p.MainModule?.FileName;
                if (path == null || string.Equals(Path.GetFullPath(path), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase))
                    mine.Add(p);
                else
                    p.Dispose();
            }
            catch
            {
                mine.Add(p); // Access denied to the module list: assume it is ours rather than miss it.
            }
        }
        return mine;
    }

    List<int> ProcessIds()
    {
        var ids = new List<int>();
        foreach (var p in Processes())
            using (p) ids.Add(p.Id);
        return ids;
    }

    public Process Launch() =>
        Process.Start(new ProcessStartInfo(ExePath) { WorkingDirectory = GameDir, UseShellExecute = true })
        ?? throw new InvalidOperationException("Windows did not start the game");

    int KillProcesses()
    {
        int killed = 0;
        foreach (var p in Processes())
        {
            using (p)
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(5000);
                    killed++;
                }
                catch
                {
                    // Already gone.
                }
            }
        }
        return killed;
    }

    /// <summary>Brings the game's window to the front.</summary>
    public void Focus()
    {
        foreach (var p in Processes())
        {
            using (p)
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                ShowWindow(p.MainWindowHandle, 9 /* SW_RESTORE */);
                SetForegroundWindow(p.MainWindowHandle);
            }
        }
    }

    /// <summary>The folder of a game that is open right now, or null.</summary>
    public static string? RunningDir()
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            using (p)
            {
                try { if (Validate(Path.GetDirectoryName(p.MainModule?.FileName)) is { } dir) return dir; }
                catch { }   // belongs to another account
            }
        }
        return null;
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
