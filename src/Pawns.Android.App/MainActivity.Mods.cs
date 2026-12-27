// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Pawns.Install;

namespace PhonePatcher;

/// <summary>
/// The marketplace page. The player picks mods here, also before the game is made. The modded game gets them itself when it is on
/// its main menu, because only it can reach its own mods and only it may ask whether a mod's code is allowed to run.
/// </summary>
partial class MainActivity
{
    // These stay when Android closes the page and opens it again.
    static bool onMods, loading, unreachable;
    static List<Marketplace.Listing>? market;
    static readonly Dictionary<string, Bitmap> pictures = new();
    static readonly HashSet<string> opened = new();

    /// <summary>The way to the marketplace from the other page.</summary>
    void ModsButton()
    {
        int waiting = Picks.Wanted.Count;
        Button(waiting > 0 ? $"Free mods ({waiting} picked)" : "Free mods", () => GoToMods(true));
    }

    void GoToMods(bool there)
    {
        onMods = there;
        if (there && market == null) LoadMarket();
        else Draw();
        scroll.ScrollTo(0, 0);
    }

#pragma warning disable CA1422, CS0672 // the newer way needs Android 13, and this one still works
    public override void OnBackPressed()
    {
        if (onMods) GoToMods(false);
        else base.OnBackPressed();
    }
#pragma warning restore CA1422, CS0672

    static async void LoadMarket()
    {
        if (loading) return;
        loading = true;
        unreachable = false;
        Redraw();
        try { market = await Task.Run(() => Marketplace.Fetch(Marketplace.Official)); }
        catch (Exception e)
        {
            Android.Util.Log.Warn("PawnsPatcher", e.ToString());
            unreachable = true;
        }
        loading = false;
        Redraw();
        foreach (Marketplace.Listing mod in market ?? new())
        {
            if (mod.IconUrl == null || pictures.ContainsKey(mod.Id)) continue;
            Bitmap? picture = await Task.Run(async () => await Marketplace.Picture(mod.IconUrl) is { Length: < 2_000_000 } bytes ? await BitmapFactory.DecodeByteArrayAsync(bytes, 0, bytes.Length) : null);
            if (picture == null) continue;
            pictures[mod.Id] = picture;
            Redraw();
        }
    }

    static void Redraw()
    {
        if (onMods) front?.Draw();
    }

    void DrawMods()
    {
        Link("‹ Back", () => GoToMods(false));
        Add("Free mods", 26, Text, bottom: 8);
        Add("Pick the ones you want. The modded game gets them on its main menu, and it asks you before it runs a mod's code.", 16, Soft);

        List<string> wanted = Picks.Wanted;
        bool haveGame = Maker.Installed != null;
        if (wanted.Count > 0)
        {
            string mods = wanted.Count == 1 ? "1 mod" : $"{wanted.Count} mods";
            if (haveGame) Button($"Open the modded game to add {mods}", OpenGame, main: true);
            else Add($"You picked {mods}. Make the modded game on the page before this one. It gets {(wanted.Count == 1 ? "it" : "them")} the first time you open it.", 16, Accent);
        }

        if (market == null)
        {
            Add(unreachable ? "The marketplace could not be reached. Check your internet connection." : "Loading the marketplace…", 16, Soft, top: 10);
            if (unreachable) Button("Try again", LoadMarket);
            return;
        }
        Dictionary<string, string> inGame = Picks.InGame;
        foreach (Marketplace.Listing mod in market) Card(mod, inGame.GetValueOrDefault(mod.Id), wanted.Contains(mod.Id));
        Add("A code mod can do anything the game can do on your phone, so only take mods from people you trust. People look at every mod before it gets on this list. That helps, but it is not a promise that a mod is safe.", 14, Soft, top: 10);
        Link("Load the list again", () => { market = null; LoadMarket(); });
        Link("Send in your own mod", () => Open(Marketplace.SendIn));
    }

    void Card(Marketplace.Listing mod, string? installed, bool picked)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical, Background = Box(Panel, picked ? Accent : Line) };
        box.SetPadding(Dp(16), Dp(14), Dp(16), Dp(8));
        page.AddView(box, Wide(Dp(6), Dp(8)));

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        box.AddView(head, Wide(0, Dp(6)));
        if (pictures.TryGetValue(mod.Id, out Bitmap? picture))
        {
            var image = new ImageView(this);
            image.SetImageBitmap(picture);
            head.AddView(image, new LinearLayout.LayoutParams(Dp(48), Dp(48)) { RightMargin = Dp(12) });
        }
        var names = new LinearLayout(this) { Orientation = Orientation.Vertical };
        head.AddView(names, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        Add(mod.Name, 17, Text, bottom: 2, into: names);
        Add(mod.Byline, 14, Soft, bottom: 0, into: names);

        bool all = mod.Beginning == mod.Description || opened.Contains(mod.Id);
        if (mod.Description.Length > 0) Add(all ? mod.Description : mod.Beginning, 15, Text, bottom: 4, into: box);
        if (!all) Link("Read more", () => { opened.Add(mod.Id); Draw(); }, box);

        if (picked) Link("Picked. Tap to take it off again", () => Pick(mod, false), box);
        else if (installed == mod.Version) Add("Your modded game has it.", 15, Good, top: 4, bottom: 8, into: box);
        else Button(installed == null ? "Get" : $"Update from {installed}", () => Pick(mod, true), into: box);
    }

    void Pick(Marketplace.Listing mod, bool wanted)
    {
        Picks.Set(mod.Id, wanted);
        Draw();
    }
}
