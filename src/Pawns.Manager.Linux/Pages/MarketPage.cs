// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gtk;
using Pawns.Install;
using Pawns.Manager.Services;
using Pawns.Shared;

namespace Pawns.Manager.Pages;

/// <summary>All mods in one place: the code mods of the marketplace first, then the game's community hangar.</summary>
sealed class MarketPage : Page
{
    readonly SearchEntry search = SearchEntry.New();
    readonly Label title = Ui.Text("Code mods", "title-4"), about = Ui.Text("", "dim-label");
    readonly Box list = Box.New(Orientation.Vertical, 0);
    readonly Widget otherList;
    readonly HangarSection hangar = new();
    readonly Adw.EntryRow address = Adw.EntryRow.New();
    readonly Adw.Spinner spinner = Adw.Spinner.New();
    readonly Button reload;
    readonly Dictionary<string, Gdk.Texture?> pictures = new();
    /// <summary>What is downloading and how far it is, and the bars that show it. A search or a reload makes new bars.</summary>
    readonly Dictionary<string, Arrived> downloading = new();
    readonly Dictionary<string, ProgressBar> bars = new();
    List<Marketplace.Listing> listings = new();
    bool loadedOnce;

    public MarketPage()
    {
        reload = Ui.IconButton("view-refresh-symbolic", "Reload the lists", () =>
        {
            hangar.Reload();
            _ = Load(Shell.MarketplaceUrl);
        });
        search.PlaceholderText = "Search all mods";
        search.Hexpand = true;
        search.SearchDelay = 400;   // the hangar is asked when the typing pauses
        search.OnSearchChanged += (_, _) =>
        {
            Fill();
            hangar.Search(search.GetText().Trim());
        };

        address.Title = "Marketplace address (empty for the normal one)";
        address.ShowApplyButton = true;
        address.SetText(Shell.Settings.MarketplaceUrl);
        address.OnApply += (_, _) => _ = Load(address.GetText().Trim() is { Length: > 0 } url ? url : Marketplace.Official);
        otherList = Ui.Group("", "", address);
        otherList.Visible = false;
        spinner.SetSizeRequest(32, 32);

        var made = Ui.Group("Made a mod?", "",
            Ui.LinkRow("Send in a code mod", "Opens a form on GitHub, where you need a free account. Every one is looked at before it shows up here.", () => Ui.Open(Marketplace.SendIn)),
            Ui.LinkRow("Share a game mod", "Publish it from the game's own mod creator. The hangar is also on the web, together with rockets.", () => Ui.Open(Hangar.Website)));

        hangar.Widget.MarginTop = made.MarginTop = 12;
        Widget = Ui.Scroll(Ui.Column(18, search, Ui.Column(12, Ui.Column(3, title, about), spinner, otherList, list), hangar.Widget, made), 860);
    }

    public override Widget Widget { get; }
    public override Widget[] HeaderButtons => new Widget[] { reload };

    public override void Opened()
    {
        if (!loadedOnce) _ = Load(Shell.MarketplaceUrl);
        else Fill();
        loadedOnce = true;
        hangar.Opened();
    }

    async Task Load(string url)
    {
        bool official = url == Marketplace.Official;
        title.SetText(official ? "Code mods" : "Mods from another list");
        about.SetText("");
        otherList.Visible = list.Visible = false;
        spinner.Visible = true;
        try
        {
            // Game mods come from the hangar. The official list still has some, for managers that can't look in there.
            listings = (await Marketplace.Fetch(url)).Where(l => l.IsCode || !official).ToList();
            Shell.Settings.MarketplaceUrl = official ? "" : url;
            Shell.Settings.Save();
            hangar.LeaveOut(listings.Where(l => l.IsCode).Select(l => l.Id));
            about.SetText(official ? "They can do things a game mod can't, and they ask for your OK before they run."
                : $"They come from {url}. Code mods ask for your OK before they run.");
            Fill();
            list.Visible = true;
            _ = LoadPictures();
        }
        catch (Exception e)
        {
            listings = new();
            about.SetText(e is System.Net.Http.HttpRequestException or TaskCanceledException
                ? "Couldn't reach the list. Check your internet connection and reload. You can also load another mod list you trust."
                : "Couldn't load the list: " + e.Message);
            otherList.Visible = true;
        }
        finally
        {
            spinner.Visible = false;
        }
    }

