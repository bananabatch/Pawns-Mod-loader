// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using HarmonyLib;
using Pawns.Install;
using Pawns.Shared;
using RocketFoundry.Engine;
using RocketFoundry.Mods;
using RocketFoundry.UI;
using static Pawns.Loader.PhoneUi;

namespace Pawns.Loader;

/// <summary>
/// The code mods screen inside the game, for phones: what the manager window does on a PC. It adds mods from a file or from
/// the marketplace, asks before new code runs, switches mods on and off and shows what went wrong. Changes count from the next start.
/// </summary>
static class PhoneMods
{
    static bool changed;
    /// <summary>What is going on with a mod that is being added, or null.</summary>
    static string? busy;
    static int fills;
    /// <summary>The code mods screen that was opened last.</summary>
    static UiModal? screen;
    /// <summary>How adding a mod went, if no code mods screen was open to say it.</summary>
    static (string Text, bool Problem)? missed;

    public const string StillAdding = "A mod is being added. Wait until it is done, then try again.";
    public static bool Busy => busy != null;

    static string ModsRoot => Path.Combine(Entry.GameDataRoot, "mods");
    static LoaderSettings Settings => LoaderSettings.Load(Entry.LoaderDir);

    static readonly System.Reflection.MethodInfo? addMenuItem = AccessTools.Method(typeof(MainMenu), "AddMenuItem");
    static readonly System.Reflection.FieldInfo? continueButton = AccessTools.Field(typeof(MainMenu), "_continueButton");

    /// <summary>Puts the entry on the main menu, below the game's own ones. The game builds that page again and again, for example when the phone is turned.</summary>
    public static void Apply(Harmony harmony) => harmony.Patch(AccessTools.Method(typeof(MainMenu), "BuildMainMenu"), postfix: new HarmonyMethod(typeof(PhoneMods), nameof(AddEntry)));

    static void AddEntry(MainMenu __instance)
    {
        try
        {
            // The game makes the button itself, so it looks and sounds like the others.
            Node list = ((Node)continueButton!.GetValue(__instance)!).GetParent();
            addMenuItem!.Invoke(__instance, new object[] { list, Title(), () => { Open(__instance); }, false });
        }
        catch (Exception e)
        {
            Log.Error("Could not add CODE MODS to the main menu: " + e);
        }
    }

    /// <summary>The entry's text. It says when something needs the player.</summary>
    static string Title()
    {
        int loaded = ModHost.Entries.Count(e => e.State == "loaded"), failed = ModHost.Entries.Count(e => e.State == "failed");
        int waiting = ModHost.Entries.Count(e => e.State == "needs-approval");
        return waiting > 0 ? $"CODE MODS: {waiting} NEED{(waiting == 1 ? "S" : "")} YOUR OK"
            : StartGuard.SafeMode ? "CODE MODS: OFF THIS TIME"
            : failed > 0 ? $"CODE MODS: {failed} DIDN'T START"
            : loaded > 0 ? $"CODE MODS: {loaded} ON" : "CODE MODS";
    }

    public static void MenuReady(MainMenu menu)
    {
        // Test builds can be told to add a file that lies in the test folder, without the phone's file picker.
        if (Entry.TestBuild)
            Pawns.Api.PawnsCommands.Register("add-mod", name => Add(Open(menu), File.ReadAllBytes(Path.Combine(Entry.SharedDir, "test", Path.GetFileName(name)))));
    }

    /// <summary>The code mods screen that is open, or a new one.</summary>
    public static UiModal OpenScreen(Node owner) => screen != null && IsOpen(screen) ? screen : Open(owner);

    static UiModal Open(Node owner)
    {
        UiModal modal = Popup(owner, "Code mods");
        modal.AddAction("GET MODS", () => PhoneMarket.Open(modal));
        modal.AddAction("ADD A FILE", () => PickFile(modal));
        modal.AddAction("RESTART GAME", () => Restart(modal), primary: true);
        Text(modal, "Looking at your mods...", AppTheme.TextSecondary);
        if (!ShowBusy(modal) && missed is { } last) modal.SetStatus(last.Text, last.Problem);
        missed = null;
        screen = modal;
        Fill(modal);
        return modal;
    }

    public static bool ShowBusy(UiModal modal)
    {
        if (busy != null) modal.SetStatus(busy, problem: false);
        return busy != null;
    }

