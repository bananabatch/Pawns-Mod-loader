// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Pawns.Android.Builder;

/// <summary>
/// Makes the PC version's DLLs fit for the phone: the part that was already translated for PC processors goes, the game looks
/// for its worlds in the folder of our app, it keeps its statistics and crash reports to itself, and it starts the loader.
/// </summary>
sealed class GameDlls
{
    public const string HookedDll = "RocketFoundry.Content.dll";
    public const string TestMark = "PawnsTestBuild", VersionMark = "PawnsGameVersion";
    const string Statistics = "RocketFoundry.Engine.Telemetry.TelemetryClient", Reports = "RocketFoundry.Engine.CrashReporting";

    readonly string oldPackage, package, commit, version;
    readonly bool testBuild;
    readonly IAssemblyResolver others;
    readonly HashSet<string> silenced = new();
    bool folderChanged, hooked;
    int stamped;

    /// <param name="others">Finds the DLLs a DLL refers to, among the game's and Microsoft's.</param>
    public GameDlls(string oldPackage, string package, string commit, string version, bool testBuild, IAssemblyResolver others) =>
        (this.oldPackage, this.package, this.commit, this.version, this.testBuild, this.others) = (oldPackage, package, commit, version, testBuild, others);

    static PatcherException Changed(string what) =>
        new($"This game version is built differently from the ones this patcher knows: {what}.", "Look for a newer version of the patcher. Until there is one, keep playing the modded game you have.");

    public byte[] Convert(string name, byte[] dll)
    {
        using var m = ModuleDefinition.ReadModule(new MemoryStream(dll), new ReaderParameters { AssemblyResolver = others, ReadingMode = ReadingMode.Immediate });
        HashSet<string> before = m.AssemblyReferences.Select(r => r.Name).ToHashSet();
        if (name.StartsWith("RocketFoundry", StringComparison.Ordinal)) CheckBuild(name, m);

        // Only then: code that was looked at is written anew, and what needs no change should stay just as it was.
        if (MightHave(dll, oldPackage)) ChangeFolder(m);
        if (m.GetType(Statistics) is { } statistics)
        {
            Silence(statistics, "Flush", ForgetEvents(statistics));
            Silence(statistics, "SendAsync");
        }
        if (m.GetType(Reports) is { } reports) Silence(reports, "Start");
        if (name == HookedDll)
        {
            AddHook(m);
            AddMark(m, VersionMark, version);
            FillWhenUsed(m, "RocketFoundry.Mods.Catalogs");
            if (testBuild) AddMark(m, TestMark, "1");
            hooked = true;
        }

        m.Attributes = (m.Attributes & ~ModuleAttributes.ILLibrary) | ModuleAttributes.ILOnly;
        m.Architecture = TargetArchitecture.I386; // together with ILOnly this means any processor
        var result = new MemoryStream(dll.Length);
        m.Write(result);

        // A reference to something new would be to the .NET this patcher runs on, which can be another one than the phone gets.
        using var written = ModuleDefinition.ReadModule(new MemoryStream(result.ToArray()));
        if (written.AssemblyReferences.FirstOrDefault(r => !before.Contains(r.Name)) is { } extra) throw new InvalidDataException($"{name} got a reference to {extra.Name}");
        return result.ToArray();
    }

    /// <summary>To be called after the last DLL: everything that had to be changed was there.</summary>
    public void CheckAllDone()
    {
        if (!folderChanged) throw new PatcherException("This game version keeps its data somewhere new.", "Look for a newer version of the patcher. Until there is one, keep playing the modded game you have.");
        if (!hooked || stamped == 0) throw Changed("a program file is missing");
        foreach (string needed in new[] { "Flush", "SendAsync", "Start" })
            if (!silenced.Contains(needed)) throw Changed("its reports to the developers can't be switched off");
    }

