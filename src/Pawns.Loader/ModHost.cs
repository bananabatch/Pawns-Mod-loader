// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using Pawns.Api;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>Finds code mods, checks they are approved, loads their assemblies and runs them.</summary>
static class ModHost
{
    public sealed class Entry
    {
        public required PawnsPackage Package { get; init; }
        public string State { get; set; } = "pending";   // loaded, failed, disabled, banned, needs-approval, safe-mode, data-only
        public string? Error { get; set; }
        public PawnsModContext? Context { get; set; }
        public List<IPawnsMod> Instances { get; } = new();
    }

    static readonly List<Entry> entries = new();
    static readonly List<string> scanProblems = new();
    static readonly List<Assembly> modAssemblies = new();

    public static IReadOnlyList<Entry> Entries => entries;
    public static int LoadedCount => entries.Count(e => e.State == "loaded");

    public static void LoadAll(string modsRoot)
    {
        var settings = LoaderSettings.Load(Pawns.Loader.Entry.LoaderDir);
        var bans = settings.Bans;
        var packages = PawnsPackage.ScanInstalled(modsRoot, scanProblems);
        foreach (var p in scanProblems) Log.Warn("Could not read mod " + p);
        if (OperatingSystem.IsAndroid()) CodeStore.CleanUp(packages, settings);

        foreach (var package in packages)
        {
            var entry = new Entry { Package = package };
            entries.Add(entry);
            if (!package.HasCode) { entry.State = "data-only"; continue; }

            if (settings.IsDisabled(package.Id))
            {
                entry.State = "disabled";
                Log.Info($"{package.Id} {package.Version}: switched off in {Pawns.Loader.Entry.Place("the manager")}, not loaded");
                continue;
            }
            if (bans.TryGetValue(package.Id, out string? reason))
            {
                entry.State = "banned";
                Log.Warn($"{package.Id} {package.Version}: banned from the marketplace, not loaded{(reason.Length > 0 ? " (" + reason + ")" : "")}");
                continue;
            }
            string hash = package.CodeHash();
            if (!settings.IsApproved(package.Id, hash))
            {
                entry.State = "needs-approval";
                Log.Warn($"{package.Id} {package.Version}: code not approved yet. Open {Pawns.Loader.Entry.Place("Pawns Mod Loader")} and allow it to run.");
                continue;
            }
            if (!VersionAtLeast(Pawns.Loader.Entry.Version, package.MinLoaderVersion))
            {
                Fail(entry, $"needs Pawns Mod Loader {package.MinLoaderVersion} or newer");
                continue;
            }
            if (StartGuard.SafeMode)
            {
                entry.State = "safe-mode";
                Log.Info($"{package.Id} {package.Version}: left out, safe mode");
                continue;
            }
            if (GameVersion.Differs(package.GameVersion, Pawns.Loader.Entry.GameVersion))
                Log.Warn($"{package.Id} {package.Version} was made for game version {package.GameVersion}, this is {Pawns.Loader.Entry.GameVersion}");
            Load(entry, hash);
        }
        StartGuard.Loading(null);
        Log.Info($"{LoadedCount} code mod(s) loaded, {entries.Count(e => e.Package.HasCode)} with code, {entries.Count} mods installed");
    }

