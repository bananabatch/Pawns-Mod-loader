// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Pawns.Loader;

/// <summary>
/// Finds assemblies the game's load context cannot: the loader's own (0Harmony, Pawns.Loader) and the extra DLLs mods
/// ship in their .pawns/ folder. It never loads a game or Godot assembly from disk, so there is only ever one copy.
/// </summary>
static class Resolver
{
    static bool installed;
    static readonly ConcurrentDictionary<string, string> modDirs = new(StringComparer.OrdinalIgnoreCase);

    public static void Install()
    {
        if (installed) return;
        installed = true;
        Entry.GameContext.Resolving += Resolve;
    }

    /// <summary>Lets a mod's .pawns/ folder supply its extra DLLs.</summary>
    public static void AddModDirectory(string dir, string modId) => modDirs.TryAdd(dir, modId);

    static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
    {
        string? simple = name.Name;
        if (string.IsNullOrEmpty(simple)) return null;

        // Already loaded here (for example Pawns.Loader itself, referenced by a mod): hand back that copy.
        var loaded = context.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, simple, StringComparison.OrdinalIgnoreCase));
        if (loaded != null) return loaded;

        // The game and Godot are already in this context; a second copy from disk would split the type system.
        if (simple.StartsWith("RocketFoundry", StringComparison.OrdinalIgnoreCase) || simple.StartsWith("Godot", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            string own = Path.Combine(Entry.LoaderDir, simple + ".dll");
            if (File.Exists(own)) return context.LoadFromAssemblyPath(own);

            foreach (string dir in modDirs.Keys)
            {
                string candidate = Path.Combine(dir, simple + ".dll");
                if (File.Exists(candidate)) return context.LoadFromAssemblyPath(candidate);
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Could not load {simple}: {e.Message}");
        }
        return null;
    }
}
