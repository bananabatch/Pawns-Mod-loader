// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using Pawns.Manager.Pages;
using Pawns.Manager.Services;

namespace Pawns.Manager;

/// <summary>A button in the toolbar.</summary>
public sealed record ToolbarButton(string Symbol, string Name, Action Action);

/// <summary>A page of the window. Buttons that belong to it go in the toolbar while it is open.</summary>
public abstract class Page
{
    public abstract NSView View { get; }
    public virtual ToolbarButton[] Buttons => Array.Empty<ToolbarButton>();
    public virtual void Refresh() { }
    /// <summary>Called each time the player opens the page.</summary>
    public virtual void Opened() => Refresh();
    /// <summary>The player asked for it.</summary>
    public virtual void Reload() => Refresh();
}

public sealed class MainWindow
{
    public const string Website = "https://github.com/bananabatch/Pawns-Mod-loader";
    public static readonly string[] PageNames = { "Home", "Mods", "Mod Marketplace", "Modding guide", "Settings" };
    static readonly string[] symbols = { "house", "puzzlepiece.extension", "bag", "book", "gearshape" };

    readonly DropWindow window = new();
    readonly NSSplitViewController split = new();
    readonly Page[] pages = { new HomePage(), new ModsPage(), new MarketPage(), new GuidePage(), new SettingsPage() };
    readonly NSTableView menu;
    readonly Sidebar sidebar;
    readonly NSView host = new();
    readonly Toolbar toolbar;
    readonly Toast toast = new();
    readonly NSTimer poll;

    readonly StatusLine loaderLine = new(), gameLine = new();
    readonly NSButton launchButton, killButton, creatorButton;

    Page? open;
    bool lastRunning, launching, updating;
    LoaderState lastLoader = (LoaderState)(-1);
    DateTime lastStatusWrite;
    int gone;

    public MainWindow()
    {
        // ---- the sidebar
        sidebar = new Sidebar(PageNames, symbols, Open);
        menu = new NSTableView
        {
            Style = NSTableViewStyle.SourceList,
            RowSizeStyle = NSTableViewRowSizeStyle.Default,
            HeaderView = null!,
            AllowsEmptySelection = false,
            AllowsColumnReordering = false,
            ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform,
            BackgroundColor = NSColor.Clear,
        }.Called("Pages");
        menu.AddColumn(new NSTableColumn("page") { Editable = false, ResizingMask = NSTableColumnResizing.Autoresizing });

        // ---- the page, with the game's buttons under it
        creatorButton = Ui.Button("Mod creator", () => Ui.Run(OpenModCreator));
        creatorButton.ToolTip = "Open the game's mod creator. Starts the game if needed.";
        killButton = Ui.Button("Kill game", Shell.KillGame, danger: true);
        killButton.ToolTip = "Close Rocket Foundry straight away";
        launchButton = Ui.Button("Launch game", () => Ui.Run(Launch), prominent: true);
        launchButton.ToolTip = "Start Rocket Foundry";

        var side = NSSplitViewItem.CreateSidebar(new NSViewController { View = SideView() });
        side.MinimumThickness = 200;
        side.MaximumThickness = 300;
        var main = NSSplitViewItem.FromViewController(new NSViewController { View = MainView() });
        main.MinimumThickness = 520;
        split.AddSplitViewItem(side);
        split.AddSplitViewItem(main);
        split.SplitView.AutosaveName = "Main";

        window.ContentViewController = split;
        window.ContentMinSize = new CGSize(740, 460);
        window.SetContentSize(new CGSize(1060, 700));
        toolbar = new Toolbar();
        window.Toolbar = toolbar.Bar;
        window.ToolbarStyle = NSWindowToolbarStyle.Unified;
        window.AutorecalculatesKeyViewLoop = true;
        window.InitialFirstResponder = menu;
        if (!window.SetFrameUsingName("Main")) window.Center();
        window.FrameAutosaveName = "Main";

        Shell.Changed += UpdateSoon;
        poll = NSTimer.CreateRepeatingScheduledTimer(1.5, _ => Ui.Run(Poll));
        menu.Source = sidebar;   // not earlier: the table tells about its first page straight away
        menu.ReloadData();
        Choose(0);
        Update();
    }

