// SPDX-License-Identifier: MPL-2.0
using HarmonyLib;

namespace Pawns.Api;

/// <summary>
/// Implement this in a code mod. The loader creates one instance of every public, non-abstract class
/// in the mod's assemblies that implements it.
/// </summary>
public interface IPawnsMod
{
    /// <summary>
    /// Called very early, before the game has built its first scene and before it scans mods.
    /// Apply Harmony patches here. Do not touch the scene tree yet.
    /// </summary>
    void OnLoad(PawnsModContext context);

    /// <summary>Called once the game's bootstrap node is ready and the scene tree exists.</summary>
    void OnGameReady(PawnsModContext context) { }
}

/// <summary>What the loader gives each code mod.</summary>
public sealed class PawnsModContext
{
    internal PawnsModContext(string id, string name, string version, string modDirectory, string codeDirectory)
    {
        Id = id;
        Name = name;
        Version = version;
        ModDirectory = modDirectory;
        CodeDirectory = codeDirectory;
        configDirectory = System.IO.Path.Combine(Loader.Entry.GameDataRoot, "pawns", id);
        Harmony = new Harmony("pawns.mod." + id);
        Log = new PawnsLog(id);
    }

    /// <summary>The mod id from mod.json, such as "yourname.mymod".</summary>
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }

    /// <summary>The installed version folder: mods/&lt;id&gt;/&lt;version&gt;/.</summary>
    public string ModDirectory { get; }

    /// <summary>The mod's .pawns/ folder, where its DLLs and other code files live.</summary>
    public string CodeDirectory { get; }

    /// <summary>
    /// The mod's own folder for settings and anything else it wants to keep. Updating or uninstalling the mod leaves it
    /// alone, and files in it don't count as code. It is made the first time you ask for it.
    /// </summary>
    public string ConfigDirectory => System.IO.Directory.CreateDirectory(configDirectory).FullName;
    readonly string configDirectory;

    /// <summary>A Harmony instance owned by this mod.</summary>
    public Harmony Harmony { get; }

    public PawnsLog Log { get; }
}

/// <summary>Writes to the loader log and to the game's own log (godot.log).</summary>
public sealed class PawnsLog
{
    readonly string source;
    internal PawnsLog(string source) => this.source = source;

    public void Info(string message) => Loader.Log.Info($"[{source}] {message}");
    public void Warn(string message) => Loader.Log.Warn($"[{source}] {message}");
    public void Error(string message) => Loader.Log.Error($"[{source}] {message}");
}

/// <summary>
/// Commands a mod can be sent from outside the game: drop a file named &lt;name&gt;.cmd into
/// PawnsModLoader/commands/ and its text arrives as the argument. Handy for testing and tools.
/// Handlers run on the game's main thread.
/// </summary>
public static class PawnsCommands
{
    public static void Register(string name, System.Action<string> handler)
    {
        Loader.Commands.Registered[name] = handler;
    }
}
