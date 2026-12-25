// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;

namespace Pawns.Shared;

/// <summary>Tells the game's own DLLs from a mod's. There may only ever be one copy of a game DLL, the game's.</summary>
public static class GameDlls
{
    /// <summary>
    /// Whether this assembly comes with the game. A mod's DLL may start with RocketFoundry too, so for those names the
    /// game's data folder decides. When that folder isn't known, every such name counts as the game's.
    /// </summary>
    public static bool Has(string assembly, string? dataDir)
    {
        if (assembly.StartsWith("Godot", StringComparison.OrdinalIgnoreCase)) return true;
        if (!assembly.StartsWith("RocketFoundry", StringComparison.OrdinalIgnoreCase)) return false;
        if (dataDir == null || !File.Exists(Path.Combine(dataDir, "RocketFoundry.dll"))) return true;
        return Directory.EnumerateFiles(dataDir).Any(f => Path.GetFileName(f).Equals(assembly + ".dll", StringComparison.OrdinalIgnoreCase));
    }
}
