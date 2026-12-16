// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Pawns.Manager.Services;

/// <summary>
/// Programs outside the Flatpak. The game runs there, and a Flatpak can neither see nor start it, so that goes through
/// flatpak-spawn. When the manager isn't a Flatpak, programs are started directly.
/// </summary>
static class Host
{
    static readonly bool sandboxed = File.Exists("/.flatpak-info");

    public static void Init() => Pawns.Install.Injector.IsGameRunning = () => Shell.Game?.IsRunning ?? false;

    static ProcessStartInfo Command(string? folder, string program, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(sandboxed ? "flatpak-spawn" : program) { UseShellExecute = false };
        if (sandboxed)
        {
            info.ArgumentList.Add("--host");
            if (folder != null) info.ArgumentList.Add("--directory=" + folder);
            info.ArgumentList.Add(program);
        }
        else if (folder != null)
        {
            info.WorkingDirectory = folder;
        }
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    public static Process Start(string folder, string program) =>
        Process.Start(Command(folder, program, Array.Empty<string>())) ?? throw new InvalidOperationException("Linux did not start " + program);

    /// <summary>Runs a short command and returns what it printed.</summary>
    public static string Output(string program, params string[] args)
    {
        var info = Command(null, program, args);
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Linux did not start " + program);
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        return text;
    }
}
