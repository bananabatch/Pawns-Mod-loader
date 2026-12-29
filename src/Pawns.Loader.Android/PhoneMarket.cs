// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Pawns.Install;
using RocketFoundry.UI;
using static Pawns.Loader.PhoneUi;

namespace Pawns.Loader;

/// <summary>The marketplace inside the game. It shows the official list only, and <see cref="PhoneMods.Get"/> does the rest.</summary>
static class PhoneMarket
{
    public static void Open(UiModal list)
    {
        UiModal modal = Popup(list, "Get mods");
        modal.AddAction("RESTART GAME", () => PhoneMods.Restart(modal));
        Text(modal, "Loading the marketplace...", AppTheme.TextSecondary);
        PhoneMods.ShowBusy(modal);
        InBackground(async () => (List: await Marketplace.Fetch(Marketplace.Official), Have: PhoneMods.Installed()), market =>
        {
            if (!IsOpen(modal)) return;
            Clear(modal);
            Text(modal, "These mods are free and have code, so each one asks for your OK before it runs. Mods without code are in the COMMUNITY HANGAR on the main menu.", AppTheme.TextSecondary);
            foreach (Marketplace.Listing mod in market.List.Where(m => m.IsCode)) Row(modal, mod, market.Have.GetValueOrDefault(mod.Id));
        }, _ =>
        {
            if (!IsOpen(modal)) return;
            Clear(modal);
            Text(modal, "The marketplace could not be reached. Check your internet connection, then open this again.");
        });
    }

    static void Row(UiModal modal, Marketplace.Listing mod, string? installed)
    {
        VBoxContainer box = CardIn(modal);
        box.AddChild(Label(mod.Name, AppTheme.TextPrimary, 14));
        box.AddChild(Label(mod.Byline, AppTheme.TextSecondary));
        if (mod.Description.Length > 0)
        {
            Label about = Label(mod.Beginning, AppTheme.TextPrimary);
            box.AddChild(about);
            if (mod.Beginning != mod.Description)
            {
                Button more = null!;
                more = UiKit.TextButton("READ MORE", () => { about.Text = mod.Description; more.Hide(); });
                box.AddChild(more);
            }
        }
        if (installed == mod.Version)
        {
            box.AddChild(Label("You have this one.", AppTheme.Success));
            return;
        }
        Button get = null!;
        get = UiKit.OutlinedButton(installed == null ? "GET" : $"UPDATE FROM {installed}", () =>
        {
            if (PhoneMods.Busy) { modal.SetStatus(PhoneMods.StillAdding); return; }
            PhoneMods.Get(modal, new[] { mod }, (_, added) =>
            {
                if (!added || !GodotObject.IsInstanceValid(get)) return;
                get.Text = "YOU HAVE IT";
                get.Disabled = true;
            }, PhoneHandover.Changed);
        }, accent: true);
        box.AddChild(get);
    }
}
