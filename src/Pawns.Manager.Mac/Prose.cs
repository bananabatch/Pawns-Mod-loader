// SPDX-License-Identifier: MPL-2.0
using System;
using AppKit;
using CoreGraphics;
using Foundation;

namespace Pawns.Manager;

/// <summary>Text that can be selected, with links in it. As tall as it needs to be; something else has to scroll it.</summary>
sealed class Prose : NSTextView, IMeasured
{
    // A text view doesn't hold on to its storage, and the storage holds on to the rest.
    readonly NSTextStorage storage;
    readonly NSLayoutManager layout;
    readonly NSTextContainer container;

    public Prose() : this(new NSTextStorage(), new NSLayoutManager(), new NSTextContainer(new CGSize(400, 1e7))) { }

    Prose(NSTextStorage storage, NSLayoutManager layout, NSTextContainer container) : base(new CGRect(0, 0, 400, 20), Join(storage, layout, container))
    {
        (this.storage, this.layout, this.container) = (storage, layout, container);
        container.LineFragmentPadding = 0;
        container.WidthTracksTextView = container.HeightTracksTextView = false;
        TextContainerInset = new CGSize(0, 0);
        VerticallyResizable = HorizontallyResizable = false;
        Editable = false;
        Selectable = true;
        DrawsBackground = false;
    }

    static NSTextContainer Join(NSTextStorage storage, NSLayoutManager layout, NSTextContainer container)
    {
        storage.AddLayoutManager(layout);
        layout.AddTextContainer(container);
        return container;
    }

    public void Say(NSAttributedString text) => storage.SetString(text);

    public void Say(string text, NSFont? font = null) => Say(new NSAttributedString(text, new NSStringAttributes { Font = font ?? Ui.Font, ForegroundColor = NSColor.Label }));

    public double HeightFor(double width)
    {
        double wide = Math.Max(20, width - 2 * TextContainerInset.Width);
        if (Math.Abs(container.Size.Width - wide) > 0.1) container.Size = new CGSize(wide, 1e7);
        layout.EnsureLayoutForTextContainer(container);
        return Math.Ceiling(layout.GetUsedRect(container).Height + 2 * TextContainerInset.Height);
    }

    /// <summary>Where a letter is, from the top of this view.</summary>
    public CGPoint PlaceOf(int letter)
    {
        layout.EnsureLayoutForTextContainer(container);
        var box = layout.GetBoundingRect(layout.GetGlyphRange(new NSRange(letter, 1)), container);
        return new CGPoint(0, box.Y + TextContainerInset.Height);
    }
}
