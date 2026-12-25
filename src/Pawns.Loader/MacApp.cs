// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;

namespace Pawns.Loader;

/// <summary>The app this game runs from on a Mac.</summary>
static class MacApp
{
    /// <summary>From …/Rocket Foundry.app/Contents/Resources/data_RocketFoundry_macos_arm64/PawnsModLoader.</summary>
    static string AppPath => Path.GetFullPath(Path.Combine(Entry.LoaderDir, "..", "..", "..", ".."));

    /// <summary>On a Mac the game ends without Godot, so Godot can't start it again. This waits for the end and opens the app.</summary>
    public static void OpenAgainAfterQuit()
    {
        const string wait = "while kill -0 \"$1\" 2>/dev/null; do sleep 0.2; done; exec /usr/bin/open -n \"$2\"";
        Process.Start(new ProcessStartInfo("/bin/sh", new[] { "-c", wait, "sh", Environment.ProcessId.ToString(), AppPath }));
    }
}