    public void Present()
    {
        if (window.IsMiniaturized) window.Deminiaturize(null);
        window.MakeKeyAndOrderFront(null);
    }

    /// <summary>Where a panel over the window goes.</summary>
    public CGRect Frame => window.Frame;

    NSView SideView()
    {
        var view = new NSView(new CGRect(0, 0, 220, 700));
        var scroll = new NSScrollView { DocumentView = menu, DrawsBackground = false, HasVerticalScroller = true, AutohidesScrollers = true, BorderType = NSBorderType.NoBorder };
        foreach (var part in new NSView[] { scroll, loaderLine, gameLine })
        {
            part.TranslatesAutoresizingMaskIntoConstraints = false;
            view.AddSubview(part);
        }
        Ui.Pin(scroll.TopAnchor.ConstraintEqualTo(view.TopAnchor), scroll.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor), scroll.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor),
            loaderLine.TopAnchor.ConstraintEqualTo(scroll.BottomAnchor, 8), loaderLine.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor, 18), loaderLine.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor, -10),
            gameLine.TopAnchor.ConstraintEqualTo(loaderLine.BottomAnchor, 6), gameLine.LeadingAnchor.ConstraintEqualTo(loaderLine.LeadingAnchor), gameLine.TrailingAnchor.ConstraintEqualTo(loaderLine.TrailingAnchor),
            gameLine.BottomAnchor.ConstraintEqualTo(view.BottomAnchor, -14));
        return view;
    }

    NSView MainView()
    {
        var view = new NSView(new CGRect(0, 0, 840, 700));
        var line = new NSBox { BoxType = NSBoxType.NSBoxSeparator };
        var buttons = NSStackView.FromViews(new NSView[] { creatorButton, killButton, launchButton });
        buttons.Orientation = NSUserInterfaceLayoutOrientation.Horizontal;
        buttons.Spacing = 10;
        foreach (var button in new[] { creatorButton, killButton, launchButton }) button.ControlSize = NSControlSize.Large;
        foreach (var part in new NSView[] { host, line, buttons, toast })
        {
            part.TranslatesAutoresizingMaskIntoConstraints = false;
            view.AddSubview(part);
        }
        Ui.Pin(host.TopAnchor.ConstraintEqualTo(view.TopAnchor), host.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor), host.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor),
            line.TopAnchor.ConstraintEqualTo(host.BottomAnchor), line.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor), line.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor), line.HeightAnchor.ConstraintEqualTo(1),
            buttons.TopAnchor.ConstraintEqualTo(line.BottomAnchor, 11), buttons.BottomAnchor.ConstraintEqualTo(view.BottomAnchor, -12), buttons.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor, -20),
            buttons.LeadingAnchor.ConstraintGreaterThanOrEqualTo(view.LeadingAnchor, 20),
            toast.CenterXAnchor.ConstraintEqualTo(view.CenterXAnchor), toast.BottomAnchor.ConstraintEqualTo(line.TopAnchor, -14), toast.WidthAnchor.ConstraintLessThanOrEqualTo(view.WidthAnchor, 1, -40));
        return view;
    }

    void Open(int index)
    {
        if (index < 0 || open == pages[index]) return;
        open?.View.RemoveFromSuperview();
        open = pages[index];
        Ui.Cover(host, open.View);
        window.Title = PageNames[index];
        toolbar.Show(open.Buttons);
        open.Opened();
    }

    void Choose(int index)
    {
        menu.SelectRow(index, false);
        Open(index);   // does nothing when the table has already told about it
    }

    public void Show(int index)
    {
        Present();
        Choose(index);
    }

    public void ShowMods() => Show(1);
    public void ShowMarket() => Show(2);
    public void ShowGuide() => Show(3);
    public void ShowSettings() => Show(4);
    public void Reload() => open?.Reload();

    public void ShowToast(string message)
    {
        toast.Show(message);
        // VoiceOver reads it out.
        NSAccessibility.PostNotification(window, NSApplication.AnnouncementRequestedNotification, NSDictionary.FromObjectsAndKeys(
            new NSObject[] { new NSString(message), NSNumber.FromInt64((long)NSAccessibilityPriorityLevel.High) },
            new NSObject[] { NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey }));
    }

    /// <summary>Picks up changes made outside the manager: the game starting or stopping, the loader writing its status.</summary>
    async Task Poll()
    {
        if (Shell.Game is not { } game) return;
        await Task.Run(Game.LookAgain);
        if (!Directory.Exists(game.Injector.DataDir) || !File.Exists(game.ExePath))
        {
            // The game's updater takes the app away for a moment. If it stays away, the player moved it.
            if (++gone > 40 && !Game.IsUpdating) Shell.ForgetGame();
            return;
        }
        gone = 0;
        bool running = game.IsRunning;
        var loader = Shell.Loader;
        DateTime statusWrite = DateTime.MinValue;
        try { statusWrite = File.GetLastWriteTimeUtc(Pawns.Shared.LoaderFiles.Status(game.Injector.LoaderDir)); } catch { }
        if (running == lastRunning && loader == lastLoader && statusWrite == lastStatusWrite) return;
        lastStatusWrite = statusWrite;
        Shell.NotifyChanged();
    }

    /// <summary>Several changes at once make one update, after the click that caused them is done and its questions are answered.</summary>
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
            LoaderState.RemovedByUpdate => ("Loader needs a new copy", false),
            LoaderState.NotInstalled => ("Loader not set up", false),
            LoaderState.NoGame when Shell.Searching => ("Looking for the game", false),
            _ => ("Loader has no game", false),
        };
        loaderLine.Say(text, good ? "checkmark.circle.fill" : "exclamationmark.triangle.fill", good ? NSColor.SystemGreen : NSColor.SystemOrange);
        gameLine.Say(game == null ? Shell.Searching ? "Looking for the game" : "Game not found" : running ? Game.IsOpening ? "Game starting" : "Game running" : "Game not running",
            running ? "checkmark.circle.fill" : "gamecontroller", running ? NSColor.SystemGreen : NSColor.SecondaryLabel);

        launchButton.Enabled = game != null && !running && !launching;
        launchButton.BezelColor = launchButton.Enabled ? NSColor.ControlAccent : null;   // white on pale blue is hard to read on macOS 26
        killButton.Enabled = running;
        creatorButton.Enabled = game != null;
        open?.Refresh();
    }

    /// <summary>Starts the game. The button stays off until it shows up, so a second click can't start it twice.</summary>
    public async Task Launch()
    {
        if (launching) return;
        launching = true;
        launchButton.Enabled = false;
        try { await Shell.LaunchGame(); }
        finally { launching = false; Update(); }
    }

    public async Task OpenModCreator()
    {
        creatorButton.Enabled = false;
        try { await Shell.OpenModCreator(); }
        finally { creatorButton.Enabled = Shell.Game != null; }
    }

    public static void About()
    {
        var text = new NSMutableAttributedString();
        void Say(string words, string? link = null) => text.Append(new NSAttributedString(words, new NSStringAttributes
        {
            Font = Ui.Small,
            ForegroundColor = NSColor.Label,
            LinkUrl = link == null ? null : NSUrl.FromString(link),
        }));
        Say("A mod loader for Rocket Foundry, made by a fan of the game. It isn't made or supported by the game's developers.\n\n"
            + "Mods with code run with full access to your computer, so only allow code from people you trust. The manager asks before a mod's code runs for the first time, and again whenever that code changes.\n\n"
            + "While the loader is on, the game doesn't send usage statistics or crash reports. If a modded game crashes, tell the mod's maker, not the game's developers.\n\n");
        Say("Website", Website);
        Say("     ");
        Say("Report a problem", Website + "/issues");
        Say("     ");
        Say("License", "https://www.mozilla.org/MPL/2.0/");
        NSApplication.SharedApplication.OrderFrontStandardAboutPanelWithOptions(NSDictionary.FromObjectsAndKeys(
            new NSObject[] { new NSString("Pawns Mod Loader"), new NSString(Shell.Version), new NSString(""), text },
            new NSObject[] { NSAboutPanelOption.ApplicationName, NSAboutPanelOption.ApplicationVersion, NSAboutPanelOption.Version, NSAboutPanelOption.Credits }));
    }
}