    /// <summary>The game's own DLLs carry the build they are from.</summary>
    void CheckBuild(string name, ModuleDefinition m)
    {
        string? stamp = m.Assembly.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "AssemblyInformationalVersionAttribute")?.ConstructorArguments[0].Value as string;
        if (stamp?.EndsWith("+" + commit, StringComparison.Ordinal) != true)
            throw new PatcherException($"{name} from the PC version is not from the same build as the phone version.", "The game's site is probably being updated. Try again later.");
        stamped++;
    }

    void ChangeFolder(ModuleDefinition m)
    {
        foreach (TypeDefinition t in m.GetTypes())
        {
            foreach (FieldDefinition f in t.Fields.Where(f => f.HasConstant))
                if (f.Constant is string s) f.Constant = Renamed(s);
            foreach (MethodDefinition method in t.Methods.Where(x => x.HasBody))
            {
                bool changed = false, media = false;
                foreach (Instruction i in method.Body.Instructions)
                {
                    if (i.OpCode != OpCodes.Ldstr) continue;
                    var s = (string)i.Operand;
                    string now = Renamed(s);
                    i.Operand = now;
                    // A path or a part of one. The help texts have the name in the middle of a sentence.
                    changed |= now != s && !s.Contains(' ');
                    media |= !s.Contains(' ') && s.Replace('\\', '/').Split('/').Contains("media");
                }
                folderChanged |= changed && media;
            }
        }
    }

    /// <summary>Also inside longer texts, because the game's help tells players where their worlds are. A web address stays as it is.</summary>
    string Renamed(string text) => IsAddress(text) ? text : text.Replace(oldPackage, package);

    public static bool IsAddress(string text) => text.Contains("http://") || text.Contains("https://");

    /// <summary>Whether a text is anywhere in a DLL. Texts in program code are kept in this form, so this is a quick first look.</summary>
    public static bool MightHave(byte[] dll, string text) => dll.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;

    /// <summary>The call that empties the list of collected events, taken over from the method that would send them.</summary>
    static Instruction[] ForgetEvents(TypeDefinition statistics)
    {
        foreach (Instruction i in statistics.Methods.Where(x => x.Name == "Flush" && x.HasBody).SelectMany(x => x.Body.Instructions))
            if (i.OpCode == OpCodes.Ldfld && i.Next is { Operand: MethodReference { Name: "Clear", Parameters.Count: 0 } clear } && ((FieldReference)i.Operand).DeclaringType == statistics)
                return [Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, (FieldReference)i.Operand), Instruction.Create(i.Next.OpCode, clear)];
        throw Changed("its statistics work in another way");
    }

    /// <summary>A changed game must not send its trouble or its numbers to the developers.</summary>
    void Silence(TypeDefinition type, string name, params Instruction[] first)
    {
        List<MethodDefinition> found = type.Methods.Where(x => x.Name == name && x.HasBody).ToList();
        if (found.Count != 1) throw Changed($"{type.Name}.{name}");
        MethodDefinition method = found[0];
        string returns = method.ReturnType.FullName;
        method.Body = new MethodBody(method);
        foreach (CustomAttribute a in method.CustomAttributes.Where(a => a.AttributeType.Name == "AsyncStateMachineAttribute").ToList()) method.CustomAttributes.Remove(a);
        ILProcessor il = method.Body.GetILProcessor();
        foreach (Instruction i in first) il.Append(i);
        switch (returns)
        {
            case "System.Void": break;
            case "System.Boolean": il.Emit(OpCodes.Ldc_I4_0); break;
            case "System.Threading.Tasks.Task": il.Emit(OpCodes.Call, new MethodReference("get_CompletedTask", method.ReturnType, method.ReturnType)); break;
            default: throw Changed($"{type.Name}.{name}");
        }
        il.Emit(OpCodes.Ret);
        silenced.Add(name);
    }

    static void AddMark(ModuleDefinition m, string name, string value)
    {
        var create = new MethodReference(".ctor", m.TypeSystem.Void, Net(m, "System.Reflection", "AssemblyMetadataAttribute")) { HasThis = true };
        create.Parameters.Add(new(m.TypeSystem.String));
        create.Parameters.Add(new(m.TypeSystem.String));
        var mark = new CustomAttribute(create);
        mark.ConstructorArguments.Add(new(m.TypeSystem.String, name));
        mark.ConstructorArguments.Add(new(m.TypeSystem.String, value));
        m.Assembly.CustomAttributes.Add(mark);
    }

    /// <summary>One of .NET's own types, in the DLL the game itself gets them from.</summary>
    static TypeReference Net(ModuleDefinition m, string space, string name) => new(space, name, m, m.TypeSystem.CoreLibrary);

    /// <summary>
    /// .NET runs a module initializer before anything else in that DLL, so the loader is there before the game looks for mods.
    /// It does: try { Assembly.Load("Pawns.Android").GetType("Pawns.Android.Boot").GetMethod("Start").Invoke(null, null); }
    /// catch (Exception e) { Console.WriteLine(e); }
    /// </summary>
    /// <summary>
    /// Makes a class set itself up when it is first used, as it happens on a PC. The .NET for phones does it as soon as code that
    /// uses the class is compiled, and a mod's patch is compiled while the mods load. The game's own parts aren't there yet then,
    /// so its catalogs would fail, and a class that failed once stays broken: the main menu never came up.
    /// </summary>
    static void FillWhenUsed(ModuleDefinition m, string name)
    {
        if (m.GetType(name) is { } type) type.IsBeforeFieldInit = false;
    }

    static void AddHook(ModuleDefinition m)
    {
        TypeDefinition type = m.GetType("<Module>");
        MethodDefinition? start = type.Methods.FirstOrDefault(x => x.IsConstructor && x.IsStatic);
        if (start == null)
        {
            start = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, m.TypeSystem.Void);
            start.Body.GetILProcessor().Emit(OpCodes.Ret);
            type.Methods.Add(start);
        }

        TypeReference assembly = Net(m, "System.Reflection", "Assembly"), anyType = Net(m, "System", "Type"), method = Net(m, "System.Reflection", "MethodInfo"),
            methodBase = Net(m, "System.Reflection", "MethodBase"), exception = Net(m, "System", "Exception"), text = m.TypeSystem.String, thing = m.TypeSystem.Object;
        MethodReference Method(TypeReference on, string name, TypeReference returns, bool isStatic, params TypeReference[] takes)
        {
            var r = new MethodReference(name, returns, on) { HasThis = !isStatic };
            foreach (TypeReference t in takes) r.Parameters.Add(new(t));
            return r;
        }

        Instruction after = Instruction.Create(OpCodes.Nop), tryStart = Instruction.Create(OpCodes.Ldstr, "Pawns.Android");
        // Without a console to write to, trouble stays silent. The loader's own start writes to the phone's log by itself.
        AssemblyNameReference? console = m.AssemblyReferences.FirstOrDefault(r => r.Name == "System.Console");
        Instruction handler = console == null ? Instruction.Create(OpCodes.Pop)
            : Instruction.Create(OpCodes.Call, Method(new TypeReference("System", "Console", m, console), "WriteLine", m.TypeSystem.Void, true, thing));
        Instruction[] code =
        [
            tryStart,
            Instruction.Create(OpCodes.Call, Method(assembly, "Load", assembly, true, text)),
            Instruction.Create(OpCodes.Ldstr, "Pawns.Android.Boot"),
            Instruction.Create(OpCodes.Callvirt, Method(assembly, "GetType", anyType, false, text)),
            Instruction.Create(OpCodes.Ldstr, "Start"),
            Instruction.Create(OpCodes.Callvirt, Method(anyType, "GetMethod", method, false, text)),
            Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Callvirt, Method(methodBase, "Invoke", thing, false, thing, new ArrayType(thing))),
            Instruction.Create(OpCodes.Pop),
            Instruction.Create(OpCodes.Leave, after),
            handler,
            Instruction.Create(OpCodes.Leave, after),
            after,
        ];
        ILProcessor il = start.Body.GetILProcessor();
        Instruction first = start.Body.Instructions[0];
        foreach (Instruction i in code) il.InsertBefore(first, i);
        start.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch) { CatchType = exception, TryStart = tryStart, TryEnd = handler, HandlerStart = handler, HandlerEnd = after });
    }
}

/// <summary>Finds DLLs only among those that go into the app, never in the .NET this patcher runs on.</summary>
sealed class DllFinder(Func<string, byte[]?> read) : IAssemblyResolver
{
    readonly Dictionary<string, AssemblyDefinition> known = new();

    public AssemblyDefinition Resolve(AssemblyNameReference name)
    {
        if (known.TryGetValue(name.Name, out AssemblyDefinition? a)) return a;
        byte[] dll = read(name.Name + ".dll") ?? throw new AssemblyResolutionException(name);
        return known[name.Name] = AssemblyDefinition.ReadAssembly(new MemoryStream(dll), new ReaderParameters { AssemblyResolver = this });
    }

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) => Resolve(name);

    public void Dispose()
    {
        foreach (AssemblyDefinition a in known.Values) a.Dispose();
        known.Clear();
    }
}
