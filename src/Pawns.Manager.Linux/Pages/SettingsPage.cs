// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class SettingsPage : Page
{
    static readonly (string Id, string Name)[] colours = { ("system", "Same as the desktop"), ("light", "Light"), ("dark", "Dark") };

    readonly Adw.ActionRow loader, game, mods;
    readonly Button on, off;

    public SettingsPage()
    {
        var colour = Adw.ComboRow.New();
        colour.Title = "Colours";
        colour.Subtitle = "Of this window, not of the game";
        colour.Model = StringList.New(colours.Select(c => c.Name).ToArray());
        colour.Selected = (uint)Math.Max(0, Array.FindIndex(colours, c => c.Id == Shell.Settings.Theme));
        colour.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected" || colour.Selected >= colours.Length) return;
            Shell.Settings.Theme = colours[colour.Selected].Id;
            Shell.Settings.Save();
            Ui.ApplyColours();
        };

        loader = Ui.Row("");
        on = Ui.Button("", () => Shell.SwitchLoaderOn(), "suggested-action");
        off = Ui.Button("Un-inject", () => Shell.SwitchLoaderOff());
        off.TooltipText = "Restores the game's original file. The loader stays here so you can switch it back on any time.";
        loader.AddSuffix(off);
        loader.AddSuffix(on);

        game = Ui.Row("Rocket Foundry folder");
        game.SubtitleSelectable = true;
        game.AddSuffix(Ui.Button("Change…", ChangeGame));
        game.AddSuffix(Ui.IconButton("folder-open-symbolic", "Open the game's folder", () => { if (Shell.Game != null) Shell.OpenFolder(Shell.Game.GameDir); }));
        mods = Ui.Row("Mods folder");
        mods.SubtitleSelectable = true;
        mods.AddSuffix(Ui.IconButton("folder-open-symbolic", "Open the mods folder", () => Shell.OpenFolder(mods.Subtitle!)));

        var remove = Ui.Row("Uninstall Pawns Mod Loader", "Takes the loader out of the game, restores the original game file and deletes the loader's settings. Your mods stay installed.");
        remove.AddSuffix(Ui.Button("Uninstall completely", () => Shell.UninstallEverything(), "destructive-action"));

        Widget = Ui.Scroll(Ui.Column(24,
            Ui.Group("Appearance", "", colour),
            Ui.Group("Pawns Mod Loader in the game", "While it is on, the game's usage statistics and crash reports aren't sent, so trouble caused by mods doesn't end up with the game's developers. Your own choices in the game's settings come back when you switch the loader off.", loader),
            Ui.Group("Game", "", game, mods),
            Ui.Group("Remove", "", remove)));
    }

    public override Widget Widget { get; }

    public override void Refresh()
    {
        game.Subtitle = Shell.Game?.GameDir ?? (Shell.Searching ? "Looking for it…" : $"Not found. Choose the folder with {Game.ExeName} in it.");
        mods.Subtitle = Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot;
        var state = Shell.Loader;
        (loader.Title, loader.Subtitle, on.Label) = state switch
        {
            LoaderState.On => ("On", "The loader is injected into the game. Code mods you allow run every time Rocket Foundry starts.", "Re-inject"),
            LoaderState.Outdated => ("Update ready", "The loader is on, and this app has a newer version of it. Update to get the fixes.", "Update loader"),
            LoaderState.Off => ("Off", "The loader is installed but not injected, so the game runs unmodified. Switch it back on any time.", "Inject into game"),
            LoaderState.RemovedByUpdate => ("Needs a re-inject", "Updating Rocket Foundry takes the loader out. Inject again to switch it back on. The mods you allowed stay allowed.", "Inject into game"),
            LoaderState.NotInstalled => ("Not installed", "Install the loader into the game to run code mods. The game's original file is backed up first.", "Install into game"),
            _ => ("No game", "Choose the game's folder below first.", "Inject into game"),
        };
        on.Sensitive = state != LoaderState.NoGame;
        off.Visible = state is LoaderState.On or LoaderState.Outdated;
    }

    static void ChangeGame() => _ = Ui.Try(async () =>
    {
        var dialog = FileDialog.New();
        dialog.Title = "Choose the Rocket Foundry folder";
        if (await dialog.SelectFolderAsync(Shell.Window!.Widget) is not { } folder) return;
        if (Game.Validate(folder.GetPath()) is not { } dir)
            Dialog.Info("That isn't the Rocket Foundry folder", $"Choose the folder that has {Game.ExeName} and the data_RocketFoundry_linuxbsd_x86_64 folder in it.");
        else if (dir.StartsWith("/run/", StringComparison.Ordinal) && dir.Contains("/doc/"))
            // A stand-in the desktop makes for folders the Flatpak has no access to. The game can't start from there.
            Dialog.Info("This app isn't allowed to use that folder", "Move the game into your home folder, or allow the folder in an app like Flatseal, then choose it again.");
        else
            Shell.SetGame(dir);
    });
}