    public static void Restart(UiModal modal)
    {
        if (Busy) modal.SetStatus(StillAdding);
        else GameRestart.Now(modal);
    }

    // ---- The list --------------------------------------------------------------------------------------

    /// <summary>Reads the mods and their fingerprints in the background and then shows them. What was there stays until then.</summary>
    static void Fill(UiModal modal)
    {
        int fill = ++fills;
        InBackground(() => PawnsPackage.ScanInstalled(ModsRoot).Where(p => p.HasCode).Select(p => (Mod: p, Hash: p.CodeHash())).ToList(), mods =>
        {
            if (fill == fills && IsOpen(modal)) Show(modal, mods);
        }, problem =>
        {
            if (IsOpen(modal)) modal.SetStatus("Your mods could not be read: " + problem);
        });
    }

    static void Show(UiModal modal, List<(PawnsPackage Mod, string Hash)> mods)
    {
        Clear(modal);
        LoaderSettings settings = Settings;
        var bans = settings.Bans;

        if (mods.Count == 0)
            Text(modal, "No code mods yet. Tap GET MODS for the free ones on the marketplace. If you have a mod file (it ends in .spacemod), tap ADD A FILE and pick it.");
        foreach (var (mod, hash) in mods) Row(modal, mod, hash, settings, bans);

        if (changed) Text(modal, "Restart the game to use your changes.", AppTheme.WarningBright);
        if (mods.Count > 0) Text(modal, "Does a mod want a right click? In flight, hold your finger on the part instead.", AppTheme.TextSecondary);
        Text(modal, $"Pawns Mod Loader {Entry.Version} for Android, a test version. Mods without code are under MODS on the main menu.", AppTheme.TextDim, 11);
        if (Entry.TestBuild) Text(modal, "TEST BUILD: this copy also runs a loader from the phone's shared storage. Don't pass it on.", AppTheme.WarningBright, 11);
    }

    static void Row(UiModal modal, PawnsPackage mod, string hash, LoaderSettings settings, IReadOnlyDictionary<string, string> bans)
    {
        VBoxContainer box = CardIn(modal);
        ModHost.Entry? now = ModHost.Entries.FirstOrDefault(e => e.Package.Id == mod.Id && e.Package.Version == mod.Version);
        bool allowed = settings.IsApproved(mod.Id, hash);
        string by = mod.Author.Length > 0 ? " by " + mod.Author : "";

        if (bans.TryGetValue(mod.Id, out string? reason))
        {
            box.AddChild(Label($"{mod.Name} {mod.Version}{by}", AppTheme.TextPrimary, 14));
            box.AddChild(Label("Banned from the marketplace, so it doesn't run." + (reason.Length > 0 ? " Reason: " + reason : ""), AppTheme.DangerBright));
        }
        else if (!allowed)
        {
            box.AddChild(Label($"{mod.Name} {mod.Version}{by}", AppTheme.TextPrimary, 14));
            box.AddChild(Label("This mod has code you haven't allowed yet, so it doesn't run.", AppTheme.WarningBright));
            box.AddChild(UiKit.OutlinedButton("LOOK AT IT AND ALLOW", () => AskToAllow(modal, mod, hash, modal), accent: true));
        }
        else
        {
            box.AddChild(UiKit.ToggleRow($"{mod.Name} {mod.Version}", !settings.IsDisabled(mod.Id), on =>
            {
                LoaderSettings s = Settings;
                s.SetDisabled(mod.Id, !on);
                s.Save(Entry.LoaderDir);
                changed = true;
                modal.SetStatus("Restart the game to use your changes.", problem: false);
            }));
            (string state, UiColor color) = now?.State switch
            {
                "loaded" => ("Running.", AppTheme.Success),
                "failed" => ("It didn't start.", AppTheme.DangerBright),
                "safe-mode" => ("Left out this time, because the last start didn't finish.", AppTheme.WarningBright),
                "disabled" => ("Off.", AppTheme.TextSecondary),
                _ => ("Starts with the next restart.", AppTheme.TextSecondary),
            };
            box.AddChild(Label(state, color));
            if (now?.State == "failed") box.AddChild(UiKit.TextButton("SHOW WHAT WENT WRONG", () => ShowError(modal, now)));
        }
        box.AddChild(UiKit.TextButton("REMOVE", () => AskToRemove(modal, mod)));
    }

