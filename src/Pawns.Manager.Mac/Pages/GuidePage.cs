// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AppKit;
using CoreGraphics;
using Foundation;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>The modding guide, readable here, with the guide and a starter project to save. Knows as much Markdown as the guide uses.</summary>
sealed class GuidePage : Page
{
    static readonly Regex HeadingLine = new(@"^(#{1,4}) (.+)$");
    static readonly Regex ListLine = new(@"^(-|\d+\.) (.+)$");
    static readonly Regex InlineToken = new(@"`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|\[(?<text>[^\]]+)\]\((?<url>[^)]+)\)|<(?<url>https?://[^>]+)>");

    readonly Scroll scroll;
    readonly Column body;
    readonly List<NSView> parts = new();
    readonly Dictionary<string, (Prose Text, int Letter)> headings = new();
    // Text between two code blocks or tables is one piece, so more than a paragraph can be selected.
    NSMutableAttributedString words = new();
    readonly List<(string Name, int Letter)> newHeadings = new();
    bool built;

    public GuidePage()
    {
        parts.Add(new Flow(false,
            Ui.Button("Save guide", () => Save("Rocket Foundry modding guide.md", ModdingKit.SaveGuide, "Saved the guide to {0}")),
            Ui.Button("Save starter project", () =>
            {
                string? game = Shell.Game?.BuildDir;
                Save("MyMod starter.zip", path => ModdingKit.SaveStarter(path, game),
                    game != null ? "Saved the starter project to {0}" : "Saved to {0}. Put your game's folder in GameDir.props before you build.");
            })));
        body = new Column(14, parts.ToArray());
        scroll = new Scroll(body, 780);
    }

    public override NSView View => scroll;

    public override void Opened()
    {
        if (built) return;
        built = true;
        // The page has its own title.
        Blocks(ModdingKit.Guide.Replace("\r\n", "\n").Split('\n').Where(l => !l.StartsWith("# ")).ToArray());
        body.Set(parts.ToArray());
        scroll.Relayout();
    }

    static void Save(string name, Action<string> write, string done) => Ui.Later(() =>
    {
        var panel = NSSavePanel.SavePanel;
        panel.NameFieldStringValue = name;
        if (panel.RunModal() != (nint)(long)NSModalResponse.OK || panel.Url?.Path is not { } path) return;
        try
        {
            write(path);
            Shell.Toast(string.Format(done, path));
        }
        catch (Exception e)
        {
            Dialog.Info("Could not save " + name, e.Message);
        }
    });

    // ---- blocks ----

    void Blocks(string[] lines)
    {
        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];
            if (line.Trim().Length == 0) { i++; continue; }

