// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using AppKit;
using CoreGraphics;

namespace Pawns.Manager.Services;

/// <summary>Questions and messages. The caller waits for the answer, as on Windows, while the window keeps drawing.</summary>
public static class Dialog
{
    public static bool Confirm(string title, string message, string confirmText, bool danger = false, string cancelText = "Cancel") =>
        Show(title, message, confirmText, cancelText, danger);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false);

    static bool Show(string title, string message, string confirmText, string? cancelText, bool danger)
    {
        var alert = new NSAlert { MessageText = title, AlertStyle = danger ? NSAlertStyle.Warning : NSAlertStyle.Informational };
        if (message.Length > 260 || message.Contains('\n')) alert.AccessoryView = Long(message);
        else alert.InformativeText = message;

        var ok = alert.AddButton(confirmText);
        if (cancelText != null)
        {
            alert.AddButton(cancelText).KeyEquivalent = "\u001b";   // Escape, whatever the button is called
            if (danger)
            {
                ok.HasDestructiveAction = true;
                ok.KeyEquivalent = "";   // Return alone shouldn't delete or close anything
            }
        }
        return alert.RunModal() == (nint)(long)NSAlertButtonReturn.First;
    }

    /// <summary>macOS squeezes a message into a narrow, centred column. A long one gets a wider place that starts at the left, and scrolls when it is very long.</summary>
    static NSView Long(string message)
    {
        const double Width = 440, Most = 360;
        var text = new Prose();
        text.Say(message);
        text.AccessibilityLabel = "Message";
        double tall = text.HeightFor(Width);
        if (tall <= Most)
        {
            text.Frame = new CGRect(0, 0, Width, tall);
            return text;
        }

        const double Margin = 8;
        double wide = Width - NSScroller.GetScrollerWidth(NSControlSize.Regular, NSScrollerStyle.Legacy) - 2;
        text.TextContainerInset = new CGSize(Margin, Margin);
        text.Frame = new CGRect(0, 0, wide, text.HeightFor(wide));
        return new NSScrollView(new CGRect(0, 0, Width, Most))
        {
            BorderType = NSBorderType.LineBorder,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DocumentView = text,
        };
    }
}
