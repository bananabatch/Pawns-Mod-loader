// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Gtk;
using Pawns.Manager.Pages;
using Pawns.Manager.Services;

namespace Pawns.Manager;

/// <summary>A page of the window. Buttons that belong to it go in the header bar while it is open.</summary>
public abstract class Page
{
    public abstract Widget Widget { get; }
    public virtual Widget[] HeaderButtons => Array.Empty<Widget>();
    public virtual void Refresh() { }
    /// <summary>Called each time the player opens the page.</summary>
    public virtual void Opened() => Refresh();
}

public sealed class MainWindow
{
    const string Style = """
        .sidebar-status { padding: 6px 14px; }
        .guide-code { padding: 12px; }
        .guide-cell { padding: 8px 12px; }
        """;

    readonly Adw.ApplicationWindow window;
    readonly Adw.ToastOverlay toasts = Adw.ToastOverlay.New();
    readonly Adw.NavigationSplitView split = Adw.NavigationSplitView.New();
    readonly Adw.NavigationPage content;
    readonly Stack stack = Stack.New();
    readonly ListBox menu = ListBox.New();
    readonly Adw.HeaderBar header = Adw.HeaderBar.New();
    readonly List<(Page Page, string Title, ListBoxRow Row)> pages = new();
    readonly List<Widget> headerButtons = new();

    readonly Label gameText = Label.New(""), loaderText = Label.New("");
    readonly Image gameIcon = Image.New(), loaderIcon = Image.New();
    readonly Button launchButton, killButton, creatorButton;

    Page? open;
    bool lastRunning, launching, updating;
    LoaderState lastLoader = (LoaderState)(-1);
    DateTime lastStatusWrite;

    public MainWindow(Adw.Application app)
    {
        window = Adw.ApplicationWindow.New(app);
        window.Title = "Pawns Mod Loader";
        window.IconName = App.Id;
        window.SetDefaultSize(1060, 720);
        window.SetSizeRequest(430, 320);

        var css = CssProvider.New();
        css.LoadFromString(Style);
        StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, css, 600);

        // ---- the sidebar
        menu.AddCssClass("navigation-sidebar");
        menu.SelectionMode = SelectionMode.Browse;
        menu.Vexpand = true;
        Add(new HomePage(), "Home", "go-home-symbolic");
        Add(new ModsPage(), "Mods", "application-x-addon-symbolic");
        Add(new MarketPage(), "Mod Marketplace", "folder-download-symbolic");
        Add(new HangarPage(), "Community Hangar", "network-workgroup-symbolic");
        Add(new GuidePage(), "Modding guide", "accessories-text-editor-symbolic");
        Add(new SettingsPage(), "Settings", "emblem-system-symbolic");
        menu.OnRowSelected += (_, e) => { if (e.Row != null) Open(e.Row.GetIndex()); };
        menu.OnRowActivated += (_, _) => split.ShowContent = true;

        var sideHeader = Adw.HeaderBar.New();
        sideHeader.PackEnd(Ui.IconButton("help-about-symbolic", "About Pawns Mod Loader", About));
        var status = Ui.Column(6, Line(loaderIcon, loaderText), Line(gameIcon, gameText));
        status.AddCssClass("sidebar-status");
        status.MarginBottom = 6;
        var side = Adw.ToolbarView.New();
        side.AddTopBar(sideHeader);
        side.Content = menu;
        side.AddBottomBar(status);
        split.Sidebar = Adw.NavigationPage.New(side, "Pawns Mod Loader");

        // ---- the page, with the game's buttons under it
        creatorButton = Ui.Button("Mod creator", () => _ = OpenModCreator());
        killButton = Ui.Button("Kill game", Shell.KillGame, "destructive-action");
        launchButton = Ui.Button("Launch game", () => _ = Launch(), "suggested-action");
        var buttons = Box.New(Orientation.Horizontal, 8);
        buttons.Halign = Align.End;
        buttons.MarginTop = buttons.MarginBottom = 10;
        buttons.MarginStart = buttons.MarginEnd = 12;
        buttons.Append(creatorButton);
        buttons.Append(killButton);
        buttons.Append(launchButton);

        var main = Adw.ToolbarView.New();
        main.AddTopBar(header);
        stack.Hhomogeneous = stack.Vhomogeneous = false;   // a wide page doesn't make the others wide
        toasts.Child = stack;   // messages appear above the buttons, not over them
        main.Content = toasts;
        main.AddBottomBar(buttons);
        main.BottomBarStyle = Adw.ToolbarStyle.RaisedBorder;
        content = Adw.NavigationPage.New(main, "Home");
        split.Content = content;
        split.MinSidebarWidth = 220;

        // In a narrow window the sidebar becomes a page of its own.
        var narrow = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 720sp"));
        narrow.OnApply += (_, _) => split.Collapsed = true;
        narrow.OnUnapply += (_, _) => split.Collapsed = false;
        window.AddBreakpoint(narrow);

        window.Content = split;

        var drop = DropTarget.New(Gdk.FileList.GetGType(), Gdk.DragAction.Copy);
        drop.OnDrop += (_, e) => { Shell.Dropped(e.Value); return true; };
        window.AddController(drop);

