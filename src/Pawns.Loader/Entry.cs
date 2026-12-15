// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>Called once by the hook the installer adds to RocketFoundry.Content.dll.</summary>
public static class Entry
{
    public const string Version = "0.1.0";

    /// <summary>The game version this loader was last tested with. Others are fine too; a difference is only noted in the log.</summary>
    const string TestedGameVersion = "0.8.16";

    static int booted;
    internal static string LoaderDir { get; private set; } = "";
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

        LoaderDir = Path.GetDirectoryName(typeof(Entry).Assembly.Location)!;
        GameContext = AssemblyLoadContext.GetLoadContext(typeof(Entry).Assembly) ?? AssemblyLoadContext.Default;
        Log.Start(LoaderDir);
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
            if (GameContext == AssemblyLoadContext.Default)
                Log.Warn("Loader is in the default load context; patches may not reach the game. Re-run the installer.");

            GameDataRoot = ResolveUserDataRoot();
            Log.Info("Game user data: " + GameDataRoot);

            GameVersion = Pawns.Shared.GameVersion.Read(Path.GetFullPath(Path.Combine(LoaderDir, "..", "..")));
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

    /// <summary>
    /// The game's user:// folder, worked out without Godot (Godot must not be called during boot).
    /// Checked against Godot's own answer once the game is ready.
    /// </summary>
    static string ResolveUserDataRoot()
    {
        const string app = "Rocket Foundry";
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Godot", "app_userdata", app);
        if (OperatingSystem.IsMacOS())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Godot", "app_userdata", app);
        string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(xdg, "godot", "app_userdata", app);
    }
}
