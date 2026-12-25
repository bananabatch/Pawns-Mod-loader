// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Pawns.Install;
using Pawns.Shared;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>
/// The mods the marketplace banned. On a PC the manager asks for that list; on a phone the loader does it itself, once per
/// start and only when the main menu is up. Without internet the last list counts.
/// </summary>
static class PhoneBans
{
    static bool asked;

    public static void MenuReady(MainMenu menu)
    {
        Callable.From(() => Tell(menu)).CallDeferred();
        if (asked) return;
        asked = true;
        PhoneUi.InBackground(() => Marketplace.News(Entry.Version), news =>
        {
            // Read again and saved in one go on the main thread, where mods are allowed too, so neither overwrites the other.
            LoaderSettings settings = LoaderSettings.Load(Entry.LoaderDir);
            settings.Bans = news.Bans;
            settings.Save(Entry.LoaderDir);
            Log.Info($"Marketplace: {news.Bans.Count} banned mod(s) listed");
            Tell(menu);
        }, _ => Log.Info("The marketplace wasn't reached, so the last list of banned mods counts"));
    }

    public static string Text(string name, string reason) => $"{name} was banned from the marketplace{(reason.Length > 0 ? ": " + reason.TrimEnd('.') : "")}.";

    /// <summary>Says once which of the player's mods are banned. If the menu is gone by now, that waits until it is back.</summary>
    static void Tell(MainMenu menu)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
            LoaderSettings settings = LoaderSettings.Load(Entry.LoaderDir);
            IReadOnlyDictionary<string, string> bans = settings.Bans;
            List<ModHost.Entry> hit = ModHost.Entries.Where(e => bans.ContainsKey(e.Package.Id)).ToList();
            List<string> told = settings.ToldBans.ToList(), ids = hit.Select(e => e.Package.Id).ToList();
            if (told.SequenceEqual(ids)) return;
            settings.ToldBans = ids;
            settings.Save(Entry.LoaderDir);
            hit.RemoveAll(e => told.Contains(e.Package.Id));
            if (hit.Count == 0) return;

            UiModal modal = PhoneUi.Popup(menu, hit.Count == 1 ? "A MOD WAS BANNED" : "MODS WERE BANNED");
            foreach (ModHost.Entry mod in hit)
                PhoneUi.Text(modal, Text(mod.Package.Name, bans[mod.Package.Id]) + (mod.State == "loaded" ? " It is still running now. After a restart it won't run any more."
                    : mod.Package.HasCode ? " Its code won't run any more." : " It has no code, so the game itself still loads it. You can delete it under MODS."));
            modal.AddAction("CLOSE", modal.Close);
            if (hit.Any(e => e.State == "loaded")) modal.AddAction("RESTART GAME", () => PhoneMods.Restart(modal), primary: true);
        }
        catch (Exception e)
        {
            Log.Warn("Could not tell about banned mods: " + e.Message);
        }
    }
}
