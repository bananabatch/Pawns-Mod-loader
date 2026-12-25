// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Pawns.Manager.Services;
using Pawns.Shared;

namespace Pawns.Manager.Pages;

sealed class MarketPage : Page
{
    readonly Scroll scroll;
    readonly NSSearchField search = new() { PlaceholderString = "Search mods", SendsSearchStringImmediately = true, AccessibilityLabel = "Search mods" };
    readonly KindFilter filter;
    readonly NSTextField source = Ui.Text("", dim: true), nothing = Ui.Text("No mod matches.", dim: true);
    readonly Flow tools;
    readonly Card list = new();
    readonly Empty failure = new("wifi.slash");
    readonly Column failed;
    readonly NSTextField address = new() { AccessibilityLabel = "Marketplace address" };
    readonly NSProgressIndicator spinner = new() { Style = NSProgressIndicatorStyle.Spinning, Indeterminate = true, Frame = new CGRect(0, 0, 32, 32), AccessibilityLabel = "Loading the marketplace" };
    readonly Middle loading;
    readonly Dictionary<string, NSImage?> pictures = new();
    List<Marketplace.Listing> listings = new();
    bool loadedOnce, busy;

    public MarketPage()
    {
        filter = new KindFilter(Fill);
        search.Activated += (_, _) => Ui.Safely(Fill);
        tools = new Flow(true, filter.View, search);

        address.PlaceholderString = Marketplace.Official;
        address.StringValue = Shell.Settings.MarketplaceUrl;
        address.UsesSingleLineMode = true;
        address.Activated += (_, _) => LoadAddress();
        failed = new Column(12, failure, new Group("", "", new AddressRow(address, Ui.Button("Load", LoadAddress)))) { Hidden = true };
        loading = new Middle(spinner, 40);

        var sendIn = new Card(Row.Link("Send in a mod", "Opens a form on GitHub, where you need a free account. Every mod is looked at before it shows up here.", () => Ui.Open(Marketplace.SendIn)));
        scroll = new Scroll(new Column(18, tools, source, loading, failed, nothing, list, sendIn), 860);
        Show(false);
    }

    public override NSView View => scroll;
    public override ToolbarButton[] Buttons => new ToolbarButton[] { new("arrow.clockwise", "Reload the list", Reload) };
    public override void Reload() => Ui.Run(() => Load(Marketplace.Url));

    public override void Opened()
    {
        if (!loadedOnce) Reload();
        else Fill();
        loadedOnce = true;
    }

    void LoadAddress() => Ui.Run(() => Load(address.StringValue.Trim() is { Length: > 0 } url ? url : Marketplace.Official));

    /// <summary>The list and what belongs to it, or none of it.</summary>
    void Show(bool there) => tools.Hidden = source.Hidden = list.Hidden = nothing.Hidden = !there;

    async Task Load(string url)
    {
        if (busy) return;
        busy = true;
        Show(false);
        failed.Hidden = true;
        loading.Hidden = false;
        spinner.StartAnimation(null);
        scroll.Relayout();
        try
        {
            listings = await Marketplace.Fetch(url);
            Shell.Settings.MarketplaceUrl = url == Marketplace.Official ? "" : url;
            Shell.Settings.Save();
            source.StringValue = (listings.Count == 1 ? "One free mod" : $"{listings.Count} free mods")
                + (url == Marketplace.Official ? ". " : $" from another list, {url}. ") + "Code mods still ask for your OK before they run.";
            filter.Count(listings.Count, listings.Count(l => l.IsCode));
            Show(true);
            Fill();
            Ui.Run(LoadPictures);
        }
        catch (Exception e)
        {
            listings = new();
            Show(false);
            bool offline = e is System.Net.Http.HttpRequestException or TaskCanceledException;
            failure.Say(offline ? "Couldn't reach the marketplace" : "Couldn't load the marketplace",
                offline ? "Check your internet connection and reload. You can also load another mod list you trust. Leave the address empty for the normal one." : e.Message);
            failed.Hidden = false;
        }
        finally
        {
            busy = false;
            loading.Hidden = true;
            spinner.StopAnimation(null);
            scroll.Relayout();
        }
    }

