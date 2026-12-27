// SPDX-License-Identifier: MPL-2.0
using RocketFoundry.Engine;
using RocketFoundry.Engine.Audio;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>
/// What UPDATE AVAILABLE on the main menu opens on a phone. The game's own popup downloads the normal app, and that would
/// not update this copy: it would end up beside it, without the mods.
/// </summary>
static class UpdateNotice
{
    /// <summary>False when there is nothing to show.</summary>
    public static bool Show(MainMenu menu)
    {
        if (UpdateChecker.Latest is not { } latest) return false;
        string news = $"Rocket Foundry {latest.Version} is out. This copy is version {UpdateChecker.CurrentVersion}.";

        UiAudio.Instance?.PlayClack();
        UiModal modal = PhoneUi.Popup(menu, "UPDATE AVAILABLE");
        PhoneUi.Text(modal, news);
        PhoneUi.Text(modal, "This is a modded copy of the game, and it is updated separately. The normal download would put the normal game beside it, without your mods.");
        PhoneUi.Text(modal, $"To play {latest.Version} with mods, open the patcher again, on this phone or on your PC, whichever you made this copy with. It makes the new version and puts it over this one, and your mods and worlds stay. Until then you can keep playing this one.");
        modal.AddAction("OK", () =>
        {
            UpdateChecker.Dismiss();
            modal.Close();
        }, primary: true);
        return true;
    }
}
