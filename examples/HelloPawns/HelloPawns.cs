using Godot;
using HarmonyLib;
using Pawns.Api;
using RocketFoundry.UI;

namespace HelloPawns;

/// <summary>The smallest useful code mod: one Harmony patch that adds a label to the main menu.</summary>
public sealed class HelloPawnsMod : IPawnsMod
{
    public void OnLoad(PawnsModContext context)
    {
        context.Log.Info("Hello from a code mod!");
        context.Harmony.Patch(
            AccessTools.Method(typeof(MainMenu), nameof(MainMenu._Ready)),
            postfix: new HarmonyMethod(typeof(HelloPawnsMod), nameof(MainMenuReady)));
    }

    public void OnGameReady(PawnsModContext context) => context.Log.Info("The game is ready.");

    static void MainMenuReady(MainMenu __instance)
    {
        var label = new Label { Text = "Hello Pawns is running", Modulate = new Color(0.75f, 0.85f, 1f, 0.8f) };
        PawnsUi.Overlay(__instance).Pin(label, Control.LayoutPreset.TopRight, 14);
    }
}