    static void Load(Entry entry, string hash)
    {
        var p = entry.Package;
        try
        {
            StartGuard.Loading(p.Id);
            // On a phone other apps may be able to change the mods folder, so the code runs from a copy only the game can reach.
            string codeDirectory = OperatingSystem.IsAndroid() ? CodeStore.Protect(p, hash) : p.CodeDirectory;
            Resolver.AddModDirectory(codeDirectory, p.Id);
            var context = new PawnsModContext(p.Id, p.Name, p.Version, p.Directory, codeDirectory);
            entry.Context = context;

            foreach (string file in p.Assemblies)
            {
                string path = Path.GetFullPath(Path.Combine(codeDirectory, file));
                if (!path.StartsWith(Path.GetFullPath(codeDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"assembly path \"{file}\" leaves the pawns folder");
                var assembly = Pawns.Loader.Entry.GameContext.LoadFromAssemblyPath(path);
                modAssemblies.Add(assembly);

                foreach (var type in SafeTypes(assembly).Where(t => typeof(IPawnsMod).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
                {
                    var mod = (IPawnsMod)Activator.CreateInstance(type)!;
                    entry.Instances.Add(mod);
                }
            }
            if (entry.Instances.Count == 0) PatchOnly(entry, context);

            foreach (var mod in entry.Instances) mod.OnLoad(context);
            entry.State = "loaded";
            Log.Info($"Loaded {p.Id} {p.Version} ({entry.Instances.Count} entry point(s))");
        }
        catch (Exception e)
        {
            Fail(entry, (e is TargetInvocationException { InnerException: { } inner } ? inner : e).ToString());
        }
    }

    /// <summary>A mod that is only Harmony patches, with no class of its own to start.</summary>
    static void PatchOnly(Entry entry, PawnsModContext context)
    {
        var withPatches = modAssemblies.Skip(modAssemblies.Count - entry.Package.Assemblies.Count)
            .Where(a => SafeTypes(a).Any(t => t.IsDefined(typeof(HarmonyLib.HarmonyPatch), false))).ToList();
        foreach (var assembly in withPatches) context.Harmony.PatchAll(assembly);
        if (withPatches.Count > 0) Log.Info($"{entry.Package.Id}: applied its Harmony patches");
        else Log.Warn($"{entry.Package.Id}: no class implements IPawnsMod, so nothing runs");
    }

    static volatile bool isGameReady;

    /// <summary>Runs OnGameReady for every loaded mod, once the game's bootstrap node is ready.</summary>
    public static void GameReady()
    {
        isGameReady = true;
        foreach (var assembly in modAssemblies) RegisterGodotScripts(assembly);
        foreach (var entry in entries.Where(e => e.State == "loaded"))
        {
            StartGuard.Loading(entry.Package.Id);
            foreach (var mod in entry.Instances)
            {
                try { mod.OnGameReady(entry.Context!); }
                catch (Exception e) { Fail(entry, "OnGameReady: " + e); }
            }
        }
        StartGuard.Loading(null);
        WriteStatus();
    }

    static void Fail(Entry entry, string error)
    {
        if (GameVersion.Differs(entry.Package.GameVersion, Pawns.Loader.Entry.GameVersion))
            error = $"This mod was made for Rocket Foundry {entry.Package.GameVersion} and you have {Pawns.Loader.Entry.GameVersion}, which may be why.\n\n{error}";
        entry.State = "failed";
        entry.Error = error;
        Log.Error($"{entry.Package.Id} {entry.Package.Version} failed: {error}");
    }

    /// <summary>Lets mods define their own Godot node classes (needs Godot's source generators in the mod project).</summary>
    static void RegisterGodotScripts(Assembly assembly)
    {
        try { Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(assembly); }
        catch (Exception e) { Log.Warn($"Godot script registration skipped for {assembly.GetName().Name}: {e.Message}"); }
    }

    static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null)!; }
    }

    static bool VersionAtLeast(string have, string need) =>
        System.Version.TryParse(have, out var h) && System.Version.TryParse(need, out var n) ? h >= n : true;

    /// <summary>status.json, which the manager reads to show what loaded.</summary>
    public static void WriteStatus()
    {
        try
        {
            var mods = new JsonArray();
            foreach (var e in entries)
            {
                mods.Add(new JsonObject
                {
                    ["id"] = e.Package.Id,
                    ["version"] = e.Package.Version,
                    ["name"] = e.Package.Name,
                    ["hasCode"] = e.Package.HasCode,
                    ["state"] = e.State,
                    ["error"] = e.Error,
                });
            }
            LoaderFiles.WriteJson(LoaderFiles.Status(Pawns.Loader.Entry.SharedDir), new JsonObject
            {
                ["loaderVersion"] = Pawns.Loader.Entry.Version,
                ["processId"] = Environment.ProcessId,
                ["gameReady"] = isGameReady,
                ["gameVersion"] = Pawns.Loader.Entry.GameVersion,
                ["safeMode"] = StartGuard.SafeMode,
                ["safeModeMod"] = StartGuard.Blamed,
                ["updatedUtc"] = DateTime.UtcNow.ToString("o"),
                ["mods"] = mods,
            });
        }
        catch (Exception e)
        {
            Log.Warn("Could not write status.json: " + e.Message);
        }
    }
}
