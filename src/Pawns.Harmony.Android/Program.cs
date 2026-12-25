// SPDX-License-Identifier: MPL-2.0
// Makes the phone version of 0Harmony.dll:
//
//     Pawns.Harmony.Android 0Harmony.dll changed\0Harmony.dll
//
// Harmony rewrites methods while the game runs. The part that does it, MonoMod, knows Windows, Linux and macOS but not
// Android. Android's core is Linux, so it gets the Linux part, with the few things changed that are different on a phone.
// Harmony and MonoMod are under the MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Pawns.Android;
using MethodAttributes = Mono.Cecil.MethodAttributes;

namespace Pawns.Harmony.Android;

static class Program
{
    /// <summary>
    /// 0Harmony.dll of Lib.Harmony 2.4.3 for .NET 9. The changes below look for exact places in this file, so another one has
    /// to be looked at, and tried on a phone, before its fingerprint goes here.
    /// </summary>
    const string Known = "da13884801bebd9f640430ba2c21b3eebd5c75bea41a97d1c6bbdc546d99becb";

    static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Pawns.Harmony.Android 0Harmony.dll changed\\0Harmony.dll");
            return 2;
        }
        try
        {
            // An older result must never be taken for a new one.
            string target = Path.GetFullPath(args[1]);
            if (target.Equals(Path.GetFullPath(args[0]), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The changed file can't replace the one it is made from.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Delete(target);

            // What is added below refers to .NET's core library by the version this program runs on, and the phone has .NET 9.
            if (Environment.Version.Major != 9) throw new InvalidOperationException($"This has to run on .NET 9, not on {Environment.Version}.");
            byte[] original = File.ReadAllBytes(args[0]);
            string print = Fingerprint(original);
            if (print != Known) throw new InvalidDataException($"This isn't the 0Harmony.dll of Lib.Harmony 2.4.3 for .NET 9. Its SHA-256 is {print}.");

            byte[] changed = new PhoneHarmony(original).Change();
            File.WriteAllBytes(target, changed);
            Console.WriteLine($"{target}  SHA-256 {Fingerprint(changed)}");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("0Harmony.dll was not made: " + e);
            return 1;
        }
    }

    static string Fingerprint(byte[] file) => Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
}

/// <summary>The changes. Each one stops with an error when the code it is meant for looks different.</summary>
sealed class PhoneHarmony
{
    readonly ModuleDefinition module;
    readonly TypeDefinition linux, unix;
    readonly MethodDefinition start;

    public PhoneHarmony(byte[] original)
    {
        module = ModuleDefinition.ReadModule(new MemoryStream(original), new ReaderParameters { ReadingMode = ReadingMode.Immediate });
        linux = Find("MonoMod.Core.Platforms.Systems.LinuxSystem");
        unix = Find("MonoMod.Core.Interop.Unix");
        start = linux.Methods.Single(x => x.IsConstructor && !x.IsStatic);
    }

    public byte[] Change()
    {
        TakeLinuxPart();
        AskForPageSize();
        FindErrorNumber();
        LeaveOutExceptionHelper();
        RefreshCodeCache();
        KeepSignatureMarkers();
        SkipAccessChecks();
        var changed = new MemoryStream();
        module.Write(changed);
        return changed.ToArray();
    }

    // ---- What is different on a phone -------------------------------------------------------------------

    /// <summary>MonoMod picks its part by the name of the system and has none for Android.</summary>
    void TakeLinuxPart() => Replace(Find("MonoMod.Core.Platforms.PlatformTriple").Methods.Single(x => x.Name == "CreateCurrentSystem"),
        Instruction.Create(OpCodes.Newobj, start), Instruction.Create(OpCodes.Ret));

    /// <summary>The settings you can ask Linux for have other numbers in Android's C library.</summary>
    void AskForPageSize()
    {
        bool AsksLinux(Instruction i) => i.Operand is MethodReference { Name: "Sysconf" } r && r.DeclaringType.FullName == unix.FullName;
        Instruction number = start.Body.Instructions.Single(AsksLinux).Previous;
        Expect(number.OpCode == OpCodes.Ldc_I4_S && Convert.ToInt32(number.Operand) == 30, "asking for the page size");
        number.OpCode = OpCodes.Ldc_I4;
        number.Operand = 39; // _SC_PAGESIZE
        Expect(!module.GetTypes().SelectMany(t => t.Methods).Any(x => x.HasBody && x != start && x.Body.Instructions.Any(AsksLinux)), "other uses of sysconf");
    }

