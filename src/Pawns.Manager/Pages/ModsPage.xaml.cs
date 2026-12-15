// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

public partial class ModsPage : UserControl
{
    List<ModItem> items = new();
    Action? bannerAction;

    public ModsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        var problems = new List<string>();
        try
        {
            items = ModItem.Build(Shell.Game, problems);
        }
        catch (Exception e)
        {
            items = new List<ModItem>();
            problems.Add(e.Message);
        }

        int code = items.Count(i => i.HasCode);
        FilterAll.Content = $"All ({items.Count})";
        FilterCode.Content = $"Code mods ({code})";
        FilterGame.Content = $"Game mods ({items.Count - code})";
        ApplyFilter();
        UpdateBanner(problems);
    }

    void ApplyFilter()
    {
        IEnumerable<ModItem> shown = items;
        if (FilterCode.IsChecked == true) shown = items.Where(i => i.HasCode);
        else if (FilterGame.IsChecked == true) shown = items.Where(i => !i.HasCode);
        var list = shown.ToList();
        Rows.ItemsSource = list;
        Empty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = items.Count == 0
            ? "You don't have any mods yet. Drop a .spacemod file on this window, use Add mod file, or make one in the game's mod creator."
            : "You don't have any mods of this kind.";
    }

    void UpdateBanner(List<string> problems)
    {
        bannerAction = null;
        bool codeMods = items.Any(i => i.HasCode);
        switch (Shell.Loader)
        {
            case LoaderState.NoGame when Shell.Searching:
                Show(Tone.Neutral, "Looking for Rocket Foundry…",
                    "This takes a few seconds. You can also choose the game's folder yourself.", "Choose folder", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NoGame:
                Show(Tone.Bad, "Rocket Foundry wasn't found",
                    "Choose the game's folder (the one with RocketFoundry.exe) to manage the loader.", "Choose folder", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NotInstalled:
                Show(Tone.Warn, "Pawns Mod Loader isn't in the game yet",
                    "Install it to run code mods. Game mods work either way.", "Install into game", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.RemovedByUpdate:
                Show(Tone.Warn, "A game update switched the loader off",
                    "Updating Rocket Foundry takes the loader out. Switch it back on to run your code mods again; the ones you allowed stay allowed.", "Switch back on", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Outdated:
                Show(Tone.Warn, "A newer loader is ready",
                    "This manager has a newer version of the loader than the one in the game.", "Update loader", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Off when codeMods:
                Show(Tone.Neutral, "The loader is switched off",
                    "The game is running unmodified. Your code mods won't run until you switch it back on.", "Switch on", () => Shell.SwitchLoaderOn());
                return;
        }
        if (codeMods && Shell.Loader == LoaderState.On && ShowCrash()) return;
        if (problems.Count > 0)
        {
            Show(Tone.Warn, "Some mods could not be read",
                string.Join("\n", problems.Take(2)) + (problems.Count > 2 ? $"\n(and {problems.Count - 2} more)" : ""), null, null);
            return;
        }
        Banner.Visibility = Visibility.Collapsed;
    }

    /// <summary>The last start crashed, or this one is the safe start after a crash.</summary>
    bool ShowCrash()
    {
        var game = Shell.Game!;
        bool crashed = game.CrashedWhileStarting;
        var status = game.ReadStatus();
        bool safe = !crashed && status is { SafeMode: true } && game.IsLive(status);
        if (!crashed && !safe) return false;

        string? id = crashed ? game.CrashedIn : status!.SafeModeMod;
        ModItem? culprit = items.FirstOrDefault(i => i.Id == id && i.Enabled);
        string title = culprit == null ? "The game crashed while starting" : $"The game crashed while loading {culprit.Name}";
        string text = crashed
            ? "The next start leaves code mods out, so you can get into the game. After that they run again."
            : "This start left code mods out. They run again the next time the game starts.";
        Show(Tone.Warn, title,
            text + (culprit == null ? " Switch off the mod you added last if it keeps happening." : $" Switch {culprit.Name} off if it keeps happening."),
            culprit == null ? null : "Switch it off", culprit == null ? null : () =>
            {
                game.ForgetCrash();   // the cause is off, so the others can run
                Shell.SetEnabled(culprit, false);
            });
        return true;
    }

    void Show(Tone tone, string title, string text, string? button, Action? action)
    {
        Banner.Visibility = Visibility.Visible;
        BannerGlyph.Foreground = ToneBrush.For(tone);
        BannerTitle.Text = title;
        BannerText.Text = text;
        BannerButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
        BannerButton.Content = button;
        bannerAction = action;
    }

    void OnBannerAction(object sender, RoutedEventArgs e) => bannerAction?.Invoke();

    void OnFilter(object sender, RoutedEventArgs e)
    {
        if (Rows != null) ApplyFilter();
    }

    void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    void OnOpenMods(object sender, RoutedEventArgs e) =>
        Shell.OpenFolder(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot);

    void OnAdd(object sender, RoutedEventArgs e) => Shell.ChooseModFiles();

    void OnApprove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ModItem item) Shell.Approve(item.Package);
    }

    void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: ModItem item } box) Shell.SetEnabled(item, box.IsChecked == true);
    }

    void OnMore(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModItem item } button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        if (item.HasCode)
        {
            menu.Items.Add(Item(item.NeedsApproval ? "Review and allow code…" : "Review code permission…", () => Shell.Approve(item.Package)));
        }
        if (item.HasError)
            menu.Items.Add(Item("Show error…", () => Dialog.Info($"{item.Name} failed to load", item.Error!)));
        menu.Items.Add(Item("Open folder", () => Shell.OpenFolder(item.Package.Directory)));
        menu.Items.Add(Item("Uninstall…", () => Shell.Uninstall(item)));
        menu.IsOpen = true;
    }

    static MenuItem Item(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }
}

public sealed class ToneBrush : IValueConverter
{
    public static Brush For(Tone tone) => (Brush)Application.Current.FindResource(tone switch
    {
        Tone.Good => "GoodBrush",
        Tone.Warn => "WarnBrush",
        Tone.Bad => "BadBrush",
        _ => "SubTextBrush",
    });

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => For(value is Tone t ? t : Tone.Neutral);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NotVisible : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
