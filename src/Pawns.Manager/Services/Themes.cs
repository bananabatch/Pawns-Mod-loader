// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Pawns.Manager.Services;

/// <summary>Colour schemes. Every brush in the UI is a DynamicResource, so switching is instant.</summary>
public static class Themes
{
    public sealed record Palette(string Id, string Name, string Window, string Sidebar, string Surface, string Hover,
        string Line, string Text, string SubText, string Faint, string Accent);

    public static readonly IReadOnlyList<Palette> All = new[]
    {
        // Default: grey/black with the game's own orange.
        new Palette("graphite", "Graphite", "#141518", "#0D0E10", "#1D1F23", "#26292E", "#2F3238", "#ECEEF1", "#A4A9B1", "#6C717A", "#E2792F"),
        new Palette("midnight", "Midnight", "#0D1220", "#080C17", "#141B2C", "#1B2440", "#263049", "#E8ECF6", "#9AA6C2", "#66708A", "#4C8DFF"),
        new Palette("nebula",   "Nebula",   "#120E1C", "#0B0813", "#1B1528", "#251D37", "#33294A", "#EEE9F8", "#AFA3C8", "#756A8E", "#9B6BFF"),
        new Palette("ember",    "Ember",    "#17110E", "#0F0A08", "#211814", "#2C201B", "#3A2B23", "#F4ECE7", "#BCA99D", "#85746A", "#FF7A3D"),
        new Palette("moss",     "Moss",     "#0F1512", "#090E0B", "#16201B", "#1E2A23", "#2A3830", "#E8F2EC", "#9DB5A8", "#67806F", "#4CC38A"),
        new Palette("carbon",   "Carbon",   "#0A0A0A", "#050505", "#151515", "#1E1E1E", "#2A2A2A", "#F2F2F2", "#A8A8A8", "#6E6E6E", "#D8D8D8"),
    };

    public static Palette Find(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    public static void Apply(string id, double opacity)
    {
        var p = Find(id);
        var r = Application.Current.Resources;
        r["WindowBg"] = Brush(p.Window, opacity);
        r["SidebarBg"] = Brush(p.Sidebar, System.Math.Min(1, opacity + 0.03));
        r["SurfaceBg"] = Brush(p.Surface, 0.97);
        r["HoverBg"] = Brush(p.Hover);
        r["LineBrush"] = Brush(p.Line);
        r["TextBrush"] = Brush(p.Text);
        r["SubTextBrush"] = Brush(p.SubText);
        r["FaintBrush"] = Brush(p.Faint);
        r["AccentBrush"] = Brush(p.Accent);
        r["AccentSoftBrush"] = Brush(p.Accent, 0.16);
        r["AccentTextBrush"] = Brush(Luminance(p.Accent) > 0.6 ? "#111111" : "#FFFFFF");
        r["GoodBrush"] = Brush("#4CC38A");
        r["GoodSoftBrush"] = Brush("#4CC38A", 0.15);
        r["WarnBrush"] = Brush("#E5B543");
        r["WarnSoftBrush"] = Brush("#E5B543", 0.15);
        r["BadBrush"] = Brush("#E5534B");
        r["BadSoftBrush"] = Brush("#E5534B", 0.15);
        r["AccentColor"] = (Color)ColorConverter.ConvertFromString(p.Accent);
    }

    public static SolidColorBrush Brush(string hex, double alpha = 1)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        c.A = (byte)System.Math.Round(255 * System.Math.Clamp(alpha, 0, 1));
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    static double Luminance(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    }
}
