// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gtk;
using Pawns.Install;
using Pawns.Manager.Services;
using Pawns.Shared;

namespace Pawns.Manager.Pages;

/// <summary>
/// The part of the marketplace with the game's community hangar: the list comes from its server a piece at a time, already
/// searched and sorted.
/// </summary>
sealed class HangarSection
{
    readonly DropDown order = DropDown.NewFromStrings(Hangar.Orders.Select(o => o.Name).ToArray());
    readonly DropDown category = DropDown.NewFromStrings(Hangar.Categories.Select(c => c.Code == null ? "All categories" : c.Name).ToArray());
    readonly Box list = Box.New(Orientation.Vertical, 0);
    readonly Label status = Ui.Text("", "dim-label");
    readonly Adw.Spinner spinner = Adw.Spinner.New();
    readonly Button more;
    readonly List<Hangar.Mod> mods = new();
    readonly Dictionary<string, Gdk.Texture?> pictures = new();
    /// <summary>What is downloading and how far it is, and the bars that show it. A search makes new bars.</summary>
    readonly Dictionary<string, Arrived> downloading = new();
    readonly Dictionary<string, ProgressBar> bars = new();
    CancellationTokenSource asking = new();
    HashSet<string> taken = new();
    string text = "";
    string? next;
    bool loadedOnce;

    public HangarSection()
    {
        Hangar.Layout = HangarGame.Layout;
        more = Ui.Button("Show more", () => _ = Load(fresh: false));
        more.Halign = Align.Center;
        more.Visible = false;
        foreach (var choice in new[] { order, category }) choice.OnNotify += (_, e) => { if (e.Pspec.GetName() == "selected") Reload(); };
        order.TooltipText = "Order";
        category.TooltipText = "Category";
        spinner.SetSizeRequest(32, 32);
        status.Visible = false;

        var tools = Adw.WrapBox.New();
        tools.ChildSpacing = tools.LineSpacing = 12;
        tools.Append(order);
        tools.Append(category);
        var title = Ui.Text("From the community hangar", "title-4");
        Widget = Ui.Column(12, Ui.Column(3, title, Ui.Text("Game mods that players share in the game's own hangar. There is no code in them, so they work with the loader on or off.", "dim-label")),
            tools, list, status, spinner, more);
    }

    public Widget Widget { get; }

    public void Opened()
    {
        if (!loadedOnce) _ = Load(fresh: true);
        else Fill();
        loadedOnce = true;
    }

    public void Reload() => _ = Load(fresh: true);

    /// <summary>Looks for something else. Called once the typing has paused.</summary>
    public void Search(string text)
    {
        if (this.text == text) return;
        this.text = text;
        Reload();
    }

    /// <summary>The mods of the other section. A mod in the hangar that uses one of their ids is a different one, so it stays out.</summary>
    public void LeaveOut(IEnumerable<string> ids)
    {
        taken = ids.ToHashSet(StringComparer.Ordinal);
        if (mods.RemoveAll(m => taken.Contains(m.Listing.Id)) > 0) Fill();
    }

    async Task Load(bool fresh)
    {
        asking.Cancel();   // an older question: its answer isn't wanted any more
        var mine = (asking = new CancellationTokenSource()).Token;
        if (fresh) next = null;
        more.Visible = status.Visible = false;
        spinner.Visible = true;
        try
        {
            var batch = await Hangar.Search(Hangar.Orders[(int)order.Selected].Code, Hangar.Categories[(int)category.Selected].Code, text, next, mine);
            if (mine.IsCancellationRequested) return;
            if (fresh) mods.Clear();   // only now, or the page would jump
            next = batch.Next;
            mods.AddRange(batch.Mods.Where(m => !taken.Contains(m.Listing.Id) && mods.All(o => o.Listing.Id != m.Listing.Id)));
            Fill();
            more.Label = "Show more";
            more.Visible = next != null;
            Say(mods.Count == 0 ? "No mod in this section matches." : "");
            spinner.Visible = false;
            await Task.WhenAll(mods.ToList().Select(m => LoadPicture(m, mine)));
            if (!mine.IsCancellationRequested) Fill();
        }
        catch (Exception e)
        {
            if (mine.IsCancellationRequested) return;
            if (fresh)
            {
                mods.Clear();
                Fill();
            }
            Say(e is System.Net.Http.HttpRequestException or TaskCanceledException ? "Couldn't reach the hangar. Check your internet connection and try again." : "Couldn't load the hangar: " + e.Message);
            more.Label = "Try again";
            more.Visible = true;
            spinner.Visible = false;
        }
    }

    static string Key(Hangar.Mod mod) => mod.Listing.IconUrl + mod.PictureSha256;   // a changed picture is another one

    async Task LoadPicture(Hangar.Mod mod, CancellationToken cancel)
    {
        if (pictures.ContainsKey(Key(mod))) return;
        try { if (await Hangar.Picture(mod, cancel) is { } bytes) pictures[Key(mod)] = Ui.Texture(bytes); }
        catch (OperationCanceledException) { }
    }

    void Say(string text)
    {
        status.SetText(text);
        status.Visible = text.Length > 0;
    }

    void Fill()
    {
        list.Sensitive = false;   // a button in there gives up the focus, or the page would jump
        Ui.Clear(list);
        list.Sensitive = true;
        bars.Clear();
        if (mods.Count == 0) return;
        var installed = HangarGame.Installed();
        list.Append(Ui.Group("", "", mods.Select(m => Row(m, installed)).ToArray()));
    }

    Widget Row(Hangar.Mod mod, Dictionary<string, PawnsPackage> installed)
    {
        var listing = mod.Listing;
        var row = Ui.Row(listing.Name, $"{mod.Facts}\n{listing.Description}".TrimEnd());
        row.SubtitleLines = 3;
        row.AddPrefix(Ui.Picture(listing.Name, pictures.GetValueOrDefault(Key(mod))));
        if (downloading.TryGetValue(listing.Id, out var arrived))
        {
            var bar = bars[listing.Id] = ProgressBar.New();
            bar.ShowText = true;
            bar.Valign = Align.Center;
            bar.SetSizeRequest(140, -1);
            MarketPage.Show(bar, arrived);
            row.AddSuffix(bar);
            return row;
        }
        var (has, newer) = Hangar.Compare(listing, installed);
        if (has && !newer)
        {
            var label = Label.New("Installed");
            label.AddCssClass("dim-label");
            row.AddSuffix(label);
            return row;
        }
        Button? button = null;
        button = Ui.Button(has ? "Update" : "Install", () => _ = Install(listing, button!), "suggested-action");
        button.TooltipText = $"{(has ? "Update" : "Install")} {listing.Name}";
        row.AddSuffix(button);
        return row;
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
                if (bars.TryGetValue(listing.Id, out var bar)) MarketPage.Show(bar, arrived);
            }));
            Marketplace.RequireSameMod(listing, temp);
            Shell.InstallModFile(temp, gameFilesOnly: true);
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
