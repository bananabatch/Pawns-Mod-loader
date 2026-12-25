// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Pawns.Install;

/// <summary>
/// Adds or removes the loader hook. The hook is a module initializer in RocketFoundry.Content.dll, the assembly that
/// holds the game's mod system. .NET runs a module initializer before any thread can use code from that module, so
/// the loader's patches are always in place before the game scans mods, whichever thread gets there first. The
/// initializer loads PawnsModLoader/Pawns.Loader.dll from the same folder and calls Pawns.Loader.Entry.Boot().
/// Every failure inside the hook is caught, so a missing or broken loader never stops the game. The untouched
/// original sits beside it as RocketFoundry.Content.dll.pawns-original.
///
///   Inject   hook on; loader files copied in
///   Eject    hook off (original restored); loader files kept, so it can be switched back on
///   Remove   hook off and loader files deleted
///
/// On a Mac all of this happens to a copy of the game, see <see cref="MacCopy"/>.
/// </summary>
public sealed class Injector
{
    public const string TargetDll = "RocketFoundry.Content.dll";
    /// <summary>Where version 0.1 put the hook; cleaned up on eject.</summary>
    const string LegacyTargetDll = "RocketFoundry.Foundation.dll";
    public const string BackupSuffix = ".pawns-original";
    public const string LoaderFolder = "PawnsModLoader";
    public const string LoaderDll = "Pawns.Loader.dll";
    const string EntryType = "Pawns.Loader.Entry";

    readonly string dataDir = "";
    readonly MacCopy? mac;

    public string DataDir => mac?.DataDir ?? dataDir;
    public Action<string> Report { get; set; } = _ => { };

    public Injector(string gameOrDataDir)
    {
        if (OperatingSystem.IsMacOS()) mac = new MacCopy(gameOrDataDir);
        else dataDir = FindDataDir(gameOrDataDir);
    }

    string Target => Path.Combine(DataDir, TargetDll);
    string Backup => Target + BackupSuffix;
    public string LoaderDir => Path.Combine(DataDir, LoaderFolder);
    /// <summary>The game's folder. On a Mac, the player's own Rocket Foundry.app.</summary>
    public string GameDir => mac?.App ?? Path.GetDirectoryName(DataDir)!;
    /// <summary>What to start: the game's folder, or on a Mac the copy with the loader while it is on.</summary>
    public string StartDir => mac != null && IsHooked ? mac.Copy! : GameDir;

    /// <summary>The folder a mod project builds against: it has the data folder and, while the loader is on, the loader in it.</summary>
    public string BuildDir => mac?.BuildDir ?? GameDir;

    public bool IsHooked => (mac == null || mac.IsCurrent) && IsPatched(Target);
    public bool HasLoaderFiles => mac?.WasMade ?? File.Exists(Path.Combine(LoaderDir, LoaderDll));

    /// <summary>Whether the game is open. The Linux manager replaces this, because a Flatpak can't see the game itself.</summary>
    public static Func<bool> IsGameRunning { get; set; } =
        () => Process.GetProcessesByName(OperatingSystem.IsMacOS() ? "Rocket Foundry" : OperatingSystem.IsLinux() ? "RocketFoundry.x86_64" : "RocketFoundry").Length > 0;

    public static string FindDataDir(string dir)
    {
        if (File.Exists(Path.Combine(dir, TargetDll))) return Path.GetFullPath(dir);
        var match = Directory.Exists(dir)
            ? Directory.GetDirectories(dir, "data_RocketFoundry_*").FirstOrDefault(d => File.Exists(Path.Combine(d, TargetDll)))
            : null;
        return match ?? throw new DirectoryNotFoundException($"No Rocket Foundry install in \"{dir}\" (looked for data_RocketFoundry_*/{TargetDll}).");
    }

