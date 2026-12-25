// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;

namespace Pawns.Shared;

/// <summary>Tells the game's own DLLs from a mod's. There may only ever be one copy of a game DLL, the game's.</summary>
public static class GameDlls
{
    /// <summary>
    /// Whether this assembly comes with the game. A mod's DLL may start with RocketFoundry or Godot too, so the game's
    /// data folder decides. When that folder isn't known, every name that starts with RocketFoundry counts as the game's.
    /// </summary>
    public static bool Has(string assembly, string? dataDir)
    {
        if (assembly.Equals("GodotSharp", StringComparison.OrdinalIgnoreCase)) return true;
        if (!LooksLikeIt(assembly)) return false;
        if (dataDir == null || !File.Exists(Path.Combine(dataDir, "RocketFoundry.dll")))
            return assembly.StartsWith("RocketFoundry", StringComparison.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(dataDir).Any(f => Path.GetFileName(f).Equals(assembly + ".dll", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A name the game could have. Loaders before 1.5.4 never load a mod's helper DLL with such a name.</summary>
    public static bool LooksLikeIt(string assembly) =>
        assembly.StartsWith("RocketFoundry", StringComparison.OrdinalIgnoreCase) || assembly.StartsWith("Godot", StringComparison.OrdinalIgnoreCase);
}
