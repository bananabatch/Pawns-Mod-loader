// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>The first page: what state things are in, in a few sentences, with links to act on it.</summary>
public partial class HomePage : UserControl
{
    Action? loaderAction;

    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        (LoaderSays.Text, LoaderLinkText.Text, loaderAction) = Shell.Loader switch
        {
            LoaderState.On when Shell.Game!.CrashedWhileStarting => ("The game crashed while starting last time, so the next start leaves code mods out. ", "See more.", () => Shell.Window?.ShowMods()),
            LoaderState.On => ("The loader is on, so the code mods you allow run every time the game starts.", "", (Action?)null),
            LoaderState.Outdated => ("The loader is on, but this manager has a newer one. ", "Update the loader.", () => Shell.SwitchLoaderOn()),
            LoaderState.Off => ("The loader is off, so the game runs without code mods. ", "Switch it on.", () => Shell.SwitchLoaderOn()),
            LoaderState.RemovedByUpdate => ("A game update switched the loader off, so code mods won't run. ", "Switch it back on.", () => Shell.SwitchLoaderOn()),
            LoaderState.NotInstalled => ("The loader isn't in the game yet, so code mods won't run. ", "Install it into the game.", () => Shell.SwitchLoaderOn()),
            LoaderState.NoGame when Shell.Searching => ("Looking for Rocket Foundry on this computer… ", "Or choose its folder in Settings.", () => Shell.Window?.ShowSettings()),
            _ => ("Rocket Foundry wasn't found on this computer. ", "Choose its folder in Settings.", () => Shell.Window?.ShowSettings()),
        };

        if (Shell.NewerLoader is { } newer)
        {
            NewerSays.Text = $"Pawns Mod Loader {newer.Version} is out, you have {Shell.Version}.";
            NewerLine.Visibility = Visibility.Visible;
        }

        List<ModItem> items;
        try { items = ModItem.Build(Shell.Game, new List<string>()); }
        catch { items = new List<ModItem>(); }   // the Mods page says what went wrong
        int waiting = items.Count(i => i.NeedsApproval);
        ModsSay.Text = items.Count switch
        {
            0 => "You don't have any mods yet.",
            1 => "You have one mod installed.",
            int n => $"You have {n} mods installed.",
        };
        if (waiting > 0) ModsSay.Text += waiting == 1 ? " One of them needs your OK before its code runs." : $" {waiting} of them need your OK before their code runs.";
        ModsLinkText.Text = items.Count == 0 ? "Look in the marketplace." : waiting > 0 ? "Have a look." : "See your mods.";
        PlayLine.Visibility = Shell.Game is { IsRunning: false } ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnNewer(object sender, RoutedEventArgs e)
    {
        if (Shell.NewerLoader is { } newer)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(newer.Page) { UseShellExecute = true });
    }

    void OnLoaderLink(object sender, RoutedEventArgs e) => loaderAction?.Invoke();

    void OnMods(object sender, RoutedEventArgs e)
    {
        if (ModsLinkText.Text.Contains("marketplace")) Shell.Window?.ShowMarket();
        else Shell.Window?.ShowMods();
    }

    void OnAdd(object sender, RoutedEventArgs e) => Shell.ChooseModFiles();
    void OnGuide(object sender, RoutedEventArgs e) => Shell.Window?.ShowGuide();
    async void OnCreator(object sender, RoutedEventArgs e) => await Shell.OpenModCreator();

    async void OnLaunch(object sender, RoutedEventArgs e)
    {
        if (Shell.Window != null) await Shell.Window.Launch();
    }
}
