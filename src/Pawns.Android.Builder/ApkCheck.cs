// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Pawns.Android.Builder;

/// <summary>What must be true for a finished app, looked up in the finished file itself. Only an app that passes gets its final name.</summary>
static class ApkCheck
{
    /// <param name="gameDlls">The DLLs that came from the game.</param>
    public static void Run(string apk, BuildOptions options, string oldPackage, string certificate, IReadOnlyCollection<string> gameDlls, CancellationToken cancel)
    {
        if (SigningKey.Fingerprint(ApkSignature.Verify(apk, cancel)) != certificate) throw Wrong("it is signed with another key");

        using var zip = new ZipFiles(apk); // refuses names that are there twice
        foreach (ZipItem item in zip.Items.Where(i => i.Method == 0))
            if (zip.DataStart(item) % (item.Name.EndsWith(".so", StringComparison.Ordinal) ? 16384 : 4) != 0) throw Wrong($"{item.Name} is at an odd place");
        if (zip.Find(AppLayout.CompiledGame) != null) throw Wrong("the normal game's code is still in it");
        if (zip.Find(AppLayout.Libraries + AppLayout.Mono) == null) throw Wrong(".NET is missing");

        var manifest = new Manifest(zip.Read(AppLayout.Manifest));
        if (manifest.Package != options.Package || manifest.Label != options.Label || !manifest.AsksToKeepData) throw Wrong("its manifest didn't change the way it should");
        if (!manifest.Sees.Contains(BuildOptions.PhonePatcher)) throw Wrong("it can't see Pawns Patcher");
        if (manifest.Texts.Any(t => t.Contains(oldPackage, StringComparison.Ordinal))) throw Wrong("its manifest still has the normal game's name");
        if (new ResourceTable(zip.Read(AppLayout.Resources)).Package != options.Package) throw Wrong("its resources still have the normal game's name");
        if (!manifest.ExtractsLibraries && zip.Items.Any(i => i.Method != 0 && i.Name.StartsWith("lib/", StringComparison.Ordinal))) throw Wrong("a library is compressed");

        CheckDlls(zip, options, oldPackage, gameDlls, cancel);
    }

    static void CheckDlls(ZipFiles zip, BuildOptions options, string oldPackage, IReadOnlyCollection<string> gameDlls, CancellationToken cancel)
    {
        var there = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
        var needed = new List<(string By, AssemblyNameReference What)>();
        bool marked = false;
        // Cecil would look for .NET's own files on the computer this runs on, and a phone has none. They are in the app, too.
        using var inApp = new DllFinder(file => zip.Find(AppLayout.Dlls + file) is { } found ? zip.Read(found) : null);
        foreach (ZipItem item in zip.Items.Where(i => i.Name.StartsWith(AppLayout.Dlls, StringComparison.Ordinal) && i.Name.EndsWith(".dll", StringComparison.Ordinal)))
        {
            cancel.ThrowIfCancellationRequested();
            string file = item.Name[AppLayout.Dlls.Length..];
            byte[] dll = zip.Read(item);
            using var m = ModuleDefinition.ReadModule(new MemoryStream(dll), new ReaderParameters { ReadingMode = ReadingMode.Deferred, AssemblyResolver = inApp });
            if (m.Assembly.Name.Name + ".dll" != file) throw Wrong($"{file} is really {m.Assembly.Name.Name}");
            there.Add(m.Assembly.Name.Name, m.Assembly.Name.Version);
            // Some of Microsoft's own point at old parts of .NET that no phone has. That is how they come, and nothing uses them.
            if (gameDlls.Contains(file) || AppLayout.OurDlls.Contains(file)) needed.AddRange(m.AssemblyReferences.Select(r => (file, r)));
            if (file == GameDlls.HookedDll) marked = m.Assembly.CustomAttributes.Any(a => a.AttributeType.Name == "AssemblyMetadataAttribute" && a.ConstructorArguments.FirstOrDefault().Value is GameDlls.TestMark);
            if (KeepsName(dll, m, oldPackage)) throw Wrong($"{file} still uses the normal game's folder");
        }
        if (marked != options.TestBuild) throw Wrong(marked ? "it is marked as a test build" : "it is not marked as a test build");
        foreach (string dll in gameDlls.Concat(AppLayout.OurDlls).Append("System.Private.CoreLib.dll"))
            if (!there.ContainsKey(Path.GetFileNameWithoutExtension(dll))) throw Wrong($"{dll} is missing");
        foreach (var (by, what) in needed)
            if (!there.TryGetValue(what.Name, out Version? version)) throw Wrong($"{by} needs {what.Name}, and that isn't in it");
            else if (version < what.Version) throw Wrong($"{by} needs a newer {what.Name}");
    }

    static bool KeepsName(byte[] dll, ModuleDefinition m, string oldPackage)
    {
        return GameDlls.MightHave(dll, oldPackage) && m.GetTypes().Any(t => t.Fields.Any(f => f.HasConstant && IsOld(f.Constant)) || t.Methods.Any(x => x.HasBody && x.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && IsOld(i.Operand))));
        bool IsOld(object? text) => text is string s && s.Contains(oldPackage) && !GameDlls.IsAddress(s);
    }

    static PatcherException Wrong(string what) =>
        new($"The finished app didn't pass the last check: {what}.", "Try once more. If it happens again, look for a newer version of the patcher. The app from before is still there.");
}
