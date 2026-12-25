// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>Called once by the hook the installer adds to RocketFoundry.Content.dll.</summary>
public static class Entry
{
    public const string Version = "1.5.3";

    /// <summary>The game version this loader was last tested with. Others are fine too; a difference is only noted in the log.</summary>
    const string TestedGameVersion = "0.8.17";

    static int booted;
    /// <summary>The loader's own folder: settings and what it needs for itself.</summary>
    internal static string LoaderDir { get; private set; } = "";
    /// <summary>Where the log, status.json and screenshots go. The same folder on a PC; on a phone the one the player can open.</summary>
    internal static string SharedDir { get; private set; } = "";
    internal static string GameDataRoot { get; private set; } = "";
    /// <summary>The running game's version, or null if it couldn't be read.</summary>
    internal static string? GameVersion { get; private set; }

    /// <summary>
    /// The load context the game runs in (Godot's IsolatedComponentLoadContext). The hook loads the loader here, and
    /// mods are loaded here too, so everything binds to the game's own copies of its assemblies.
    /// </summary>
    internal static AssemblyLoadContext GameContext { get; private set; } = AssemblyLoadContext.Default;

    public static void Boot()
    {
        if (System.Threading.Interlocked.Exchange(ref booted, 1) != 0) return;

        if (OperatingSystem.IsAndroid())
        {
            // The loader itself is inside the app there, so it has no folder on disk to go by.
            GameDataRoot = LoaderFiles.GameUserData();
            LoaderDir = Path.Combine(AndroidApp.Home, LoaderFiles.FolderName);
            SharedDir = Path.Combine(GameDataRoot, LoaderFiles.FolderName);
            Directory.CreateDirectory(LoaderDir);
            Directory.CreateDirectory(SharedDir);
        }
        else
        {
            LoaderDir = SharedDir = Path.GetDirectoryName(typeof(Entry).Assembly.Location)!;
        }
        GameContext = AssemblyLoadContext.GetLoadContext(typeof(Entry).Assembly) ?? AssemblyLoadContext.Default;
        Log.Start(SharedDir);
        Log.Info($"Pawns Mod Loader {Version} booting (game data folder: {LoaderDir})");

        // Must come before anything that uses Harmony: the game's context does not know where 0Harmony.dll is.
        Resolver.Install();
        BootCore();
    }

    // Kept out of Boot so Harmony types are only needed once the resolver is in place.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BootCore()
    {
        try
        {
            Log.Info($"Boot thread {Environment.CurrentManagedThreadId}, load context: {GameContext.Name}");
            // On Android the game itself runs in the default one.
            if (GameContext == AssemblyLoadContext.Default && !OperatingSystem.IsAndroid())
                Log.Warn("Loader is in the default load context; patches may not reach the game. Re-run the installer.");

            // Checked against Godot's own answer once the game is ready.
            if (GameDataRoot.Length == 0) GameDataRoot = LoaderFiles.GameUserData();
            Log.Info("Game user data: " + GameDataRoot);

            GameVersion = OperatingSystem.IsAndroid() ? BuildNote("PawnsGameVersion") : Pawns.Shared.GameVersion.Read(Path.GetFullPath(Path.Combine(LoaderDir, "..", "..")));
            Log.Info("Game version: " + (GameVersion ?? "unknown")
                + (Pawns.Shared.GameVersion.Differs(TestedGameVersion, GameVersion) ? $" (this loader was tested with {TestedGameVersion})" : ""));
            StartGuard.Begin(LoaderDir);

            HarmonyJsonFix.Apply();

            // Core patches first: the game's mod checker must accept .pawns/ before the game imports mods.
            var harmony = new HarmonyLib.Harmony("pawns.loader");
            GamePatches.Apply(harmony);
            Privacy.Apply(harmony);

            ModHost.LoadAll(Path.Combine(GameDataRoot, "mods"));
        }
        catch (Exception e)
        {
            Log.Error("Loader failed to start: " + e);
        }
        finally
        {
            ModHost.WriteStatus();
        }
    }

    /// <summary>Our own test app for phones, which also takes a loader and commands from shared storage.</summary>
    internal static bool TestBuild => BuildNote("PawnsTestBuild") != null;

    /// <summary>Where the player allows and switches mods, for texts. A phone has no manager window, but a screen in the game.</summary>
    internal static string Place(string onPc) => OperatingSystem.IsAndroid() ? "CODE MODS on the main menu" : onPc;

    /// <summary>What the Android builder wrote into the game's assembly, such as the game's version, or null.</summary>
    internal static string? BuildNote(string key) => typeof(RocketFoundry.Mods.ModStore).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
}
