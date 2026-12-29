// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using RocketFoundry.Engine;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>
/// The popup on the main menu when a mod's code isn't allowed to run yet, or couldn't be loaded. Its parts are in the game all the same (they are data), so without
/// this it looks as if the mod is broken: a part that does nothing when it is switched on.
/// </summary>
static class WaitingNotice
{
    static bool shown;

    public static void Show(MainMenu menu)
    {
        if (shown || StartGuard.SafeMode) return;
        List<string> waiting = Names("needs-approval"), failed = Names("failed");
        if (waiting.Count + failed.Count == 0) return;
        shown = true;
        Callable.From(() =>
        {
            try { Open(menu, waiting, failed); }
            catch (Exception e) { Log.Warn("Could not show the popup about mods that wait: " + e.Message); }
        }).CallDeferred();
    }

    static List<string> Names(string state) => ModHost.Entries.Where(e => e.State == state).Select(e => e.Package.Name).ToList();

    static void Open(MainMenu menu, List<string> waiting, List<string> failed)
    {
        if (!GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
        UiModal modal = UiModal.Open(menu, "SOME MODS AREN'T RUNNING", 480f);
        if (waiting.Count > 0) Add(modal, $"Waiting for your OK: {List(waiting)}. Close the game, open Pawns Mod Loader and allow {(waiting.Count == 1 ? "it" : "them")} to run.", 13, AppTheme.TextPrimary);
        if (failed.Count > 0) Add(modal, $"Couldn't be loaded: {List(failed)}. Look for an update in Pawns Mod Loader, or see what went wrong there.", 13, AppTheme.TextPrimary);
        Add(modal, "Their parts still show up in the game, but they won't do anything.", 12, AppTheme.TextSecondary);
        modal.AddAction("OK", modal.Close, primary: true);
        Log.Info("Popup about mods that aren't running shown");
    }

    static string List(List<string> names) => string.Join(", ", names.Take(6)) + (names.Count > 6 ? $" and {names.Count - 6} more" : "");

    static void Add(UiModal modal, string text, int size, Color color)
    {
        Label label = UiKit.SansLabel(text, size, color);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        modal.Content.AddChild(label);
    }
}
