// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using HarmonyLib;
using Pawns.Shared;
using RocketFoundry.Core.Rocket.Parts;
using RocketFoundry.Engine;
using RocketFoundry.Mods;
using RocketFoundry.Persistence;
using RocketFoundry.UI;

namespace Pawns.Loader;

/// <summary>The loader's own patches to the game.</summary>
static class GamePatches
{
    public static void Apply(Harmony harmony)
    {
        Patch(harmony, AccessTools.Method(typeof(ModLayout), nameof(ModLayout.Classify)), prefix: nameof(ClassifyPrefix));
        Patch(harmony, AccessTools.Method(typeof(ModStore), "InstallLocked"), prefix: nameof(InstallLockedPrefix), postfix: nameof(InstallLockedPostfix));
        Patch(harmony, AccessTools.Method(typeof(Bootstrap), nameof(Bootstrap._Ready)), postfix: nameof(BootstrapReadyPostfix));
        Patch(harmony, AccessTools.Method(typeof(MainMenu), nameof(MainMenu._Ready)), postfix: nameof(MainMenuReadyPostfix));
        Patch(harmony, AccessTools.Method(AccessTools.TypeByName("RocketFoundry.Engine.CrashReporting"), "OnCleanQuit"), postfix: nameof(CleanQuitPostfix));
        Patch(harmony, AccessTools.Method(AccessTools.TypeByName("RocketFoundry.Engine.DesktopRenderer"), "SwitchToOpenGL"), postfix: nameof(CleanQuitPostfix));
        Patch(harmony, AccessTools.Method(typeof(SavegameStore), nameof(SavegameStore.LoadProgramLaunch)), postfix: nameof(LoadLaunchPostfix));
        if (OperatingSystem.IsMacOS())
            Patch(harmony, AccessTools.Method(AccessTools.TypeByName("RocketFoundry.Engine.DesktopUpdater"), "Unavailable"), postfix: nameof(UpdatePostfix));
    }

    /// <summary>
    /// Going back into a flight also loads the world as it was at launch, for "revert to launch". That copy names the
    /// mod versions of back then, and loading it switches the whole game to them: after a mod update the world would
    /// run with the old parts, and new parts would be missing. So the copy is moved to the mods the world uses now.
    /// </summary>
    static void LoadLaunchPostfix(Savegame current, ref ProgramLaunchCheckpoint? __result)
    {
        if (__result == null) return;
        try
        {
            if (__result.Before.RequiredMods.SequenceEqual(current.RequiredMods)
                && __result.Launched.RequiredMods.SequenceEqual(current.RequiredMods)) return;

            bool usable = __result.Before.Vessels.Concat(__result.Launched.Vessels)
                .All(vessel => vessel.Blueprint.Parts.All(part => PartCatalog.Resolve(part) != null));
            __result = usable
                ? new ProgramLaunchCheckpoint(
                    __result.Before with { RequiredMods = current.RequiredMods },
                    __result.Launched with { RequiredMods = current.RequiredMods })
                : null;
            Log.Info(usable
                ? "This world's mods changed since the last launch; its launch copy now uses them too"
                : "This world's mods changed since the last launch and its launch copy needs parts that are gone, so it can't go back to the launch");
        }
        catch (Exception e)
        {
            Log.Error("Could not check the world's launch copy: " + e.Message);
        }
    }

    /// <summary>
    /// On a Mac this game is the copy with the loader. Updating the copy would leave the player's own game old, so the
    /// update popup says where to do it instead of offering to.
    /// </summary>
    static void UpdatePostfix(ref string? __result)
    {
        if (string.IsNullOrEmpty(__result))
            __result = "This is the copy with your mods. Quit it, open your normal Rocket Foundry app and update it there. The updated game opens without mods: quit it again, then start it from Pawns Mod Loader.";
    }

    /// <summary>Closing the game while it is still starting isn't a crash, and neither is the game starting itself again with OpenGL.</summary>
    static void CleanQuitPostfix() => StartGuard.Finished();