    /// <summary>Turn the hook on and copy loader files from <paramref name="loaderSource"/> (if given).</summary>
    public void Inject(string? loaderSource)
    {
        RequireGameClosed();
        if (!string.IsNullOrEmpty(loaderSource))
        {
            if (!File.Exists(Path.Combine(loaderSource, LoaderDll)))
                throw new FileNotFoundException($"{LoaderDll} not found in \"{loaderSource}\"");
            if (mac != null)
            {
                mac.Make(copy =>
                {
                    CopyLoader(loaderSource, Path.Combine(copy, LoaderFolder));
                    PatchFrom(Path.Combine(copy, TargetDll), Path.Combine(copy, TargetDll));   // still the original one here
                }, Report);
                Report("Hook on");
                return;
            }
            CopyLoader(loaderSource, LoaderDir);
        }
        else if (mac != null || !HasLoaderFiles)
        {
            throw new InvalidOperationException("The loader files are missing; reinstall Pawns Mod Loader.");
        }

        Restore(Path.Combine(DataDir, LegacyTargetDll));
        if (!IsPatched(Target))
        {
            // First install, or the game updated itself since: the current file is the true original.
            File.Copy(Target, Backup, overwrite: true);
            Report($"Backed up {TargetDll}");
        }
        else if (!File.Exists(Backup))
        {
            throw new InvalidOperationException($"{TargetDll} is hooked but its backup is missing. Verify the game files, then try again.");
        }
        PatchFrom(Backup, Target); // always from the original, so doing it twice is safe
        Report("Hook on");
    }

