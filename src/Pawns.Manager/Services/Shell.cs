// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Pawns.Install;
using Pawns.Shared;

namespace Pawns.Manager.Services;

public enum LoaderState { NoGame, NotInstalled, Off, On, RemovedByUpdate, Outdated }

/// <summary>Shared state and the actions the pages run. Pages refresh when <see cref="Changed"/> fires.
/// What differs per system is in Shell.Windows.cs, Shell.Linux.cs and Shell.Mac.cs.</summary>
public static partial class Shell
{
    public static ManagerSettings Settings { get; private set; } = new();
    public static Game? Game { get; private set; }
    public static MainWindow? Window { get; set; }

    public static event Action? Changed;
    public static void NotifyChanged()
    {
        KeepChoices();
        KeepBans();
        Changed?.Invoke();
    }

    /// <summary>The loader files shipped beside the manager.</summary>
    public static string BundledLoaderDir => Path.Combine(AppContext.BaseDirectory, "loader");
    public static string Version => typeof(Shell).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    public static void Init()
    {
        Settings = ManagerSettings.Load();
        if (!OperatingSystem.IsMacOS())
        {
            if (InKnownPlaces() is { } dir) SetGame(dir);
            return;
        }
        // macOS may first ask the player whether this app may look into a folder. The window shouldn't wait for that answer.
        looking = Task.Run(InKnownPlaces);
        if (!((IAsyncResult)looking).AsyncWaitHandle.WaitOne(500) || !looking.IsCompletedSuccessfully || looking.Result is not { } found) return;
        looking = null;   // only good once: a later search is for a game that was moved
        SetGame(found);
    }

    /// <summary>On a Mac: the look at the known places that Init started, until its answer was used.</summary>
    static Task<string?>? looking;

    static string? InKnownPlaces() => Pawns.Manager.Services.Game.Validate(Settings.GameDir) ?? GameFinder.Nearby();

    /// <summary>A newer version of this program and the page to get it from, once the marketplace has said so.</summary>
    public static (string Version, string Page)? NewerLoader { get; private set; }

    /// <summary>The banned mods as the marketplace lists them now, or null when it wasn't reached: then the last known ones count.</summary>
    static Dictionary<string, string>? bans;

    /// <summary>Asks the marketplace once for a newer loader and for banned mods.</summary>
    public static async Task ReadNews()
    {
        try { (bans, NewerLoader) = await Marketplace.News(); }
        catch { return; }   // offline, or the marketplace is down: nothing to tell
        NotifyChanged();

        var hit = PawnsPackage.ScanInstalled(Game?.ModsRoot ?? ModInstaller.DefaultModsRoot, new List<string>())
            .Where(p => bans.ContainsKey(p.Id)).ToList();
        var told = Settings.ToldBans;
        Settings.ToldBans = hit.Select(p => p.Id).ToList();
        if (!told.SequenceEqual(Settings.ToldBans)) Settings.Save();
        hit.RemoveAll(p => told.Contains(p.Id));
        if (hit.Count == 0) return;

        string title = hit.Count == 1 ? $"{hit[0].Name} was banned" : $"{hit.Count} of your mods were banned";
        string text = string.Join("\n\n", hit.Select(p => BanText(p.Name, bans[p.Id], p.HasCode))) + (hit.Count == 1 ? "\n\nYou can uninstall it on the Mods page." : "\n\nYou can uninstall them on the Mods page.");
        if (Loader != LoaderState.Outdated || !hit.Any(p => p.HasCode)) Dialog.Info(title, text);
        else if (Dialog.Confirm(title, text, "Update the loader")) SwitchLoaderOn();
    }