    static void Patch(Harmony harmony, System.Reflection.MethodBase? target, string? prefix = null, string? postfix = null)
    {
        if (target == null)
        {
            Log.Error($"Game method for {prefix ?? postfix} not found; this game version may have changed");
            return;
        }
        try
        {
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(GamePatches), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(GamePatches), postfix));
            Log.Info($"Patched {target.DeclaringType?.Name}.{target.Name}");
        }
        catch (Exception e)
        {
            Log.Error($"Could not patch {target.DeclaringType?.Name}.{target.Name}: {e.Message}");
        }
    }

    // ---- 1. Let a .spacemod carry a .pawns/ code folder ------------------------------------------------
    // Installed mods need no help: the game skips hidden folders when it reads a mod from disk. Only the
    // in-game .spacemod import checks every archive entry, and it rejects names that start with a dot.

    static bool loggedClassify;

    /// <summary>Accepts .pawns/ files during import. InstallLocked then takes them back out of the bundle.</summary>
    static bool ClassifyPrefix(string path, ref ModLayout.FileRole? __result, ref ModLayout.ItemKind? kind, ref string? reason)
    {
        if (!path.StartsWith(PawnsPackage.CodeFolder + "/", StringComparison.Ordinal)) return true;

        kind = null;
        reason = null;
        foreach (string part in path.Split('/').Skip(1))
        {
            string? problem = ModIdentity.ValidateFileName(part);
            if (problem != null)
            {
                reason = $"\"{path}\": {problem}";
                __result = null;
                return false;
            }
        }
        __result = ModLayout.FileRole.Manifest;
        if (!loggedClassify)
        {
            loggedClassify = true;
            Log.Info("Mod import accepted a .pawns/ code file (" + path + ")");
        }
        return false;
    }

    // ---- 2. Install code beside the content, and keep it when the game re-saves a mod ------------------

    /// <summary>
    /// Before the game installs a mod: take any .pawns/ files out of the bundle (so the game's content hash stays
    /// the same as a plain install), or, if there are none, remember the code of the version being replaced
    /// (the mod creator rebuilds mods from content only, and replacing the folder would delete the code).
    /// </summary>
    static void InstallLockedPrefix(ModStore __instance, ref ModBundle bundle, out Dictionary<string, byte[]>? __state)
    {
        __state = null;
        try
        {
            var code = bundle.Files.Where(f => f.Key.StartsWith(PawnsPackage.CodeFolder + "/", StringComparison.Ordinal))
                .ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
            if (code.Count > 0)
            {
                bundle = ModBundle.FromFiles(bundle.Files.Where(f => !code.ContainsKey(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal));
                __state = code;
                return;
            }

            string home = (string)AccessTools.Method(typeof(ModStore), "ModHome").Invoke(__instance, new object[] { bundle.Manifest.Id })!;
            string activeFile = Path.Combine(home, "active");
            if (!File.Exists(activeFile)) return;
            string codeDir = Path.Combine(home, File.ReadAllText(activeFile).Trim(), PawnsPackage.CodeFolder);
            if (!Directory.Exists(codeDir)) return;

            __state = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string full in Directory.GetFiles(codeDir, "*", SearchOption.AllDirectories))
                __state[PawnsPackage.CodeFolder + "/" + Path.GetRelativePath(codeDir, full).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllBytes(full);
        }
        catch (Exception e)
        {
            Log.Error("Could not prepare a mod's code for install: " + e.Message);
        }
    }

    /// <summary>After the game installs a mod: write the code into the new version folder if it has none.</summary>
    static void InstallLockedPostfix(string __result, Dictionary<string, byte[]>? __state)
    {
        if (__state == null || string.IsNullOrEmpty(__result)) return;
        try
        {
            string codeDir = Path.Combine(__result, PawnsPackage.CodeFolder);
            if (Directory.Exists(codeDir)) return;
            foreach (var (rel, bytes) in __state)
            {
                string full = Path.GetFullPath(Path.Combine(__result, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(Path.GetFullPath(codeDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
            }
            Log.Info($"Installed the code of {Path.GetFileName(Path.GetDirectoryName(__result))} ({__state.Count} file(s)); approve it in the manager");
        }
        catch (Exception e)
        {
            Log.Error("Could not write a mod's code: " + e.Message);
        }
    }

    // ---- 3. Game ready: run OnGameReady, start listening to the manager --------------------------------

    static bool gameReady;

    // Boot can happen before or during Bootstrap._Ready (it runs on whichever thread first touches the mod system),
    // so the game counts as ready at whichever of these runs first on the main thread.
    static void BootstrapReadyPostfix(Bootstrap __instance) => EnsureGameReady(__instance);

    static void EnsureGameReady(Node node)
    {
        if (gameReady) return;
        gameReady = true;
        try
        {
            Log.MainThreadId = System.Environment.CurrentManagedThreadId;
            Log.GodotReady = true;
            string godotRoot = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath("user://")).TrimEnd('\\', '/');
            if (!string.Equals(godotRoot, Entry.GameDataRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                Log.Warn($"Game data folder is {godotRoot}, but code mods were looked for in {Entry.GameDataRoot}");
            ModHost.GameReady();
            Commands.Start(node.GetTree());
            Log.Info("Game ready");
        }
        catch (Exception e)
        {
            Log.Error("Game-ready step failed: " + e);
        }
    }

    // ---- 4. Show the loader and its code mods on the main menu ----------------------------------------

    static void MainMenuReadyPostfix(MainMenu __instance)
    {
        EnsureGameReady(__instance);
        Privacy.StopReports();
        // A few seconds on the menu, so a mod that crashes the first frames still counts as a failed start.
        __instance.GetTree().CreateTimer(4.0).Timeout += StartGuard.Finished;
        try
        {
            var loaded = ModHost.Entries.Where(e => e.State == "loaded").Select(e => e.Package.Name).ToList();
            int waiting = ModHost.Entries.Count(e => e.State == "needs-approval");
            int failed = ModHost.Entries.Count(e => e.State == "failed");

            string text = $"Pawns Mod Loader {Entry.Version}  ·  {loaded.Count} code mod{(loaded.Count == 1 ? "" : "s")} loaded";
            if (loaded.Count > 0) text += ": " + string.Join(", ", loaded.Take(4)) + (loaded.Count > 4 ? $" +{loaded.Count - 4}" : "");
            if (StartGuard.SafeMode)
            {
                string? name = ModHost.Entries.FirstOrDefault(e => e.Package.Id == StartGuard.Blamed)?.Package.Name ?? StartGuard.Blamed;
                text = $"Pawns Mod Loader {Entry.Version}  ·  Safe mode: the last start crashed{(name == null ? "" : $" while {name} was loading")}, so code mods are off this time";
            }
            if (waiting > 0) text += $"  ·  {waiting} waiting for approval";
            if (failed > 0) text += $"  ·  {failed} failed (see the manager)";

            var label = new Label
            {
                Name = "PawnsModLoaderBadge",
                Text = text,
                Modulate = new Color(1, 1, 1, 0.55f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", 13);
            Pawns.Api.PawnsUi.Pin(Pawns.Api.PawnsUi.Overlay(__instance), label, Control.LayoutPreset.BottomLeft, 10);
        }
        catch (Exception e)
        {
            Log.Warn("Could not add the main menu badge: " + e.Message);
        }
        try { SafeModeNotice.Show(__instance); }
        catch (Exception e) { Log.Warn("Could not show the safe mode popup: " + e.Message); }
    }
}
