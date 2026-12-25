// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>The modding guide, readable here, with the guide and a starter project to save. Knows as much Markdown as the guide uses.</summary>
sealed class GuidePage : Page
{
    static readonly Regex HeadingLine = new(@"^(#{1,4}) (.+)$");
    static readonly Regex ListLine = new(@"^(-|\d+\.) (.+)$");
    static readonly Regex InlineToken = new(@"`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|\[(?<text>[^\]]+)\]\((?<url>[^)]+)\)|<(?<url>https?://[^>]+)>");

    readonly Box body = Box.New(Orientation.Vertical, 12);
    readonly ScrolledWindow scroll;
    readonly Dictionary<string, Widget> headings = new();
    bool built;

    public GuidePage()
    {
        var buttons = Adw.WrapBox.New();
        buttons.ChildSpacing = buttons.LineSpacing = 8;
        buttons.Append(Ui.Button("Save guide", () => Save("Rocket Foundry modding guide.md", ModdingKit.SaveGuide, "Saved the guide to {0}")));
        buttons.Append(Ui.Button("Save starter project", () =>
        {
            string? game = Shell.Game?.BuildDir;
            Save("MyMod starter.zip", path => ModdingKit.SaveStarter(path, game),
                game != null ? "Saved the starter project to {0}" : "Saved to {0}. Put your game's folder in GameDir.props before you build.");
        }));
        body.Append(buttons);
        scroll = Ui.Scroll(body, 780);
        Widget = scroll;
    }

    public override Widget Widget { get; }

    public override void Opened()
    {
        if (built) return;
        built = true;
        // The page has its own title.
        Blocks(ModdingKit.Guide.Replace("\r\n", "\n").Split('\n').Where(l => !l.StartsWith("# ")).ToArray());
    }