    /// <summary>Banned mods by id, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> Bans =>
        bans ?? (Game != null ? LoaderSettings.Load(Game.Injector.LoaderDir).Bans : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    public static string BanText(string name, string reason, bool hasCode) =>
        $"{name} was banned from the marketplace{(reason.Length > 0 ? ": " + reason.TrimEnd('.') : "")}. "
        + (hasCode ? Loader == LoaderState.Outdated ? "Its code still runs until you update the loader." : "Its code won't run any more." : "It's a game mod, so the game itself still loads it.");

    /// <summary>Writes the bans where the loader reads them, so they also count when the game is started without the manager.</summary>
    static void KeepBans()
    {
        if (bans == null || Game == null || !Directory.Exists(LoaderFiles.Home(Game.Injector.LoaderDir))) return;
        // After a game update KeepChoices still has to put the allowed mods back; a new file here would be in its way.
        if (!File.Exists(LoaderFiles.Settings(Game.Injector.LoaderDir)) && File.Exists(KeptChoices)) return;
        try
        {
            var settings = LoaderSettings.Load(Game.Injector.LoaderDir);
            var known = settings.Bans;
            if (known.Count == bans.Count && bans.All(b => known.TryGetValue(b.Key, out var reason) && reason == b.Value)) return;
            settings.Bans = bans;
            settings.Save(Game.Injector.LoaderDir);
            KeepChoices();
        }
        catch (Exception e)
        {
            Toast("Could not save the marketplace's list of banned mods: " + e.Message);
        }
    }

    /// <summary>True while the computer is being searched for the game.</summary>
    public static bool Searching { get; private set; }

    /// <summary>Looks through the usual folders for the game, without holding up the window.</summary>
    public static async Task SearchForGame()
    {
        if (Game != null || Searching) return;
        Searching = true;
        NotifyChanged();
        string? dir = null;
        try { if (looking != null) dir = await looking; }
        catch { }
        looking = null;
        try { dir ??= await Task.Run(() => GameFinder.Everywhere(TimeSpan.FromSeconds(20))); }
        catch { }   // not finding it is fine: the window says how to choose the folder
        Searching = false;
        if (dir != null && Game == null)
        {
            bool known = dir == Settings.GameDir;
            SetGame(dir);
            if (!known) Toast((OperatingSystem.IsMacOS() ? "Found Rocket Foundry: " : "Found Rocket Foundry in ") + dir);
        }
        NotifyChanged();
    }

    public static void SetGame(string dir)
    {
        Game = new Game(dir);
        // For another copy of the game, "a game update switched the loader off" would be wrong.
        if (Settings.GameDir.Length > 0 && !string.Equals(Settings.GameDir, Game.GameDir, StringComparison.OrdinalIgnoreCase))
            Settings.WantLoaderOn = OperatingSystem.IsMacOS() && Game.Injector.IsHooked;   // on a Mac a moved game still has its copy
        Settings.GameDir = Game.GameDir;
        Settings.Save();
        NotifyChanged();
    }

    public static void Toast(string message) => Window?.ShowToast(message);

    public static LoaderState Loader
    {
        get
        {
            if (Game == null) return LoaderState.NoGame;
            var inj = Game.Injector;
            // The game's own updater swaps the whole data folder, and the loader's files go with it.
            if (!inj.HasLoaderFiles) return Settings.WantLoaderOn ? LoaderState.RemovedByUpdate : LoaderState.NotInstalled;
            if (!inj.IsHooked) return Settings.WantLoaderOn ? LoaderState.RemovedByUpdate : LoaderState.Off;
            return IsOutdated() ? LoaderState.Outdated : LoaderState.On;
        }
    }

    static string KeptChoices => Path.Combine(ManagerSettings.Folder, "allowed.json");

    /// <summary>
    /// The allowed and switched-off mods are in the game's data folder, which a game update deletes. This keeps a copy
    /// beside the manager's settings and puts it back after an update, so nobody has to allow every mod again. Allowing
    /// is tied to the exact code, so a changed mod is still asked about.
    /// </summary>
    static void KeepChoices()
    {
        if (Game == null) return;
        try
        {
            string live = LoaderFiles.Settings(Game.Injector.LoaderDir);
            string kept = KeptChoices;
            if (File.Exists(live))
            {
                if (File.Exists(kept) && File.ReadAllBytes(kept).AsSpan().SequenceEqual(File.ReadAllBytes(live))) return;
                Directory.CreateDirectory(ManagerSettings.Folder);
                File.Copy(live, kept, overwrite: true);
            }
            else if (Settings.WantLoaderOn && File.Exists(kept) && !Game.IsRunning)
            {
                Directory.CreateDirectory(LoaderFiles.Home(Game.Injector.LoaderDir));
                File.Copy(kept, live);
            }
        }
        catch
        {
            // Only a convenience: without it the player allows the mods again.
        }
    }

    static bool IsOutdated()
    {
        try
        {
            string bundled = Path.Combine(BundledLoaderDir, Injector.LoaderDll);
            string installed = Path.Combine(Game!.Injector.LoaderDir, Injector.LoaderDll);
            if (!File.Exists(bundled) || !File.Exists(installed)) return false;
            // Any difference counts: the game should run exactly the loader this manager ships.
            return !File.ReadAllBytes(bundled).AsSpan().SequenceEqual(File.ReadAllBytes(installed));
        }
        catch
        {
            return false;
        }
    }

    // ---- Loader on / off / remove --------------------------------------------------------------------

    public static bool SwitchLoaderOn()
    {
        if (!RequireGame() || !RequireGameClosed("switch the loader on")) return false;
        try
        {
            if (!File.Exists(Path.Combine(BundledLoaderDir, Injector.LoaderDll)))
                throw new FileNotFoundException(LoaderMissing);
            Busy("Getting the game ready for mods…", () => Game!.Injector.Inject(BundledLoaderDir));
            Settings.WantLoaderOn = true;
            Settings.Save();
            Toast(OperatingSystem.IsMacOS()
                ? "The loader is on. Start the game from here to play with your code mods."
                : "Pawns Mod Loader is on. Code mods run the next time the game starts.");
            return true;
        }
        catch (Exception e)
        {
            Dialog.Info("Could not switch the loader on", e.Message);
            return false;
        }
        finally
        {
            NotifyChanged();
        }
    }

    public static bool SwitchLoaderOff()
    {
        if (!RequireGame() || !RequireGameClosed("switch the loader off")) return false;
        try
        {
            Game!.Injector.Eject();
            Settings.WantLoaderOn = false;
            Settings.Save();
            Toast(OperatingSystem.IsMacOS()
                ? "The loader is off. Launch game starts your own Rocket Foundry now, without code mods."
                : "Loader switched off. The game is back to normal; your mods still work as game mods.");
            return true;
        }
        catch (Exception e)
        {
            Dialog.Info("Could not switch the loader off", e.Message);
            return false;
        }
        finally
        {
            NotifyChanged();
        }
    }

    public static bool UninstallEverything()
    {
        if (!Dialog.Confirm("Uninstall Pawns Mod Loader?",
                (OperatingSystem.IsMacOS()
                    ? "This deletes the copy of the game that runs your code mods and the loader's settings, "
                    : "This takes the loader out of Rocket Foundry, restores the game's original file and deletes the loader's settings, ")
                + "including which code mods you allowed.\n\nYour mods stay installed. Game mods keep working; code mods just won't run.",
                "Uninstall", danger: true))
            return false;
        if (Game != null)
        {
            if (!RequireGameClosed("uninstall the loader")) return false;
            try
            {
                Game.Injector.Remove();
            }
            catch (Exception e)
            {
                Dialog.Info("Could not uninstall", e.Message);
                return false;
            }
        }
        ManagerSettings.DeleteAll();
        Dialog.Info("Pawns Mod Loader is uninstalled",
            (OperatingSystem.IsMacOS() ? "Your own Rocket Foundry was never changed. " : "The game is back to how it was. ") + HowToDeleteManager);
        Quit();
        return true;
    }

    // ---- Mods ----------------------------------------------------------------------------------------

    public static void InstallModFile(string path, bool fromMarketplace = false)
    {
        if (!RequireGameClosed("install a mod")) return;
        try
        {
            string modsRoot = Game?.ModsRoot ?? ModInstaller.DefaultModsRoot;
            var files = ModFile.Read(path, modsRoot, (name, sources) => SourceBuilder.Build(
                Game ?? throw new InvalidOperationException("Source files are built with your game's files. Choose the game in Settings first."), name, sources));
            if (ModInstaller.IdOf(files) is { } id && Bans.TryGetValue(id, out string? reason))
            {
                Dialog.Info("This mod is banned", $"{id} was banned from the marketplace{(reason.Length > 0 ? ": " + reason.TrimEnd('.') : "")}. It was not installed.");
                return;
            }
            var package = ModInstaller.InstallFiles(files, modsRoot);
            Toast($"Installed {package.Name} {package.Version}.");
            NotifyChanged();
            if (package.HasCode && Game != null
                && !LoaderSettings.Load(Game.Injector.LoaderDir).IsApproved(package.Id, package.CodeHash()))
                Approve(package, fromMarketplace);
        }
        catch (Exception e)
        {
            Dialog.Info("Could not install " + Path.GetFileName(path), e.Message);
        }
    }

    public static void Approve(PawnsPackage package, bool fromMarketplace = false)
    {
        if (!RequireGame()) return;
        if (Bans.TryGetValue(package.Id, out string? reason))
        {
            Dialog.Info("This mod is banned", BanText(package.Name, reason, hasCode: true));
            return;
        }
        string hash = package.CodeHash();
        if (!Dialog.Confirm($"Allow code from {package.Name}?", ApprovalText(package, hash, fromMarketplace), "Allow code")) return;

        var settings = LoaderSettings.Load(Game!.Injector.LoaderDir);
        settings.Approve(package.Id, hash);
        settings.SetDisabled(package.Id, false);
        Directory.CreateDirectory(LoaderFiles.Home(Game.Injector.LoaderDir));
        settings.Save(Game.Injector.LoaderDir);
        Toast(Game.IsRunning ? $"{package.Name} is allowed. Restart the game to run it." : $"{package.Name} is allowed.");
        NotifyChanged();
    }

    /// <summary>What the player reads before allowing a mod's code: who made it, whether anyone checked it, what it can do.</summary>
    public static string ApprovalText(PawnsPackage package, string hash, bool fromMarketplace = false)
    {
        var text = new System.Text.StringBuilder();
        text.Append($"{package.Name} {package.Version}").Append(string.IsNullOrWhiteSpace(package.Author) ? "" : $" by {package.Author}").Append(" contains code. ");
        text.Append(fromMarketplace
            ? "It comes from the marketplace, where a person looks at every version before it is added. That helps, but it is not a promise that it is safe. "
            : "Unless you got it from the marketplace, nobody has checked it. ");
        text.Append("Code mods have the same access to your computer as any program you run, so only allow it if you trust the person who made it.\n\n");

        List<CodeScan.Finding> findings;
        try { findings = CodeScan.Folder(package.CodeDirectory); }
        catch (Exception e) { findings = new() { new($"do anything: its code could not be looked into ({e.Message})", true) }; }
        if (findings.Any(f => f.Unusual))
        {
            text.Append("A quick look through the code found that this mod can:\n");
            foreach (var f in findings) text.Append("  •  ").Append(f.Text).Append('\n');
            text.Append("That can be fine, but ask its maker why if it isn't obvious.\n\n");
        }
        else
        {
            text.Append("A quick look through the code found nothing unusual").Append(findings.Count > 0 ? $" (it can {findings[0].Text})" : "").Append(". That is not a promise that it is safe.\n\n");
        }

        if (GameVersion.Differs(package.GameVersion, Game?.Version))
            text.Append($"It was made for Rocket Foundry {package.GameVersion} and you have {Game!.Version}, so it may not work.\n\n");
        return text.Append($"Code fingerprint: {hash[..16]}\nIf the code changes, you will be asked again.").ToString();
    }

    public static void SetEnabled(ModItem item, bool on)
    {
        if (!RequireGame()) return;
        var settings = LoaderSettings.Load(Game!.Injector.LoaderDir);
        settings.SetDisabled(item.Id, !on);
        Directory.CreateDirectory(LoaderFiles.Home(Game.Injector.LoaderDir));
        settings.Save(Game.Injector.LoaderDir);
        if (Game.IsRunning) Toast($"{item.Name} will be {(on ? "on" : "off")} after the game restarts.");
        NotifyChanged();
    }

    public static void Uninstall(ModItem item)
    {
        if (!Dialog.Confirm($"Uninstall {item.Name}?",
                "This deletes the mod from the game's mods folder. Worlds that use it won't open until you install it again.",
                "Uninstall", danger: true))
            return;
        if (!RequireGameClosed("uninstall a mod")) return;
        try
        {
            ModInstaller.Uninstall(Game?.ModsRoot ?? ModInstaller.DefaultModsRoot, item.Id);
            Toast($"Uninstalled {item.Name}.");
        }
        catch (Exception e)
        {
            Dialog.Info("Could not uninstall " + item.Name, e.Message);
        }
        NotifyChanged();
    }

    // ---- Game buttons --------------------------------------------------------------------------------

    public static void KillGame()
    {
        if (Game == null || !Game.IsRunning) return;
        if (!Dialog.Confirm("Kill the game?", "Rocket Foundry closes straight away. Anything you haven't saved in the game is lost.", "Kill game", danger: true))
            return;
        int n = Game.Kill();
        Toast(n > 0 ? "Game closed." : "The game was already closed.");
        NotifyChanged();
    }

    /// <summary>Starts the game, or brings it forward if it is open. Returns once it is running.</summary>
    public static async Task LaunchGame()
    {
        if (!RequireGame()) return;
        try
        {
            if (Game!.IsRunning)
            {
                Game.Focus();
                return;
            }
            if (!CopyIsReady()) return;
            using var process = Game.Launch();
            Toast(Loader is LoaderState.On or LoaderState.Outdated
                ? "Starting Rocket Foundry…"
                : "Starting Rocket Foundry without the loader, so code mods won't run.");
            for (int i = 0; i < 40 && !Game.IsRunning; i++)
            {
                if (process.HasExited && process.ExitCode != 0) throw new InvalidOperationException("It closed again straight away.");
                await Task.Delay(250);
            }
        }
        catch (Exception e)
        {
            Dialog.Info("Could not start the game", e.Message);
        }
        finally
        {
            NotifyChanged();
        }
    }

    public static async Task OpenModCreator()
    {
        if (!RequireGame()) return;
        bool loaderOn = Loader is LoaderState.On or LoaderState.Outdated || (OperatingSystem.IsMacOS() && Loader == LoaderState.RemovedByUpdate);
        try
        {
            if (Game!.IsRunning)
            {
                var status = Game.ReadStatus();
                if (loaderOn && Game.IsLive(status) && status!.GameReady)
                {
                    Game.SendCommand("open-mod-creator");
                    Game.Focus();
                    Toast("Opening the mod creator in the game.");
                }
                else
                {
                    Game.Focus();
                    Toast("The game is open. Choose Mods on its main menu to reach the mod creator.");
                }
                return;
            }

            if (!CopyIsReady()) return;
            using var process = Game.Launch();
            if (!loaderOn)
            {
                Toast("Starting the game. Choose Mods on its main menu to reach the mod creator.");
                return;
            }
            Toast("Starting the game and opening the mod creator…");
            if (await Game.WaitForReady(TimeSpan.FromSeconds(120)))
            {
                Game.SendCommand("open-mod-creator");
                Game.Focus();
            }
            else
            {
                Toast("The game took too long to start. Choose Mods on its main menu to reach the mod creator.");
            }
        }
        catch (Exception e)
        {
            Dialog.Info("Could not open the mod creator", e.Message);
        }
        finally
        {
            NotifyChanged();
        }
    }

    // ---- Guards ---------------------------------------------------------------------------------------

    static bool RequireGame()
    {
        if (Game != null) return true;
        Dialog.Info("Rocket Foundry not found", OperatingSystem.IsMacOS()
            ? "Choose the Rocket Foundry app in Settings first."
            : "Choose the game's folder in Settings first (the folder with " + Pawns.Manager.Services.Game.ExeName + " in it).");
        return false;
    }

    public static bool RequireGameClosed(string what)
    {
        if (Game == null || !Game.IsRunning) return true;
        if (!Dialog.Confirm("Close the game first",
                $"Rocket Foundry is running. To {what}, the game has to be closed.\n\nKill it now? Anything you haven't saved in the game is lost.",
                "Kill game and continue", danger: true))
            return false;
        Game.Kill();
        return !Game.IsRunning;
    }
}
