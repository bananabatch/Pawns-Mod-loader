// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Pawns.Install;
using Pawns.Shared;

namespace Pawns.Manager.Services;

/// <summary>What the hangar has to know about the player's game: which mods are in it, and which ones it can read.</summary>
static class HangarGame
{
    public static Dictionary<string, PawnsPackage> Installed() => PawnsPackage.ById(Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot);

    static (string Dll, DateTime Time, int Layout) read;

    /// <summary>
    /// The game tells the hangar which make-up of mods it understands, so that it gets no newer ones. The number is only inside the
    /// game's own code. When it can't be found there, the one that was current when this was written has to do.
    /// </summary>
    public static int Layout()
    {
        try
        {
            if (Shell.Game == null) return Hangar.NewestLayout;
            string dll = Path.Combine(Shell.Game.Injector.DataDir, "RocketFoundry.Community.dll");
            var time = File.GetLastWriteTimeUtc(dll);
            if (read.Dll == dll && read.Time == time) return read.Layout;
            using var module = ModuleDefinition.ReadModule(dll);
            var body = module.GetType("RocketFoundry.Community.CommunityClient")?.Methods.FirstOrDefault(m => m.Name == "ModLayoutQuery")?.Body;
            var before = body?.Instructions.FirstOrDefault(i => i.Operand is MethodReference { Name: "AppendFormatted" } call && call is GenericInstanceMethod { GenericArguments: [{ FullName: "System.Int32" }] })?.Previous;
            int layout = before == null ? Hangar.NewestLayout : Constant(before) is > 0 and < 1000 and var n ? n : Hangar.NewestLayout;
            read = (dll, time, layout);
            return layout;
        }
        catch { return Hangar.NewestLayout; }
    }

    static int Constant(Instruction i) => i.OpCode.Code switch
    {
        >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 and var c => c - Code.Ldc_I4_0,
        Code.Ldc_I4_S => (sbyte)i.Operand,
        Code.Ldc_I4 => (int)i.Operand,
        _ => 0,
    };
}
