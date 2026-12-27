// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Builder;

namespace BuilderTest;

/// <summary>
/// resign &lt;apk&gt; &lt;out&gt; &lt;key&gt;                                      an APK with nothing changed but its signature, to check the ZIP and signing parts alone
/// build &lt;cache&gt; &lt;payload&gt; &lt;key&gt; [--apk file] [--test package]   what the patcher does, with the real sites
/// run &lt;apk&gt;                                                     runs the changed game code of a finished app on this computer
/// tests &lt;folder&gt; &lt;payload&gt; &lt;apk&gt; &lt;pc dlls&gt; &lt;runtime.nupkg&gt;       everything that can go wrong, with a pretend connection. The folder must be new.
///                                                               The DLLs and the package are in the cache folder of a real build.
/// </summary>
static class Program
{
    static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["resign", var from, var to, var key]: Resign(from, to, key); return 0;
                case ["build", var cache, var payload, var key, .. var more]:
                    int apk = Array.IndexOf(more, "--apk"), test = Array.IndexOf(more, "--test");
                    var options = new BuildOptions { Cache = cache, Payload = payload, KeyFile = key, OfficialApk = apk < 0 ? null : more[apk + 1], TestBuild = test >= 0 };
                    if (test >= 0) options = options with { Package = more[test + 1] };
                    using (var builder = new AppBuilder()) await Show(builder, options);
                    return 0;
                case ["run", var made]: return TryDlls.Run(made);
                case ["tests", var folder, var ours, var real, var pc, var net]:
                    PretendSite.Commit = Path.GetFileName(Path.TrimEndingDirectorySeparator(pc));
                    using (var given = new ZipFiles(real)) PretendSite.Version = new Manifest(given.Read(AppLayout.Manifest)).Version ?? "";
                    return await new Tests(folder, ours, real, pc, net).Run();
                default: Console.WriteLine("see the comment at the top of Program.cs"); return 2;
            }
        }
        catch (PatcherException e)
        {
            Console.WriteLine($"FAILED: {e.Message}\n  -> {e.WhatToDo}\n{e.InnerException}");
            return 1;
        }
    }

    static void Resign(string from, string to, string keyFile)
    {
        var time = Stopwatch.StartNew();
        using (var apk = new ZipFiles(from))
        using (var app = new ApkWriter(to))
        {
            foreach (ZipItem item in apk.Items) app.Copy(apk, item);
            app.Finish();
        }
        Console.WriteLine($"copied and checked in {time.Elapsed.TotalSeconds:0.0} s");
        time.Restart();
        using var key = SigningKey.LoadOrMake(keyFile);
        ApkSignature.Sign(to, key, default);
        Console.WriteLine($"signed in {time.Elapsed.TotalSeconds:0.0} s, key {SigningKey.Fingerprint(ApkSignature.Verify(to, default))}");
    }

    public static async Task<BuildResult> Show(AppBuilder builder, BuildOptions options)
    {
        var time = Stopwatch.StartNew();
        GameOffer offer = await builder.LookUp(default);
        Console.WriteLine($"site: {offer.Version} {offer.Commit}, still to download about {builder.StillToDownload(offer, options) / 1e6:0} MB");
        BuildResult result = await builder.Build(options, new Bar(), default);
        Console.WriteLine($"{time.Elapsed.TotalSeconds:0.0} s, {new FileInfo(result.Apk).Length / 1e6:0} MB\n{result}");
        return result;
    }

    /// <summary>A line for each step, with how long it took, and a check that the bar never goes back.</summary>
    public sealed class Bar : IProgress<BuildStep>
    {
        readonly Stopwatch time = Stopwatch.StartNew();
        BuildStep last = new("", 0);

        public void Report(BuildStep step)
        {
            if (step.Fraction < last.Fraction) throw new InvalidOperationException($"the bar went back: {last} then {step}");
            if (step.Title != last.Title) Console.WriteLine($"{time.Elapsed.TotalSeconds,6:0.0} s {step.Fraction,4:0%} {step.Title}   (before: {last.Fraction:0%} {last.Detail})");
            last = step;
        }
    }
}
