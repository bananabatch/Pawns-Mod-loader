// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Pawns.Manager.Services;

/// <summary>
/// Turns Markdown into a FlowDocument in the manager's colours. Knows what the modding guide uses: headings,
/// paragraphs, lists, task lists, tables, code blocks, bold, inline code and links.
/// </summary>
public sealed class MarkdownView
{
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    static readonly Regex HeadingLine = new(@"^(#{1,4}) (.+)$");
    static readonly Regex ListLine = new(@"^(-|\d+\.) (.+)$");
    static readonly Regex InlineToken = new(@"`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|\[(?<text>[^\]]+)\]\((?<url>[^)]+)\)|<(?<url>https?://[^>]+)>");

    /// <summary>A heading, where it sits in the document, and the name links to it use.</summary>
    public sealed record Heading(int Level, string Text, string Anchor, Block Block);

    public FlowDocument Document { get; }
    public List<Heading> Headings { get; } = new();

    readonly Action<string> openLink;

    MarkdownView(Action<string> openLink)
    {
        this.openLink = openLink;
        Document = new FlowDocument { PagePadding = new Thickness(0, 0, 14, 40), FontSize = 13.5, LineHeight = 21, TextAlignment = TextAlignment.Left };
        Document.SetResourceReference(FlowDocument.FontFamilyProperty, "UiFont");
        Document.SetResourceReference(FlowDocument.ForegroundProperty, "SubTextBrush");
    }

