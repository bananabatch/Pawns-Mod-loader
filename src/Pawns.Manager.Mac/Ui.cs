// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using Pawns.Manager.Services;

namespace Pawns.Manager;

/// <summary>Short ways to make the things the pages use.</summary>
static class Ui
{
    public static NSFont Font => NSFont.SystemFontOfSize(NSFont.SystemFontSize)!;
    public static NSFont Bold => NSFont.BoldSystemFontOfSize(NSFont.SystemFontSize)!;
    public static NSFont Small => NSFont.SystemFontOfSize(NSFont.SmallSystemFontSize)!;
    public static NSFont Heading => NSFont.SystemFontOfSize(17, NSFontWeight.Semibold)!;
    public static NSFont Title => NSFont.SystemFontOfSize(26, NSFontWeight.Bold)!;

    /// <summary>The fill of the boxes with rows. macOS 13 doesn't have the colour System Settings uses.</summary>
    public static NSColor BoxColour => OperatingSystem.IsMacOSVersionAtLeast(14) ? NSColor.QuaternarySystemFill : NSColor.ControlBackground;

    /// <summary>Once the click, menu or drag that is going on is over. While a question is open it waits for the answer.</summary>
    public static void Later(Action action) => NSTimer.CreateScheduledTimer(0, _ => Safely(action));

    /// <summary>macOS swallows errors that come out of a click, so they are caught and shown here.</summary>
    public static void Safely(Action action)
    {
        try { action(); }
        catch (Exception e) { Failed(e); }
    }

    /// <summary>The same for work that takes a while.</summary>
    public static async void Run(Func<Task> work)
    {
        try { await work(); }
        catch (Exception e) { Failed(e); }
    }

    static readonly HashSet<string> told = new();

    public static void Failed(Exception e)
    {
        Console.Error.WriteLine(e);
        // Something that goes wrong while drawing goes wrong every time. Once is enough.
        if (!told.Add(e.ToString())) return;
        StartLog.Say(e.ToString());
        Later(() => Dialog.Info("Something went wrong", e.Message));
    }

    /// <summary>macOS decides between light and dark unless the player did.</summary>
    public static void ApplyColours() => NSApplication.SharedApplication.Appearance = Shell.Settings.Theme switch
    {
        "light" => NSAppearance.GetAppearance(NSAppearance.NameAqua),
        "dark" => NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
        _ => null,
    };

    public static NSButton Button(string text, Action action, bool prominent = false, bool danger = false)
    {
        var button = NSButton.CreateButton(text, () => Safely(action));
        if (prominent) button.BezelColor = NSColor.ControlAccent;
        button.HasDestructiveAction = danger;
        return button;
    }

    public static NSImage? Image(string symbol, string description = "") => NSImage.GetSystemSymbol(symbol, description);

    public static NSImageView Symbol(string symbol, double size, NSColor colour) => new()
    {
        Image = Image(symbol),
        SymbolConfiguration = NSImageSymbolConfiguration.Create((System.Runtime.InteropServices.NFloat)size, NSFontWeight.Regular),
        ContentTintColor = colour,
        AccessibilityElement = false,   // the words beside it say the same
    };

    public static NSTextField Text(string text, bool dim = false) => new Label(text, Font, dim ? NSColor.SecondaryLabel : NSColor.Label);

    public static void Open(string url)
    {
        if (NSUrl.FromString(url) is not { } address || !NSWorkspace.SharedWorkspace.OpenUrl(address)) Shell.Toast("Could not open the link: " + url);
    }

    /// <summary>A mod's picture. Null when the file or the download isn't one.</summary>
    public static NSImage? Picture(byte[]? bytes)
    {
        if (bytes == null) return null;
        try { return new NSImage(NSData.FromArray(bytes)) is { IsValid: true } image ? image : null; }
        catch { return null; }
    }

    /// <summary>What VoiceOver calls it, where the words on it don't say enough.</summary>
    public static T Called<T>(this T view, string name) where T : NSView
    {
        view.AccessibilityLabel = name;
        return view;
    }

