// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Pawns.Install;
using Pawns.Shared;
using RocketFoundry.UI;
using static Pawns.Loader.PhoneUi;

namespace Pawns.Loader;

/// <summary>
/// What this game and Pawns Patcher on the same phone tell each other. Android keeps their files apart, so the patcher offers
/// two small ones, which the game's engine can open like a picked file:
///   wanted   { "mods": [ id, ... ] }                             what the player picked on the patcher's marketplace page
///   have     { "mods": { id: version, ... }, "done": [ id ] }    the game's mods, and which picks are dealt with
/// Only names of mods are exchanged. The game gets the mods from the official marketplace itself and asks about their code as
/// always, so another app that pretended to be the patcher could do no more than suggest a mod from there.
/// </summary>
static class PhoneHandover
{
    const string Patcher = "content://io.github.bananabatch.pawnsmodloader.mods/";

    static MainMenu? menu;
    static bool watching, looking, saidOffline, saidAlone;

    public static void MenuReady(MainMenu now)
    {
        menu = now;
        if (!watching)
        {
            watching = true;
            now.GetTree().Root.FocusEntered += () => Look(); // coming back from the patcher while the game was still open
        }
        Look();
    }

    /// <summary>Tells the patcher which mods are here, and gets the ones the player picked there. Only on the main menu, where nothing is in the way.</summary>
    /// <param name="tried">Mods that just had their try, so that one that can't be had isn't asked for over and over.</param>
    static void Look(IEnumerable<string>? tried = null)
    {
        if (looking || PhoneMods.Busy || menu == null || !GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
        looking = true;
        // Not on the main thread: Android may have to start the patcher first, and that takes a second or two.
        InBackground<List<Marketplace.Listing>?>(async () =>
        {
            List<Marketplace.Listing> get = new();
            Dictionary<string, string> have = PhoneMods.Installed();
            if (!await Tell(have, Array.Empty<string>())) return get; // no Pawns Patcher here, for example because a PC made this game
            string[] wanted = (await Wanted()).Except(tried ?? Array.Empty<string>()).ToArray();
            if (wanted.Length == 0) return get;
            List<Marketplace.Listing> market;
            try { market = await Marketplace.Fetch(Marketplace.Official); }
            catch (Exception e)
            {
                Log.Info($"Pawns Patcher: {wanted.Length} mod(s) picked there, but the marketplace wasn't reached: {e.Message}");
                return null; // they stay picked, and the next time the menu comes up is another chance
            }
            get.AddRange(market.Where(l => wanted.Contains(l.Id) && have.GetValueOrDefault(l.Id) != l.Version));
            await Tell(have, wanted.Except(get.Select(l => l.Id)));
            Log.Info($"Pawns Patcher: {wanted.Length} mod(s) picked there, {get.Count} to get");
            return get;
        }, get =>
        {
            looking = false;
            if (get is { Count: 0 } || !GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
            if (get != null) PhoneMods.Get(PhoneMods.OpenScreen(menu), get, null, () => Ended(get.Select(l => l.Id).Concat(tried ?? Array.Empty<string>()).ToList()));
            else if (!saidOffline)
            {
                saidOffline = true;
                PhoneMods.OpenScreen(menu).SetStatus("The mods you picked in Pawns Patcher could not be downloaded, because the marketplace could not be reached. Check your internet connection. They stay picked and come the next time you are on the main menu.");
            }
        }, _ => looking = false);
    }

    /// <summary>Each pick gets one try. What didn't work is said on the screen, and the player can get it there again.</summary>
    static void Ended(List<string> tried) => InBackground<bool>(() => Tell(PhoneMods.Installed(), tried), told =>
    {
        if (told) Look(tried); // in case something was picked in the meantime
    }, _ => { });

    /// <summary>After mods were added or removed inside the game.</summary>
    public static void Changed() => InBackground<bool>(() => Tell(PhoneMods.Installed(), Array.Empty<string>()), _ => { }, _ => { });

    static Task<string[]> Wanted() => OnEngineThread(() =>
    {
        using FileAccess? file = FileAccess.Open(Patcher + "wanted", FileAccess.ModeFlags.Read);
        if (file == null) Log.Warn("Pawns Patcher: what was picked there could not be read: " + FileAccess.GetOpenError());
        if (file == null || file.GetLength() is 0 or > 100_000) return Array.Empty<string>();
        var root = JsonNode.Parse(Encoding.UTF8.GetString(file.GetBuffer((long)file.GetLength()))) as JsonObject;
        return (root?["mods"] as JsonArray ?? new JsonArray()).OfType<JsonValue>().Select(v => v.TryGetValue(out string? id) ? id : "").Where(id => id.Length > 0).Distinct().ToArray();
    });

    /// <returns>False when there is no Pawns Patcher that listens.</returns>
    static Task<bool> Tell(IReadOnlyDictionary<string, string> have, IEnumerable<string> done) => OnEngineThread(() =>
    {
        var mods = new JsonObject();
        foreach (var (id, version) in have) mods[id] = version;
        var text = new JsonObject { ["mods"] = mods, ["done"] = new JsonArray(done.Select(id => (JsonNode)id).ToArray()) };
        using FileAccess? file = FileAccess.Open(Patcher + "have", FileAccess.ModeFlags.Write);
        if (file == null && !saidAlone)
        {
            saidAlone = true;
            Log.Info("No Pawns Patcher on this phone to talk to: " + FileAccess.GetOpenError());
        }
        return file != null && file.StoreBuffer(Encoding.UTF8.GetBytes(text.ToJsonString()));
    });

    /// <summary>Opening another app's file is a call into Android, and only the engine's own threads are sure to be set up for that.</summary>
    static async Task<T> OnEngineThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        long task = WorkerThreadPool.AddTask(Callable.From(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }));
        try { return await done.Task; }
        finally { WorkerThreadPool.WaitForTaskCompletion(task); } // it is through by now, and this lets the engine forget it
    }
}
