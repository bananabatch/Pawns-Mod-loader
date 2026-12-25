// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>The modding guide, readable here, with the guide and a starter project to save.</summary>
public partial class GuidePage : UserControl
{
    readonly List<(MarkdownView.Heading Heading, RadioButton Link)> sections = new();
    MarkdownView? view;
    ScrollViewer? scroller;
    bool following;   // a section is being marked because of scrolling, not because it was clicked

    public GuidePage()
    {
        InitializeComponent();
        Loaded += (_, _) => Build();
    }

    void Build()
    {
        if (view != null) return;
        view = MarkdownView.Render(WithoutContents(ModdingKit.Guide), OpenLink);
        Reader.Document = view.Document;

        foreach (var heading in view.Headings.Where(h => h.Level == 2))
        {
            var link = new RadioButton { Content = heading.Text, Style = (Style)Resources["SectionLink"], GroupName = "GuideSections" };
            link.Checked += (_, _) => { if (!following) ScrollTo(heading); };
            link.Click += (_, _) => ScrollTo(heading);
            sections.Add((heading, link));
            Sections.Children.Add(link);
        }

        Reader.ApplyTemplate();
        scroller = Find<ScrollViewer>(Reader);
        if (scroller != null) scroller.ScrollChanged += (_, _) => MarkSection();
        MarkSection();
    }

    /// <summary>The page has its own title and list of sections, so the file's are left out here.</summary>
    static string WithoutContents(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        return string.Join("\n", lines.Where(l => !l.StartsWith("# ") && !l.StartsWith("- [") || l.StartsWith("- [ ]")));
    }

    // ---- moving around ----

    static double TopOf(MarkdownView.Heading heading) => heading.Block.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top;

    void ScrollTo(MarkdownView.Heading heading)
    {
        if (scroller == null) return;
        Reader.UpdateLayout();
        double top = TopOf(heading);
        if (double.IsFinite(top)) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top - 6);
    }

    void MarkSection()
    {
        if (sections.Count == 0 || scroller == null) return;
        var current = sections[0];
        foreach (var section in sections)
            if (TopOf(section.Heading) <= 60) current = section;
        if (scroller.ScrollableHeight > 0 && scroller.VerticalOffset >= scroller.ScrollableHeight - 1) current = sections[^1];
        following = true;
        current.Link.IsChecked = true;
        following = false;
    }

    void OpenLink(string url)
    {
        if (url.StartsWith('#'))
        {
            if (view!.Headings.Find(h => h.Anchor == url[1..]) is { } heading) ScrollTo(heading);
            return;
        }
        if (!url.StartsWith("https://", StringComparison.Ordinal)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Shell.Toast("Could not open the link: " + e.Message); }
    }

    static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // ---- downloads ----

    void OnSaveGuide(object sender, RoutedEventArgs e) =>
        Save("Rocket Foundry modding guide.md", "Markdown file|*.md", ModdingKit.SaveGuide, "Saved the guide to {0}");

    void OnSaveStarter(object sender, RoutedEventArgs e)
    {
        string? game = Shell.Game?.BuildDir;
        Save("MyMod starter.zip", "Zip file|*.zip", path => ModdingKit.SaveStarter(path, game),
            game != null ? "Saved the starter project to {0}" : "Saved to {0}. Put your game's folder in GameDir.props before you build.");
    }

    static void Save(string name, string filter, Action<string> write, string done)
    {
        var dialog = new SaveFileDialog { FileName = name, Filter = filter, AddExtension = true };
        if (dialog.ShowDialog(Shell.Window) != true) return;
        try
        {
            write(dialog.FileName);
            Shell.Toast(string.Format(done, dialog.FileName));
        }
        catch (Exception e)
        {
            Dialog.Info("Could not save " + Path.GetFileName(dialog.FileName), e.Message);
        }
    }
}
