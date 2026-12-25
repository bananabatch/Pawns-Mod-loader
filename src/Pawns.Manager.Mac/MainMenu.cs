// SPDX-License-Identifier: MPL-2.0
using System;
using AppKit;
using Foundation;
using ObjCRuntime;
using Pawns.Manager.Services;

namespace Pawns.Manager;

/// <summary>The menu bar.</summary>
static class MainMenu
{
    const NSEventModifierMask Command = NSEventModifierMask.CommandKeyMask;

    public static void Build()
    {
        var app = NSApplication.SharedApplication;
        var services = new NSMenu("Services");
        var window = Menu("Window",
            Standard("Minimize", "performMiniaturize:", "m"),
            Standard("Zoom", "performZoom:"),
            NSMenuItem.SeparatorItem,
            Standard("Bring All to Front", "arrangeInFront:"));
        var help = Menu("Help",
            Own("Modding guide", () => Shell.Window?.ShowGuide()),
            NSMenuItem.SeparatorItem,
            Own("Pawns Mod Loader on GitHub", () => Ui.Open(MainWindow.Website)),
            Own("Report a problem", () => Ui.Open(MainWindow.Website + "/issues")));

        var view = Menu("View");
        for (int i = 0; i < MainWindow.PageNames.Length; i++)
        {
            int page = i;
            view.AddItem(Own(MainWindow.PageNames[i], () => Shell.Window?.Show(page), $"{i + 1}"));
        }
        foreach (var item in new[]
        {
            NSMenuItem.SeparatorItem,
            Own("Reload", () => Shell.Window?.Reload(), "r"),
            NSMenuItem.SeparatorItem,
            Standard("Show or Hide Sidebar", "toggleSidebar:", "s", Command | NSEventModifierMask.ControlKeyMask),
        }) view.AddItem(item);

        var bar = new NSMenu();
        foreach (var menu in new[]
        {
            Menu("Pawns Mod Loader",
                Own("About Pawns Mod Loader", MainWindow.About),
                NSMenuItem.SeparatorItem,
                Own("Settings…", () => Shell.Window?.ShowSettings(), ","),
                NSMenuItem.SeparatorItem,
                new NSMenuItem("Services") { Submenu = services },
                NSMenuItem.SeparatorItem,
                Standard("Hide Pawns Mod Loader", "hide:", "h"),
                Standard("Hide Others", "hideOtherApplications:", "h", Command | NSEventModifierMask.AlternateKeyMask),
                Standard("Show All", "unhideAllApplications:"),
                NSMenuItem.SeparatorItem,
                Standard("Quit Pawns Mod Loader", "terminate:", "q")),
            Menu("File",
                Own("Add a mod…", Shell.ChooseModFiles, "o"),
                NSMenuItem.SeparatorItem,
                Standard("Close", "performClose:", "w")),
            // The menu that makes copy and paste work in text fields.
            Menu("Edit",
                Standard("Undo", "undo:", "z"),
                Standard("Redo", "redo:", "z", Command | NSEventModifierMask.ShiftKeyMask),
                NSMenuItem.SeparatorItem,
                Standard("Cut", "cut:", "x"),
                Standard("Copy", "copy:", "c"),
                Standard("Paste", "paste:", "v"),
                Standard("Delete", "delete:"),
                Standard("Select All", "selectAll:", "a")),
            view, window, help,
        }) bar.AddItem(new NSMenuItem(menu.Title) { Submenu = menu });

        app.MainMenu = bar;
        app.ServicesMenu = services;
        app.WindowsMenu = window;
        app.HelpMenu = help;
    }

    static NSMenu Menu(string title, params NSMenuItem[] items)
    {
        var menu = new NSMenu(title);
        foreach (var item in items) menu.AddItem(item);
        return menu;
    }

    /// <summary>Something the app does itself. Not while a question is open.</summary>
    static NSMenuItem Own(string title, Action action, string key = "") =>
        new(title, key, (_, _) => Ui.Later(action), _ => NSApplication.SharedApplication.ModalWindow == null);

    /// <summary>Something macOS knows how to do. It goes to whatever has the keyboard.</summary>
    static NSMenuItem Standard(string title, string selector, string key = "", NSEventModifierMask keys = Command) =>
        new(title, new Selector(selector), key) { KeyEquivalentModifierMask = keys };
}
