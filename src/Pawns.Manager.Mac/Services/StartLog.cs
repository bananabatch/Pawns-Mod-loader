// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Pawns.Manager.Services;

/// <summary>
/// A few lines about each start in ~/Library/Logs, for when the app doesn't open on somebody's Mac. No file at all means that
/// macOS never let the app run. It stays on the Mac, and the player's name is left out of it.
/// </summary>
static class StartLog
{
    const int Longest = 64 * 1024;
    static readonly object gate = new();

    public static void Begin()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ManagerSettings.MacLog)!);
            if (new FileInfo(ManagerSettings.MacLog) is { Exists: true, Length: > Longest })
                File.WriteAllText(ManagerSettings.MacLog, File.ReadAllText(ManagerSettings.MacLog)[^(Longest / 4)..]);
        }
        catch { }   // no log is no reason not to start
        string build = typeof(StartLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        Say($"---- Pawns Mod Loader {(build.Length > 14 ? build[..14] : build)}, macOS {Environment.OSVersion.Version}, {Model()}, started from {AppContext.BaseDirectory}");
    }

    public static void Say(string what)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 1) what = what.Replace(home, "~");
        what = Regex.Replace(what, "/Volumes/(?!Pawns Mod Loader)[^/\"\n]+", "/Volumes/(a disk)");   // often named after its owner
        try { lock (gate) File.AppendAllText(ManagerSettings.MacLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {what}\n"); }
        catch { }
    }

    /// <summary>Which Mac this is, such as Mac15,12.</summary>
    static string Model()
    {
        var name = new byte[64];
        nint length = name.Length;
        return sysctlbyname("hw.model", name, ref length, 0, 0) == 0 ? Encoding.UTF8.GetString(name).TrimEnd('\0') : "unknown Mac";
    }

    [DllImport("/usr/lib/libSystem.B.dylib")] static extern int sysctlbyname([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] value, ref nint length, nint newValue, nint newLength);
}
