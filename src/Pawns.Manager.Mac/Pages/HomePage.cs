// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using AppKit;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class HomePage : Page
{
    readonly Scroll scroll;
    readonly Card newer;
    readonly Row newerRow, loaderRow, modsRow;
    readonly NSButton loaderButton;
    Action? loaderAction;
    bool hasMods;

    public HomePage()
    {
        newerRow = Row.Link("", "Go to the download page", () => { if (Shell.NewerLoader is { } n) Ui.Open(n.Page); });
        newer = new Card(newerRow) { Hidden = true };

        loaderButton = Ui.Button("", () => loaderAction?.Invoke(), prominent: true);
        loaderRow = new Row("The loader", "", null, loaderButton);
        modsRow = Row.Link("Your mods", "", () => { if (hasMods) Shell.Window!.ShowMods(); else Shell.Window!.ShowMarket(); });

        scroll = new Scroll(new Column(24,
            new Column(6, new Label("Welcome to Pawns Mod Loader!", Ui.Title, NSColor.Label),
                Ui.Text("This is where you add mods to Rocket Foundry, switch them on and off, and take them out again.", dim: true)),
            newer,
            new Card(loaderRow, modsRow,
                Row.Link("Add a mod", "Choose its file, or drop it anywhere on this window", () => Ui.Later(Shell.ChooseModFiles))),
            new Group("Make your own", "",
                Row.Link("Modding guide", "From the first build to sharing it, with a starter project", () => Shell.Window!.ShowGuide()),
                Row.Link("The game's mod creator", "For parts and planets without code", () => Ui.Run(() => Shell.Window!.OpenModCreator())))), 620);
    }

    public override NSView View => scroll;

    public override void Refresh()
    {
        (loaderRow.Title, loaderRow.Subtitle, loaderButton.Title, loaderAction) = Shell.Loader switch
        {
            LoaderState.On when Shell.Game!.CrashedWhileStarting => ("The game crashed while starting last time", "The next start leaves code mods out.", "See more", () => Shell.Window?.ShowMods()),
            LoaderState.On => ("The loader is on", "The code mods you allow run when you start the game from here.", "", (Action?)null),
            LoaderState.Outdated => ("A newer loader is ready", "The loader is on, but this app has a newer one.", "Update", () => Shell.SwitchLoaderOn()),
            LoaderState.Off => ("The loader is off", "The game runs without code mods.", "Switch on", () => Shell.SwitchLoaderOn()),
            LoaderState.RemovedByUpdate => ("The game was updated", "The modded copy has to be made again. Launch game does that by itself, or you can do it now.", "Make the copy again", () => Shell.SwitchLoaderOn()),
            LoaderState.NotInstalled => ("The loader isn't set up yet", "Switching it on makes a separate copy of the game for mods; your own game stays as it is.", "Switch on", () => Shell.SwitchLoaderOn()),
            LoaderState.NoGame when Shell.Searching => ("Looking for Rocket Foundry…", "You can also choose it in Settings.", "Settings", () => Shell.Window?.ShowSettings()),
            _ => ("Rocket Foundry wasn't found", $"Choose {Game.AppName} in Settings.", "Settings", () => Shell.Window?.ShowSettings()),
        };
        loaderButton.Hidden = loaderAction == null;

        if (Shell.NewerLoader is { } latest)
        {
            newerRow.Title = $"Pawns Mod Loader {latest.Version} is out, you have {Shell.Version}";
            newer.Hidden = false;
        }

        List<ModItem> items;
        try { items = ModItem.Build(Shell.Game, new List<string>()); }
        catch { items = new List<ModItem>(); }   // the Mods page says what went wrong
        hasMods = items.Count > 0;
        int waiting = items.Count(i => i.NeedsApproval);
        modsRow.Title = hasMods ? "Your mods" : "Find mods";
        modsRow.Subtitle = items.Count switch
        {
            0 => "You don't have any mods yet. Look in the marketplace.",
            1 => "You have one mod installed.",
            int n => $"You have {n} mods installed.",
        } + (waiting == 0 ? "" : waiting == 1 ? " One of them needs your OK before its code runs." : $" {waiting} of them need your OK before their code runs.");
        scroll.Relayout();
    }
}