        Shell.Changed += UpdateSoon;
        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, 1500, () => { _ = Poll(); return true; });
        menu.SelectRow(pages[0].Row);
        split.ShowContent = true;
        Update();
    }

    public Gtk.Window Widget => window;
    public void Present() => window.Present();

    void Add(Page page, string title, string icon)
    {
        var line = Line(Image.NewFromIconName(icon), Label.New(title));
        line.Spacing = 12;
        var row = ListBoxRow.New();
        row.Child = line;
        menu.Append(row);
        stack.AddChild(page.Widget);
        pages.Add((page, title, row));
    }

    static Box Line(Image icon, Label text)
    {
        var line = Box.New(Orientation.Horizontal, 8);
        line.Append(icon);
        line.Append(text);
        return line;
    }

    void Open(int index)
    {
        var (page, title, _) = pages[index];
        open = page;
        stack.VisibleChild = page.Widget;
        content.Title = title;
        foreach (var button in headerButtons) header.Remove(button);
        headerButtons.Clear();
        foreach (var button in page.HeaderButtons)
        {
            header.PackEnd(button);
            headerButtons.Add(button);
        }
        page.Opened();
    }

    void Show(int index)
    {
        menu.SelectRow(pages[index].Row);
        split.ShowContent = true;
    }

    public void ShowMods() => Show(1);
    public void ShowMarket() => Show(2);
    public void ShowGuide() => Show(4);
    public void ShowSettings() => Show(5);

    public void ShowToast(string message)
    {
        var toast = Adw.Toast.New("");
        toast.UseMarkup = false;
        toast.Title = message;
        toasts.AddToast(toast);
    }

    /// <summary>Picks up changes made outside the manager: the game starting or stopping, the loader writing its status.</summary>
    async Task Poll()
    {
        if (Shell.Game is not { } game) return;
        await Task.Run(Game.LookAgain);
        bool running = game.IsRunning;
        var loader = Shell.Loader;
        DateTime statusWrite = DateTime.MinValue;
        try { statusWrite = File.GetLastWriteTimeUtc(Pawns.Shared.LoaderFiles.Status(game.Injector.LoaderDir)); } catch { }
        if (running == lastRunning && loader == lastLoader && statusWrite == lastStatusWrite) return;
        lastStatusWrite = statusWrite;
        Shell.NotifyChanged();
    }

    /// <summary>Several changes at once make one update, after the click that caused them is done.</summary>
    void UpdateSoon()
    {
        if (updating) return;
        updating = true;
        Ui.Later(() => { updating = false; Update(); });
    }

    void Update()
    {
        var game = Shell.Game;
        bool running = lastRunning = game?.IsRunning ?? false;
        lastLoader = Shell.Loader;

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
        Say(loaderIcon, loaderText, text, good ? "object-select-symbolic" : "dialog-warning-symbolic", good ? "success" : "warning");
        Say(gameIcon, gameText, game == null ? Shell.Searching ? "Looking for the game" : "Game not found" : running ? "Game running" : "Game not running",
            running ? "object-select-symbolic" : "applications-games-symbolic", running ? "success" : "dim-label");

        launchButton.Sensitive = game != null && !running && !launching;
        killButton.Sensitive = running;
        creatorButton.Sensitive = game != null;
        open?.Refresh();
    }

    static void Say(Image icon, Label label, string text, string iconName, string style)
    {
        label.SetText(text);
        icon.SetFromIconName(iconName);
        foreach (string old in new[] { "success", "warning", "dim-label" }) icon.RemoveCssClass(old);
        icon.AddCssClass(style);
    }

    /// <summary>Starts the game. The button stays off until it shows up, so a second click can't start it twice.</summary>
    public async Task Launch()
    {
        if (launching) return;
        launching = true;
        launchButton.Sensitive = false;
        try { await Shell.LaunchGame(); }
        finally { launching = false; Update(); }
    }

    public async Task OpenModCreator()
    {
        creatorButton.Sensitive = false;
        try { await Shell.OpenModCreator(); }
        finally { creatorButton.Sensitive = Shell.Game != null; }
    }

    void About()
    {
        var about = Adw.AboutDialog.New();
        about.ApplicationName = "Pawns Mod Loader";
        about.ApplicationIcon = App.Id;
        about.DeveloperName = "Pawn";
        about.Version = Shell.Version;
        about.Website = "https://github.com/bananabatch/Pawns-Mod-loader";
        about.IssueUrl = "https://github.com/bananabatch/Pawns-Mod-loader/issues";
        about.LicenseType = License.Mpl20;
        about.Comments = "A mod loader for Rocket Foundry, made by a fan of the game. It isn't made or supported by the game's developers.\n\n"
            + "Mods with code run with full access to your computer, so only allow code from people you trust. The manager asks before a mod's code runs for the first time, and again whenever that code changes.\n\n"
            + "While the loader is on, the game doesn't send usage statistics or crash reports. If a modded game crashes, tell the mod's maker, not the game's developers.";
        about.Present(window);
    }
}