/// <summary>The window. Mods can be dropped anywhere on it.</summary>
sealed class DropWindow : NSWindow
{
    public DropWindow() : base(new CGRect(0, 0, 1060, 700),
        NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable | NSWindowStyle.FullSizeContentView, NSBackingStore.Buffered, false)
    {
        Title = "Pawns Mod Loader";
        RegisterForDraggedTypes(new[] { "public.file-url" });
    }

    static string[] Mods(INSDraggingInfo drag)
    {
        var files = drag.DraggingPasteboard.ReadObjectsForClasses(new[] { new ObjCRuntime.Class(typeof(NSUrl)) }, null);
        return (files ?? Array.Empty<NSObject>()).OfType<NSUrl>().Where(u => u.IsFileUrl).Select(u => (u.FilePathUrl ?? u).Path)
            .OfType<string>().Where(Pawns.Install.ModFile.CanAdd).ToArray();
    }

    [Export("draggingEntered:")]
    public NSDragOperation DraggingEntered(INSDraggingInfo sender) => Mods(sender).Length > 0 ? NSDragOperation.Copy : NSDragOperation.None;

    [Export("prepareForDragOperation:")]
    public bool PrepareForDragOperation(INSDraggingInfo sender) => true;

    [Export("performDragOperation:")]
    public bool PerformDragOperation(INSDraggingInfo sender)
    {
        var mods = Mods(sender);
        Shell.Add(mods);
        return mods.Length > 0;
    }
}