    /// <param name="openLink">Called with a web address, or with "#anchor" for a heading of this document.</param>
    public static MarkdownView Render(string markdown, Action<string> openLink)
    {
        var view = new MarkdownView(openLink);
        view.Blocks(markdown.Replace("\r\n", "\n").Split('\n'));
        return view;
    }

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
                Document.Blocks.Add(CodeBlock(string.Join("\n", code)));
            }
            else if (HeadingLine.Match(line) is { Success: true } heading)
            {
                AddHeading(heading.Groups[1].Length, heading.Groups[2].Value);
                i++;
            }
            else if (IsTable(lines, i))
            {
                var rows = new List<string[]>();
                for (; i < lines.Length && lines[i].StartsWith('|'); i++) rows.Add(Cells(lines[i]));
                rows.RemoveAt(1);   // the |---| line
                Document.Blocks.Add(TableBlock(rows));
            }
            else if (ListLine.IsMatch(line))
            {
                i = AddList(lines, i);
            }
            else
            {
                var text = new StringBuilder(line.Trim());
                for (i++; i < lines.Length && !StartsBlock(lines, i); i++) text.Append(' ').Append(lines[i].Trim());
                Document.Blocks.Add(Text(text.ToString(), new Thickness(0, 0, 0, 12)));
            }
        }
    }

    static bool IsTable(string[] lines, int i) =>
        lines[i].StartsWith('|') && i + 1 < lines.Length && lines[i + 1].StartsWith("|-");

    static bool StartsBlock(string[] lines, int i) =>
        lines[i].Trim().Length == 0 || lines[i].StartsWith("```") || HeadingLine.IsMatch(lines[i]) || ListLine.IsMatch(lines[i]) || IsTable(lines, i);

    void AddHeading(int level, string text)
    {
        var p = new Paragraph
        {
            FontSize = level switch { 1 => 22, 2 => 19, _ => 15 },
            FontWeight = FontWeights.SemiBold,
            LineHeight = level <= 2 ? 27 : 21,
            Margin = level <= 2 ? new Thickness(0, Headings.Count == 0 ? 0 : 26, 0, 10) : new Thickness(0, 12, 0, 7),
            KeepWithNext = true,
        };
        p.SetResourceReference(TextElement.FontFamilyProperty, "DisplayFont");
        p.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        Inlines(p.Inlines, text);
        Document.Blocks.Add(p);
        string plain = text.Replace("`", "");
        Headings.Add(new Heading(level, plain, Anchor(plain), p));
    }

    /// <summary>The same names GitHub gives headings.</summary>
    static string Anchor(string text) => Regex.Replace(text.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

    int AddList(string[] lines, int i)
    {
        bool numbered = char.IsDigit(lines[i][0]);
        var list = new List
        {
            MarkerStyle = numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(numbered ? 24 : 20, 0, 0, 0),
        };
        while (i < lines.Length && ListLine.Match(lines[i]) is { Success: true } item && char.IsDigit(lines[i][0]) == numbered)
        {
            var text = new StringBuilder(item.Groups[2].Value);
            for (i++; i < lines.Length && lines[i].StartsWith("  ") && lines[i].Trim().Length > 0; i++) text.Append(' ').Append(lines[i].Trim());
            string content = text.ToString();
            if (content.StartsWith("[ ] "))
            {
                list.MarkerStyle = TextMarkerStyle.Box;
                content = content[4..];
            }
            list.ListItems.Add(new ListItem(Text(content, new Thickness(0, 0, 0, 5))));
        }
        Document.Blocks.Add(list);
        return i;
    }

    Paragraph Text(string text, Thickness margin)
    {
        var p = new Paragraph { Margin = margin };
        Inlines(p.Inlines, text);
        return p;
    }

    // ---- tables ----

    static string[] Cells(string row) => row.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    Table TableBlock(List<string[]> rows)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 16), BorderThickness = new Thickness(1, 1, 1, 0) };
        table.SetResourceReference(Block.BorderBrushProperty, "LineBrush");
        for (int c = 0; c < rows[0].Length; c++)
        {
            // Wider columns for longer text, without starving the short ones.
            double longest = rows.Max(r => c < r.Length ? r[c].Length : 0);
            table.Columns.Add(new TableColumn { Width = new GridLength(Math.Sqrt(Math.Clamp(longest, 12, 120)), GridUnitType.Star) });
        }
        var group = new TableRowGroup();
        for (int r = 0; r < rows.Count; r++)
        {
            var row = new TableRow();
            if (r == 0) row.SetResourceReference(TextElement.BackgroundProperty, "HoverBg");
            foreach (string cell in rows[r])
            {
                var p = Text(cell, new Thickness(0));
                p.FontSize = 12.5;
                p.LineHeight = 18;
                if (r == 0)
                {
                    p.FontWeight = FontWeights.SemiBold;
                    p.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                }
                var box = new TableCell(p) { Padding = new Thickness(10, 6, 10, 7), BorderThickness = new Thickness(0, 0, 0, 1) };
                box.SetResourceReference(TableCell.BorderBrushProperty, "LineBrush");
                row.Cells.Add(box);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    // ---- code ----

    static Block CodeBlock(string code)
    {
        var text = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            FontFamily = Mono,
            FontSize = 12.5,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        text.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        text.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "AccentBrush");
        // Let the page scroll when the mouse is over code.
        text.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            (VisualTreeHelper.GetParent(text) as UIElement)?.RaiseEvent(
                new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = text });
        };

        var copy = new Button
        {
            Content = "Copy",
            FontSize = 11.5,
            Padding = new Thickness(10, 3, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, -4, -4, 0),
        };
        copy.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(code.Replace("\n", Environment.NewLine));
                Shell.Toast("Copied.");
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Shell.Toast("Another program is using the clipboard. Try again.");
            }
        };

        // The button sits over the code's corner, so long lines get the full width.
        var grid = new Grid();
        grid.Children.Add(text);
        grid.Children.Add(copy);
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(14, 11, 12, 12), Child = grid };
        frame.SetResourceReference(Border.BackgroundProperty, "SidebarBg");
        frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return new BlockUIContainer(frame) { Margin = new Thickness(0, 0, 0, 14) };
    }

    // ---- text ----

    void Inlines(InlineCollection into, string text)
    {
        int at = 0;
        foreach (Match m in InlineToken.Matches(text))
        {
            if (m.Index > at) into.Add(new Run(text[at..m.Index]));
            at = m.Index + m.Length;
            if (m.Groups["code"].Success)
            {
                var run = new Run(m.Groups["code"].Value) { FontFamily = Mono, FontSize = 12.5 };
                run.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                run.SetResourceReference(TextElement.BackgroundProperty, "HoverBg");
                into.Add(run);
            }
            else if (m.Groups["bold"].Success)
            {
                var span = new Span { FontWeight = FontWeights.SemiBold };
                span.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                Inlines(span.Inlines, m.Groups["bold"].Value);
                into.Add(span);
            }
            else
            {
                string url = m.Groups["url"].Value;
                var link = new Hyperlink { Cursor = Cursors.Hand, ToolTip = url.StartsWith('#') ? null : url };
                link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
                Inlines(link.Inlines, m.Groups["text"].Success ? m.Groups["text"].Value : url);
                link.Click += (_, _) => openLink(url);
                into.Add(link);
            }
        }
        if (at < text.Length) into.Add(new Run(text[at..]));
    }
}