    /// <summary>The same function under another name.</summary>
    void FindErrorNumber() => unix.Methods.Single(x => x.Name == "__errno_location").PInvokeInfo.EntryPoint = "__errno";

    /// <summary>MonoMod unpacks a small library that carries errors through native code. That file is made for desktop Linux, and MonoMod also works without it.</summary>
    void LeaveOutExceptionHelper() => Replace(linux.Methods.Single(x => x.Name == "get_NativeExceptionHelper"), Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ret));

    /// <summary>
    /// A phone's processor can go on running the old code from its cache, and this version of MonoMod doesn't refresh that on
    /// Linux. So every change to memory ends with our own routine for it.
    /// </summary>
    void RefreshCodeCache()
    {
        MethodReference flush = module.ImportReference(typeof(CodeCache).GetMethod(nameof(CodeCache.Flush))!);
        MethodDefinition patch = linux.Methods.Single(x => x.Name == "PatchData");
        ParameterDefinition data = patch.Parameters[2];
        MethodReference length = module.GetTypes().SelectMany(t => t.Methods).Where(x => x.HasBody).SelectMany(x => x.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>()
            .First(r => r.Name == "get_Length" && r.DeclaringType.FullName == data.ParameterType.FullName);
        List<Instruction> ends = patch.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
        Expect(ends.Count > 0 && data.ParameterType.FullName == "System.ReadOnlySpan`1<System.Byte>", "changing memory");

        ILProcessor il = patch.Body.GetILProcessor();
        foreach (Instruction end in ends)
        {
            // CodeCache.Flush(target, (nuint)data.Length); return;
            end.OpCode = OpCodes.Ldarg_2; // the return itself is reused, so that jumps to it still lead to the end
            InsertAfter(il, end, Instruction.Create(OpCodes.Ldarga, data), Instruction.Create(OpCodes.Call, length), Instruction.Create(OpCodes.Conv_U),
                Instruction.Create(OpCodes.Call, flush), Instruction.Create(OpCodes.Ret));
        }
    }

    // ---- What is different in the phone's .NET ----------------------------------------------------------

    /// <summary>
    /// Harmony copies a method by writing a small assembly that calls the same things. It forgets the markers C# puts on some
    /// signatures (modreq and modopt, such as IsExternalInit on "init" properties). The PC's .NET doesn't mind, but the phone's
    /// says "Method not found". So the markers are put back on the return type and on every parameter.
    /// </summary>
    void KeepSignatureMarkers()
    {
        TypeDefinition importer = Find("MonoMod.Utils.MMReflectionImporter");
        MethodDefinition import = importer.Methods.Single(x => x.Name == "_ImportReference" && x.Parameters[0].ParameterType.FullName == "System.Reflection.MethodBase");
        MethodDefinition keep = AddKeep(importer), returned = AddReturned(importer);

        var code = import.Body.Instructions;
        ILProcessor il = import.Body.GetILProcessor();
        static bool Is(Instruction i, string name) => i.Operand is MethodReference r && r.Name == name;
        static bool Loads(Instruction i) => i.OpCode.Name.StartsWith("ldloc", StringComparison.Ordinal);
        static Instruction Copy(Instruction from)
        {
            Instruction copy = Instruction.Create(OpCodes.Nop);
            (copy.OpCode, copy.Operand) = (from.OpCode, from.Operand);
            return copy;
        }

        // result.ReturnType = _ImportReference(type, result, kind)  becomes  Keep(_ImportReference(...), this, Returned(method), result)
        Instruction setReturn = code.Single(i => Is(i, "set_ReturnType"));
        Instruction result = setReturn.Previous.Previous.Previous;
        Expect(Is(setReturn.Previous, "_ImportReference") && Loads(result), "copying the return type");
        InsertBefore(il, setReturn, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, returned), Copy(result), Instruction.Create(OpCodes.Call, keep));

        // new ParameterDefinition(_ImportReference(info.ParameterType, result, kind))  in the same way, with info itself
        Instruction create = code.Single(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference { DeclaringType.Name: "ParameterDefinition" });
        Instruction getType = create.Previous.Previous.Previous.Previous;
        Expect(Is(create.Previous, "_ImportReference") && Is(getType, "get_ParameterType") && Loads(getType.Previous), "copying the parameters");
        InsertBefore(il, create, Instruction.Create(OpCodes.Ldarg_0), Copy(getType.Previous), Copy(result), Instruction.Create(OpCodes.Call, keep));
    }

    /// <summary>
    /// <code>
    /// static TypeReference PawnsKeep(TypeReference type, MMReflectionImporter self, ParameterInfo from, IGenericParameterProvider context)
    /// {
    ///     if (from == null) return type;
    ///     foreach (Type marker in from.GetRequiredCustomModifiers()) type = new RequiredModifierType(self.ImportReference(marker, context), type);
    ///     foreach (Type marker in from.GetOptionalCustomModifiers()) type = new OptionalModifierType(self.ImportReference(marker, context), type);
    ///     return type;
    /// }
    /// </code>
    /// </summary>
    MethodDefinition AddKeep(TypeDefinition importer)
    {
        TypeDefinition typeReference = Find("Mono.Cecil.TypeReference");
        TypeReference info = module.ImportReference(typeof(ParameterInfo)), type = module.ImportReference(typeof(Type));
        MethodDefinition importType = importer.Methods.Single(x => x.Name == "ImportReference" && x.Parameters.Count == 2 && x.Parameters[0].ParameterType.FullName == "System.Type");

        var keep = new MethodDefinition("PawnsKeep", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, typeReference);
        foreach (TypeReference p in new[] { typeReference, importer, info, Find("Mono.Cecil.IGenericParameterProvider") }) keep.Parameters.Add(new ParameterDefinition(p));
        var markers = new VariableDefinition(new ArrayType(type));
        var index = new VariableDefinition(module.TypeSystem.Int32);
        keep.Body.InitLocals = true;
        keep.Body.Variables.Add(markers);
        keep.Body.Variables.Add(index);

        ILProcessor il = keep.Body.GetILProcessor();
        Instruction end = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Brfalse, end);
        Loop(nameof(ParameterInfo.GetRequiredCustomModifiers), "Mono.Cecil.RequiredModifierType");
        Loop(nameof(ParameterInfo.GetOptionalCustomModifiers), "Mono.Cecil.OptionalModifierType");
        il.Append(end);
        il.Emit(OpCodes.Ret);
        importer.Methods.Add(keep);
        return keep;

        void Loop(string get, string wrapper)
        {
            Instruction test = il.Create(OpCodes.Ldloc, index), body = il.Create(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Callvirt, module.ImportReference(typeof(ParameterInfo).GetMethod(get)!));
            il.Emit(OpCodes.Stloc, markers);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Stloc, index);
            il.Emit(OpCodes.Br, test);

            il.Append(body);
            il.Emit(OpCodes.Ldloc, markers);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Call, importType);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Newobj, Find(wrapper).Methods.Single(x => x.IsConstructor && x.Parameters.Count == 2));
            il.Emit(OpCodes.Starg, keep.Parameters[0]);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, index);

            il.Append(test);
            il.Emit(OpCodes.Ldloc, markers);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Blt, body);
        }
    }

    /// <summary><c>static ParameterInfo PawnsReturn(MethodBase method) => (method as MethodInfo)?.ReturnParameter;</c></summary>
    MethodDefinition AddReturned(TypeDefinition importer)
    {
        var returned = new MethodDefinition("PawnsReturn", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, module.ImportReference(typeof(ParameterInfo)));
        returned.Parameters.Add(new ParameterDefinition(module.ImportReference(typeof(MethodBase))));
        ILProcessor il = returned.Body.GetILProcessor();
        Instruction none = il.Create(OpCodes.Pop);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Isinst, module.ImportReference(typeof(MethodInfo)));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brfalse, none);
        il.Emit(OpCodes.Callvirt, module.ImportReference(typeof(MethodInfo).GetProperty(nameof(MethodInfo.ReturnParameter))!.GetMethod));
        il.Emit(OpCodes.Ret);
        il.Append(none);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
        importer.Methods.Add(returned);
        return returned;
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    TypeDefinition Find(string name) => module.GetTypes().Single(t => t.FullName == name);

    /// <summary>
    /// A rewritten method lives in an assembly of its own. MonoMod asks .NET to let that assembly touch everything
    /// (IgnoresAccessChecksTo), but Mono leaves "protected" members out of that, so using one throws MethodAccessException.
    /// Mono has a switch for this on every method, skip_visibility: bit 13 of the flags at byte 32 of its MonoMethod (.NET 9,
    /// 64-bit). The method's attributes are in the first two bytes; if they aren't, this Mono is laid out differently and is
    /// left alone.
    /// </summary>
    void SkipAccessChecks()
    {
        MethodDefinition generate = Find("MonoMod.Utils.DMDCecilGenerator").Methods.Single(x => x.Name == "GenerateCore");
        List<Instruction> ends = generate.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
        Expect(ends.Count == 1 && generate.ReturnType.FullName == typeof(MethodInfo).FullName, "making a rewritten method");

        // static MethodInfo SkipAccessChecks(MethodInfo made)
        TypeReference info = module.ImportReference(typeof(MethodInfo));
        var skip = new MethodDefinition("SkipAccessChecks", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, info);
        skip.Parameters.Add(new ParameterDefinition(info));
        var handle = new VariableDefinition(module.ImportReference(typeof(RuntimeMethodHandle)));
        var at = new VariableDefinition(module.TypeSystem.IntPtr);
        skip.Body.InitLocals = true;
        skip.Body.Variables.Add(handle);
        skip.Body.Variables.Add(at);
        MethodReference Get(Type type, string property) => module.ImportReference(type.GetProperty(property)!.GetMethod);
        ILProcessor il = skip.Body.GetILProcessor();
        Instruction end = il.Create(OpCodes.Ldarg_0);
        // IntPtr at = made.MethodHandle.Value;
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, Get(typeof(MethodBase), nameof(MethodBase.MethodHandle)));
        il.Emit(OpCodes.Stloc, handle);
        il.Emit(OpCodes.Ldloca, handle);
        il.Emit(OpCodes.Call, Get(typeof(RuntimeMethodHandle), nameof(RuntimeMethodHandle.Value)));
        il.Emit(OpCodes.Stloc, at);
        // if (*(ushort*)at == (ushort)made.Attributes) *(uint*)(at + 32) |= 1 << 13;
        il.Emit(OpCodes.Ldloc, at);
        il.Emit(OpCodes.Ldind_U2);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, Get(typeof(MethodBase), nameof(MethodBase.Attributes)));
        il.Emit(OpCodes.Conv_U2);
        il.Emit(OpCodes.Bne_Un, end);
        il.Emit(OpCodes.Ldloc, at);
        il.Emit(OpCodes.Ldc_I4, 32);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldind_U4);
        il.Emit(OpCodes.Ldc_I4, 1 << 13);
        il.Emit(OpCodes.Or);
        il.Emit(OpCodes.Stind_I4);
        // return made;
        il.Append(end);
        il.Emit(OpCodes.Ret);
        generate.DeclaringType.Methods.Add(skip);
        InsertBefore(generate.Body.GetILProcessor(), ends[0], Instruction.Create(OpCodes.Call, skip));
    }

    static void Expect(bool asKnown, string what)
    {
        if (!asKnown) throw new InvalidDataException($"The code for {what} looks different in this 0Harmony.dll.");
    }

    static void Replace(MethodDefinition method, params Instruction[] code)
    {
        method.Body.ExceptionHandlers.Clear();
        method.Body.Variables.Clear();
        method.Body.Instructions.Clear();
        foreach (Instruction i in code) method.Body.Instructions.Add(i);
    }

    static void InsertBefore(ILProcessor il, Instruction at, params Instruction[] code)
    {
        foreach (Instruction i in code) il.InsertBefore(at, i);
    }

    static void InsertAfter(ILProcessor il, Instruction at, params Instruction[] code)
    {
        foreach (Instruction i in code)
        {
            il.InsertAfter(at, i);
            at = i;
        }
    }
}
