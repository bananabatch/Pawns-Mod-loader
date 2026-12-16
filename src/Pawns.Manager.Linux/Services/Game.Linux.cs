// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Pawns.Manager.Services;

public sealed partial class Game
{
    public const string ExeName = "RocketFoundry.x86_64";

    static readonly object gate = new();
    static List<(int Id, string Path)> seen = new();
    static long seenAt = long.MinValue / 2;

    /// <summary>Every open copy of the game. Asking costs a moment, so an answer is used again for a short while.</summary>
    static List<(int Id, string Path)> Look(int maxAge)
    {
        lock (gate)
        {
            if (Environment.TickCount64 - seenAt <= maxAge) return seen;
            var found = new List<(int, string)>();
            try
            {
                // One line for each program: "… /proc/123/exe -> /home/me/Games/RocketFoundry/RocketFoundry.x86_64"
                foreach (string line in Host.Output("sh", "-c", "ls -l /proc/[0-9]*/exe 2>/dev/null").Split('\n'))
                {
                    int from = line.IndexOf("/proc/", StringComparison.Ordinal), arrow = line.IndexOf("/exe -> ", StringComparison.Ordinal);
                    if (from < 0 || arrow < from) continue;
                    string path = line[(arrow + 8)..].Replace(" (deleted)", "");
                    if (Path.GetFileName(path) == ExeName && int.TryParse(line[(from + 6)..arrow], out int id)) found.Add((id, path));
                }
            }
            catch { }   // without an answer the game counts as closed
            seen = found;
            seenAt = Environment.TickCount64;
            return found;
        }
    }

    /// <summary>Looks again, away from the window's own thread, so asking never makes it stutter.</summary>
    public static void LookAgain() => Look(2500);

    List<int> ProcessIds() => Look(6000).Where(p => Same(p.Path, ExePath)).Select(p => p.Id).ToList();

    /// <summary>On some systems /home is a link to /var/home, and the two names mean the same folder.</summary>
    static bool Same(string a, string b)
    {
        static string Plain(string path) => path.StartsWith("/var/home/", StringComparison.Ordinal) ? path[4..] : path;
        return Plain(a) == Plain(b);
    }

    public Process Launch()
    {
        var mode = File.GetUnixFileMode(ExePath);
        if ((mode & UnixFileMode.UserExecute) == 0) File.SetUnixFileMode(ExePath, mode | UnixFileMode.UserExecute);
        seenAt = long.MinValue / 2;
        return Host.Start(GameDir, ExePath);
    }

    int KillProcesses()
    {
        var ids = Look(0).Where(p => Same(p.Path, ExePath)).Select(p => p.Id.ToString()).ToArray();
        if (ids.Length == 0) return 0;
        Host.Output("kill", ids.Prepend("-9").ToArray());
        for (int i = 0; i < 25 && Look(0).Any(p => Same(p.Path, ExePath)); i++) Thread.Sleep(200);
        return ids.Length;
    }

    /// <summary>Linux desktops don't let one program bring another's window forward.</summary>
    public void Focus() { }

    /// <summary>The folder of a game that is open right now, or null.</summary>
    public static string? RunningDir() => Look(6000).Select(p => Validate(Path.GetDirectoryName(p.Path))).FirstOrDefault(d => d != null);
}
