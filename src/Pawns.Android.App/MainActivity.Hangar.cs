// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Text;
using Android.Views.InputMethods;
using Android.Widget;
using Pawns.Install;

namespace PhonePatcher;

/// <summary>The second half of the marketplace page: mods without code from the game's own community hangar, a piece at a time.</summary>
partial class MainActivity
{
    static readonly List<Hangar.Mod> hangar = new();
    static CancellationTokenSource asking = new();
    static string hangarText = "", hangarSays = "";
    static string? hangarNext;
    static int order, category;
    static bool hangarOpened, hangarBusy;

    static async void LoadHangar(bool fresh)
    {
        hangarOpened = true;
        asking.Cancel(); // an older question: its answer isn't wanted any more
        CancellationToken mine = (asking = new CancellationTokenSource()).Token;
        if (fresh) hangarNext = null;
        (hangarBusy, hangarSays) = (true, "");
        Redraw();
        List<Hangar.Mod> came = new();
        try
        {
            Hangar.Batch batch = await Task.Run(() => Hangar.Search(Hangar.Orders[order].Code, Hangar.Categories[category].Code, hangarText, hangarNext, mine));
            if (mine.IsCancellationRequested) return;
            if (fresh) hangar.Clear();
            HashSet<string> there = hangar.Select(m => m.Number).ToHashSet();
            hangar.AddRange(came = batch.Mods.Where(m => there.Add(m.Number)).ToList());
            hangarNext = batch.Next;
            if (hangar.Count == 0) hangarSays = "No mod here matches.";
        }
        catch (Exception e)
        {
            if (mine.IsCancellationRequested) return;
            Android.Util.Log.Warn("PawnsPatcher", e.ToString());
            if (fresh) hangar.Clear();
            hangarSays = "The hangar could not be reached. Check your internet connection.";
        }
        hangarBusy = false;
        Redraw();
        await Task.WhenAll(came.Where(m => !pictures.ContainsKey(m.Number)).Select(async mod =>
        {
            try { ShowPicture(mod.Number, await Task.Run(() => Hangar.Picture(mod, CancellationToken.None))); }
            catch (Exception e) when (e is not OutOfMemoryException) { } // it just has no picture then
        }));
    }

    void DrawHangar(List<string> wanted, Dictionary<string, string> inGame)
    {
        Add("Community hangar", 22, Text, top: 26, bottom: 6);
        Add("Mods without code by other players, such as parts and planets. This is the same hangar as in the game.", 16, Soft);

        var search = new EditText(this) { Text = hangarText, Hint = "Search the hangar", TextSize = 16, InputType = InputTypes.ClassText, ImeOptions = ImeAction.Search, Background = Box(Panel, Line) };
        search.SetSingleLine(true);
        search.SetTextColor(Text);
        search.SetHintTextColor(Soft);
        search.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
        search.EditorAction += (_, e) =>
        {
            e.Handled = true;
            if (hangarText == search.Text?.Trim()) return;
            hangarText = search.Text?.Trim() ?? "";
            ((InputMethodManager)GetSystemService(InputMethodService)!).HideSoftInputFromWindow(search.WindowToken, HideSoftInputFlags.None);
            LoadHangar(fresh: true);
        };
        page.AddView(search, Wide(Dp(4), Dp(4)));
        Link($"Order: {Hangar.Orders[order].Name}", () => Choose("Order", Hangar.Orders.Select(o => o.Name), order, i => order = i));
        Link($"Show: {Hangar.Categories[category].Name}", () => Choose("Show", Hangar.Categories.Select(c => c.Name), category, i => category = i));

        // A mod in the hangar that uses the id of one above is a different one, so it stays out.
        HashSet<string> taken = (market ?? new()).Select(m => m.Id).ToHashSet();
        foreach (Hangar.Mod mod in hangar.Where(m => !taken.Contains(m.Listing.Id)))
            Card(mod.Listing, mod.Number, mod.Facts, inGame.GetValueOrDefault(mod.Listing.Id), wanted.Contains(mod.Number));

        if (hangarSays.Length > 0) Add(hangarSays, 16, Soft, top: 8);
        if (hangarBusy) Add("Asking the hangar…", 16, Soft, top: 8);
        else if (hangarNext != null || hangar.Count == 0 && !hangarSays.StartsWith("No ")) Button(hangar.Count == 0 ? "Try again" : "Show more", () => LoadHangar(fresh: hangar.Count == 0));
    }

    void Choose(string title, IEnumerable<string> names, int now, Action<int> chosen) =>
        new AlertDialog.Builder(this).SetTitle(title)!.SetSingleChoiceItems(names.ToArray(), now, (dialog, e) =>
        {
            ((IDialogInterface)dialog!).Dismiss();
            if (e.Which == now) return;
            chosen(e.Which);
            LoadHangar(fresh: true);
        })!.Show();
}
