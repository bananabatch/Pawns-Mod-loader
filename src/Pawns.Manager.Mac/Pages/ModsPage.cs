// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AppKit;
using CoreGraphics;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class ModsPage : Page
{
    readonly Scroll scroll;
    readonly Card notice, list = new();
    readonly Row noticeRow;
    readonly NSButton noticeButton;
    readonly KindFilter filter;
    readonly Empty empty = new("puzzlepiece.extension");
    readonly Dictionary<string, ModRow> rows = new(StringComparer.Ordinal);
    Action? noticeAction;
    List<ModItem> items = new();

    public ModsPage()
    {
        filter = new KindFilter(Fill);
        noticeButton = Ui.Button("", () => noticeAction?.Invoke());
        noticeRow = new Row("", "", Ui.Symbol("exclamationmark.triangle.fill", 18, NSColor.SystemOrange), noticeButton);
        notice = new Card(noticeRow) { Warning = true, Hidden = true };
        scroll = new Scroll(new Column(18, notice, new Flow(false, filter.View), empty, list), 860);
    }

    public override NSView View => scroll;
    public override ToolbarButton[] Buttons => new ToolbarButton[]
    {
        new("plus", "Add a mod file", Shell.ChooseModFiles),
        new("folder", "Open the mods folder", () => Shell.OpenFolder(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot)),
        new("arrow.clockwise", "Refresh", Refresh),
    };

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
        UpdateNotice(problems);
        Fill();
    }

    void Fill()
    {
        var shown = items.Where(i => filter.Shows(i.HasCode)).ToList();
        empty.Hidden = shown.Count > 0;
        list.Hidden = shown.Count == 0;
        empty.Say(items.Count == 0 ? "No mods yet" : "No mods of this kind",
            items.Count == 0 ? "Drop a mod file on this window, look in the marketplace, or make one in the game's mod creator." : "");
        // A mod keeps its row, so a switch isn't replaced while somebody is using it.
        foreach (string gone in rows.Keys.Except(items.Select(i => i.Id)).ToList()) rows.Remove(gone);
        foreach (var item in shown)
        {
            if (!rows.TryGetValue(item.Id, out var row)) rows[item.Id] = row = new ModRow();
            row.Show(item);
        }
        list.Set(shown.Select(i => (NSView)rows[i.Id]).ToArray());
        scroll.Relayout();
    }

    void UpdateNotice(List<string> problems)
    {
        bool codeMods = items.Any(i => i.HasCode);
        switch (Shell.Loader)
        {
            case LoaderState.NoGame when Shell.Searching:
                Say("Looking for Rocket Foundry. You can also choose it yourself.", "Choose the game", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NoGame:
                Say($"Rocket Foundry wasn't found. Choose {Game.AppName} yourself.", "Choose the game", () => Shell.Window?.ShowSettings());
                return;
            case LoaderState.NotInstalled:
                Say("The loader isn't set up yet. Code mods need it; game mods work either way. Switching it on makes a separate copy of the game for mods; your own game stays as it is.", "Switch on", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.RemovedByUpdate:
                Say("The game was updated, so the modded copy has to be made again. Launch game does that by itself. The mods you allowed stay allowed.", "Make the copy again", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Outdated:
                Say("This app has a newer loader than the modded copy of the game.", "Update the loader", () => Shell.SwitchLoaderOn());
                return;
            case LoaderState.Off when codeMods:
                Say("The loader is switched off, so your code mods won't run.", "Switch on", () => Shell.SwitchLoaderOn());
                return;
        }
        if (codeMods && Shell.Loader == LoaderState.On && SayCrash()) return;
        if (problems.Count > 0)
            Say("Some mods could not be read: " + string.Join("; ", problems.Take(2)) + (problems.Count > 2 ? $" (and {problems.Count - 2} more)" : ""), null, null);
        else
            notice.Hidden = true;
    }

    /// <summary>The last start crashed, or this one is the safe start after a crash.</summary>
    bool SayCrash()
    {
        var game = Shell.Game!;
        bool crashed = game.CrashedWhileStarting;
        var status = game.ReadStatus();
        if (!crashed && !(status is { SafeMode: true } && game.IsLive(status))) return false;

        string? id = crashed ? game.CrashedIn : status!.SafeModeMod;
        ModItem? culprit = items.FirstOrDefault(i => i.Id == id && i.Enabled);
        Say((culprit == null ? "The game crashed while starting. " : $"The game crashed while loading {culprit.Name}. ")
            + (crashed ? "The next start leaves code mods out; after that they run again." : "This start left code mods out; they run again next time.")
            + (culprit == null ? " Switch off the mod you added last if it keeps happening." : ""),
            culprit == null ? null : "Switch it off", culprit == null ? null : () =>
            {
                game.ForgetCrash();   // the cause is off, so the others can run
                Shell.SetEnabled(culprit, false);
            });
        return true;
    }

    void Say(string text, string? button, Action? action)
    {
        noticeRow.Title = text;
        noticeButton.Title = button ?? "";
        noticeButton.Hidden = button == null;
        noticeAction = action;
        notice.Hidden = false;
    }
}

/// <summary>One installed mod.</summary>
sealed class ModRow : Row
{
    readonly Picture picture = new();
    readonly NSImageView dot = Ui.Symbol("circle.fill", 7, NSColor.SystemGreen);
    readonly Label status = new("", Ui.Small, NSColor.SecondaryLabel);
    readonly NSButton approve;
    readonly NSSwitch toggle = new();
    readonly NSPopUpButton more = new(new CGRect(0, 0, 40, 24), true) { Bordered = false, ImagePosition = NSCellImagePosition.ImageOnly };
    ModItem? item;
    (string?, DateTime) shownPicture = ("", default);

    public ModRow() : base("")
    {
        approve = Ui.Button("Review and allow code", () => Shell.Approve(item!.Package), prominent: true);
        toggle.Activated += (_, _) =>
        {
            bool on = toggle.State == (nint)(long)NSCellStateValue.On;
            Ui.Later(() =>
            {
                Shell.SetEnabled(item!, on);
                if (Shell.Game == null) toggle.State = (nint)(long)NSCellStateValue.On;   // it had to say no
            });
        };
        more.Cell.ArrowPosition = NSPopUpArrowPosition.None;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
        Fill(picture, dot, status, approve, toggle, more);
    }

    protected override int SubtitleLines => 3;

    public void Show(ModItem now)
    {
        item = now;
        Title = now.Name;
        Subtitle = (now.Byline + "\n" + now.Description).TrimEnd();
        ToolTip = now.Id;
        AccessibilityLabel = now.Name;

        var file = (now.Package.IconPath, now.Package.IconPath != null ? File.GetLastWriteTimeUtc(now.Package.IconPath) : default);
        if (file != shownPicture) picture.Show(now.Name, Load(now.Package.IconPath));
        shownPicture = file;

        status.StringValue = now.Status;
        status.ToolTip = now.StatusTip;
        status.Hidden = !now.ShowStatus;
        // Coloured words are hard to read on a light window, so the colour goes in a dot before them.
        dot.Hidden = status.Hidden || now.Tone == Tone.Neutral;
        dot.ContentTintColor = now.Tone switch { Tone.Good => NSColor.SystemGreen, Tone.Warn => NSColor.SystemOrange, _ => NSColor.SystemRed };
        approve.Hidden = !now.NeedsApproval;
        toggle.Hidden = !now.CanToggle;
        toggle.State = (nint)(long)(now.Enabled ? NSCellStateValue.On : NSCellStateValue.Off);
        toggle.Called(toggle.ToolTip = $"Run code from {now.Name}");
        FillMenu(now);
    }

    void FillMenu(ModItem now)
    {
        more.Called(more.ToolTip = $"More options for {now.Name}");
        var menu = new NSMenu();
        menu.AddItem(new NSMenuItem("") { Image = Ui.Image("ellipsis.circle", "More") });   // what the button itself shows
        void Entry(string text, Action action) => menu.AddItem(new NSMenuItem(text, (_, _) => Ui.Later(action)));
        if (now.HasCode) Entry(now.NeedsApproval ? "Review and allow code…" : "Review code permission…", () => Shell.Approve(now.Package));
        if (now.HasError) Entry("Show error…", () => Dialog.Info($"{now.Name} failed to load", now.Error!));
        Entry("Open folder", () => Shell.OpenFolder(now.Package.Directory));
        Entry("Uninstall…", () => Shell.Uninstall(now));
        more.Menu = menu;
    }

    static NSImage? Load(string? path)
    {
        try { return path == null ? null : Ui.Picture(File.ReadAllBytes(path)); }
        catch { return null; }
    }
}

/// <summary>All, code mods or game mods.</summary>
sealed class KindFilter
{
    static readonly string[] names = { "All", "Code mods", "Game mods" };
    readonly NSSegmentedControl control;

    public KindFilter(Action changed)
    {
        control = NSSegmentedControl.FromLabels(names, NSSegmentSwitchTracking.SelectOne, () => Ui.Safely(changed));
        control.SelectedSegment = 0;
        control.AccessibilityLabel = "Kind of mod";
    }

    public NSView View => control;
    public bool Shows(bool code) => (int)control.SelectedSegment switch { 1 => code, 2 => !code, _ => true };

    public void Count(int all, int code)
    {
        int[] counts = { all, code, all - code };
        for (int i = 0; i < 3; i++) control.SetLabel($"{names[i]} ({counts[i]})", i);
    }
}
