// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pawns.Manager.Pages;
using Pawns.Manager.Services;

namespace Pawns.Manager;

public partial class MainWindow : Window
{
    const double SidebarWidth = 220, SidebarIcons = 48;

    readonly HomePage home = new();
    readonly ModsPage mods = new();
    readonly MarketPage market = new();
    readonly HangarPage hangar = new();
    readonly GuidePage guide = new();
    readonly SettingsPage settings = new();
    readonly AboutPage about = new();
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(1.5) };
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(7) };

    bool lastRunning, launching;
    LoaderState lastLoader = (LoaderState)(-1);
    DateTime lastStatusWrite;

    public MainWindow()
    {
        InitializeComponent();
        Open(home, "Welcome to Pawns Mod Loader!");
        ShowSidebar();

        Shell.Changed += () => Dispatcher.BeginInvoke(UpdateStatus);
        poll.Tick += (_, _) => Poll();
        toastTimer.Tick += (_, _) => { Toast.Text = ""; toastTimer.Stop(); };
        Loaded += (_, _) => { UpdateStatus(); poll.Start(); };
        StateChanged += (_, _) => MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        Drop += OnDrop;
    }

    public void ShowToast(string message)
    {
        Toast.Text = message;
        Toast.ToolTip = message;
        toastTimer.Stop();
        toastTimer.Start();
    }

    void Open(UserControl page, string title)
    {
        PageHost.Content = page;
        PageTitle.Text = title;
    }

    void OnNav(object sender, RoutedEventArgs e)
    {
        if (PageHost == null) return;
        if (sender == NavHome) { Open(home, "Welcome to Pawns Mod Loader!"); home.Refresh(); }
        else if (sender == NavMods) { Open(mods, "Mods"); mods.Refresh(); }
        else if (sender == NavMarket) Open(market, "Mod Marketplace");
        else if (sender == NavHangar) Open(hangar, "Community Hangar");
        else if (sender == NavGuide) Open(guide, "Modding guide");
        else if (sender == NavSettings) { Open(settings, "Settings"); settings.Refresh(); }
        else if (sender == NavAbout) Open(about, "About");
    }

    public void ShowMods() => NavMods.IsChecked = true;
    public void ShowMarket() => NavMarket.IsChecked = true;
    public void ShowGuide() => NavGuide.IsChecked = true;
    public void ShowSettings() => NavSettings.IsChecked = true;

    void OnMenu(object sender, RoutedEventArgs e)
    {
        Shell.Settings.SidebarCollapsed = !Shell.Settings.SidebarCollapsed;
        Shell.Settings.Save();
        ShowSidebar();
    }

    /// <summary>With only icons showing, each row says its name when pointed at.</summary>
    void ShowSidebar()
    {
        bool icons = Shell.Settings.SidebarCollapsed;
        SidebarColumn.Width = new GridLength(icons ? SidebarIcons : SidebarWidth);
        foreach (var row in new[] { NavHome, NavMods, NavMarket, NavHangar, NavGuide, NavSettings, NavAbout })
            row.ToolTip = icons ? row.Content : null;
        GameRow.ToolTip = icons ? GameText.Text : null;
        LoaderRow.ToolTip = icons ? LoaderText.Text : null;
    }

    /// <summary>Picks up changes made outside the manager: the game starting or stopping, the loader writing its status.</summary>
    void Poll()
    {
        var game = Shell.Game;
        bool running = game?.IsRunning ?? false;
        var loader = Shell.Loader;
        DateTime statusWrite = DateTime.MinValue;
        if (game != null)
        {
            try { statusWrite = File.GetLastWriteTimeUtc(Pawns.Shared.LoaderFiles.Status(game.Injector.LoaderDir)); } catch { }
        }

        if (running != lastRunning || loader != lastLoader || statusWrite != lastStatusWrite)
        {
            lastRunning = running;
            lastLoader = loader;
            lastStatusWrite = statusWrite;
            Shell.NotifyChanged();
        }
    }

    void UpdateStatus()
    {
        var game = Shell.Game;
        bool running = game?.IsRunning ?? false;
        lastRunning = running;
        lastLoader = Shell.Loader;

        const string Tick = "\uE73E", Warning = "\uE7BA";
        (string text, bool good) = Shell.Loader switch
        {
            LoaderState.On => ("Loader on", true),
            LoaderState.Outdated => ("Loader update ready", false),
            LoaderState.Off => ("Loader off", false),
            LoaderState.RemovedByUpdate => ("Loader needs a re-inject", false),
            LoaderState.NotInstalled => ("Loader not installed", false),
            LoaderState.NoGame when Shell.Searching => ("Looking for the game", false),
            _ => ("Loader has no game", false),
        };
        LoaderText.Text = text;
        LoaderGlyph.Text = good ? Tick : Warning;
        LoaderGlyph.Foreground = (Brush)FindResource(good ? "GoodBrush" : "WarnBrush");

        GameText.Text = game == null ? Shell.Searching ? "Looking for the game" : "Game not found" : running ? "Game running" : "Game not running";
        GameGlyph.Text = running ? Tick : Warning;
        GameGlyph.Foreground = (Brush)FindResource(running ? "GoodBrush" : "WarnBrush");
        ShowSidebar();

        LaunchButton.IsEnabled = game != null && !running && !launching;
        KillButton.IsEnabled = running;
        ModCreatorButton.IsEnabled = game != null;

        if (PageHost.Content == home) home.Refresh();
        else if (PageHost.Content == mods) mods.Refresh();
        else if (PageHost.Content == settings) settings.Refresh();
    }

    async void OnLaunch(object sender, RoutedEventArgs e) => await Launch();

    /// <summary>Starts the game. The button stays off until it shows up, so a second click can't start it twice.</summary>
    public async Task Launch()
    {
        if (launching) return;
        launching = true;
        LaunchButton.IsEnabled = false;
        try { await Shell.LaunchGame(); }
        finally { launching = false; UpdateStatus(); }
    }

    async void OnModCreator(object sender, RoutedEventArgs e)
    {
        ModCreatorButton.IsEnabled = false;
        try { await Shell.OpenModCreator(); }
        finally { ModCreatorButton.IsEnabled = Shell.Game != null; }
    }

    void OnKill(object sender, RoutedEventArgs e) => Shell.KillGame();

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        foreach (string f in files.Where(Pawns.Install.ModFile.CanAdd))
            Shell.InstallModFile(f);
    }

    void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { OnMaximize(sender, e); return; }
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();
}
