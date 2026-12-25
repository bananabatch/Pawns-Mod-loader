// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using AppKit;
using CoreGraphics;

namespace Pawns.Manager;

/// <summary>Something whose height depends on how wide it may be.</summary>
interface IMeasured
{
    double HeightFor(double width);
}

/// <summary>
/// A part of a page. Wrapped text decides most heights here, so a page is laid out from the top down with plain frames:
/// ask for the height at a width, then put it there. Auto Layout needs several rounds for that and can disagree with itself.
/// </summary>
abstract class Block : NSView, IMeasured
{
    public override bool IsFlipped => true;
    public abstract double HeightFor(double width);

    /// <summary>Puts what is inside at its place.</summary>
    protected abstract void Arrange(double width, double height);

    public void Place(double x, double y, double width, double height)
    {
        Frame = new CGRect(x, y, width, height);
        Arrange(width, height);
        NeedsDisplay = true;
    }

    /// <summary>How big a button, switch or picture wants to be.</summary>
    protected static CGSize Natural(NSView view)
    {
        var size = view.IntrinsicContentSize;
        // A text field has no width of its own, and a few things have no size at all but the one they were given.
        return new CGSize(Math.Ceiling(size.Width > 0 ? size.Width : view.Frame.Width), Math.Ceiling(size.Height > 0 ? size.Height : Math.Max((double)view.FittingSize.Height, view.Frame.Height)));
    }

    protected static double HeightOf(NSView view, double width) => view is IMeasured m ? m.HeightFor(width) : Natural(view).Height;

    protected static void Put(NSView view, double x, double y, double width, double height)
    {
        if (view is Block block) block.Place(x, y, width, height);
        else if (view is IMeasured) view.Frame = new CGRect(x, y, width, height);
        else view.Frame = view.GetFrameForAlignmentRect(new CGRect(x, y, width, height));   // buttons draw a little outside their own size
    }

    /// <summary>Swaps the views inside. Those that stay are left alone, so a switch keeps moving and the keyboard keeps its place.</summary>
    protected void Swap(NSView[] old, NSView[] views)
    {
        foreach (var view in old.Except(views)) view.RemoveFromSuperview();
        foreach (var view in views.Except(old)) AddSubview(view);
    }
}

/// <summary>Things below each other, all as wide as the page.</summary>
sealed class Column : Block
{
    readonly double spacing;
    NSView[] views = Array.Empty<NSView>();

    public Column(double spacing, params NSView[] views)
    {
        this.spacing = spacing;
        Set(views);
    }

    public void Set(params NSView[] now)
    {
        Swap(views, now);
        views = now;
    }

    NSView[] Shown => views.Where(v => !v.Hidden).ToArray();

    public override double HeightFor(double width)
    {
        var shown = Shown;
        return shown.Sum(v => HeightOf(v, width)) + Math.Max(0, shown.Length - 1) * spacing;
    }

    protected override void Arrange(double width, double height)
    {
        double y = 0;
        foreach (var view in Shown)
        {
            double tall = HeightOf(view, width);
            Put(view, 0, y, width, tall);
            y += tall + spacing;
        }
    }
}

/// <summary>Controls beside each other, on more lines when there isn't room. The last one can take the space that is left.</summary>
sealed class Flow : Block
{
    const double Gap = 10, Least = 180;
    readonly NSView[] views;
    readonly bool stretchLast;

    public Flow(bool stretchLast, params NSView[] views)
    {
        this.stretchLast = stretchLast;
        this.views = views;
        Swap(Array.Empty<NSView>(), views);
    }

    List<CGRect> Places(double width)
    {
        var places = new List<CGRect>();
        double x = 0, y = 0, tall = 0;
        for (int i = 0; i < views.Length; i++)
        {
            var size = Natural(views[i]);
            bool stretch = stretchLast && i == views.Length - 1;
            double wide = Math.Min(stretch ? Least : size.Width, width);
            if (x > 0 && x + wide > width) (x, y, tall) = (0, y + tall + Gap, 0);
            if (stretch) wide = width - x;
            places.Add(new CGRect(x, y, wide, size.Height));
            x += wide + Gap;
            tall = Math.Max(tall, size.Height);
        }
        return places;
    }

