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
///   wanted   { "mods": [ pick, ... ] }                             what the player picked on the patcher's marketplace page
///   have     { "mods": { id: version, ... }, "done": [ pick ] }    the game's mods, and which picks are dealt with
/// A pick is the id of a mod on the marketplace, or the number of one in the game's community hangar, which is a GUID.
/// Only these are exchanged. The game gets the mods from there itself and asks about their code as always, so another app that
/// pretended to be the patcher could do no more than suggest a mod.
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
        InBackground<Dictionary<Marketplace.Listing, string>?>(async () =>
        {
            Dictionary<Marketplace.Listing, string> get = new(); // each one with its pick
            Dictionary<string, string> have = PhoneMods.Installed();
            if (!await Tell(have, Array.Empty<string>())) return get; // no Pawns Patcher here, for example because a PC made this game
            string[] wanted = (await Wanted()).Except(tried ?? Array.Empty<string>()).ToArray();
            if (wanted.Length == 0) return get;
            try
            {
                if (wanted.Any(w => !Guid.TryParse(w, out _)))
                    foreach (Marketplace.Listing mod in await Marketplace.Fetch(Marketplace.Official))
                        if (wanted.Contains(mod.Id)) get[mod] = mod.Id;
                foreach (string number in wanted.Where(w => Guid.TryParse(w, out _)))
                    if (await Hangar.Get(number) is { } mod) get[mod.Listing] = number;
            }
            catch (Exception e)
            {
                Log.Info($"Pawns Patcher: {wanted.Length} mod(s) picked there, but their lists weren't reached: {e.Message}");
                return null; // they stay picked, and the next time the menu comes up is another chance
            }
            foreach (Marketplace.Listing mod in get.Keys.Where(l => have.GetValueOrDefault(l.Id) == l.Version).ToList()) get.Remove(mod);
            await Tell(have, wanted.Except(get.Values));
            Log.Info($"Pawns Patcher: {wanted.Length} mod(s) picked there, {get.Count} to get");
            return get;
        }, get =>
        {
            looking = false;
            if (get is { Count: 0 } || !GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
            if (get != null) PhoneMods.Get(PhoneMods.OpenScreen(menu), get.Keys.ToList(), null, () => Ended(get.Values.Concat(tried ?? Array.Empty<string>()).ToList()));
            else if (!saidOffline)
            {
                saidOffline = true;
                PhoneMods.OpenScreen(menu).SetStatus("The mods you picked in Pawns Patcher could not be downloaded, because there was no way to reach them. Check your internet connection. They stay picked and come the next time you are on the main menu.");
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
    static async Task<bool> Tell(IReadOnlyDictionary<string, string> have, IEnumerable<string> done)
    {
        var mods = new JsonObject();
        foreach (var (id, version) in have) mods[id] = version;
        byte[] text = Encoding.UTF8.GetBytes(new JsonObject { ["mods"] = mods, ["done"] = new JsonArray(done.Select(id => (JsonNode)id).ToArray()) }.ToJsonString());

        // If Android has closed the patcher, the first call only wakes it up: the wait for it ends too early in this game, and
        // that looks the same as no patcher at all. A moment later it is there.
        for (int tries = 1; ; tries++)
        {
            Error? wrong = await OnEngineThread<Error?>(() =>
            {
                using FileAccess? file = FileAccess.Open(Patcher + "have", FileAccess.ModeFlags.Write);
                return file == null ? FileAccess.GetOpenError() : file.StoreBuffer(text) ? null : file.GetError();
            });
            if (wrong == null) return true;
            if (tries < 3)
            {
                await Task.Delay(1500);
                continue;
            }
            if (!saidAlone) Log.Info("No Pawns Patcher on this phone to talk to: " + wrong);
            saidAlone = true;
            return false;
        }
    }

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