    /// <summary>The list shows straight away; its pictures follow.</summary>
    async Task LoadPictures()
    {
        bool any = false;
        foreach (var listing in listings.Where(l => l.IconUrl != null && !pictures.ContainsKey(l.IconUrl)).ToList())
        {
            pictures[listing.IconUrl!] = Ui.Texture(await Marketplace.Picture(listing.IconUrl));
            any = true;
        }
        if (any) Fill();
    }

    void Fill()
    {
        Ui.Clear(list);
        bars.Clear();
        if (listings.Count == 0) return;
        var installed = PawnsPackage.ById(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot).ToDictionary(p => p.Key, p => p.Value.Version, StringComparer.Ordinal);
        string query = search.GetText().Trim();
        bool Has(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        var shown = listings.Where(l => query.Length == 0 || Has(l.Name) || Has(l.Author) || Has(l.Description)).ToList();
        list.Append(shown.Count == 0
            ? Ui.Text("No mod in this section matches.", "dim-label")
            : Ui.Group("", "", shown.Select(l => Row(l, installed.GetValueOrDefault(l.Id))).ToArray()));
    }

    Widget Row(Marketplace.Listing listing, string? installed)
    {
        string kind = listing.IsCode ? "Code mod" : "Game mod";
        var row = Ui.Row(listing.Name, $"{kind}{(listing.Author.Trim().Length > 0 ? " by " + listing.Author : "")}, version {listing.Version}\n{listing.Description}".TrimEnd());
        row.SubtitleLines = 3;
        row.AddPrefix(Ui.Picture(listing.Name, listing.IconUrl != null ? pictures.GetValueOrDefault(listing.IconUrl) : null));
        if (installed == listing.Version)
        {
            var label = Label.New("Installed");
            label.AddCssClass("dim-label");
            row.AddSuffix(label);
            return row;
        }
        if (downloading.TryGetValue(listing.Id, out var arrived))
        {
            var bar = bars[listing.Id] = ProgressBar.New();
            bar.ShowText = true;
            bar.Valign = Align.Center;
            bar.SetSizeRequest(140, -1);
            Show(bar, arrived);
            row.AddSuffix(bar);
            return row;
        }
        string action = installed == null ? "Install" : "Update";
        Button? button = null;
        button = Ui.Button(action, () => _ = Install(listing, button!), "suggested-action");
        button.TooltipText = $"{action} {listing.Name}";
        row.AddSuffix(button);
        return row;
    }

    internal static void Show(ProgressBar bar, Arrived arrived)
    {
        if (arrived.Part is { } part) bar.Fraction = part;
        else bar.Pulse();
        bar.Text = arrived.Bytes > 0 ? arrived.ToString() : "Downloading…";
    }

    async Task Install(Marketplace.Listing listing, Button button)
    {
        if (!Shell.RequireGameClosed("install a mod")) return;
        if (!downloading.TryAdd(listing.Id, default)) return;
        button.Sensitive = false;   // gives up the focus, or the page would jump to the first mod when the rows are made again
        Fill();
        string? temp = null;
        try
        {
            temp = await Marketplace.Download(listing, new Progress<Arrived>(arrived =>
            {
                if (!downloading.ContainsKey(listing.Id)) return;
                downloading[listing.Id] = arrived;
                if (bars.TryGetValue(listing.Id, out var bar)) Show(bar, arrived);
            }));
            Marketplace.RequireSameMod(listing, temp);
            Shell.InstallModFile(temp, fromMarketplace: Shell.MarketplaceUrl == Marketplace.Official);
        }
        catch (Exception e)
        {
            Dialog.Info("Could not download " + listing.Name, e.Message);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            downloading.Remove(listing.Id);
            Fill();
        }
    }
}