    public override double HeightFor(double width) => Places(width).Select(p => (double)p.Bottom).DefaultIfEmpty(0).Max();

    protected override void Arrange(double width, double height)
    {
        var places = Places(width);
        for (int i = 0; i < views.Length; i++)
        {
            double line = places.Where(p => p.Y == places[i].Y).Max(p => (double)p.Height);
            Put(views[i], places[i].X, places[i].Y + Math.Floor((line - places[i].Height) / 2), places[i].Width, places[i].Height);
        }
    }
}

/// <summary>One thing in the middle.</summary>
sealed class Middle : Block
{
    readonly NSView view;
    readonly double margin;

    public Middle(NSView view, double margin = 0)
    {
        this.view = view;
        this.margin = margin;
        AddSubview(view);
    }

    public override double HeightFor(double width) => HeightOf(view, width) + 2 * margin;

    protected override void Arrange(double width, double height)
    {
        double wide = view is IMeasured ? width : Math.Min(Natural(view).Width, width);
        Put(view, Math.Floor((width - wide) / 2), margin, wide, height - 2 * margin);
    }
}

/// <summary>A rounded box with rows in it and a thin line between them, as in System Settings.</summary>
class Card : Block
{
    const double Radius = 10, LineInset = 14;
    readonly List<double> lines = new();
    NSView[] rows = Array.Empty<NSView>();

    public Card(params NSView[] rows) => Set(rows);

    /// <summary>For something the player should look at.</summary>
    public bool Warning { get; init; }

    public void Set(params NSView[] now)
    {
        Swap(rows, now);
        rows = now;
    }

    public override double HeightFor(double width) => rows.Where(r => !r.Hidden).Sum(r => HeightOf(r, width));

    protected override void Arrange(double width, double height)
    {
        lines.Clear();
        double y = 0;
        foreach (var row in rows.Where(r => !r.Hidden))
        {
            if (y > 0) lines.Add(y);
            double tall = HeightOf(row, width);
            Put(row, 0, y, width, tall);
            y += tall;
        }
    }

    // Colours are looked up while drawing, so they follow light, dark and more contrast by themselves.
    public override void DrawRect(CGRect dirtyRect)
    {
        var box = NSBezierPath.FromRoundedRect(new CGRect(0.5, 0.5, Bounds.Width - 1, Bounds.Height - 1), (System.Runtime.InteropServices.NFloat)Radius, (System.Runtime.InteropServices.NFloat)Radius);
        (Warning ? NSColor.SystemOrange.ColorWithAlphaComponent(0.14f) : Ui.BoxColour).SetFill();
        box.Fill();
        NSColor.Separator.Set();
        box.Stroke();
        double thin = 1 / Math.Max(1, (double)(Window?.BackingScaleFactor ?? 1));
        foreach (double y in lines) NSBezierPath.FillRect(new CGRect(LineInset, y, Bounds.Width - 2 * LineInset, thin));
    }
}

/// <summary>A card with a heading and an explanation above it.</summary>
sealed class Group : Block
{
    readonly Column column;

    public Group(string title, string description, params NSView[] rows)
    {
        Card = new Card(rows);
        var parts = new List<NSView>();
        if (title.Length > 0) parts.Add(new Label(title, Ui.Bold, NSColor.Label));
        if (description.Length > 0) parts.Add(new Label(description, Ui.Small, NSColor.SecondaryLabel));
        parts.Add(Card);
        column = new Column(6, parts.ToArray());
        AddSubview(column);
    }

    public Card Card { get; }
    public override double HeightFor(double width) => column.HeightFor(width);
    protected override void Arrange(double width, double height) => column.Place(0, 0, width, height);
}

/// <summary>A line in a card: a picture, a title with a smaller text below it, and controls on the right.</summary>
class Row : Block
{
    const double Side = 14, Edge = 10, Gap = 12, Between = 8, LeastText = 190;
    readonly Label title, subtitle;
    NSView? picture;
    NSView[] trailing = Array.Empty<NSView>();
    RowButton? press;

