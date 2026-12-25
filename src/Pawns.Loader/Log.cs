// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;

namespace Pawns.Loader;

/// <summary>
/// Loader log: PawnsModLoader/loader.log in the game's data folder, mirrored to godot.log once the game is ready.
/// Boot runs on whatever thread first touches RocketFoundry.Content (often a background JIT warm-up thread), and
/// calling Godot from there crashes the game, so nothing goes to Godot until <see cref="GodotReady"/> is set.
/// </summary>
static class Log
{
    static readonly object Gate = new();
    static string? filePath;

    /// <summary>Set on the main thread once the game is ready; only then is it safe to print through Godot.</summary>
    public static volatile bool GodotReady;

    public static void Start(string directory)
    {
        filePath = Path.Combine(directory, "loader.log");
        try
        {
            Directory.CreateDirectory(directory);
            // Keep one previous session for troubleshooting.
            if (File.Exists(filePath)) File.Copy(filePath, filePath + ".previous", overwrite: true);
            File.WriteAllText(filePath, "");
        }
        catch { }
    }

    public static int MainThreadId;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    static void Write(string level, string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {level} {message}";
        lock (Gate)
        {
            try { if (filePath != null) File.AppendAllText(filePath, line + Environment.NewLine); } catch { }
        }
        if (!GodotReady || Environment.CurrentManagedThreadId != MainThreadId) return;
        try
        {
            if (level == "ERROR") Godot.GD.PrintErr("[Pawns] " + message);
            else Godot.GD.Print("[Pawns] " + message);
        }
        catch { }
    }
}
