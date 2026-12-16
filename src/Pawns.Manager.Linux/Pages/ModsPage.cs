// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class ModsPage : Page
{
    readonly Adw.Banner banner = Adw.Banner.New("");
    readonly KindFilter filter;
    readonly Box list = Box.New(Orientation.Vertical, 0);
    readonly Adw.StatusPage empty = Adw.StatusPage.New();
    readonly Button add, folder, refresh;
    System.Action? bannerAction;
    List<ModItem> items = new();

    public ModsPage()
    {
        add = Ui.IconButton("list-add-symbolic", "Add a mod file", Shell.ChooseModFiles);
        folder = Ui.IconButton("folder-open-symbolic", "Open the mods folder", () => Shell.OpenFolder(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot));
        refresh = Ui.IconButton("view-refresh-symbolic", "Refresh", Refresh);
        filter = new KindFilter(Fill);
        banner.UseMarkup = false;
        banner.OnButtonClicked += (_, _) => bannerAction?.Invoke();
        empty.IconName = "application-x-addon-symbolic";
        Widget = Ui.Column(0, banner, Ui.Scroll(Ui.Column(18, filter.Widget, empty, list), 860));
    }

    public override Widget Widget { get; }
    public override Widget[] HeaderButtons => new Widget[] { refresh, folder, add };

    public override void Refresh()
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
        filter.Count(items.Count, items.Count(i => i.HasCode));
        Fill();
        UpdateBanner(problems);
    }

    void Fill()
    {
        Ui.Clear(list);
        var shown = items.Where(i => filter.Shows(i.HasCode)).ToList();
        empty.Visible = shown.Count == 0;
        empty.Title = items.Count == 0 ? "No mods yet" : "No mods of this kind";
        empty.Description = items.Count == 0 ? "Drop a .spacemod file on this window, look in the marketplace, or make one in the game's mod creator." : "";
        if (shown.Count > 0) list.Append(Ui.Group("", "", shown.Select(Row).ToArray()));
    }

    static Widget Row(ModItem item)
    {
        var row = Ui.Row(item.Name, (item.Byline + "\n" + item.Description).TrimEnd());
        row.SubtitleLines = 3;
        row.TooltipText = item.Id;
        row.AddPrefix(Ui.Picture(item.Name, Icon(item.Package.IconPath)));

        if (item.ShowStatus)
        {
            var status = Label.New(item.Status);
            status.TooltipText = item.StatusTip;
            if (item.Tone != Tone.Neutral) status.AddCssClass(item.Tone switch { Tone.Good => "success", Tone.Warn => "warning", _ => "error" });
            row.AddSuffix(status);
        }
        if (item.NeedsApproval) row.AddSuffix(Ui.Button("Review and allow code", () => Shell.Approve(item.Package), "suggested-action"));
        if (item.CanToggle)
        {
            var toggle = Switch.New();
            toggle.Active = item.Enabled;
            toggle.Valign = Align.Center;
            toggle.TooltipText = $"Run code from {item.Name}";
            toggle.OnStateSet += (_, e) => { Shell.SetEnabled(item, e.State); return false; };
            row.AddSuffix(toggle);
        }
        row.AddSuffix(More(item));
        return row;
    }

    static Widget More(ModItem item)
    {
        var popover = Popover.New();
        popover.AddCssClass("menu");
        var entries = Box.New(Orientation.Vertical, 0);
        void Entry(string text, System.Action action)
        {
            var entry = Button.NewWithLabel(text);
            entry.AddCssClass("flat");
            if (entry.Child is Label label) label.Xalign = 0;
            entry.OnClicked += (_, _) => { popover.Popdown(); Ui.Later(action); };
            entries.Append(entry);
        }
        if (item.HasCode) Entry(item.NeedsApproval ? "Review and allow code…" : "Review code permission…", () => Shell.Approve(item.Package));
        if (item.HasError) Entry("Show error…", () => Dialog.Info($"{item.Name} failed to load", item.Error!));
        Entry("Open folder", () => Shell.OpenFolder(item.Package.Directory));
        Entry("Uninstall…", () => Shell.Uninstall(item));
        popover.Child = entries;

        var button = MenuButton.New();
        button.IconName = "view-more-symbolic";
        button.Valign = Align.Center;
        button.AddCssClass("flat");
        button.TooltipText = $"More options for {item.Name}";
        button.Popover = popover;
        return button;
    }

    static Gdk.Texture? Icon(string? path)
    {
        if (path == null) return null;
        try { return Gdk.Texture.NewFromFilename(path); }
        catch { return null; }
    }

    void UpdateBanner(List<string> problems)
    {
        bool codeMods = items.Any(i => i.HasCode);
        switch (Shell.Loader)
        {
            case LoaderState.NoGame when Shell.Searching:
                Show("Looking for Rocket Foundry. You can also choose its folder yourself.", "Choose folder", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NoGame:
                Show($"Rocket Foundry wasn't found. Choose the folder with {Game.ExeName} in it.", "Choose folder", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NotInstalled:
                Show("Pawns Mod Loader isn't in the game yet. Install it to run code mods; game mods work either way.", "Install into game", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.RemovedByUpdate:
                Show("A game update switched the loader off. The mods you allowed stay allowed.", "Switch back on", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Outdated:
                Show("This app has a newer loader than the one in the game.", "Update the loader", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Off when codeMods:
                Show("The loader is switched off, so your code mods won't run.", "Switch on", () => Shell.SwitchLoaderOn());
                return;
        }
        if (codeMods && Shell.Loader == LoaderState.On && ShowCrash()) return;
        if (problems.Count > 0)
            Show("Some mods could not be read: " + string.Join("; ", problems.Take(2)) + (problems.Count > 2 ? $" (and {problems.Count - 2} more)" : ""), null, null);
        else
            banner.Revealed = false;
    }

    /// <summary>The last start crashed, or this one is the safe start after a crash.</summary>
    bool ShowCrash()
    {
        var game = Shell.Game!;
        bool crashed = game.CrashedWhileStarting;
        var status = game.ReadStatus();
        if (!crashed && !(status is { SafeMode: true } && game.IsLive(status))) return false;

        string? id = crashed ? game.CrashedIn : status!.SafeModeMod;
        ModItem? culprit = items.FirstOrDefault(i => i.Id == id && i.Enabled);
        Show((culprit == null ? "The game crashed while starting. " : $"The game crashed while loading {culprit.Name}. ")
            + (crashed ? "The next start leaves code mods out; after that they run again." : "This start left code mods out; they run again next time.")
            + (culprit == null ? " Switch off the mod you added last if it keeps happening." : ""),
            culprit == null ? null : "Switch it off", culprit == null ? null : () =>
            {
                game.ForgetCrash();   // the cause is off, so the others can run
                Shell.SetEnabled(culprit, false);
            });
        return true;
    }

    void Show(string text, string? button, System.Action? action)
    {
        banner.Title = text;
        banner.ButtonLabel = button;
        bannerAction = action;
        banner.Revealed = true;
    }
}

/// <summary>All, code mods or game mods.</summary>
sealed class KindFilter
{
    static readonly string[] names = { "All", "Code mods", "Game mods" };
    readonly Adw.ToggleGroup group = Adw.ToggleGroup.New();
    readonly Adw.Toggle[] toggles = new Adw.Toggle[3];

    public KindFilter(System.Action changed)
    {
        for (int i = 0; i < 3; i++)
        {
            toggles[i] = Adw.Toggle.New();
            toggles[i].Label = names[i];
            group.Add(toggles[i]);
        }
        group.Active = 0;
        group.Halign = Align.Start;
        group.OnNotify += (_, e) => { if (e.Pspec.GetName() == "active") changed(); };
    }

    public Widget Widget => group;
    public bool Shows(bool code) => group.Active switch { 1 => code, 2 => !code, _ => true };

    public void Count(int all, int code)
    {
        int[] counts = { all, code, all - code };
        for (int i = 0; i < 3; i++) toggles[i].Label = $"{names[i]} ({counts[i]})";
    }
}