    static void ShowError(Node owner, ModHost.Entry entry)
    {
        UiModal modal = Popup(owner, entry.Package.Name);
        Text(modal, entry.Error ?? "No details.", null, 11);
        Text(modal, "The full log is in " + Path.Combine(Entry.SharedDir, "loader.log"), AppTheme.TextDim, 11);
        modal.AddAction("COPY", () => { DisplayServer.ClipboardSet($"{entry.Package.Id} {entry.Package.Version}\n{entry.Error}"); modal.SetStatus("Copied.", problem: false); });
    }

    // ---- Adding, allowing and removing -----------------------------------------------------------------

    static void PickFile(UiModal modal)
    {
        if (Busy) { modal.SetStatus(StillAdding); return; }
        // Android has no file type for .spacemod, so the picker shows every file and the content is checked instead.
        NativeFilePicker.OpenFile(modal, "*", "Mod", "Pick a mod file", path =>
        {
            byte[] bytes;
            try { bytes = NativeFilePicker.ReadAllBytes(path, 256 * 1024 * 1024); }
            catch (Exception e) { modal.SetStatus("That file could not be read: " + e.Message); return; }
            Add(modal, bytes);
        }, message => modal.SetStatus(message));
    }

    static void Add(UiModal modal, byte[] bytes)
    {
        if (Busy) { modal.SetStatus(StillAdding); return; }
        Say(modal, "Adding the mod...");
        var bans = Settings.Bans;
        InBackground(() => Install(bytes, bans, null), added =>
        {
            var (mod, hash, _) = added;
            UiModal? list = Tell(modal, mod.HasCode ? "" : WithoutCode(mod), problem: false);
            if (list != null && mod.HasCode && !Settings.IsApproved(mod.Id, hash)) AskToAllow(list, mod, hash, list);
            PhoneHandover.Changed();
        }, problem => Tell(modal, problem, problem: true));
    }

    /// <summary>Gets mods from the marketplace, one after the other, and then asks about their code.</summary>
    /// <param name="each">Told about each one that is through, and whether it was added.</param>
    /// <param name="ended">Called after the last one.</param>
    public static void Get(UiModal from, IReadOnlyList<Marketplace.Listing> wanted, Action<Marketplace.Listing, bool>? each, Action ended)
    {
        var added = new List<(PawnsPackage Mod, string Hash)>();
        var problems = new List<string>();
        var notes = new List<string>();
        Next(0);

        void Next(int i)
        {
            if (i == wanted.Count) { End(); return; }
            Marketplace.Listing listing = wanted[i];
            string count = wanted.Count > 1 ? $" ({i + 1} of {wanted.Count})" : "";
            Say(from, $"Getting {listing.Name}{count}...");
            var bans = Settings.Bans;
            var progress = new Steps(arrived => Say(from, arrived.Part == 1 ? $"Adding {listing.Name}{count}..." : $"Getting {listing.Name}{count}: {arrived}"));
            InBackground(async () => Install(await Marketplace.Get(listing, progress), bans, listing), it =>
            {
                added.Add((it.Mod, it.Hash));
                if (it.LeftOut) notes.Add($"{it.Mod.Name} also has code in it. Nobody checks that in the hangar, so it was left out.");
                each?.Invoke(listing, true);
                Next(i + 1);
            }, problem =>
            {
                problems.Add($"{listing.Name} could not be added: {problem.TrimEnd('.')}.");
                each?.Invoke(listing, false);
                Next(i + 1);
            });
        }

        void End()
        {
            string text = added.Count switch
            {
                0 => "",
                1 => added[0].Mod.HasCode ? $"{added[0].Mod.Name} is added. Restart the game when you have everything you want." : WithoutCode(added[0].Mod),
                _ => $"{added.Count} mods are added. " + (added.Any(a => a.Mod.HasCode) ? "Restart the game when you have everything you want." : "They have no code, so you find them under MODS on the main menu."),
            };
            if (notes.Count > 0) text += " " + string.Join(' ', notes);
            if (problems.Count > 0) text = $"{text} {string.Join(' ', problems)}{(wanted.All(w => w.FromHangar) ? "" : " You can try again under GET MODS.")}".Trim();
            UiModal? shown = Tell(from, text, problems.Count > 0);
            if (shown != null) AskInTurn(shown, added.Where(a => a.Mod.HasCode && !Settings.IsApproved(a.Mod.Id, a.Hash)).ToList(), 0);
            ended();
        }
    }

