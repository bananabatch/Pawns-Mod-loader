using Godot;
using HarmonyLib;
using Pawns.Api;
using RocketFoundry.UI;

namespace MyMod;

/// <summary>The mod's entry point. The loader finds it because it implements IPawnsMod.</summary>
public sealed class MyModEntry : IPawnsMod
{
    static PawnsLog? log;

    // Runs early, on a background thread: set up patches here, and don't touch Godot yet.
    public void OnLoad(PawnsModContext context)
    {
        log = context.Log;
        context.Harmony.PatchAll(typeof(MyModEntry).Assembly);
        log.Info("Patches applied");
    }

    // Runs once the main menu is up: Godot is safe to use from here on.
    public void OnGameReady(PawnsModContext context) => log?.Info("The game is ready");

    // Runs every time the game's main menu opens.
    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu._Ready))]
    static class MainMenuPatch
    {
        static void Postfix(MainMenu __instance)
        {
            var label = new Label { Text = "My Mod is running" };
            PawnsUi.Overlay(__instance).Pin(label, Control.LayoutPreset.TopRight, 14);
        }
    }
}
