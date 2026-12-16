// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading.Tasks;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager;

/// <summary>Short ways to make the widgets the pages use.</summary>
static class Ui
{
    public static void Later(System.Action action) => GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () => { action(); return false; });

    /// <summary>The desktop decides between light and dark unless the player did.</summary>
    public static void ApplyColours() => Adw.StyleManager.GetDefault().ColorScheme = Shell.Settings.Theme switch
    {
        "light" => Adw.ColorScheme.ForceLight,
        "dark" => Adw.ColorScheme.ForceDark,
        _ => Adw.ColorScheme.Default,
    };

    public static Button Button(string text, System.Action action, string? style = null)
    {
        var button = Gtk.Button.NewWithLabel(text);
        button.Valign = Align.Center;
        if (style != null) button.AddCssClass(style);
        button.OnClicked += (_, _) => action();
        return button;
    }

    public static Button IconButton(string icon, string tip, System.Action action)
    {
        var button = Gtk.Button.NewFromIconName(icon);
        button.Valign = Align.Center;
        button.TooltipText = tip;
        button.OnClicked += (_, _) => action();
        return button;
    }

    public static Adw.ActionRow Row(string title, string subtitle = "")
    {
        var row = Adw.ActionRow.New();
        row.UseMarkup = false;   // mod names are plain text, whatever they contain
        row.Title = title;
        row.Subtitle = subtitle;
        return row;
    }

    /// <summary>A row that is one big button.</summary>
    public static Adw.ActionRow LinkRow(string title, string subtitle, System.Action action)
    {
        var row = Row(title, subtitle);
        row.AddSuffix(Image.NewFromIconName("go-next-symbolic"));
        row.Activatable = true;
        row.OnActivated += (_, _) => action();
        return row;
    }

    public static Adw.PreferencesGroup Group(string title, string description, params Widget[] rows)
    {
        var group = Adw.PreferencesGroup.New();
        group.Title = title;
        group.Description = description;
        foreach (var row in rows) group.Add(row);
        return group;
    }

    /// <summary>A page that scrolls, with its content at a comfortable width.</summary>
    public static ScrolledWindow Scroll(Widget content, int width = 720)
    {
        var clamp = Adw.Clamp.New();
        clamp.MaximumSize = width;
        clamp.Child = content;
        clamp.MarginTop = clamp.MarginBottom = 24;
        clamp.MarginStart = clamp.MarginEnd = 12;
        var scroll = ScrolledWindow.New();
        scroll.HscrollbarPolicy = PolicyType.Never;
        scroll.Vexpand = true;
        scroll.Child = clamp;
        return scroll;
    }

    public static void Clear(Box box)
    {
        while (box.GetFirstChild() is { } child) box.Remove(child);
    }

    /// <summary>Text for a place that reads markup, shown exactly as written.</summary>
    public static string Plain(string text) => System.Security.SecurityElement.Escape(text);

    public static Box Column(int spacing, params Widget[] children)
    {
        var box = Box.New(Orientation.Vertical, spacing);
        foreach (var child in children) box.Append(child);
        return box;
    }

    public static Label Text(string text, params string[] styles)
    {
        var label = Label.New(text);
        label.Wrap = true;
        label.WrapMode = Pango.WrapMode.WordChar;   // so a long path doesn't set the width of the window
        label.Xalign = 0;
        foreach (string style in styles) label.AddCssClass(style);
        return label;
    }

    /// <summary>A mod's picture, or its initials when it has none.</summary>
    public static Widget Picture(string name, Gdk.Texture? texture)
    {
        if (texture == null) return Adw.Avatar.New(44, name, true);
        var image = Image.NewFromPaintable(texture);
        image.PixelSize = 44;
        return image;
    }

    public static Gdk.Texture? Texture(byte[]? bytes)
    {
        if (bytes == null) return null;
        try { return Gdk.Texture.NewFromBytes(GLib.Bytes.New(bytes)); }
        catch { return null; }   // not a picture
    }

    public static void Open(string url) => _ = Try(async () => { await UriLauncher.New(url).LaunchAsync(Shell.Window!.Widget); }, "Could not open the link");

    /// <summary>Runs something that asks the desktop. Closing a file chooser counts as an error there, so that one stays quiet.</summary>
    public static async Task Try(Func<Task> action, string? failed = null)
    {
        try { await action(); }
        catch (Exception e) { if (failed != null) Shell.Toast($"{failed}: {e.Message}"); }
    }
}