    /// <summary>Pins a view to all sides of another.</summary>
    public static void Cover(NSView view, NSView with)
    {
        with.TranslatesAutoresizingMaskIntoConstraints = false;
        view.AddSubview(with);
        Pin(with.TopAnchor.ConstraintEqualTo(view.TopAnchor), with.BottomAnchor.ConstraintEqualTo(view.BottomAnchor),
            with.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor), with.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor));
    }

    public static void Pin(params NSLayoutConstraint[] constraints) => NSLayoutConstraint.ActivateConstraints(constraints);
}

/// <summary>Text that wraps and, when asked, ends with "…" after some lines.</summary>
sealed class Label : NSTextField, IMeasured
{
    readonly double most = double.MaxValue;

    public Label(string text, NSFont font, NSColor colour, int lines = 0)
    {
        Editable = Selectable = false;
        Bezeled = Bordered = DrawsBackground = false;
        Font = font;
        TextColor = colour;
        LineBreakMode = NSLineBreakMode.ByWordWrapping;
        if (lines > 0)
        {
            StringValue = string.Join("\n", Enumerable.Repeat("x", lines));
            most = Tall(10000);
            MaximumNumberOfLines = lines;
            Inner.TruncatesLastVisibleLine = true;
        }
        StringValue = text;
    }

#pragma warning disable CA1422   // Apple means to replace cells some day, but only they know these two things about a text.
    NSCell Inner => Cell!;
#pragma warning restore CA1422

    double Tall(double width) => Math.Ceiling(Inner.CellSizeForBounds(new CGRect(0, 0, width, 100000)).Height);

    public double HeightFor(double width) => Math.Min(most, Tall(width));

    /// <summary>The width it takes on one line.</summary>
    public double Wanted => Math.Ceiling(Inner.CellSize.Width) + 1;

    /// <summary>For the few texts that Auto Layout places: they give their greatest width themselves.</summary>
    public override CGSize IntrinsicContentSize => PreferredMaxLayoutWidth > 0 && Wanted > PreferredMaxLayoutWidth
        ? new CGSize(PreferredMaxLayoutWidth, HeightFor(PreferredMaxLayoutWidth))
        : new CGSize(Wanted, HeightFor(10000));
}

/// <summary>A mod's picture, or its initials when it has none.</summary>
sealed class Picture : NSView
{
    const double Side = 44, Radius = 10;
    static readonly NSColor[] colours =
    {
        NSColor.SystemBlue, NSColor.SystemPurple, NSColor.SystemPink, NSColor.SystemRed, NSColor.SystemOrange,
        NSColor.SystemGreen, NSColor.SystemTeal, NSColor.SystemIndigo, NSColor.SystemBrown, NSColor.SystemGray,
    };

    string name = "";
    NSImage? image;

    public Picture() { }
    public Picture(string name, NSImage? image) => Show(name, image);

    public void Show(string name, NSImage? image)
    {
        (this.name, this.image) = (name, image);
        NeedsDisplay = true;
    }

    public override CGSize IntrinsicContentSize => new(Side, Side);

    public override void DrawRect(CGRect dirtyRect)
    {
        NSGraphicsContext.GlobalSaveGraphicsState();
        NSBezierPath.FromRoundedRect(Bounds, (System.Runtime.InteropServices.NFloat)Radius, (System.Runtime.InteropServices.NFloat)Radius).AddClip();
        var size = image?.Size ?? default;
        if (image != null && size.Width > 0 && size.Height > 0)
        {
            double scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height), wide = size.Width * scale, tall = size.Height * scale;
            image.Draw(new CGRect((Bounds.Width - wide) / 2, (Bounds.Height - tall) / 2, wide, tall));
        }
        else
        {
            colours[name.Sum(c => c) % colours.Length].SetFill();
            NSBezierPath.FillRect(Bounds);
            var text = new NSAttributedString(ModItem.MakeInitials(name), new NSStringAttributes { Font = NSFont.SystemFontOfSize(17, NSFontWeight.Semibold), ForegroundColor = NSColor.White });
            text.DrawString(new CGPoint((Bounds.Width - text.Size.Width) / 2, (Bounds.Height - text.Size.Height) / 2));
        }
        NSGraphicsContext.GlobalRestoreGraphicsState();
    }
}
