// SPDX-License-Identifier: MPL-2.0
using System;
using Godot;
using HarmonyLib;
using RocketFoundry.Engine;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>Closes the game the normal way and starts it again.</summary>
static class GameRestart
{
    static bool restarting;

    /// <param name="popup">The popup whose button was pressed. On a phone it says what is going on.</param>
    public static void Now(UiModal popup)
    {
        SceneTree tree = popup.GetTree();
        if (!OperatingSystem.IsAndroid())
        {
            Quit(tree, OS.GetCmdlineArgs());
            return;
        }
        if (restarting) return;
        restarting = true;
        // Closing can take a few seconds there, and the screen stands still meanwhile. The timer lets it draw the text first.
        popup.SetStatus("Restarting...", problem: false);
        tree.CreateTimer(0.15).Timeout += () =>
        {
            EndOnPurpose();
            // No arguments: the app adds its own again, so passing these on would double them.
            Quit(tree, Array.Empty<string>());
        };
    }

    static void Quit(SceneTree tree, string[] arguments)
    {
        StartGuard.Finished();
        OS.SetRestartOnExit(true, arguments);
        if (Bootstrap.Instance is { } game) game.RequestQuit();
        else tree.Quit();
    }

    /// <summary>The game takes two starts in a row that end early for a graphics problem and switches to OpenGL. This one ends on purpose.</summary>
    static void EndOnPurpose()
    {
        try { AccessTools.Method(AccessTools.TypeByName("RocketFoundry.Engine.AndroidRenderer"), "OnPaused")?.Invoke(null, null); }
        catch (Exception e) { Log.Warn("Could not tell the game that this restart is meant: " + e.Message); }
    }
}
