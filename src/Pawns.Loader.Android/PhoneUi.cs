// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading.Tasks;
using Godot;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>What the loader's popups on a phone have in common.</summary>
static class PhoneUi
{
    public static UiModal Popup(Node owner, string title)
    {
        UiModal modal = UiModal.Open(owner, title, 560f);
        KeepClear(modal);
        return modal;
    }

    /// <summary>Keeps a popup away from the camera hole and the bar at the bottom. It sits in the middle, so both sides get the same room.</summary>
    public static void KeepClear(UiModal modal)
    {
        var (_, top, _, bottom) = UiSafeArea.InsetsPx();
        float room = Math.Max(top, bottom) + AppTheme.S(12f);
        modal.KeepClearOfTopAndBottom(room, room);
    }

    public static bool IsOpen(UiModal modal) => GodotObject.IsInstanceValid(modal) && !modal.IsClosing;

    public static void Clear(UiModal modal)
    {
        foreach (Node child in modal.Content.GetChildren()) child.QueueFree();
    }

    /// <summary>A card at the end of the popup, for one mod.</summary>
    public static VBoxContainer CardIn(UiModal modal)
    {
        PanelContainer card = UiKit.Card(12f, 10f);
        card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Mathf.RoundToInt(AppTheme.S(6f)));
        card.AddChild(box);
        modal.Content.AddChild(card);
        return box;
    }

    public static void Text(UiModal modal, string text, UiColor? color = null, int size = 13) => modal.Content.AddChild(Label(text, color ?? AppTheme.TextPrimary, size));

    public static Label Label(string text, UiColor color, int size = 12)
    {
        Label label = UiKit.SansLabel(text, size, color);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }

    /// <summary>What the game draws with, why, and the graphics chip, like "vulkan;default;Adreno 740". It comes from the game's own Android part.</summary>
    public static string Graphics()
    {
        const string plugin = "RocketFoundryRenderer";
        try { return Godot.Engine.HasSingleton(plugin) ? Godot.Engine.GetSingleton(plugin).Call("getStatus").AsString() : "unknown"; }
        catch (Exception e) { return "unknown: " + e.Message; }
    }

    /// <summary>Does slow work beside the game, so the screen doesn't stand still, and hands over what came out on the main thread.</summary>
    public static void InBackground<T>(Func<Task<T>> work, Action<T> done, Action<string> failed) => Task.Run(work).ContinueWith(task => Callable.From(() =>
    {
        try
        {
            if (task.IsCompletedSuccessfully) { done(task.Result); return; }
            // A download that takes too long is cancelled, and then there is no error to go with it.
            Log.Warn("Code mods: " + (task.Exception?.InnerException?.ToString() ?? "it took too long"));
            failed(task.Exception?.InnerException?.Message ?? "It took too long.");
        }
        catch (Exception e)
        {
            Log.Error("Code mods screen: " + e);
        }
    }).CallDeferred());

    public static void InBackground<T>(Func<T> work, Action<T> done, Action<string> failed) => InBackground(() => Task.FromResult(work()), done, failed);
}
