// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;
using System.Linq;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class HomePage : Page
{
    readonly Adw.PreferencesGroup newer;
    readonly Adw.ActionRow newerRow, loaderRow, modsRow;
    readonly Button loaderButton;
    System.Action? loaderAction;
    bool hasMods;

    public HomePage()
    {
        newerRow = Ui.LinkRow("", "Go to the download page", () => { if (Shell.NewerLoader is { } n) Ui.Open(n.Page); });
        newer = Ui.Group("", "", newerRow);
        newer.Visible = false;

        loaderRow = Ui.Row("The loader");
        loaderButton = Ui.Button("", () => loaderAction?.Invoke(), "suggested-action");
        loaderRow.AddSuffix(loaderButton);
        modsRow = Ui.LinkRow("Your mods", "", () => { if (hasMods) Shell.Window!.ShowMods(); else Shell.Window!.ShowMarket(); });

        Widget = Ui.Scroll(Ui.Column(24,
            Ui.Column(6, Ui.Text("Welcome to Pawns Mod Loader!", "title-1"),
                Ui.Text("This is where you add mods to Rocket Foundry, switch them on and off, and take them out again.", "dim-label")),
            newer,
            Ui.Group("", "", loaderRow, modsRow,
                Ui.LinkRow("Add a mod", "Choose a .spacemod file, or drop it anywhere on this window", Shell.ChooseModFiles)),
            Ui.Group("Make your own", "",
                Ui.LinkRow("Modding guide", "From the first build to sharing it, with a starter project", () => Shell.Window!.ShowGuide()),
                Ui.LinkRow("The game's mod creator", "For parts and planets without code", () => _ = Shell.Window!.OpenModCreator()))), 620);
    }

    public override Widget Widget { get; }

    public override void Refresh()
    {
        (loaderRow.Title, loaderRow.Subtitle, loaderButton.Label, loaderAction) = Shell.Loader switch
        {
            LoaderState.On when Shell.Game!.CrashedWhileStarting => ("The game crashed while starting last time", "The next start leaves code mods out.", "See more", () => Shell.Window?.ShowMods()),
            LoaderState.On => ("The loader is on", "The code mods you allow run every time the game starts.", "", (System.Action?)null),
            LoaderState.Outdated => ("A newer loader is ready", "The loader is on, but this app has a newer one.", "Update", () => Shell.SwitchLoaderOn()),
            LoaderState.Off => ("The loader is off", "The game runs without code mods.", "Switch on", () => Shell.SwitchLoaderOn()),
            LoaderState.RemovedByUpdate => ("A game update switched the loader off", "Code mods won't run until you switch it back on.", "Switch back on", () => Shell.SwitchLoaderOn()),
            LoaderState.NotInstalled => ("The loader isn't in the game yet", "Code mods won't run until you install it.", "Install", () => Shell.SwitchLoaderOn()),
            LoaderState.NoGame when Shell.Searching => ("Looking for Rocket Foundry…", "You can also choose its folder in Settings.", "Settings", () => Shell.Window?.ShowSettings()),
            _ => ("Rocket Foundry wasn't found", "Choose its folder in Settings.", "Settings", () => Shell.Window?.ShowSettings()),
        };
        loaderButton.Visible = loaderAction != null;

        if (Shell.NewerLoader is { } latest)
        {
            newerRow.Title = $"Pawns Mod Loader {latest.Version} is out, you have {Shell.Version}";
            newer.Visible = true;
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
    }
}
