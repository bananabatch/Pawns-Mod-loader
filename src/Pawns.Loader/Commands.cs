// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>
/// Picks up requests from the manager: it drops a file named &lt;command&gt;.cmd in PawnsModLoader/commands/.
/// Checked twice a second on the game's main thread. The file's text, if any, is passed to the command.
/// Code mods add their own commands with <see cref="Pawns.Api.PawnsCommands.Register"/>.
/// </summary>
static class Commands
{
    internal static readonly Dictionary<string, Action<string>> Registered = new(StringComparer.OrdinalIgnoreCase);

    const string ModsScene = "res://scenes/mods.tscn";
    static SceneTree? tree;
    static double nextCheck;

    public static void Start(SceneTree sceneTree)
    {
        if (tree != null) return;
        tree = sceneTree;
        Directory.CreateDirectory(LoaderFiles.Commands(Entry.LoaderDir));
        // Commands left over from before the game started are stale.
        foreach (string f in Directory.GetFiles(LoaderFiles.Commands(Entry.LoaderDir), "*.cmd")) TryDelete(f);
        tree.ProcessFrame += Poll;
        Log.Info("Listening for manager commands");
    }

    static void Poll()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < nextCheck) return;
        nextCheck = now + 0.5;
        try
        {
            foreach (string file in Directory.GetFiles(LoaderFiles.Commands(Entry.LoaderDir), "*.cmd"))
            {
                string command = Path.GetFileNameWithoutExtension(file);
                string argument = "";
                try { argument = File.ReadAllText(file).Trim(); } catch { }
                TryDelete(file);
                Run(command, argument);
            }
        }
        catch (Exception e)
        {
            Log.Warn("Command check failed: " + e.Message);
        }
    }

    static void Run(string command, string argument)
    {
        Log.Info("Manager asked: " + command + (argument.Length > 0 ? " " + argument : ""));
        if (Registered.TryGetValue(command, out var handler))
        {
            try { handler(argument); }
            catch (Exception e) { Log.Error($"Command {command} failed: {e}"); }
            return;
        }
        switch (command)
        {
            case "screenshot":
                Screenshot(argument);
                break;
            case "open-mod-creator":
                tree!.ChangeSceneToFile(ModsScene);
                break;
            case "quit":
                // On a Mac the game has its own way out, because Godot's crashes there.
                if (OperatingSystem.IsMacOS() && RocketFoundry.Engine.Bootstrap.Instance is { } game) game.RequestQuit();
                else tree!.Quit();
                break;
            default:
                Log.Warn("Unknown manager command: " + command);
                break;
        }
    }

    /// <summary>Saves what the game window shows to PawnsModLoader/screenshots/&lt;name&gt;.png.</summary>
    static void Screenshot(string name)
    {
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            name = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string dir = Path.Combine(LoaderFiles.Home(Entry.LoaderDir), "screenshots");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name + ".png");
        tree!.Root.GetViewport().GetTexture().GetImage().SavePng(path);
        Log.Info("Saved screenshot " + path);
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