    /// <summary>How far a download is. It says so on a thread of its own, and only the main one may touch the screen.</summary>
    sealed class Steps(Action<Arrived> show) : IProgress<Arrived>
    {
        public void Report(Arrived arrived) => Callable.From(() => show(arrived)).CallDeferred();
    }

    static void AskInTurn(UiModal owner, List<(PawnsPackage Mod, string Hash)> mods, int i)
    {
        if (i == mods.Count || !IsOpen(owner)) return;
        AskToAllow(owner, mods[i].Mod, mods[i].Hash, screen, fromMarketplace: true).Closed += () => AskInTurn(owner, mods, i + 1);
    }

    /// <param name="listing">What the marketplace says the file is, or null when the player picked it.</param>
    /// <returns>LeftOut: it came from the hangar with code in it, and that wasn't installed.</returns>
    static (PawnsPackage Mod, string Hash, bool LeftOut) Install(byte[] bytes, IReadOnlyDictionary<string, string> bans, Marketplace.Listing? listing)
    {
        bool hangar = listing is { FromHangar: true };
        Dictionary<string, byte[]> files = hangar ? ModInstaller.ReadArchive(new MemoryStream(bytes)) : ModFile.Read(bytes, ModsRoot);
        if (listing != null) Marketplace.RequireSameMod(listing, files);
        bool leftOut = hangar && Hangar.OnlyGameFiles(files, ModsRoot);
        if (ModInstaller.IdOf(files) is { } id && bans.TryGetValue(id, out string? reason))
            throw new InvalidOperationException(PhoneBans.Text(id, reason) + " It was not added.");
        // The fingerprint comes from the file itself, because other apps may be able to change the mods folder.
        string hash = PawnsPackage.ContentHash(files.Where(f => PawnsPackage.IsCodeFile(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal));
        PawnsPackage mod = ModInstaller.InstallFiles(files, ModsRoot);
        ModStore.InvalidateCache();
        if (mod.HasCode && mod.CodeHash() != hash)
            throw new InvalidDataException($"Something changed the code of {mod.Name} while it was being added, so don't allow it. Remove it and add it again.");
        Log.Info($"Added {mod.Id} {mod.Version}{(mod.HasCode ? ", with code" : "")}{(hangar ? ", from the hangar" : listing != null ? ", from the marketplace" : "")}");
        changed |= mod.HasCode;
        return (mod, hash, leftOut);
    }

    static string WithoutCode(PawnsPackage mod) => $"{mod.Name} is added. It has no code, so you find it under MODS on the main menu.";

    /// <summary>The mods that are here and in use, with and without code: id and version.</summary>
    public static Dictionary<string, string> Installed() => PawnsPackage.ScanInstalled(ModsRoot).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Version);

    /// <summary>Says what is going on, on whatever screen of ours is open.</summary>
    static void Say(UiModal from, string text)
    {
        busy = text;
        Shown(from)?.SetStatus(text, problem: false);
    }

    /// <summary>The screen a mod was added from or, if that is closed by now, the code mods screen. Null when neither is open.</summary>
    static UiModal? Shown(UiModal from) => IsOpen(from) ? from : screen != null && IsOpen(screen) ? screen : null;

    /// <summary>Says how adding a mod went and refreshes the list. If no screen of ours is open any more, that waits for the next one.</summary>
    /// <returns>The screen that shows it, or null.</returns>
    static UiModal? Tell(UiModal from, string text, bool problem)
    {
        busy = null;
        UiModal? shown = Shown(from);
        if (shown != null) shown.SetStatus(text, problem);
        else missed = (text, problem);
        if (screen != null && IsOpen(screen)) Fill(screen);
        return shown;
    }

    /// <summary>The game's own import, on whatever thread it runs, put a mod with code here. Its code has to be allowed too.</summary>
    public static void Imported(string folder) => InBackground(() =>
    {
        // Only a mod that is in use: the game also installs into the folders of worlds.
        PawnsPackage? mod = PawnsPackage.ScanInstalled(ModsRoot).FirstOrDefault(p => p.HasCode && Path.GetFullPath(p.Directory) == Path.GetFullPath(folder));
        return (Mod: mod, Hash: mod?.CodeHash() ?? "");
    }, imported =>
    {
        if (imported.Mod is not { } mod || Settings.IsApproved(mod.Id, imported.Hash)) return;
        changed = true;
        if (Godot.Engine.GetMainLoop() is SceneTree { CurrentScene: { } scene }) AskToAllow(scene, mod, imported.Hash, null);
    }, _ => { });