    /// <summary>The list shows straight away; its pictures follow.</summary>
    async Task LoadPictures()
    {
        bool any = false;
        foreach (var listing in listings.Where(l => l.IconUrl != null && !pictures.ContainsKey(l.IconUrl)).ToList())
        {
            pictures[listing.IconUrl!] = Ui.Picture(await Marketplace.Picture(listing.IconUrl));
            any = true;
        }
        if (any) Fill();
    }

    void Fill()
    {
        if (tools.Hidden) return;   // no list on the page
        var installed = PawnsPackage.ScanInstalled(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot)
            .ToDictionary(p => p.Id, p => p.Version, StringComparer.Ordinal);
        string query = search.StringValue.Trim();
        bool Has(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        var shown = listings.Where(l => filter.Shows(l.IsCode) && (query.Length == 0 || Has(l.Name) || Has(l.Author) || Has(l.Description))).ToList();
        list.Set(shown.Select(l => (NSView)new ListingRow(l, installed.GetValueOrDefault(l.Id), l.IconUrl != null ? pictures.GetValueOrDefault(l.IconUrl) : null, Install)).ToArray());
        list.Hidden = shown.Count == 0;
        nothing.Hidden = shown.Count > 0;
        scroll.Relayout();
    }

    async Task Install(Marketplace.Listing listing, NSButton button)
    {
        if (!Shell.RequireGameClosed("install a mod")) return;
        button.Enabled = false;
        string? temp = null;
        try
        {
            temp = await Marketplace.Download(listing);
            Marketplace.RequireSameMod(listing, temp);
            Shell.InstallModFile(temp, fromMarketplace: Marketplace.Url == Marketplace.Official);
        }
        catch (Exception e)
        {
            Dialog.Info("Could not download " + listing.Name, e.Message);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            Fill();
        }
    }
}

/// <summary>One mod in the marketplace.</summary>
sealed class ListingRow : Row
{
    public ListingRow(Marketplace.Listing listing, string? installed, NSImage? picture, Func<Marketplace.Listing, NSButton, Task> install)
        : base(listing.Name, $"{(listing.IsCode ? "Code mod" : "Game mod")}{(listing.Author.Trim().Length > 0 ? " by " + listing.Author : "")}, version {listing.Version}\n{listing.Description}".TrimEnd())
    {
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
        AccessibilityLabel = listing.Name;
        if (installed == listing.Version)
        {
            Fill(new Picture(listing.Name, picture), Ui.Text("Installed", dim: true));
            return;
        }
        string action = installed == null ? "Install" : "Update";
        NSButton? button = null;
        button = Ui.Button(action, () => Ui.Run(() => install(listing, button!)), prominent: true);
        button.Called(button.ToolTip = $"{action} {listing.Name}");
        Fill(new Picture(listing.Name, picture), button);
    }

    protected override int SubtitleLines => 3;
}

/// <summary>A text field that fills its row, with a button beside it.</summary>
sealed class AddressRow : Block
{
    const double Side = 14;
    readonly Label title = new("Marketplace address", Ui.Font, NSColor.Label);
    readonly NSTextField field;
    readonly NSButton button;

    public AddressRow(NSTextField field, NSButton button)
    {
        (this.field, this.button) = (field, button);
        AddSubview(title);
        AddSubview(field);
        AddSubview(button);
    }

    public override double HeightFor(double width) => 10 + title.HeightFor(width - 2 * Side) + 6 + Math.Max(Natural(field).Height, Natural(button).Height) + 12;

    protected override void Arrange(double width, double height)
    {
        double tall = title.HeightFor(width - 2 * Side), y = 10 + tall + 6;
        title.Frame = new CGRect(Side, 10, width - 2 * Side, tall);
        CGSize one = Natural(field), two = Natural(button);
        double line = Math.Max(one.Height, two.Height);
        Put(field, Side, y + (line - one.Height) / 2, width - 2 * Side - two.Width - 10, one.Height);
        Put(button, width - Side - two.Width, y + (line - two.Height) / 2, two.Width, two.Height);
    }
}