    public Row(string title, string subtitle = "", NSView? picture = null, params NSView[] trailing)
    {
        this.title = new Label(title, Ui.Font, NSColor.Label);
        this.subtitle = new Label(subtitle, Ui.Small, NSColor.SecondaryLabel, SubtitleLines) { Hidden = subtitle.Length == 0 };
        AddSubview(this.title);
        AddSubview(this.subtitle);
        Fill(picture, trailing);
    }

    /// <summary>A row that is one big button.</summary>
    public static Row Link(string title, string subtitle, Action action)
    {
        var arrow = Ui.Symbol("chevron.right", 11, NSColor.TertiaryLabel);
        var row = new Row(title, subtitle, null, arrow);
        row.press = new RowButton();
        row.press.Activated += (_, _) => Ui.Safely(action);
        // The button speaks for the whole row.
        row.title.AccessibilityElement = row.subtitle.AccessibilityElement = arrow.AccessibilityElement = false;
        row.AddSubview(row.press);
        row.Describe();
        return row;
    }

    protected virtual int SubtitleLines => 0;

    protected void Fill(NSView? picture, params NSView[] trailing)
    {
        this.picture = picture;
        this.trailing = trailing;
        if (picture != null) AddSubview(picture);
        foreach (var view in trailing) AddSubview(view);
    }

    public string Title
    {
        get => title.StringValue;
        set { title.StringValue = value; Describe(); }
    }

    public string Subtitle
    {
        get => subtitle.StringValue;
        set { subtitle.StringValue = value; subtitle.Hidden = value.Length == 0; Describe(); }
    }

    /// <summary>For a path, so it can be copied.</summary>
    public bool SubtitleSelectable { set => subtitle.Selectable = value; }

    void Describe()
    {
        if (press == null) return;
        press.Called(Title);
        press.AccessibilityHelp = Subtitle;
    }

    (double Left, double Text, double Controls, bool Below) Measure(double width)
    {
        double left = Side + (picture != null ? Natural(picture).Width + Gap : 0);
        var shown = trailing.Where(v => !v.Hidden).ToArray();
        double controls = shown.Sum(v => (double)Natural(v).Width) + Math.Max(0, shown.Length - 1) * Between;
        double text = width - left - Side - (controls > 0 ? controls + Gap : 0);
        // No room for the text beside the controls: they go below it.
        return text >= Math.Min(LeastText, Math.Max(title.Wanted, subtitle.Hidden ? 0 : subtitle.Wanted)) ? (left, text, controls, false) : (left, width - left - Side, controls, true);
    }

    double TextHeight(double width) => title.HeightFor(width) + (subtitle.Hidden ? 0 : 2 + subtitle.HeightFor(width));
    double ControlsHeight => trailing.Where(v => !v.Hidden).Select(v => (double)Natural(v).Height).DefaultIfEmpty(0).Max();

    public override double HeightFor(double width)
    {
        var (_, text, _, below) = Measure(width);
        double tall = TextHeight(text);
        tall = below ? tall + Between + ControlsHeight : Math.Max(tall, ControlsHeight);
        if (picture != null) tall = Math.Max(tall, Natural(picture).Height);
        return Math.Max(42, tall + 2 * Edge);
    }

    protected override void Arrange(double width, double height)
    {
        var (left, wide, controls, below) = Measure(width);
        double text = TextHeight(wide), band = below ? height - Between - ControlsHeight - Edge : height;
        double y = below ? Edge : Math.Floor((height - text) / 2), tall = title.HeightFor(wide);
        title.Frame = new CGRect(left, y, wide, tall);
        subtitle.Frame = new CGRect(left, y + tall + 2, wide, Math.Max(0, text - tall - 2));
        if (picture != null)
        {
            var size = Natural(picture);
            Put(picture, Side, Math.Floor((height - size.Height) / 2), size.Width, size.Height);
        }
        double x = width - Side - controls;
        foreach (var view in trailing.Where(v => !v.Hidden))
        {
            var size = Natural(view);
            Put(view, x, below ? band + Between : Math.Floor((height - size.Height) / 2), size.Width, size.Height);
            x += size.Width + Between;
        }
        if (press != null) press.Frame = new CGRect(0, 0, width, height);
    }
}

/// <summary>The button over a whole row. A real one, so the keyboard and VoiceOver can use it too.</summary>
sealed class RowButton : NSButton
{
    public RowButton()
    {
        Title = "";
        Bordered = false;
        SetButtonType(NSButtonType.MomentaryChange);
    }

