// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Pawns.Install;
using Pawns.Manager.Services;
using Pawns.Shared;

namespace Pawns.Manager.Pages;

/// <summary>All mods in one place: the code mods of the marketplace first, then the game's community hangar.</summary>
public partial class MarketPage : UserControl
{
    List<Marketplace.Listing> listings = new();
    /// <summary>The rows that are downloading. A search or a reload shows them again as they are.</summary>
    readonly Dictionary<string, ListingView> downloading = new(StringComparer.Ordinal);
    bool loadedOnce;

    public MarketPage()
    {
        InitializeComponent();
        UrlBox.Text = Shell.Settings.MarketplaceUrl;
        Loaded += async (_, _) =>
        {
            if (loadedOnce) { Show(); return; }
            loadedOnce = true;
            await Load(Shell.MarketplaceUrl);
        };
    }

    async System.Threading.Tasks.Task Load(string url)
    {
        bool official = url == Marketplace.Official;
        CodeTitle.Text = official ? "Code mods" : "Mods from another list";
        CodeText.Text = "Loading the list…";
        OtherList.Visibility = Visibility.Collapsed;
        try
        {
            // Game mods come from the hangar. The official list still has some, for managers that can't look in there.
            listings = (await Marketplace.Fetch(url)).Where(l => l.IsCode || !official).ToList();
            Shell.Settings.MarketplaceUrl = official ? "" : url;
            Shell.Settings.Save();
            Community.LeaveOut(listings.Where(l => l.IsCode).Select(l => l.Id));
            CodeText.Text = official ? "They can do things a game mod can't, and they ask for your OK before they run."
                : $"They come from {url}. Code mods ask for your OK before they run.";
        }
        catch (Exception e)
        {
            listings.Clear();
            OtherList.Visibility = Visibility.Visible;
            CodeText.Text = e switch
            {
                System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } when official =>
                    "The list isn't online yet. Until it is, you can load a mod list from an address you trust:",
                System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException =>
                    "Couldn't reach the list. Check your internet connection and press Load list to try again. You can also load another mod list you trust:",
                _ => "Couldn't load the list: " + e.Message,
            };
        }
        Show();
    }

    void Show()
    {
        var installed = PawnsPackage.ById(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot).ToDictionary(p => p.Key, p => p.Value.Version, StringComparer.Ordinal);
        string query = Search.Text.Trim();
        IEnumerable<Marketplace.Listing> shown = listings;
        if (query.Length > 0)
            shown = shown.Where(l => l.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || l.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || l.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        var rows = shown.Select(l =>
        {
            if (downloading.TryGetValue(l.Id, out var busy)) return busy;
            var row = new ListingView(l);
            row.Picture(l.IconUrl);
            string? have = installed.GetValueOrDefault(l.Id);
            row.Offer(have != null, have != l.Version);
            return row;
        }).ToList();
        Rows.ItemsSource = rows;
        NoneText.Visibility = listings.Count > 0 && rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void OnLoadUrl(object sender, RoutedEventArgs e)
    {
        string url = UrlBox.Text.Trim();
        await Load(url.Length == 0 ? Marketplace.Official : url);
    }

    void OnUrlChanged(object sender, TextChangedEventArgs e) =>
        UrlHint.Visibility = UrlBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void OnSendIn(object sender, RoutedEventArgs e) => Browse(Marketplace.SendIn);
    void OnWebsite(object sender, RoutedEventArgs e) => Browse(Hangar.Website);

    static void Browse(string address)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Exception ex) { Shell.Toast("Could not open the link: " + ex.Message); }
    }

    async void OnReload(object sender, RoutedEventArgs e)
    {
        Community.Reload();
        await Load(Shell.MarketplaceUrl);
    }

    void OnSearch(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
        Show();
        Community.Search(Search.Text);
    }

    async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: ListingView view }) return;
        if (!Shell.RequireGameClosed("install a mod")) return;
        if (!downloading.TryAdd(view.Listing.Id, view)) return;
        view.Show(default);
        string? temp = null;
        try
        {
            temp = await Marketplace.Download(view.Listing, new Progress<Arrived>(view.Show));
            Marketplace.RequireSameMod(view.Listing, temp);
            Shell.InstallModFile(temp, fromMarketplace: Shell.MarketplaceUrl == Marketplace.Official);
        }
        catch (Exception ex)
        {
            Dialog.Info("Could not download " + view.Listing.Name, ex.Message);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            downloading.Remove(view.Listing.Id);
            Show();
        }
    }
}
