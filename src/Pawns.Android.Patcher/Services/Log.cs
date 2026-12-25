// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pawns.Android.Patcher.Services;

/// <summary>
/// A plain text log, for when someone needs help. Players post these in public, so the phone's serial number, the pairing code
/// and the name of the Windows account are taken out of everything that goes in here or onto the clipboard.
/// </summary>
static class Log
{
    const long Biggest = 1_000_000;

    static readonly object gate = new();
    static readonly Dictionary<string, string> secrets = new();
    static string? file;

    public static string? File => file;

    public static void Open(string path)
    {
        file = path;
        Hide(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (System.IO.File.Exists(path) && new FileInfo(path).Length > Biggest) System.IO.File.Move(path, path + ".old", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Write($"---- Patcher {App.Version} on {Environment.OSVersion.VersionString} ----");
    }

    /// <summary>From now on this text is replaced wherever it turns up.</summary>
    public static void Hide(string secret, string shownAs)
    {
        if (secret.Length < 4) return;
        lock (gate) secrets[secret] = shownAs;
    }

    public static string Clean(string text)
    {
        lock (gate)
            // The longest first, so that a part of a serial number doesn't leave the rest of it behind.
            foreach (var (secret, shownAs) in secrets.OrderByDescending(s => s.Key.Length))
                text = text.Replace(secret, shownAs, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    public static void Write(string text)
    {
        if (file == null) return;
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {Clean(text)}{Environment.NewLine}";
        lock (gate)
        {
            // Help is nice to have; a full disk or a locked log must not stop the work.
            try { System.IO.File.AppendAllText(file, line); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
