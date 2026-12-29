// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pawns.Install;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>
/// The part of the marketplace with the game's community hangar: the list comes from its server a piece at a time, already
/// searched and sorted.
/// </summary>
public partial class HangarSection : UserControl
{
    readonly ObservableCollection<ListingView> rows = new();
    readonly HashSet<string> shown = new(StringComparer.Ordinal);
    /// <summary>The rows that are downloading. A search shows them again as they are.</summary>
    readonly Dictionary<string, ListingView> downloading = new(StringComparer.Ordinal);
    readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    HashSet<string> taken = new();
    string text = "";
    CancellationTokenSource asking = new(), looking = new();   // for the list, and for its pictures
    string order = Hangar.Orders[0].Code;
    string? category, next;
    bool loadedOnce;

    public HangarSection()
    {
        InitializeComponent();
        Hangar.Layout = HangarGame.Layout;
        Rows.ItemsSource = rows;
        foreach (var (name, code) in Hangar.Orders) Orders.Children.Add(Choice(name, "Order", code == order, () => order = code));
        foreach (var (name, code) in Hangar.Categories) Categories.Children.Add(Choice(name, "Category", code == category, () => category = code));
        typing.Tick += (_, _) => { typing.Stop(); _ = Load(fresh: true); };
        Loaded += (_, _) =>
        {
            if (!loadedOnce) _ = Load(fresh: true);
            else Compare();
            loadedOnce = true;
        };
        Shell.Changed += () => Dispatcher.BeginInvoke(() => { if (IsLoaded) Compare(); });   // a mod may have been added in another way
    }

    RadioButton Choice(string name, string group, bool on, Action choose)
    {
        var button = new RadioButton { Content = name, GroupName = group, IsChecked = on, Style = (Style)FindResource("FilterButton") };
        button.Checked += (_, _) => { choose(); _ = Load(fresh: true); };
        return button;
    }

    async Task Load(bool fresh)
    {
        asking.Cancel();   // an older question: its answer isn't wanted any more
        var mine = (asking = new CancellationTokenSource()).Token;
        if (fresh)
        {
            next = null;
            looking.Cancel();
            looking = new CancellationTokenSource();
        }
        More.Visibility = Visibility.Collapsed;
        Say("Asking the hangar…");
        try
        {
            var batch = await Hangar.Search(order, category, text, next, mine);
            if (mine.IsCancellationRequested) return;
            if (fresh) Clear();   // only now, or the page would jump
            next = batch.Next;
            foreach (var mod in batch.Mods.Where(m => !taken.Contains(m.Listing.Id) && shown.Add(m.Listing.Id)))
            {
                if (downloading.TryGetValue(mod.Listing.Id, out var busy))
                {
                    rows.Add(busy);
                    if (!busy.HasIcon) _ = LoadPicture(busy, mod, looking.Token);
                    continue;
                }
                var row = new ListingView(mod.Listing, mod.Facts);
                rows.Add(row);
                _ = LoadPicture(row, mod, looking.Token);
            }
            Compare();
            More.Content = "Show more";
            More.Visibility = next != null ? Visibility.Visible : Visibility.Collapsed;
            Say(rows.Count == 0 ? "No mod in this section matches." : "");
        }
        catch (Exception e)
        {
            if (mine.IsCancellationRequested) return;
            if (fresh) Clear();
            Say(e is System.Net.Http.HttpRequestException or TaskCanceledException ? "Couldn't reach the hangar. Check your internet connection and try again." : "Couldn't load the hangar: " + e.Message);
            More.Content = "Try again";
            More.Visibility = Visibility.Visible;
        }
    }

    void Clear()
    {
        rows.Clear();
        shown.Clear();
    }

    static async Task LoadPicture(ListingView row, Hangar.Mod mod, CancellationToken cancel)
    {
        try { if (await Hangar.Picture(mod, cancel) is { } bytes && !cancel.IsCancellationRequested) row.Picture(bytes); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Which of them are installed.</summary>
    void Compare()
    {
        var installed = HangarGame.Installed();
        foreach (var row in rows.Where(r => !downloading.ContainsKey(r.Listing.Id)))
        {
            var (has, newer) = Hangar.Compare(row.Listing, installed);
            row.Offer(has, newer);
        }
    }

    void Say(string text)
    {
        Status.Text = text;
        Status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Looks for something else once the typing pauses.</summary>
    public void Search(string text)
    {
        this.text = text;
        typing.Stop();
        typing.Start();
    }

    public void Reload() => _ = Load(fresh: true);

    /// <summary>The mods of the other section. A mod in the hangar that uses one of their ids is a different one, so it stays out.</summary>
    public void LeaveOut(IEnumerable<string> ids)
    {
        taken = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => taken.Contains(r.Listing.Id)).ToList()) rows.Remove(row);
    }

    void OnMore(object sender, RoutedEventArgs e) => _ = Load(fresh: false);

    async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: ListingView view }) return;
        if (!Shell.RequireGameClosed("install a mod")) return;
        if (!downloading.TryAdd(view.Listing.Id, view)) return;
        view.Show(default);
        string? temp = null;
        try
        {
            temp = await Marketplace.Download(view.Listing, new Progress<Arrived>(arrived => { if (downloading.ContainsKey(view.Listing.Id)) view.Show(arrived); }));
            Marketplace.RequireSameMod(view.Listing, temp);
            Shell.InstallModFile(temp, gameFilesOnly: true);
        }
        catch (Exception ex)
        {
            Dialog.Info("Could not download " + view.Listing.Name, ex.Message);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            downloading.Remove(view.Listing.Id);
            Compare();
        }
    }
}
