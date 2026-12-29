// SPDX-License-Identifier: MPL-2.0
using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>
/// Many mods open a part's menu with a right click, and a phone has none. In flight, the game opens some menus of its own when
/// a finger is held on a part. At that moment this sends a right click to that place first, the way a mouse would. If a mod
/// takes it, that was it. If none does, the game never sees that click and does what it always does.
/// </summary>
static class PhoneHold
{
    static FieldInfo[] stops = Array.Empty<FieldInfo>();
    static FieldInfo armed = null!, fired = null!, at = null!, since = null!, mouse = null!, panning = null!, map = null!, host = null!;
    static bool offering, reached;

    public static void Apply(Harmony harmony)
    {
        Type flight = AccessTools.TypeByName("RocketFoundry.Engine.FlightSceneController") ?? throw new MissingMemberException("no flight screen");
        FieldInfo Field(string name) => AccessTools.Field(flight, name) ?? throw new MissingFieldException(flight.Name, name);
        (armed, fired, at, since) = (Field("_holdArmed"), Field("_holdFired"), Field("_holdScreen"), Field("_holdStartMs"));
        (mouse, panning, map, host) = (Field("_leftMouseDown"), Field("_touchPanning"), Field("_mapView"), Field("_host"));
        stops = new[] { Field("_touchPinching"), Field("_leftMouseDragged"), Field("_touchMoved") };
        MethodInfo hold = AccessTools.Method(flight, "UpdateEngineHold") ?? throw new MissingMethodException(flight.Name, "UpdateEngineHold");
        MethodInfo input = AccessTools.Method(flight, "UnhandledInput", new[] { typeof(InputEvent) }) ?? throw new MissingMethodException(flight.Name, "UnhandledInput");
        harmony.Patch(hold, prefix: new HarmonyMethod(typeof(PhoneHold), nameof(HoldPrefix)));
        harmony.Patch(input, prefix: new HarmonyMethod(typeof(PhoneHold), nameof(InputPrefix)) { priority = Priority.Last });
        Log.Info("Holding a finger on a part counts as a right click for mods");
    }

    /// <summary>Comes after the prefixes of the mods, so it only runs when none of them took the click.</summary>
    static bool InputPrefix(InputEvent @event)
    {
        if (!offering || @event is not InputEventMouseButton { ButtonIndex: MouseButton.Right }) return true;
        reached = true;
        return false;
    }

    static bool HoldPrefix(object __instance)
    {
        try
        {
            if (!(bool)armed.GetValue(__instance)! || Time.GetTicksMsec() - (ulong)since.GetValue(__instance)! < 450) return true;
            // The same things that keep the game from opening a menu.
            foreach (FieldInfo stop in stops) if ((bool)stop.GetValue(__instance)!) return true;
            if (!(bool)mouse.GetValue(__instance)! && !(bool)panning.GetValue(__instance)! || UiModal.IsBlockingInput) return true;
            if (map.GetValue(__instance) is CanvasItem { Visible: true } || host.GetValue(__instance) is not Node { } screen) return true;
            if (!Offer(screen.GetViewport(), (Vector2)at.GetValue(__instance)!)) return true;
            armed.SetValue(__instance, false);
            fired.SetValue(__instance, true); // so lifting the finger isn't a tap, too
            return false;
        }
        catch (Exception e)
        {
            Log.Error("Offering a held finger to the mods failed: " + e);
            armed.SetValue(__instance, false);
            return true;
        }
    }

    /// <returns>True when a mod took the click.</returns>
    static bool Offer(Viewport viewport, Vector2 place)
    {
        bool taken = false;
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Right, ButtonMask = down ? MouseButtonMask.Right : 0, Pressed = down, Position = place, GlobalPosition = place };
            (offering, reached) = (true, false);
            try { viewport.PushInput(click, inLocalCoords: true); }
            finally { offering = false; }
            taken |= !reached && viewport.IsInputHandled();
        }
        return taken;
    }
}
