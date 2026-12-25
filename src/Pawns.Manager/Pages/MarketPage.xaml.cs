// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pawns.Install;
using Pawns.Manager.Services;
using Pawns.Shared;

namespace Pawns.Manager.Pages;

public partial class MarketPage : UserControl
{
    List<Marketplace.Listing> listings = new();
    bool loadedOnce;

    public MarketPage()
    {
        InitializeComponent();
        UrlBox.Text = Shell.Settings.MarketplaceUrl;
        Loaded += async (_, _) =>
        {
            if (loadedOnce) { if (listings.Count > 0) Show(); return; }
            loadedOnce = true;
            await Load(Shell.MarketplaceUrl);
        };
    }

    async System.Threading.Tasks.Task Load(string url)
    {
        ClosedTitle.Text = "Loading the marketplace…";
        ClosedText.Text = "";
        OtherList.Visibility = Visibility.Collapsed;
        try
        {
            listings = await Marketplace.Fetch(url);
            Shell.Settings.MarketplaceUrl = url == Marketplace.Official ? "" : url;
            Shell.Settings.Save();
            Closed.Visibility = Visibility.Collapsed;
            Tools.Visibility = Visibility.Visible;
            SourceText.Visibility = Visibility.Visible;
            SourceText.Text = (listings.Count == 1 ? "One free mod" : $"{listings.Count} free mods")
                + (url == Marketplace.Official ? ". " : $" from another list, {url}. ") + "Code mods still ask for your OK before they run.";
            Show();
        }
        catch (Exception e)
        {
            listings.Clear();
            Rows.ItemsSource = null;
            Closed.Visibility = Visibility.Visible;
            Tools.Visibility = Visibility.Collapsed;
            SourceText.Visibility = Visibility.Collapsed;
            OtherList.Visibility = Visibility.Visible;
            (ClosedTitle.Text, ClosedText.Text) = e switch
            {
                System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } when url == Marketplace.Official =>
                    ("The marketplace isn't open yet.", "When it opens, its mods show up here, every one of them free. Until then you can load a mod list from an address you trust:"),
                System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException =>
                    ("Couldn't reach the marketplace.", "Check your internet connection and press Load list to try again. You can also load another mod list you trust:"),
                _ => ("Couldn't load the marketplace.", e.Message),
            };
        }
    }

    void Show()
    {
        var installed = PawnsPackage.ScanInstalled(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot)
            .ToDictionary(p => p.Id, p => p.Version, StringComparer.Ordinal);
        string query = Search.Text.Trim();
        IEnumerable<Marketplace.Listing> shown = listings;
        if (KindCode.IsChecked == true) shown = shown.Where(l => l.IsCode);
        else if (KindGame.IsChecked == true) shown = shown.Where(l => !l.IsCode);
        if (query.Length > 0)
            shown = shown.Where(l => l.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || l.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || l.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        Rows.ItemsSource = shown.Select(l => new ListingView(l, installed.TryGetValue(l.Id, out var v) ? v : null)).ToList();
    }

    async void OnLoadUrl(object sender, RoutedEventArgs e)
    {
        string url = UrlBox.Text.Trim();
        await Load(url.Length == 0 ? Marketplace.Official : url);
    }

    void OnUrlChanged(object sender, TextChangedEventArgs e) =>
        UrlHint.Visibility = UrlBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void OnSendIn(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Marketplace.SendIn) { UseShellExecute = true }); }
        catch (Exception ex) { Shell.Toast("Could not open the link: " + ex.Message); }
    }

    async void OnReload(object sender, RoutedEventArgs e)
    {
        await Load(Shell.MarketplaceUrl);
    }

    void OnFilter(object sender, RoutedEventArgs e)
    {
        if (Rows != null && listings.Count > 0) Show();
    }

    void OnSearch(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (listings.Count > 0) Show();
    }

    async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ListingView view } button) return;
        if (!Shell.RequireGameClosed("install a mod")) return;
        button.IsEnabled = false;
        button.Content = "Downloading…";
        string? temp = null;
        try
        {
            temp = await Marketplace.Download(view.Listing);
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
            Show();
        }
    }

    public sealed class ListingView
    {
        public ListingView(Marketplace.Listing listing, string? installedVersion)
        {
            Listing = listing;
            Initials = ModItem.MakeInitials(listing.Name);
            PlaceholderBrush = ModItem.Placeholder(listing.Id);
            if (listing.IconUrl != null && Uri.TryCreate(listing.IconUrl, UriKind.Absolute, out var uri) && Marketplace.IsAllowed(uri))
            {
                try { Icon = new BitmapImage(uri); } catch { }   // loads by itself; the initials stay when it can't
            }
            bool installed = installedVersion != null;
            bool newer = installed && installedVersion != listing.Version;
            ActionText = !installed ? "Install" : newer ? "Update" : "Installed";
            CanInstall = !installed || newer;
        }

        public Marketplace.Listing Listing { get; }
        public string Name => Listing.Name;
        public string Description => Listing.Description;
        public string Byline => string.IsNullOrWhiteSpace(Listing.Author) ? $"{KindLabel}, version {Listing.Version}" : $"{KindLabel} by {Listing.Author}, version {Listing.Version}";
        public string KindLabel => Listing.IsCode ? "Code mod" : "Game mod";
        public string Initials { get; }
        public Brush PlaceholderBrush { get; }
        public ImageSource? Icon { get; }
        public bool HasIcon => Icon != null;
        public string ActionText { get; }
        public bool CanInstall { get; }
    }
}
