// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using AppKit;
using CoreGraphics;
using Foundation;
using Pawns.Manager.Services;
using UniformTypeIdentifiers;

namespace Pawns.Manager.Pages;

sealed class SettingsPage : Page
{
    static readonly (string Id, string Name)[] colours = { ("system", "Same as macOS"), ("light", "Light"), ("dark", "Dark") };

    readonly Scroll scroll;
    readonly Row loader, game, mods;
    readonly NSButton on, off, showGame;

    public SettingsPage()
    {
        var colour = new NSPopUpButton(new CGRect(0, 0, 150, 25), false).Called("Colours");
        colour.AddItems(colours.Select(c => c.Name).ToArray());
        colour.SelectItem((nint)Math.Max(0, Array.FindIndex(colours, c => c.Id == Shell.Settings.Theme)));
        colour.Activated += (_, _) => Ui.Safely(() =>
        {
            Shell.Settings.Theme = colours[(int)colour.IndexOfSelectedItem].Id;
            Shell.Settings.Save();
            Ui.ApplyColours();
        });

        on = Ui.Button("", () => Shell.SwitchLoaderOn(), prominent: true);
        off = Ui.Button("Switch off", () => Shell.SwitchLoaderOff());
        off.ToolTip = "Launch game starts your own Rocket Foundry again. You can switch the loader back on any time.";
        loader = new Row("", "", null, off, on);

        var change = Ui.Button("Change…", () => Ui.Later(ChangeGame));
        change.Called("Change the Rocket Foundry app");
        showGame = Ui.Button("Show in Finder", () => { if (Shell.Game != null) Shell.ShowInFinder(Shell.Game.GameDir); });
        showGame.Called("Show the Rocket Foundry app in the Finder");
        game = new Row("Rocket Foundry app", "", null, change, showGame) { SubtitleSelectable = true };
        var openMods = Ui.Button("Open", () => Shell.OpenFolder(mods!.Subtitle));
        openMods.Called("Open the mods folder");
        mods = new Row("Mods folder", "", null, openMods) { SubtitleSelectable = true };

        var remove = new Row("Uninstall Pawns Mod Loader", "Deletes the modded copy of the game and the loader's settings. Your own game and your mods stay as they are.", null,
            Ui.Button("Uninstall completely", () => Shell.UninstallEverything(), danger: true));

        scroll = new Scroll(new Column(24,
            new Group("Appearance", "", new Row("Colours", "Of this window, not of the game", null, colour)),
            new Group("Pawns Mod Loader in the game", "While it is on, the game's usage statistics and crash reports aren't sent, so trouble caused by mods doesn't end up with the game's developers. Your own choices in the game's settings come back when you switch the loader off.", loader),
            new Group("Game", "", game, mods),
            new Group("Remove", "", remove)));
    }

    public override NSView View => scroll;

    public override void Refresh()
    {
        game.Subtitle = Shell.Game?.GameDir ?? (Shell.Searching ? "Looking for it…" : $"Not found. Choose {Game.AppName}.");
        showGame.Enabled = Shell.Game != null;
        mods.Subtitle = Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot;
        var state = Shell.Loader;
        (loader.Title, loader.Subtitle, on.Title) = state switch
        {
            LoaderState.On => ("On", "Launch game starts a separate copy of the game with the loader in it, and the code mods you allow run there. Your own game stays as it is.", "Make the copy again"),
            LoaderState.Outdated => ("Update ready", "The loader is on, and this app has a newer version of it. Update to get the fixes.", "Update loader"),
            LoaderState.Off => ("Off", "Launch game starts your own Rocket Foundry, without code mods. Switch the loader back on any time.", "Switch on"),
            LoaderState.RemovedByUpdate => ("The game was updated", "The modded copy has to be made again. Launch game does that by itself, or you can do it now. The mods you allowed stay allowed.", "Make the copy again"),
            LoaderState.NotInstalled => ("Not set up yet", "Switching it on makes a separate copy of the game for mods; your own game stays as it is.", "Switch on"),
            _ => ("No game", $"Choose {Game.AppName} below first.", "Switch on"),
        };
        on.Enabled = state != LoaderState.NoGame;
        on.BezelColor = state == LoaderState.On ? null : NSColor.ControlAccent;   // nothing to do while it works
        off.Hidden = state is not (LoaderState.On or LoaderState.Outdated or LoaderState.RemovedByUpdate);
        scroll.Relayout();
    }

    static void ChangeGame()
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Message = $"Choose {Game.AppName}";
        panel.Prompt = "Choose";
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = true;   // the folder it is in will do too
        panel.AllowsMultipleSelection = false;
        panel.AllowedContentTypes = new[] { UTTypes.ApplicationBundle };
        panel.DirectoryUrl = NSUrl.CreateFileUrl(Path.GetDirectoryName(Shell.Game?.GameDir) ?? "/Applications", true, null);
        if (panel.RunModal() != (nint)(long)NSModalResponse.OK || panel.Url?.Path is not { } path) return;
        if (Game.Validate(path) is { } app) Shell.SetGame(app);
        else Dialog.Info("That isn't Rocket Foundry", $"Choose {Game.AppName}, or the folder it is in. You need the Mac version of the game.");
    }
}