    void CopyLoader(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            string name = Path.GetFileName(file);
            if (name is "settings.json" or "status.json" || name.StartsWith("loader.log")) continue;
            File.Copy(file, Path.Combine(target, name), overwrite: true);
        }
        Report($"Copied loader files to {LoaderFolder}/");
    }

    /// <summary>Turn the hook off but keep the loader files, so it can be switched back on.</summary>
    public void Eject()
    {
        RequireGameClosed();
        if (mac != null)
        {
            mac.Clear();
            Report("Hook off");
            return;
        }
        Restore(Path.Combine(DataDir, LegacyTargetDll));
        Restore(Target);
        Report("Hook off");
    }

    void Restore(string target)
    {
        string backup = target + BackupSuffix;
        string name = Path.GetFileName(target);
        if (IsPatched(target))
        {
            if (!File.Exists(backup))
                throw new InvalidOperationException($"{name} is hooked but the backup is missing. Verify the game files to restore it.");
            File.Copy(backup, target, overwrite: true);
            Report($"Restored the original {name}");
        }
        // If the file is not hooked (for example the game updated itself), any old backup is stale: never restore it.
        if (File.Exists(backup)) File.Delete(backup);
    }

    /// <summary>Turn the hook off and delete the loader files and its settings. Mods and saves are not touched.</summary>
    public void Remove()
    {
        Eject();
        mac?.Remove();
        if (mac == null && Directory.Exists(LoaderDir))
        {
            Directory.Delete(LoaderDir, recursive: true);
            Report($"Removed {LoaderFolder}/");
        }
    }

    static void RequireGameClosed()
    {
        if (IsGameRunning()) throw new InvalidOperationException("Close Rocket Foundry first: its files are in use while it runs.");
    }

    public static bool IsPatched(string path)
    {
        if (!File.Exists(path)) return false;
        using var module = ModuleDefinition.ReadModule(path, new ReaderParameters { ReadingMode = ReadingMode.Deferred });
        var cctor = module.GetType("<Module>")?.Methods.FirstOrDefault(m => m.IsConstructor && m.IsStatic);
        return cctor?.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == EntryType) ?? false;
    }

    static void PatchFrom(string originalPath, string outputPath)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(originalPath)!);
        using var module = ModuleDefinition.ReadModule(originalPath, new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate, InMemory = true });

        var moduleType = module.GetType("<Module>");
        var cctor = moduleType.Methods.FirstOrDefault(m => m.IsConstructor && m.IsStatic);
        if (cctor == null)
        {
            cctor = new MethodDefinition(".cctor",
                Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig |
                Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName,
                module.TypeSystem.Void);
            cctor.Body.GetILProcessor().Emit(OpCodes.Ret);
            moduleType.Methods.Add(cctor);
        }

        MethodReference Import(Type type, string name, params Type[] parameters) =>
            module.ImportReference(type.GetMethod(name, parameters) ?? throw new MissingMethodException(type.Name, name));

        // The game runs in Godot's IsolatedComponentLoadContext, not the default one. The loader must be loaded into
        // that same context, or its references to the game bind to duplicate copies and every patch misses.
        // try {
        //     AssemblyLoadContext.GetLoadContext(Assembly.GetExecutingAssembly())
        //         .LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "PawnsModLoader", "Pawns.Loader.dll"))
        //         .GetType("Pawns.Loader.Entry").GetMethod("Boot").Invoke(null, null);
        // } catch (Exception) { }
        var il = cctor.Body.GetILProcessor();
        var first = cctor.Body.Instructions[0];
        var afterTry = Instruction.Create(OpCodes.Nop);
        var tryStart = Instruction.Create(OpCodes.Call, Import(typeof(Assembly), nameof(Assembly.GetExecutingAssembly)));
        var code = new[]
        {
            tryStart,
            Instruction.Create(OpCodes.Call, Import(typeof(AssemblyLoadContext), nameof(AssemblyLoadContext.GetLoadContext), typeof(Assembly))),
            Instruction.Create(OpCodes.Call, Import(typeof(Assembly), nameof(Assembly.GetExecutingAssembly))),
            Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Assembly).GetProperty(nameof(Assembly.Location))!.GetMethod)),
            Instruction.Create(OpCodes.Call, Import(typeof(Path), nameof(Path.GetDirectoryName), typeof(string))),
            Instruction.Create(OpCodes.Ldstr, LoaderFolder),
            Instruction.Create(OpCodes.Ldstr, LoaderDll),
            Instruction.Create(OpCodes.Call, Import(typeof(Path), nameof(Path.Combine), typeof(string), typeof(string), typeof(string))),
            Instruction.Create(OpCodes.Callvirt, Import(typeof(AssemblyLoadContext), nameof(AssemblyLoadContext.LoadFromAssemblyPath), typeof(string))),
            Instruction.Create(OpCodes.Ldstr, EntryType),
            Instruction.Create(OpCodes.Callvirt, Import(typeof(Assembly), nameof(Assembly.GetType), typeof(string))),
            Instruction.Create(OpCodes.Ldstr, "Boot"),
            Instruction.Create(OpCodes.Callvirt, Import(typeof(Type), nameof(Type.GetMethod), typeof(string))),
            Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Callvirt, Import(typeof(MethodBase), nameof(MethodBase.Invoke), typeof(object), typeof(object[]))),
            Instruction.Create(OpCodes.Pop),
            Instruction.Create(OpCodes.Leave, afterTry),
        };
        var handlerStart = Instruction.Create(OpCodes.Pop);
        var handler = new[] { handlerStart, Instruction.Create(OpCodes.Leave, afterTry) };

        foreach (var ins in code) il.InsertBefore(first, ins);
        foreach (var ins in handler) il.InsertBefore(first, ins);
        il.InsertBefore(first, afterTry);

        cctor.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch)
        {
            CatchType = module.ImportReference(typeof(Exception)),
            TryStart = tryStart,
            TryEnd = handlerStart,
            HandlerStart = handlerStart,
            HandlerEnd = afterTry,
        });

        // The rewritten file is plain IL: ReadyToRun precompiled code cannot be kept, so the runtime JITs it instead.
        module.Attributes &= ~ModuleAttributes.ILLibrary;
        module.Attributes |= ModuleAttributes.ILOnly;
        // Precompiled files for Linux and macOS carry a processor mark of their own, and .NET refuses plain IL with that
        // mark. This one means any processor.
        if (module.Architecture != TargetArchitecture.AMD64) module.Architecture = TargetArchitecture.I386;

        // Never write straight over the game file: a failed write would leave it empty and the game would not start.
        string temp = outputPath + ".pawns-tmp";
        try
        {
            module.Write(temp);
            if (!IsPatched(temp)) throw new InvalidOperationException("the patched file did not verify");
            File.Move(temp, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
