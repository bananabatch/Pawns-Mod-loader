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
    /// <summary>Where the pictures go that aren't there yet, so that the page doesn't have to be drawn again for each one.</summary>
    readonly Dictionary<string, ImageView> frames = new();

    /// <summary>The way to the marketplace from the other page.</summary>
    void ModsButton()
    {
        int waiting = Picks.Wanted.Count;
        Button(waiting > 0 ? $"Free mods ({waiting} picked)" : "Free mods", () => GoToMods(true));
    }

    void GoToMods(bool there)
    {
        onMods = there;
        if (there && !hangarOpened) LoadHangar(fresh: true);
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
        try { market = (await Task.Run(() => Marketplace.Fetch(Marketplace.Official))).Where(m => m.IsCode).ToList(); } // the others are in the hangar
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
            ShowPicture(mod.Id, await Task.Run(() => Marketplace.Picture(mod.IconUrl)));
        }
    }

    static async void ShowPicture(string key, byte[]? bytes)
    {
        if (bytes is not { Length: > 0 and < 2_000_000 } || await BitmapFactory.DecodeByteArrayAsync(bytes, 0, bytes.Length) is not { } picture) return;
        pictures[key] = picture;
        if (front?.frames.TryGetValue(key, out ImageView? frame) == true) frame.SetImageBitmap(picture);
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

        if (Maker.Now == Step.Home && Maker.IsNewer)
        {
            Add("There is a better version of your modded game. Make it before you play: some mods need it.", 16, Accent);
            Button("Make the new version", () => { GoToMods(false); TryMake(); }, main: true);
        }
        List<string> wanted = Picks.Wanted;
        bool haveGame = Maker.Installed != null;
        if (wanted.Count > 0)
        {
            string mods = wanted.Count == 1 ? "1 mod" : $"{wanted.Count} mods";
            if (haveGame) Button($"Open the modded game to add {mods}", OpenGame, main: !Maker.IsNewer);
            else Add($"You picked {mods}. Make the modded game on the page before this one. It gets {(wanted.Count == 1 ? "it" : "them")} the first time you open it.", 16, Accent);
        }

        frames.Clear();
        Dictionary<string, string> inGame = Picks.InGame;
        if (market == null)
        {
            Add(unreachable ? "The marketplace could not be reached. Check your internet connection." : "Loading the marketplace…", 16, Soft, top: 10);
            if (unreachable) Button("Try again", LoadMarket);
            DrawHangar(wanted, inGame);
            return;
        }
        foreach (Marketplace.Listing mod in market) Card(mod, mod.Id, mod.Byline, inGame.GetValueOrDefault(mod.Id), wanted.Contains(mod.Id));
        Add("A code mod can do anything the game can do on your phone, so only take mods from people you trust. People look at every mod before it gets on this list. That helps, but it is not a promise that a mod is safe.", 14, Soft, top: 10);
        Link("Load the list again", () => { market = null; LoadMarket(); });
        Link("Send in your own mod", () => Open(Marketplace.SendIn));
        DrawHangar(wanted, inGame);
    }

    /// <param name="key">What it is picked by: its id on the marketplace, or its number in the hangar.</param>
    void Card(Marketplace.Listing mod, string key, string byline, string? installed, bool picked)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical, Background = Box(Panel, picked ? Accent : Line) };
        box.SetPadding(Dp(16), Dp(14), Dp(16), Dp(8));
        page.AddView(box, Wide(Dp(6), Dp(8)));

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        box.AddView(head, Wide(0, Dp(6)));
        if (mod.IconUrl != null)
        {
            var image = new ImageView(this);
            if (pictures.TryGetValue(key, out Bitmap? picture)) image.SetImageBitmap(picture);
            else frames[key] = image;
            head.AddView(image, new LinearLayout.LayoutParams(Dp(48), Dp(48)) { RightMargin = Dp(12) });
        }
        var names = new LinearLayout(this) { Orientation = Orientation.Vertical };
        head.AddView(names, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        Add(mod.Name, 17, Text, bottom: 2, into: names);
        Add(byline, 14, Soft, bottom: 0, into: names);

        bool all = mod.Beginning == mod.Description || opened.Contains(key);
        if (mod.Description.Length > 0) Add(all ? mod.Description : mod.Beginning, 15, Text, bottom: 4, into: box);
        if (!all) Link("Read more", () => { opened.Add(key); Draw(); }, box);

        if (picked) Link("Picked. Tap to take it off again", () => Pick(key, false), box);
        else if (installed == mod.Version || installed != null && mod.FromHangar && !Newer(mod.Version, installed)) Add("Your modded game has it.", 15, Good, top: 4, bottom: 8, into: box);
        else Button(installed == null ? "Get" : $"Update from {installed}", () => Pick(key, true), into: box);

        static bool Newer(string there, string here) => !Version.TryParse(there, out Version? theirs) || !Version.TryParse(here, out Version? ours) || theirs > ours;
    }

    void Pick(string key, bool wanted)
    {
        Picks.Set(key, wanted);
        Draw();
    }
}