    static void Save(string name, Action<string> write, string done) => _ = Ui.Try(async () =>
    {
        var dialog = FileDialog.New();
        dialog.InitialName = name;
        if ((await dialog.SaveAsync(Shell.Window!.Widget))?.GetPath() is not { } path) return;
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
                body.Append(Code(string.Join("\n", code)));
            }
            else if (HeadingLine.Match(line) is { Success: true } heading)
            {
                string text = heading.Groups[2].Value;
                var label = Markup(text, heading.Groups[1].Length <= 2 ? "title-2" : "title-4");
                label.MarginTop = heading.Groups[1].Length <= 2 ? 18 : 6;
                headings.TryAdd(Anchor(text.Replace("`", "")), label);
                body.Append(label);
                i++;
            }
            else if (IsTable(lines, i))
            {
                var rows = new List<string[]>();
                for (; i < lines.Length && lines[i].StartsWith('|'); i++) rows.Add(lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray());
                rows.RemoveAt(1);   // the |---| line
                body.Append(Table(rows));
            }
            else if (ListLine.IsMatch(line))
            {
                i = List(lines, i);
            }
            else
            {
                var text = new StringBuilder(line.Trim());
                for (i++; i < lines.Length && !StartsBlock(lines, i); i++) text.Append(' ').Append(lines[i].Trim());
                body.Append(Markup(text.ToString()));
            }
        }
    }

    static bool IsTable(string[] lines, int i) => lines[i].StartsWith('|') && i + 1 < lines.Length && lines[i + 1].StartsWith("|-");

    static bool StartsBlock(string[] lines, int i) =>
        lines[i].Trim().Length == 0 || lines[i].StartsWith("```") || HeadingLine.IsMatch(lines[i]) || ListLine.IsMatch(lines[i]) || IsTable(lines, i);

    /// <summary>The same names GitHub gives headings.</summary>
    static string Anchor(string text) => Regex.Replace(text.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

    int List(string[] lines, int i)
    {
        bool numbered = char.IsDigit(lines[i][0]);
        var list = Box.New(Orientation.Vertical, 6);
        for (int number = 1; i < lines.Length && ListLine.Match(lines[i]) is { Success: true } item && char.IsDigit(lines[i][0]) == numbered; number++)
        {
            var text = new StringBuilder(item.Groups[2].Value);
            for (i++; i < lines.Length && lines[i].StartsWith("  ") && lines[i].Trim().Length > 0; i++) text.Append(' ').Append(lines[i].Trim());
            string content = text.ToString();
            string mark = numbered ? number + "." : "•";
            if (content.StartsWith("[ ] ")) (mark, content) = ("☐", content[4..]);
            var row = Box.New(Orientation.Horizontal, 10);
            var sign = Label.New(mark);
            sign.Valign = Align.Start;
            sign.AddCssClass("dim-label");
            var words = Markup(content);
            words.Hexpand = true;
            row.MarginStart = 8;
            row.Append(sign);
            row.Append(words);
            list.Append(row);
        }
        body.Append(list);
        return i;
    }

    Widget Table(List<string[]> rows)
    {
        var grid = Grid.New();
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                var cell = r == 0 ? Markup(rows[r][c], "heading", "guide-cell") : Markup(rows[r][c], "guide-cell");
                cell.Hexpand = c == rows[r].Length - 1;
                cell.Valign = Align.Start;
                cell.WidthChars = Math.Clamp(rows.Max(row => c < row.Length ? row[c].Length : 0) / 2, 8, 22);
                grid.Attach(cell, c, r, 1, 1);
            }
        }
        var frame = Frame.New(null);
        frame.Child = Sideways(grid);
        return frame;
    }

    /// <summary>Scrolls sideways when the window is too narrow for it.</summary>
    static ScrolledWindow Sideways(Widget content)
    {
        var sideways = ScrolledWindow.New();
        sideways.VscrollbarPolicy = PolicyType.Never;
        sideways.Child = content;
        return sideways;
    }

    static Widget Code(string code)
    {
        var text = Label.New(code);
        text.Xalign = 0;
        text.Selectable = true;
        text.AddCssClass("monospace");
        text.AddCssClass("guide-code");
        var copy = Ui.IconButton("edit-copy-symbolic", "Copy", () =>
        {
            Gdk.Display.GetDefault()!.GetClipboard().SetText(code);
            Shell.Toast("Copied.");
        });
        copy.AddCssClass("flat");
        copy.Halign = Align.End;
        copy.Valign = Align.Start;
        copy.MarginTop = copy.MarginEnd = 4;
        var both = Overlay.New();
        both.Child = Sideways(text);
        both.AddOverlay(copy);
        var frame = Frame.New(null);
        frame.AddCssClass("card");
        frame.Child = both;
        return frame;
    }

    // ---- text ----

    Label Markup(string text, params string[] styles)
    {
        var label = Ui.Text("", styles);
        label.SetMarkup(Inlines(text));
        label.OnActivateLink += (_, e) =>
        {
            if (!e.Uri.StartsWith('#')) return false;   // the desktop opens web addresses
            if (headings.TryGetValue(e.Uri[1..], out var heading)) ScrollTo(heading);
            return true;
        };
        return label;
    }

    void ScrollTo(Widget heading)
    {
        if (heading.TranslateCoordinates(body, 0, 0, out _, out double y)) scroll.Vadjustment!.Value = y + 12;
    }

    static string Inlines(string text)
    {
        var markup = new StringBuilder();
        int at = 0;
        foreach (Match m in InlineToken.Matches(text))
        {
            markup.Append(Ui.Plain(text[at..m.Index]));
            at = m.Index + m.Length;
            if (m.Groups["code"].Success) markup.Append("<tt>").Append(Ui.Plain(m.Groups["code"].Value)).Append("</tt>");
            else if (m.Groups["bold"].Success) markup.Append("<b>").Append(Inlines(m.Groups["bold"].Value)).Append("</b>");
            else
            {
                string url = m.Groups["url"].Value;
                markup.Append($"<a href=\"{Ui.Plain(url)}\">").Append(m.Groups["text"].Success ? Inlines(m.Groups["text"].Value) : Ui.Plain(url)).Append("</a>");
            }
        }
        return markup.Append(Ui.Plain(text[at..])).ToString();
    }
}
