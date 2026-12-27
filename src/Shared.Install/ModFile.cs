// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Mono.Cecil;
using Pawns.Shared;

namespace Pawns.Install;

/// <summary>
/// Turns whatever a player has into a mod that can be installed: a .spacemod, a .zip with a mod, DLLs or source files in
/// it, a single .dll, or a single .cs file. A loose DLL gets a mod.json of its own, made from what the DLL says about
/// itself. Nothing in the files is run here.
/// </summary>
public static class ModFile
{
    static readonly string[] extensions = { ".spacemod", ".zip", ".dll", ".cs" };

    /// <summary>Builds C# source files (name and text) into a DLL with the given name.</summary>
    public delegate byte[] Builder(string name, IReadOnlyList<(string Name, string Text)> sources);

    public static bool CanAdd(string path) => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <param name="gameData">The game's data folder, to tell its DLLs from the mod's.</param>
    public static Dictionary<string, byte[]> Read(string path, string modsRoot, Builder? build, string? gameData = null)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".dll": return FromDll(path, modsRoot, gameData);
            case ".cs": return Wrap(new() { [name + ".dll"] = Build(build, name, new[] { (Path.GetFileName(path), File.ReadAllText(path)) }) }, name + ".cs", modsRoot, gameData);
        }
        var files = ModInstaller.ReadArchive(path);
        return files.ContainsKey("mod.json") ? files : FromZip(files, Path.GetFileName(path), modsRoot, build, gameData);
    }

    /// <summary>
    /// The same for a file that is only there as bytes: a phone's file picker gives no name that can be relied on. The first
    /// bytes say what it is, and a DLL is named after its own assembly. The game's DLLs are inside the app there, not in a folder.
    /// </summary>
    public static Dictionary<string, byte[]> Read(byte[] bytes, string modsRoot)
    {
        if (bytes.AsSpan().StartsWith("PK"u8))
        {
            var files = ModInstaller.ReadArchive(new MemoryStream(bytes));
            return files.ContainsKey("mod.json") ? files : FromZip(files, "This zip", modsRoot, null, null);
        }
        if (!bytes.AsSpan().StartsWith("MZ"u8)) throw new InvalidDataException("This isn't a mod. A mod file ends in .spacemod, .zip or .dll.");
        // The name becomes a file name, so nothing in it may lead out of the mod's folder.
        string name = new string(Look("", bytes).Assembly.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_').ToArray()).TrimStart('.');
        return Wrap(new(StringComparer.OrdinalIgnoreCase) { [name + ".dll"] = bytes }, name.Length > 0 ? name + ".dll" : "This file", modsRoot, null);
    }

    /// <summary>A zip that isn't a .spacemod as it is: the mod may be in a folder, or there are only DLLs or source files.</summary>
    static Dictionary<string, byte[]> FromZip(Dictionary<string, byte[]> files, string zipName, string modsRoot, Builder? build, string? gameData)
    {
        static bool Is(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        static bool Output(string path) => path.Split('/').Any(part => part is "obj" or "bin");
        var sources = files.Where(f => Is(f.Key, ".cs") && !Output(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => (Path.GetFileName(f.Key), Text(f.Value))).ToList();

        string? inner = files.Keys.Where(k => k.EndsWith("/mod.json", StringComparison.Ordinal) && !Output(k)).OrderBy(k => k.Count(c => c == '/')).FirstOrDefault();
        if (inner != null)
        {
            string folder = inner[..^"mod.json".Length];
            var mod = files.Where(f => f.Key.StartsWith(folder, StringComparison.Ordinal)).ToDictionary(f => f.Key[folder.Length..], f => f.Value, StringComparer.Ordinal);
            // A modder's project: the code is there, but nobody has built it yet.
            if (mod.ContainsKey(".pawns/pawns.json") && !mod.Keys.Any(k => k.StartsWith(".pawns/") && Is(k, ".dll")) && sources.Count > 0)
                mod[".pawns/Mod.dll"] = Build(build, "Mod", sources);
            return mod;
        }

        var dlls = files.Where(f => Is(f.Key, ".dll")).GroupBy(f => Path.GetFileName(f.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
        if (dlls.Count > 0) return Wrap(dlls, zipName, modsRoot, gameData);
        if (sources.Count > 0)
        {
            string name = Path.GetFileNameWithoutExtension(zipName);
            return Wrap(new() { [name + ".dll"] = Build(build, name, sources) }, zipName, modsRoot, gameData);
        }
        throw new InvalidDataException("There is no mod in this zip: no mod.json, no DLL and no .cs file.");
    }

    static Dictionary<string, byte[]> FromDll(string path, string modsRoot, string? gameData)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        // A DLL inside an unpacked mod: take the whole mod, with its parts and its own name.
        if (Path.GetFileName(folder) == PawnsPackage.CodeFolder && Path.GetDirectoryName(folder) is { } mod && File.Exists(Path.Combine(mod, "mod.json")))
            return Directory.GetFiles(mod, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(mod, f).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllBytes, StringComparer.Ordinal);

        var dlls = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [Path.GetFileName(path)] = File.ReadAllBytes(path) };
        // DLLs it needs that lie beside it, such as a library from NuGet. The game and the loader have their own.
        var look = new Queue<byte[]>(dlls.Values);
        while (look.TryDequeue(out var bytes))
        {
            foreach (string needs in References(bytes))
            {
                string beside = Path.Combine(folder, needs + ".dll");
                if (Provided(needs, gameData) || dlls.ContainsKey(needs + ".dll") || !File.Exists(beside)) continue;
                look.Enqueue(dlls[needs + ".dll"] = File.ReadAllBytes(beside));
            }
        }
        return Wrap(dlls, Path.GetFileName(path), modsRoot, gameData);
    }

    static bool Provided(string assembly, string? gameData) =>
        assembly is "0Harmony" or "Pawns.Loader" or "mscorlib" or "netstandard" || GameDlls.Has(assembly, gameData)
        || assembly == "System" || assembly.StartsWith("System.", StringComparison.Ordinal);

    static List<string> References(byte[] dll)
    {
        try
        {
            using var module = ModuleDefinition.ReadModule(new MemoryStream(dll));
            return module.AssemblyReferences.Select(r => r.Name).ToList();
        }
        catch { return new(); }   // not a .NET DLL
    }

    /// <summary>Makes a mod out of loose DLLs.</summary>
    static Dictionary<string, byte[]> Wrap(Dictionary<string, byte[]> dlls, string from, string modsRoot, string? gameData)
    {
        var infos = dlls.Where(d => !Provided(Path.GetFileNameWithoutExtension(d.Key), gameData)).Select(d => Look(d.Key, d.Value)).ToList();
        var main = infos.FirstOrDefault(i => i.Kind == Kind.Mod) ?? infos.FirstOrDefault(i => i.Kind == Kind.Patches)
            ?? throw new InvalidDataException(infos.Count > 0 && infos.All(i => i.Kind == Kind.NotDotNet)
                ? $"{from} isn't a .NET DLL, so it can't be a mod."
                : $"{from} isn't a mod for Pawns Mod Loader. A mod has a public class that implements IPawnsMod, or classes with [HarmonyPatch]. "
                + "If it was made for another mod loader, ask its maker for a version for this one. The Modding guide shows how to make one.");

        string id = "local." + new string(main.Assembly.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        if (id.Length > 64) id = id[..64];
        foreach (var installed in PawnsPackage.ScanInstalled(modsRoot).Where(p => p.HasCode && p.Id != id))
            if (File.Exists(Path.Combine(installed.CodeDirectory, main.File)))
                throw new InvalidDataException($"{main.File} is already part of {installed.Name}, which you have. Uninstall that one first if you want to use this DLL instead.");

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["mod.json"] = Json(new JsonObject
            {
                ["schemaVersion"] = 4, ["id"] = id, ["name"] = main.Name, ["version"] = main.Version,
                ["author"] = main.Author, ["description"] = "Added from a single file, so it has no description.", ["loadOrder"] = 100,
            }),
            // Only the DLLs that are mods run; the others are there for them to use.
            [".pawns/pawns.json"] = Json(new JsonObject
            {
                ["minLoaderVersion"] = infos.Any(i => i.UsesConfigDirectory || i.Kind == Kind.Library && GameDlls.LooksLikeIt(i.Assembly)) ? "1.5.4"
                    : main.Kind == Kind.Patches ? "1.5.0" : "0.1.0",
                ["assemblies"] = new JsonArray(infos.Where(i => i.Kind is Kind.Mod or Kind.Patches).Select(i => (JsonNode)i.File).ToArray()),
            }),
        };
        foreach (var info in infos) files[".pawns/" + info.File] = dlls[info.File];
        return files;
    }

    enum Kind { NotDotNet, Library, Patches, Mod }
    sealed record Info(string File, Kind Kind, string Assembly = "", string Name = "", string Version = "", string Author = "", bool UsesConfigDirectory = false);

    static Info Look(string file, byte[] dll)
    {
        ModuleDefinition module;
        try { module = ModuleDefinition.ReadModule(new MemoryStream(dll)); }
        catch { return new Info(file, Kind.NotDotNet); }
        using (module)
        {
            var types = module.GetTypes().ToList();
            var kind = types.Any(t => t.IsClass && t.Interfaces.Any(i => i.InterfaceType.FullName == "Pawns.Api.IPawnsMod")) ? Kind.Mod
                : types.Any(t => t.CustomAttributes.Any(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch")) ? Kind.Patches : Kind.Library;
            string Says(string attribute) => module.Assembly.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == attribute) is { ConstructorArguments.Count: 1 } a
                && a.ConstructorArguments[0].Value is string text ? text.Trim() : "";
            string assembly = module.Assembly.Name.Name, title = Says("AssemblyTitleAttribute"), company = Says("AssemblyCompanyAttribute");
            var version = module.Assembly.Name.Version;
            return new Info(file, kind, assembly, title.Length > 0 ? title : assembly, version.Major + version.Minor + version.Build > 0 ? version.ToString(3) : "1.0.0",
                company == assembly ? "" : company,   // .NET fills in the project's name when the maker didn't say
                module.GetMemberReferences().Any(m => m.Name == "get_ConfigDirectory" && m.DeclaringType.FullName == "Pawns.Api.PawnsModContext"));
        }
    }

    static byte[] Build(Builder? build, string name, IReadOnlyList<(string, string)> sources) =>
        (build ?? throw new InvalidOperationException("Source files can only be added in the Pawns Mod Loader window on a PC."))(name, sources);

    static string Text(byte[] bytes) => new StreamReader(new MemoryStream(bytes), Encoding.UTF8).ReadToEnd();

    static byte[] Json(JsonObject json) => Encoding.UTF8.GetBytes(json.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