            if (line.StartsWith("```"))
            {
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].StartsWith("```"); i++) code.Add(lines[i]);
                i++;
                Finish();
                parts.Add(new Card(new CodeBlock(string.Join("\n", code))));
            }
            else if (HeadingLine.Match(line) is { Success: true } heading)
            {
                string text = heading.Groups[2].Value;
                bool big = heading.Groups[1].Length <= 2;
                newHeadings.Add((Anchor(text.Replace("`", "")), (int)words.Length));
                Paragraph(Inlines(text, NSFont.SystemFontOfSize(big ? 20 : 15, NSFontWeight.Semibold)!), new NSMutableParagraphStyle { ParagraphSpacingBefore = big ? 20 : 10, ParagraphSpacing = big ? 9 : 6 });
                i++;
            }
            else if (IsTable(lines, i))
            {
                var rows = new List<string[]>();
                for (; i < lines.Length && lines[i].StartsWith('|'); i++) rows.Add(lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray());
                rows.RemoveAt(1);   // the |---| line
                Finish();
                parts.Add(new Card(Table(rows)));
            }
            else if (ListLine.IsMatch(line))
            {
                i = List(lines, i);
            }
            else
            {
                var text = new StringBuilder(line.Trim());
                for (i++; i < lines.Length && !StartsBlock(lines, i); i++) text.Append(' ').Append(lines[i].Trim());
                Paragraph(Inlines(text.ToString()), new NSMutableParagraphStyle { ParagraphSpacing = 10 });
            }
        }
        Finish();
    }

    static bool IsTable(string[] lines, int i) => lines[i].StartsWith('|') && i + 1 < lines.Length && lines[i + 1].StartsWith("|-");

    static bool StartsBlock(string[] lines, int i) =>
        lines[i].Trim().Length == 0 || lines[i].StartsWith("```") || HeadingLine.IsMatch(lines[i]) || ListLine.IsMatch(lines[i]) || IsTable(lines, i);

    /// <summary>The same names GitHub gives headings.</summary>
    static string Anchor(string text) => Regex.Replace(text.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

    int List(string[] lines, int i)
    {
        bool numbered = char.IsDigit(lines[i][0]);
        const float Indent = 28;
        for (int number = 1; i < lines.Length && ListLine.Match(lines[i]) is { Success: true } item && char.IsDigit(lines[i][0]) == numbered; number++)
        {
            var text = new StringBuilder(item.Groups[2].Value);
            for (i++; i < lines.Length && lines[i].StartsWith("  ") && lines[i].Trim().Length > 0; i++) text.Append(' ').Append(lines[i].Trim());
            string content = text.ToString();
            string mark = numbered ? number + "." : "•";
            if (content.StartsWith("[ ] ")) (mark, content) = ("☐", content[4..]);
            bool last = i >= lines.Length || !ListLine.IsMatch(lines[i]);
            var all = Piece(mark + "\t", Ui.Font, NSColor.SecondaryLabel);
            all.Append(Inlines(content));
            Paragraph(all, new NSMutableParagraphStyle
            {
                FirstLineHeadIndent = 8,
                HeadIndent = Indent,
                TabStops = new[] { new NSTextTab(NSTextAlignment.Left, Indent, new NSDictionary()) },
                ParagraphSpacing = last ? 10 : 5,
            });
        }
        return i;
    }

    void Paragraph(NSMutableAttributedString text, NSParagraphStyle style)
    {
        text.Append(Piece("\n", Ui.Font, NSColor.Label));
        text.AddAttributes(new NSStringAttributes { ParagraphStyle = style }, new NSRange(0, text.Length));
        words.Append(text);
    }

    /// <summary>Puts the text so far on the page.</summary>
    void Finish()
    {
        if (words.Length == 0) return;
        words.DeleteRange(new NSRange(words.Length - 1, 1));   // the last line break would make an empty line
        var text = Text(words);
        foreach (var (name, letter) in newHeadings) headings.TryAdd(name, (text, letter));
        newHeadings.Clear();
        parts.Add(text);
        words = new NSMutableAttributedString();
    }

    TableBlock Table(List<string[]> rows)
    {
        int columns = rows.Max(r => r.Length);
        var weights = Enumerable.Range(0, columns).Select(c => (double)Math.Clamp(rows.Max(r => c < r.Length ? r[c].Length : 0), 12, 60)).ToArray();
        return new TableBlock(rows.Select((row, r) => row.Select(cell => Text(Inlines(cell, r == 0 ? Ui.Bold : null))).ToArray()).ToList(), weights);
    }

    // ---- text ----

    Prose Text(NSAttributedString text)
    {
        var prose = new Prose();
        prose.Say(text);
        prose.LinkClicked = (_, link, _) =>
        {
            string to = link is NSUrl url ? url.AbsoluteString ?? "" : link.ToString() ?? "";
            Ui.Later(() =>
            {
                if (!to.StartsWith('#')) Ui.Open(to);
                else if (headings.TryGetValue(to[1..], out var heading)) scroll.ScrollTo(scroll.Find(heading.Text, heading.Text.PlaceOf(heading.Letter)) - 14);
            });
            return true;
        };
        return prose;
    }

    static NSMutableAttributedString Piece(string text, NSFont font, NSColor colour) => new(new NSAttributedString(text, new NSStringAttributes { Font = font, ForegroundColor = colour }));

    static NSMutableAttributedString Inlines(string text, NSFont? font = null)
    {
        font ??= Ui.Font;
        var all = new NSMutableAttributedString();
        int at = 0;
        foreach (Match m in InlineToken.Matches(text))
        {
            all.Append(Piece(text[at..m.Index], font, NSColor.Label));
            at = m.Index + m.Length;
            if (m.Groups["code"].Success) all.Append(Piece(m.Groups["code"].Value, NSFont.MonospacedSystemFont(font.PointSize - 1, NSFontWeight.Regular)!, NSColor.Label));
            else if (m.Groups["bold"].Success) all.Append(Inlines(m.Groups["bold"].Value, NSFont.BoldSystemFontOfSize(font.PointSize)));
            else
            {
                string url = m.Groups["url"].Value;
                var link = m.Groups["text"].Success ? Inlines(m.Groups["text"].Value, font) : Piece(url, font, NSColor.Label);
                var whole = new NSRange(0, link.Length);
                link.AddAttributes(NSUrl.FromString(url) is { } address && !url.StartsWith('#')
                    ? new NSStringAttributes { LinkUrl = address } : new NSStringAttributes { LinkString = new NSString(url) }, whole);
                all.Append(link);
            }
        }
        all.Append(Piece(text[at..], font, NSColor.Label));
        return all;
    }
}

