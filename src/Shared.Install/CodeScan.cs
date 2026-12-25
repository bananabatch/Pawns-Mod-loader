// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Pawns.Install;

/// <summary>
/// Looks through a code mod for things a player would want to know before allowing it: starting programs, going online,
/// changing files. It only reads the files; nothing in them is ever run. It is a help, not a guarantee: code that wants to
/// hide can hide, so a clean result must never be shown as "safe".
/// </summary>
public static class CodeScan
{
    /// <param name="Text">What the code can do, as the end of "This mod can …".</param>
    /// <param name="Unusual">False for things plenty of ordinary mods do.</param>
    public sealed record Finding(string Text, bool Unusual);

    static readonly bool Phone = OperatingSystem.IsAndroid();
    static readonly string Programs = Phone ? "open other apps or web pages" : "start other programs on your computer";
    const string Internet = "use the internet";
    const string Registry = "read or change Windows settings (the registry)";
    const string Android = "use Android's own functions";
    const string Native = "call code outside the game and .NET";
    const string MoreCode = "load more code while it runs";
    const string Delete = "delete files";
    const string Write = "write files";

    static readonly string[] Order = { Programs, Internet, Registry, Android, Native, MoreCode, Delete, Write };
    static readonly HashSet<string> Ordinary = new() { Write };

    static readonly string[] OtherPrograms = { ".exe", ".com", ".scr", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".lnk", ".sys", ".so", ".dex", ".jar", ".apk" };

    public static List<Finding> Folder(string codeDirectory)
    {
        var found = new HashSet<string>();
        var files = new List<string>();      // findings about one file, in the order met
        foreach (string path in Directory.GetFiles(codeDirectory, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(path);
            byte[] start = Start(path);
            // For Linux and Android, whatever the name says: "ELF" is a program or library, "dex" is code for Android itself.
            if (OtherPrograms.Contains(Path.GetExtension(path).ToLowerInvariant()) || start.AsSpan().SequenceEqual("\u007fELF"u8) || start.AsSpan().SequenceEqual("dex\n"u8))
            {
                files.Add($"run a program or script it brings along: {name}");
                continue;
            }
            // Any Windows program or library starts with "MZ", and so does every .NET one.
            if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !start.AsSpan().StartsWith("MZ"u8)) continue;
            try
            {
                using var module = ModuleDefinition.ReadModule(path, new ReaderParameters { ReadingMode = ReadingMode.Deferred });
                Look(module, found);
            }
            catch (Exception)
            {
                files.Add($"run code that can't be looked into: {name}");
            }
        }
        return files.Select(t => new Finding(t, true))
            .Concat(Order.Where(found.Contains).Select(t => new Finding(t, !Ordinary.Contains(t)))).ToList();
    }

    /// <summary>The first four bytes of a file, or fewer if it is shorter.</summary>
    static byte[] Start(string path)
    {
        using var stream = File.OpenRead(path);
        var bytes = new byte[4];
        return bytes[..stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
    }

    static void Look(ModuleDefinition module, HashSet<string> found)
    {
        foreach (TypeReference type in module.GetTypeReferences()) AddType(type.FullName, found);
        foreach (MemberReference member in module.GetMemberReferences()) AddMember(member.DeclaringType?.FullName ?? "", member.Name, found);
        foreach (TypeDefinition type in module.GetTypes())
        {
            foreach (MethodDefinition method in type.Methods)
            {
                if (method.IsPInvokeImpl) found.Add(Native);
                if (!method.HasBody) continue;
                // A type asked for by name instead of being used openly.
                foreach (Instruction i in method.Body.Instructions)
                {
                    if (i.OpCode != OpCodes.Ldstr || i.Operand is not string { Length: > 8 and < 200 } text) continue;
                    if (text.StartsWith("System.", StringComparison.Ordinal) || text.StartsWith("Godot.", StringComparison.Ordinal)) AddType(text.Split(',')[0].Trim(), found);
                    else if (text is "AndroidRuntime" or "JavaClassWrapper") found.Add(Android);   // Godot hands these out by name
                }
            }
        }
    }

    static void AddType(string type, HashSet<string> found)
    {
        if (type is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo") found.Add(Programs);
        else if (type.StartsWith("Microsoft.Win32.Registry", StringComparison.Ordinal))
        {
            if (!Phone) found.Add(Registry);   // there is none on a phone
        }
        else if (type is "System.Reflection.Emit.DynamicMethod" or "System.Reflection.Emit.AssemblyBuilder"
                 or "Godot.GDScript" or "Godot.GDExtension" or "Godot.GDExtensionManager" or "Godot.GDExtensionManagerInstance") found.Add(MoreCode);
        else if (type is "Godot.JavaClassWrapper" or "Godot.JavaClassWrapperInstance" or "Godot.JavaClass" or "Godot.JavaObject") found.Add(Android);
        else if (type is "System.Runtime.InteropServices.NativeLibrary") found.Add(Native);
        else if (type.StartsWith("System.Net.", StringComparison.Ordinal) && type is not ("System.Net.WebUtility" or "System.Net.HttpStatusCode")) found.Add(Internet);
        else if (type is "Godot.HttpRequest" or "Godot.HttpClient" or "Godot.WebSocketPeer" or "Godot.StreamPeerTcp" or "Godot.PacketPeerUdp"
                 or "Godot.TcpServer" or "Godot.UdpServer" or "Godot.ENetConnection" or "Godot.ENetMultiplayerPeer" or "Godot.WebSocketMultiplayerPeer") found.Add(Internet);
    }

    static void AddMember(string type, string member, HashSet<string> found)
    {
        switch (type)
        {
            case "Godot.OS":
                if (member is "Execute" or "ExecuteWithPipe" or "CreateProcess" or "CreateInstance" or "ShellOpen" or "ShellShowInFileManager") found.Add(Programs);
                if (member is "MoveToTrash") found.Add(Delete);
                break;
            case "System.Reflection.Assembly" when member is "Load" or "LoadFrom" or "LoadFile" or "UnsafeLoadFrom":
            case "System.Runtime.Loader.AssemblyLoadContext" when member.StartsWith("LoadFrom", StringComparison.Ordinal):
                found.Add(MoreCode);
                break;
            case "Godot.ProjectSettings" or "Godot.ProjectSettingsInstance" when member is "LoadResourcePack":
                found.Add(MoreCode);
                break;
            case "System.Runtime.InteropServices.Marshal" when member.StartsWith("GetDelegateForFunctionPointer", StringComparison.Ordinal):
                found.Add(Native);
                break;
            case "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo" or "System.IO.FileSystemInfo":
                if (member.StartsWith("Delete", StringComparison.Ordinal)) found.Add(Delete);
                else if (new[] { "Write", "Append", "Create", "Copy", "Move", "Replace", "OpenWrite", "Encrypt" }.Any(w => member.StartsWith(w, StringComparison.Ordinal))) found.Add(Write);
                break;
            case "Godot.DirAccess" when member.StartsWith("Remove", StringComparison.Ordinal):
                found.Add(Delete);
                break;
            case "System.IO.StreamWriter" or "Godot.ConfigFile" when member is ".ctor" or "Save":
            case "Godot.FileAccess" when member.StartsWith("Store", StringComparison.Ordinal):
                found.Add(Write);
                break;
        }
    }
}
