// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Pawns.Android.Builder;

namespace BuilderTest;

/// <summary>
/// Runs the changed parts of the game's DLLs from a finished app on this computer, with this computer's .NET. That shows
/// their code is sound; what a phone makes of them only a phone can tell.
/// </summary>
sealed class TryDlls : AssemblyLoadContext
{
    readonly ZipFiles app;

    TryDlls(ZipFiles app) => this.app = app;

    protected override Assembly? Load(AssemblyName name)
    {
        // The loader itself stays out: without it the start code has to say that it couldn't start it, and that is what is looked for.
        if (name.Name is "Pawns.Loader" || name.Name!.StartsWith("System.") || app.Find("assets/.godot/mono/publish/arm64/" + name.Name + ".dll") is not { } item) return null;
        return LoadFromStream(new MemoryStream(app.Read(item)));
    }

    public static int Run(string apk)
    {
        using var app = new ZipFiles(apk);
        var context = new TryDlls(app);
        Assembly content = context.LoadFromAssemblyName(new("RocketFoundry.Content")), game = context.LoadFromAssemblyName(new("RocketFoundry"));
        Console.WriteLine(string.Join(", ", content.GetCustomAttributes<AssemblyMetadataAttribute>().Where(a => a.Key.StartsWith("Pawns")).Select(a => $"{a.Key}={a.Value}")));

        TextWriter console = Console.Out;
        var said = new StringWriter();
        Console.SetOut(said);
        try { RuntimeHelpers.RunModuleConstructor(content.ManifestModule.ModuleHandle); }
        finally { Console.SetOut(console); }
        string first = said.ToString().Split('\n')[0].Trim();
        bool started = first.StartsWith("Pawns Mod Loader could not start") && first.Contains("Pawns.Loader");
        Console.WriteLine($"{(started ? "good" : "BAD ")}  the start code ran and called the loader: {first}");

        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type statistics = game.GetType("RocketFoundry.Engine.Telemetry.TelemetryClient", true)!;
        object client = RuntimeHelpers.GetUninitializedObject(statistics);
        GC.SuppressFinalize(client); // its end would call the engine, and there is none here
        FieldInfo list = statistics.GetField("_events", any)!;
        var events = (IList)Activator.CreateInstance(list.FieldType)!;
        events.Add(RuntimeHelpers.GetUninitializedObject(list.FieldType.GetGenericArguments()[0]));
        list.SetValue(client, events);
        statistics.GetMethod("Flush", any)!.Invoke(client, null);
        Console.WriteLine($"{(events.Count == 0 ? "good" : "BAD ")}  statistics are thrown away");
        MethodInfo send = statistics.GetMethod("SendAsync", any)!;
        bool sent = send.Invoke(send.IsStatic ? null : client, new object?[send.GetParameters().Length]) is not Task { IsCompletedSuccessfully: true };
        Console.WriteLine($"{(sent ? "BAD " : "good")}  nothing is sent");
        MethodInfo reports = game.GetType("RocketFoundry.Engine.CrashReporting", true)!.GetMethod("Start", any)!;
        int size = reports.GetMethodBody()!.GetILAsByteArray()!.Length;
        Console.WriteLine($"{(size <= 2 ? "good" : "BAD ")}  crash reports don't start ({size} bytes of code)");
        return started && events.Count == 0 && !sent && size <= 2 ? 0 : 1;
    }
}