    public override bool WantsUpdateLayer => false;   // it draws itself

    NSBezierPath Shape => NSBezierPath.FromRoundedRect(new CGRect(4, 4, Bounds.Width - 8, Bounds.Height - 8), 6, 6);

    public override void DrawRect(CGRect dirtyRect)
    {
        if (!Highlighted) return;
        NSColor.QuaternaryLabel.SetFill();
        Shape.Fill();
    }

    public override CGRect FocusRingMaskBounds => Bounds;
    public override void DrawFocusRingMask() => Shape.Fill();
}

/// <summary>A picture, a heading and a sentence in the middle of an empty page.</summary>
sealed class Empty : Block
{
    readonly Column column;
    readonly Label title, text;

    public Empty(string symbol)
    {
        title = new Label("", Ui.Heading, NSColor.Label) { Alignment = NSTextAlignment.Center };
        text = new Label("", Ui.Font, NSColor.SecondaryLabel) { Alignment = NSTextAlignment.Center };
        column = new Column(8, new Middle(Ui.Symbol(symbol, 40, NSColor.TertiaryLabel)), title, text);
        AddSubview(column);
    }

    public void Say(string heading, string sentence)
    {
        title.StringValue = heading;
        text.StringValue = sentence;
        text.Hidden = sentence.Length == 0;
    }

    static double Wide(double width) => Math.Min(width, 420);
    public override double HeightFor(double width) => column.HeightFor(Wide(width)) + 80;
    protected override void Arrange(double width, double height) => column.Place(Math.Floor((width - Wide(width)) / 2), 40, Wide(width), height - 80);
}

/// <summary>A page that scrolls, with its content in the middle at a comfortable width.</summary>
sealed class Scroll : NSScrollView
{
    readonly Paper? paper;
    bool shown;

    public Scroll(Block content, double width = 720)
    {
        paper = new Paper(content, width);
        DrawsBackground = false;
        BorderType = NSBorderType.NoBorder;
        HasVerticalScroller = true;
        AutohidesScrollers = true;
        DocumentView = paper;
    }

    /// <summary>After something on the page changed.</summary>
    public void Relayout() => paper?.Lay();

    // Runs whenever the size of the visible part changes, also when a scroll bar comes or goes.
    public override void Tile()
    {
        base.Tile();
        paper?.FitTo(ContentView.Frame.Width);
    }

    /// <summary>A new page starts at its top, below the toolbar and not behind it.</summary>
    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        if (shown || Window == null) return;
        shown = true;
        Ui.Later(() => ScrollTo(0));
    }

    /// <summary>Brings a height of the page to the top.</summary>
    public void ScrollTo(double y)
    {
        var clip = ContentView;
        var there = clip.ConstrainBoundsRect(new CGRect(0, y - ContentInsets.Top, clip.Bounds.Width, clip.Bounds.Height));
        clip.ScrollToPoint(there.Location);
        ReflectScrolledClipView(clip);
    }

    public double Find(NSView view, CGPoint point) => paper!.ConvertPointFromView(point, view).Y;

    sealed class Paper : NSView
    {
        const double Side = 24, Top = 20, Below = 28, Least = 300;
        readonly Block? content;
        readonly double most;

        public Paper(Block content, double most)
        {
            this.most = most;
            this.content = content;
            AddSubview(content);
        }

        public override bool IsFlipped => true;

        public void FitTo(double width)
        {
            if (width > 0 && width != (double)Frame.Width) SetFrameSize(new CGSize(width, Frame.Height));
        }

        public void Lay() => SetFrameSize(Frame.Size);

        /// <summary>As tall as the content is at that width, whatever was asked for.</summary>
        public override void SetFrameSize(CGSize newSize)
        {
            double width = newSize.Width, height = newSize.Height;
            if (content != null && width >= Least)   // less than that only happens before the window has its size
            {
                double wide = Math.Min(most, width - 2 * Side), tall = content.HeightFor(wide);
                content.Place(Math.Floor((width - wide) / 2), Top, wide, tall);
                height = Top + tall + Below;
            }
            base.SetFrameSize(new CGSize(width, height));
        }
    }
}