/// <summary>The names of the pages, for the table in the sidebar.</summary>
sealed class Sidebar : NSTableViewSource
{
    readonly string[] names, symbols;
    readonly Action<int> chosen;

    public Sidebar(string[] names, string[] symbols, Action<int> chosen) => (this.names, this.symbols, this.chosen) = (names, symbols, chosen);

    static NSView Line(string name, string symbol)
    {
        var text = NSTextField.CreateLabel(name);
        text.LineBreakMode = NSLineBreakMode.TruncatingTail;
        var picture = new NSImageView { Image = Ui.Image(symbol), AccessibilityElement = false };
        var cell = new NSTableCellView { TextField = text, ImageView = picture };
        text.TranslatesAutoresizingMaskIntoConstraints = picture.TranslatesAutoresizingMaskIntoConstraints = false;
        cell.AddSubview(picture);
        cell.AddSubview(text);
        Ui.Pin(picture.LeadingAnchor.ConstraintEqualTo(cell.LeadingAnchor, 2), picture.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor), picture.WidthAnchor.ConstraintEqualTo(20),
            text.LeadingAnchor.ConstraintEqualTo(picture.TrailingAnchor, 7), text.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor), text.TrailingAnchor.ConstraintLessThanOrEqualTo(cell.TrailingAnchor, -2));
        return cell;
    }

    public override nint GetRowCount(NSTableView tableView) => names.Length;
    public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row) => Line(names[row], symbols[row]);
    public override void SelectionDidChange(NSNotification notification) => Ui.Safely(() => { if (notification.Object is NSTableView table) chosen((int)table.SelectedRow); });
}

/// <summary>The toolbar: the open page's buttons on the right. macOS puts the window's title, the page's name, on the left.</summary>
sealed class Toolbar : NSToolbarDelegate
{
    static readonly string[] always = { NSToolbar.NSToolbarToggleSidebarItemIdentifier, NSToolbar.NSToolbarSidebarTrackingSeparatorItemIdentifier, NSToolbar.NSToolbarFlexibleSpaceItemIdentifier };
    readonly Dictionary<string, NSToolbarItem> items = new();
    ToolbarButton[] buttons = Array.Empty<ToolbarButton>();

    public Toolbar() => Bar = new NSToolbar("Main") { DisplayMode = NSToolbarDisplayMode.Icon, AllowsUserCustomization = false, Delegate = this };

    public NSToolbar Bar { get; }

    public void Show(ToolbarButton[] now)
    {
        while (Bar.Items.Length > always.Length) Bar.RemoveItem(Bar.Items.Length - 1);
        items.Clear();
        buttons = now;
        foreach (var button in now) Bar.InsertItem(button.Name, Bar.Items.Length);
    }