    /// <summary>
    /// Makes the protected copy first and shows what is in that copy, so the player decides about exactly the code that would run.
    /// </summary>
    /// <param name="list">The code mods screen, if it is open.</param>
    static UiModal AskToAllow(Node owner, PawnsPackage mod, string hash, UiModal? list, bool fromMarketplace = false)
    {
        UiModal modal = Popup(owner, $"Allow {mod.Name}?");
        if (Settings.Bans.TryGetValue(mod.Id, out string? reason))
        {
            Text(modal, PhoneBans.Text(mod.Name, reason) + " Its code won't run.");
            modal.AddAction("CLOSE", modal.Close, primary: true);
            return modal;
        }
        Text(modal, "Looking at the code...", AppTheme.TextSecondary);
        InBackground(() => ApprovalText(mod, hash, CodeStore.Protect(mod, hash), fromMarketplace), text =>
        {
            if (!IsOpen(modal)) return;
            Clear(modal);
            Text(modal, text);
            modal.AddAction("NOT NOW", modal.Close);
            modal.AddAction("ALLOW CODE", () =>
            {
                LoaderSettings s = Settings;
                s.Approve(mod.Id, hash);
                s.SetDisabled(mod.Id, false);
                s.Save(Entry.LoaderDir);
                Log.Info($"{mod.Id} {mod.Version}: code allowed by the player ({hash[..16]})");
                changed = true;
                modal.Close();
                if (list == null) Open(owner);   // there the player sees that a restart is needed
                else if (IsOpen(list)) Fill(list);
            }, primary: true);
        }, problem =>
        {
            if (!IsOpen(modal)) return;
            Clear(modal);
            Text(modal, "This mod can't be allowed right now: " + problem);
        });
        return modal;
    }

    static string ApprovalText(PawnsPackage mod, string hash, string codeDirectory, bool fromMarketplace)
    {
        var text = new StringBuilder($"{mod.Name} {mod.Version}{(mod.Author.Length > 0 ? " by " + mod.Author : "")} contains code. "
            + (fromMarketplace ? "It comes from the marketplace, where a person looks at every version before it is added. That helps, but it is not a promise that it is safe. " : "Unless you got it from the marketplace, nobody has checked it. ")
            + "A code mod can do anything this game can do on your phone, like changing your worlds and using the internet, so only allow it if you trust the person who made it.\n\n");
        List<CodeScan.Finding> findings;
        try { findings = CodeScan.Folder(codeDirectory); }
        catch (Exception e) { findings = new() { new($"do anything: its code could not be looked into ({e.Message})", true) }; }
        if (findings.Any(f => f.Unusual))
        {
            text.Append("A quick look through the code found that this mod can:\n");
            foreach (var f in findings) text.Append("  •  ").Append(f.Text).Append('\n');
            text.Append("That can be fine, but ask its maker why if it isn't obvious.\n\n");
        }
        else
        {
            text.Append("A quick look through the code found nothing unusual. That is not a promise that it is safe.\n\n");
        }
        if (Pawns.Shared.GameVersion.Differs(mod.GameVersion, Entry.GameVersion))
            text.Append($"It was made for Rocket Foundry {mod.GameVersion} and you have {Entry.GameVersion}, so it may not work.\n\n");
        return text.Append($"Code fingerprint: {hash[..16]}\nIf the code changes, you will be asked again.").ToString();
    }

    static void AskToRemove(UiModal list, PawnsPackage mod) =>
        KeepClear(UiModal.Confirm(list, $"Remove {mod.Name}?", "This deletes the mod from your phone. Worlds that use it won't open until you add it again.", "REMOVE", () =>
        {
            try
            {
                ModInstaller.Uninstall(ModsRoot, mod.Id);
                ModStore.InvalidateCache();
                LoaderSettings s = Settings;
                s.Forget(mod.Id);
                s.Save(Entry.LoaderDir);
                CodeStore.Remove(mod.Id);
                Log.Info("Removed " + mod.Id);
                changed = true;
                PhoneHandover.Changed();
            }
            catch (Exception e) { list.SetStatus($"Could not remove {mod.Name}: {e.Message}"); }
            Fill(list);
        }, destructive: true));
}
