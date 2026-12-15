// SPDX-License-Identifier: MPL-2.0
using Godot;

namespace Pawns.Api;

/// <summary>Small UI helpers for code mods.</summary>
public static class PawnsUi
{
    const string OverlayName = "PawnsOverlay";

    /// <summary>
    /// A full-screen layer drawn above <paramref name="owner"/>'s scene, shared by every mod and freed with that scene.
    /// Add controls here and anchor them to its corners; it ignores the mouse, so the game underneath still gets clicks.
    /// </summary>
    public static Control Overlay(Node owner)
    {
        if (owner.GetNodeOrNull<CanvasLayer>(OverlayName) is { } existing)
            return existing.GetChild<Control>(0);

        var layer = new CanvasLayer { Name = OverlayName, Layer = 90 };
        var root = new Control { Name = "Root", MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(root);
        owner.AddChild(layer);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return root;
    }

    /// <summary>Adds <paramref name="control"/> to <paramref name="overlay"/>, pinned to a corner or edge with a margin.</summary>
    public static T Pin<T>(this Control overlay, T control, Control.LayoutPreset corner, int margin = 12) where T : Control
    {
        overlay.AddChild(control);
        control.SetAnchorsAndOffsetsPreset(corner, Control.LayoutPresetMode.Minsize, margin);
        return control;
    }
}