    public override string[] DefaultItemIdentifiers(NSToolbar toolbar) => always;
    public override string[] AllowedItemIdentifiers(NSToolbar toolbar) => always.Concat(buttons.Select(b => b.Name)).ToArray();

    public override NSToolbarItem WillInsertItem(NSToolbar toolbar, string itemIdentifier, bool willBeInserted)
    {
        if (buttons.FirstOrDefault(b => b.Name == itemIdentifier) is not { } button) return null!;   // one of macOS's own
        var item = new NSToolbarItem(itemIdentifier)
        {
            Label = button.Name,
            PaletteLabel = button.Name,
            ToolTip = button.Name,
            Image = Ui.Image(button.Symbol, button.Name),
            Bordered = true,
        };
        item.Activated += (_, _) => Ui.Later(button.Action);
        return items[itemIdentifier] = item;
    }
}

/// <summary>A small picture and a few words, at the bottom of the sidebar.</summary>
sealed class StatusLine : NSView
{
    readonly NSImageView picture = new();
    readonly NSTextField text = NSTextField.CreateLabel("");

    public StatusLine()
    {
        picture.AccessibilityElement = false;
        text.Font = Ui.Small;
        text.TextColor = NSColor.SecondaryLabel;
        text.LineBreakMode = NSLineBreakMode.TruncatingTail;
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        foreach (var part in new NSView[] { picture, text })
        {
            part.TranslatesAutoresizingMaskIntoConstraints = false;
            AddSubview(part);
        }
        Ui.Pin(picture.LeadingAnchor.ConstraintEqualTo(LeadingAnchor), picture.CenterYAnchor.ConstraintEqualTo(CenterYAnchor), picture.WidthAnchor.ConstraintEqualTo(18),
            text.LeadingAnchor.ConstraintEqualTo(picture.TrailingAnchor, 6), text.TrailingAnchor.ConstraintEqualTo(TrailingAnchor), text.CenterYAnchor.ConstraintEqualTo(CenterYAnchor), HeightAnchor.ConstraintEqualTo(17));
    }

    public void Say(string words, string symbol, NSColor colour)
    {
        text.StringValue = words;
        picture.Image = Ui.Image(symbol);
        picture.ContentTintColor = colour;
    }
}

/// <summary>A short message above the buttons that goes away by itself.</summary>
sealed class Toast : NSView
{
    readonly Label text = new("", Ui.Font, NSColor.Label, 4) { PreferredMaxLayoutWidth = 440, TranslatesAutoresizingMaskIntoConstraints = false };
    NSTimer? timer;
    int number;

    public Toast()
    {
        Hidden = true;
        WantsLayer = true;
        Shadow = new NSShadow { ShadowBlurRadius = 8, ShadowOffset = new CGSize(0, -2), ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.25f) };
        AddSubview(text);
        Ui.Pin(text.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 16), text.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -16),
            text.TopAnchor.ConstraintEqualTo(TopAnchor, 9), text.BottomAnchor.ConstraintEqualTo(BottomAnchor, -9));
    }

    public void Show(string message)
    {
        int mine = ++number;
        text.StringValue = message;
        text.InvalidateIntrinsicContentSize();
        AlphaValue = 1;
        Hidden = false;
        NeedsDisplay = true;
        timer?.Invalidate();
        timer = NSTimer.CreateScheduledTimer(Math.Clamp(message.Length / 14.0, 4, 10), _ => NSAnimationContext.RunAnimation(
            context =>
            {
                context.Duration = 0.3;
                context.AllowsImplicitAnimation = true;
                AlphaValue = 0;
            },
            () => { if (mine == number) Hidden = true; }));
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        var shape = NSBezierPath.FromRoundedRect(new CGRect(0.5, 0.5, Bounds.Width - 1, Bounds.Height - 1), 10, 10);
        NSColor.ControlBackground.SetFill();
        shape.Fill();
        NSColor.Separator.SetStroke();
        shape.Stroke();
    }

    /// <summary>Clicks go to what is under it.</summary>
    public override NSView? HitTest(CGPoint aPoint) => null;
}