/// <summary>Code, with a button that copies it.</summary>
sealed class CodeBlock : Block
{
    const double Side = 14, Edge = 11, Corner = 28;
    readonly Prose text = new();
    readonly NSButton copy;

    public CodeBlock(string code)
    {
        // A line that is too long goes on a bit further to the right, so it doesn't look like the next one.
        text.Say(new NSAttributedString(code, new NSStringAttributes
        {
            Font = NSFont.MonospacedSystemFont(12, NSFontWeight.Regular),
            ForegroundColor = NSColor.Label,
            ParagraphStyle = new NSMutableParagraphStyle { HeadIndent = 28, LineSpacing = 1 },
        }));
        copy = NSButton.CreateButton(Ui.Image("doc.on.doc", "Copy")!, () => Ui.Safely(() =>
        {
            NSPasteboard.GeneralPasteboard.ClearContents();
            NSPasteboard.GeneralPasteboard.SetStringForType(code, NSPasteboardType.String.GetConstant()!);
            Shell.Toast("Copied.");
        }));
        copy.Bordered = false;
        copy.ContentTintColor = NSColor.SecondaryLabel;
        copy.ToolTip = "Copy";
        copy.Called("Copy");
        AddSubview(text);
        AddSubview(copy);
    }

    static double Wide(double width) => width - 2 * Side - Corner;
    public override double HeightFor(double width) => Math.Max(40, text.HeightFor(Wide(width)) + 2 * Edge);

    protected override void Arrange(double width, double height)
    {
        text.Frame = new CGRect(Side, Edge, Wide(width), text.HeightFor(Wide(width)));
        copy.Frame = new CGRect(width - Corner - 8, 8, Corner, 24);
    }
}

/// <summary>A table. Wide columns get more of the width, and everything wraps.</summary>
sealed class TableBlock : Block
{
    const double Side = 14, Edge = 8, Gap = 16;
    readonly List<Prose[]> rows;
    readonly double[] weights;
    readonly List<double> lines = new();

    public TableBlock(List<Prose[]> rows, double[] weights)
    {
        (this.rows, this.weights) = (rows, weights);
        foreach (var cell in rows.SelectMany(r => r)) AddSubview(cell);
    }

    double Wide(int column, double width) => Math.Floor((width - 2 * Side - (weights.Length - 1) * Gap) * weights[column] / weights.Sum());
    double Tall(Prose[] row, double width) => row.Select((cell, c) => cell.HeightFor(Wide(c, width))).Max() + 2 * Edge;

    public override double HeightFor(double width) => rows.Sum(r => Tall(r, width));

    protected override void Arrange(double width, double height)
    {
        lines.Clear();
        double y = 0;
        foreach (var row in rows)
        {
            if (y > 0) lines.Add(y);
            double x = Side;
            for (int c = 0; c < row.Length; c++)
            {
                double wide = Wide(c, width);
                row[c].Frame = new CGRect(x, y + Edge, wide, row[c].HeightFor(wide));
                x += wide + Gap;
            }
            y += Tall(row, width);
        }
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        NSColor.Separator.Set();
        double thin = 1 / Math.Max(1, (double)(Window?.BackingScaleFactor ?? 1));
        foreach (double y in lines) NSBezierPath.FillRect(new CGRect(Side, y, Bounds.Width - 2 * Side, thin));
    }
}
