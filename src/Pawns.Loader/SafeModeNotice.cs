// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>
/// The popup on the main menu after a crash. Without it a safe start looks like broken mods: their parts are still in the
/// game (they are data), but nothing they do works. It offers a restart, which is a normal start with the mods.
/// </summary>
static class SafeModeNotice
{
    static bool shown;

    /// <summary>Shows it once per start, and only when a mod really was left out.</summary>
    public static void Show(MainMenu menu)
    {
        if (shown || !StartGuard.SafeMode) return;
        List<string> left = ModHost.Entries.Where(e => e.State == "safe-mode").Select(e => e.Package.Name).ToList();
        if (left.Count == 0) return;
        shown = true;
        string? blamed = ModHost.Entries.FirstOrDefault(e => e.Package.Id == StartGuard.Blamed)?.Package.Name;
        // After the menu's own popups, so this one is on top of them.
        Callable.From(() =>
        {
            // Caught out here too: if a game update renames its popup, Open itself can't start.
            try { Open(menu, left, blamed); }
            catch (Exception e) { Log.Warn("Could not show the safe mode popup: " + e.Message); }
        }).CallDeferred();
    }

    static void Open(MainMenu menu, List<string> left, string? blamed)
    {
        if (!GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
        UiModal modal = UiModal.Open(menu, "YOUR MODS ARE OFF", 480f);
#if PAWNS_ANDROID
        PhoneUi.KeepClear(modal);
        Add(modal, "Last time, the game didn't finish starting"
            + (blamed == null ? "" : $" while {blamed} was loading") + ". To be safe, it started without code mods this time.", 13, AppTheme.TextPrimary);
#else
        Add(modal, blamed == null
            ? "Last time the game crashed or was closed by force while it was starting. To be safe, it started without code mods this time."
            : $"Last time the game crashed or was closed by force while {blamed} was loading. To be safe, it started without code mods this time.", 13, AppTheme.TextPrimary);
#endif
        Add(modal, "Off right now: " + string.Join(", ", left.Take(6)) + (left.Count > 6 ? $" and {left.Count - 6} more" : "") + ".", 13, AppTheme.TextPrimary);
        Add(modal, "Their parts still show up, but they won't do anything, and craft a mod holds in place can fall. Restart before you open a world that uses them."
            + (blamed == null ? "" : $" If it crashes again, switch {blamed} off in {Entry.Place("Pawns Mod Loader")}."), 12, AppTheme.TextSecondary);
#if PAWNS_ANDROID
        // The game doesn't go back by itself, and picking Automatic does nothing while it is already picked.
        if (PhoneUi.Graphics().Contains(";failed;"))
            Add(modal, "The game now uses OpenGL ES for its graphics, because it didn't finish starting twice. If it ran fine before that and looks worse now, "
                + "open the game's settings, set Graphics API to OpenGL ES and then back to Automatic, and restart the game.", 12, AppTheme.TextSecondary);
#endif
        modal.AddAction("PLAY WITHOUT MODS", modal.Close);
        modal.AddAction("RESTART WITH MODS", () =>
        {
            Log.Info("Safe mode: restarting with code mods");
            GameRestart.Now(modal);
        }, primary: true);
        Log.Info("Safe mode popup shown");
    }

    static void Add(UiModal modal, string text, int size, Color color)
    {
        Label label = UiKit.SansLabel(text, size, color);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        modal.Content.AddChild(label);
    }
}
