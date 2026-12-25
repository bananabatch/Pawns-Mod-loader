// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Pawns.Android.Builder;

namespace BuilderTest;

/// <summary>What can go wrong on a player's computer. Uses a small app with the real one's manifest, resources and icons, so a build takes seconds.</summary>
sealed class Tests(string folder, string payload, string apk, string pcDlls, string runtime)
{
    readonly string small = Path.Combine(folder, "small.apk"), pcZip = Path.Combine(folder, "pc.zip");
    int good, bad;

    public async Task<int> Run()
    {
        string mark = Path.Combine(folder, "made by BuilderTest");
        if (Directory.Exists(folder))
        {
            if (!File.Exists(mark)) throw new InvalidOperationException($"{folder} is there already, and not from these tests");
            Directory.Delete(folder, recursive: true);
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(mark, "");
        MakeSmallApk(small);
        MakePcZip(pcZip, "9.0.23");

        string cache = Path.Combine(folder, "cache"), keyFile = Path.Combine(folder, "key", "my.pfx");
        var options = new BuildOptions { Cache = cache, Payload = payload, KeyFile = keyFile };
        string finished = Path.Combine(cache, "out", options.Package + ".apk");

        // --- a bad connection ---
        PretendSite site = Site();
        site.CutAfter = 1_500_000;
        site.Stalls = 2;
        site.Errors = (2, HttpStatusCode.BadGateway);
        BuildResult first = await Build(site, options);
        Check("a download that is cut off, stalls and gets errors still ends well", !first.AlreadyThere && File.Exists(first.Apk));
        Check("the parts add up to about one download", site.Served < Sizes() * 1.1, $"{site.Served / 1e6:0} of {Sizes() / 1e6:0} MB, {site.Answers} connections");
        byte[] firstBytes = File.ReadAllBytes(first.Apk);
        Check("no unfinished files are left", !Directory.EnumerateFiles(cache, "*.part", SearchOption.AllDirectories).Any() && !File.Exists(Path.Combine(cache, "in use")));

        // --- an unchanged build ---
        site = Site();
        using (var builder = Builder(site)) Check("nothing to download any more", builder.StillToDownload(await builder.LookUp(default), options) == 0);
        BuildResult second = await Build(site, options);
        Check("a second build uses the app that is there", second.AlreadyThere && second with { AlreadyThere = false } == first && site.Answers == 0);

        // --- a finished app that got damaged ---
        using (FileStream f = File.OpenWrite(finished)) { f.Position = f.Length / 2; f.WriteByte(1); f.WriteByte(2); f.WriteByte(3); }
        BuildResult repaired = await Build(site, options);
        Check("a damaged app is made again, exactly the same", !repaired.AlreadyThere && File.ReadAllBytes(finished).AsSpan().SequenceEqual(firstBytes) && site.Answers == 0);

        // --- the key ---
        byte[] key = File.ReadAllBytes(keyFile);
        File.WriteAllText(keyFile, "not a key");
        await Fails("a key file that can't be read", "can't be read", site, options);
        Check("it is left as it is", File.ReadAllText(keyFile) == "not a key");
        File.WriteAllBytes(keyFile, []);
        await Fails("an empty key file", "can't be read", site, options);
        Check("it is left as it is", new FileInfo(keyFile).Length == 0);
        File.Delete(keyFile);
        BuildResult newKey = await Build(site, options);
        Check("another key means another app", !newKey.AlreadyThere && !File.ReadAllBytes(finished).AsSpan().SequenceEqual(firstBytes));
        File.WriteAllBytes(keyFile, key);
        Check("the old key back gives the first app again", !(await Build(site, options)).AlreadyThere && File.ReadAllBytes(finished).AsSpan().SequenceEqual(firstBytes));

        // --- a file the player picks ---
        await Fails("a file that isn't the game", "isn't the official phone version", site, options with { OfficialApk = pcZip });
        string changed = Path.Combine(folder, "changed.apk");
        File.Copy(small, changed);
        using (FileStream f = File.OpenWrite(changed)) { f.Position = f.Length / 2; f.WriteByte(1); f.WriteByte(2); f.WriteByte(3); }
        await Fails("the game with a few bytes changed", "isn't the official phone version", site, options with { OfficialApk = changed });
        await Fails("a file that isn't there", "isn't there", site, options with { OfficialApk = changed + "x" });
        Check("the right file", (await Build(site, options with { OfficialApk = small })).AlreadyThere);

        // --- cancelling ---
        string cache2 = Path.Combine(folder, "cache2"), part = Path.Combine(cache2, "downloads");
        BuildOptions other = options with { Cache = cache2, Label = "Other" };
        site = Site();
        site.Slow = 20;
        Check("cancelled while downloading", await Cancelled(site, other, "Downloading the phone", 0.5));
        long kept = Directory.GetFiles(part, "*.part").Sum(f => new FileInfo(f).Length);
        site.Served = 0;
        Check("cancelled while getting the PC version", await Cancelled(site, other, "Getting the game's code", 0.5));
        site.Slow = 0;
        Check("the next try went on where the first one stopped", kept > 0 && site.Served < Sizes() - kept, $"{kept / 1e6:0.0} MB were kept");
        foreach (string step in new[] { "Making", "Putting", "Signing", "Checking" }) Check($"cancelled at \"{step}\"", await Cancelled(site, other, step, 0));
        Check("nothing half-done is left", !Directory.EnumerateFiles(cache2, "*.part", SearchOption.AllDirectories).Any() && !Directory.EnumerateFiles(cache2, "*.apk", SearchOption.AllDirectories).Any(f => f.Contains("out")));
        Check("and then it works", !(await Build(site, other)).AlreadyThere);
        other = other with { Label = "Third" };
        byte[] before = File.ReadAllBytes(Path.Combine(cache2, "out", options.Package + ".apk"));
        await Cancelled(site, other, "Checking", 0);
        Check("the app from before is still there after a cancelled build", File.ReadAllBytes(Path.Combine(cache2, "out", options.Package + ".apk")).AsSpan().SequenceEqual(before));

        // --- two at once ---
        using (new FileStream(Path.Combine(cache, "in use"), FileMode.Create, FileAccess.ReadWrite, FileShare.None)) await Fails("two builds at once", "already being built", site, options);

        // --- test builds ---
        await Fails("a test build under the players' name", "package name", site, options with { TestBuild = true });
        BuildResult test = await Build(site, options with { TestBuild = true, Package = "pawns.test.small" });
        Check("a test build under its own name", test.Package == "pawns.test.small" && File.Exists(test.Apk) && test.Apk != finished);
        await Fails("a package name with odd letters", "can't be the package name", site, options with { Package = "../evil" });

        // --- the site ---
        BuildOptions fresh(string name) => options with { Cache = Path.Combine(folder, name) };
        site = Site(); site.PcCommit = new string('a', 40);
        await Fails("two versions that don't belong together", "not the same build", site, fresh("c3"));
        site = Site(); site.NewVersionAfter = 2; site.CutAfter = 300_000;
        await Fails("the site gets a new version in the middle", "just changed", site, fresh("c4"));
        site = Site(); site.Errors = (1, HttpStatusCode.NotFound);
        await Fails("a file the site doesn't have", "doesn't hand out", site, fresh("c5"));
        site = Site(); site.Errors = (99, HttpStatusCode.ServiceUnavailable);
        await Fails("a site that is down", "doesn't work right now", site, fresh("c6"));
        site = Site(); site.WrongBytes = true;
        await Fails("a download with wrong bytes in it", "not the file the site describes", site, fresh("c7"));
        Check("it isn't kept", !Directory.EnumerateFiles(Path.Combine(folder, "c7"), "*.apk*", SearchOption.AllDirectories).Any());
        site = Site(); site.NoParts = true;
        await Fails("a site that only has whole files", "parts of files", site, fresh("c8"));
        Directory.CreateDirectory(Path.Combine(folder, "c9", "downloads"));
        site = Site();
        using (var builder = Builder(site)) File.WriteAllBytes(Path.Combine(folder, "c9", "downloads", (await builder.LookUp(default)).ApkSha256 + ".apk.part"), new byte[100_000]);
        Check("a damaged start of a download is thrown away", !(await Build(site, fresh("c9"))).AlreadyThere);

        // --- a game that changed ---
        site = Site(); site.PcZip = Path.Combine(folder, "pc10.zip");
        MakePcZip(site.PcZip, "10.0.1");
        await Fails("another .NET", ".NET 10.0.1", site, fresh("c10"));
        site.PcZip = Path.Combine(folder, "pcfolder.zip");
        MakePcZip(site.PcZip, "9.0.23", m =>
        {
            foreach (Instruction i in m.GetTypes().SelectMany(t => t.Methods).Where(x => x.HasBody).SelectMany(x => x.Body.Instructions)) if (i.OpCode == OpCodes.Ldstr && (string)i.Operand == "media") i.Operand = "somewhere";
        });
        await Fails("worlds in another folder", "keeps its data somewhere new", site, fresh("c11"));
        site.PcZip = Path.Combine(folder, "pcbuild.zip");
        MakePcZip(site.PcZip, "9.0.23", m => m.Assembly.CustomAttributes.Remove(m.Assembly.CustomAttributes.First(a => a.AttributeType.Name == "AssemblyInformationalVersionAttribute")));
        await Fails("a DLL from another build", "not from the same build", site, fresh("c12"));
        foreach (var (name, says, change) in new (string, string, Action<List<(string, byte[])>>)[]
        {
            ("a game that comes with .NET", "already comes with .NET", l => l.Add(("lib/arm64-v8a/libmonosgen-2.0.so", [1]))),
            ("a game that comes with DLLs", "already comes with .NET", l => l.Add(("assets/.godot/mono/publish/arm64/A.dll", [1]))),
            ("a game without its library", "isn't where it used to be", l => l.RemoveAll(x => x.Item1.EndsWith("libRocketFoundry.so"))),
            ("a phone version from another build", "not from the build", l => l[l.FindIndex(x => x.Item1.EndsWith("libRocketFoundry.so"))] = ("lib/arm64-v8a/libRocketFoundry.so", new byte[1000])),
        })
        {
            site = Site(); site.Apk = Path.Combine(folder, Guid.NewGuid() + ".apk");
            MakeSmallApk(site.Apk, change);
            await Fails(name, says, site, options with { Cache = Path.Combine(folder, Guid.NewGuid().ToString()) });
        }

        // --- libraries that stay in the app instead of being unpacked, and a second classes.dex ---
        site = Site(); site.Apk = Path.Combine(folder, "unpacked.apk");
        MakeSmallApk(site.Apk, l =>
        {
            l.Add(("classes2.dex", [1, 2, 3]));
            int at = l.FindIndex(x => x.Item1 == "AndroidManifest.xml");
            l[at] = (l[at].Item1, WithoutExtracting(l[at].Item2));
        }, storeLibraries: true);
        BuildResult stored = await Build(site, fresh("stored"));
        using (var zip = new ZipFiles(stored.Apk))
            Check("libraries are stored at multiples of 16384 when Android doesn't unpack them",
                zip.Items.Where(i => i.Name.EndsWith(".so")).All(i => i.Method == 0 && zip.DataStart(i) % 16384 == 0) && zip.Find("classes3.dex") != null, stored.Apk);

        // --- a full drive ---
        try
        {
            AppBuilder.NeedSpace(folder, 1L << 60);
            Check("a drive without enough space", false);
        }
        catch (PatcherException e)
        {
            Check("a drive without enough space", e.Message.Contains("free space"), e.Message);
        }

        // --- ZIP files ---
        using (var w = new ApkWriter(Path.Combine(folder, "twice.zip")))
        {
            w.Add("a", [1], false);
            Check("a name can't be in the app twice", Throws(() => w.Add("a", [2], false)));
        }
        string twice = Path.Combine(folder, "twice2.zip");
        using (var z = new ZipArchive(File.Create(twice), ZipArchiveMode.Create)) { z.CreateEntry("a"); z.CreateEntry("a"); }
        Check("a ZIP with a name twice isn't read", Throws(() => new ZipFiles(twice).Dispose()));

        Console.WriteLine($"\n{good} good, {bad} BAD");
        return bad == 0 ? 0 : 1;
    }

    PretendSite Site() => new() { Apk = small, PcZip = pcZip, Runtime = runtime };
    static AppBuilder Builder(PretendSite site) => new(new Web(site) { StallLimit = TimeSpan.FromSeconds(1), FirstWait = TimeSpan.FromMilliseconds(10) });
    double Sizes() => new[] { small, pcZip, runtime }.Sum(f => new FileInfo(f).Length);

    static async Task<BuildResult> Build(PretendSite site, BuildOptions options)
    {
        using var builder = Builder(site);
        return await builder.Build(options, new Quiet(), default);
    }

    async Task Fails(string what, string says, PretendSite site, BuildOptions options)
    {
        try
        {
            await Build(site, options);
            Check(what, false, "it worked");
        }
        catch (PatcherException e)
        {
            Check(what, e.Message.Contains(says), $"{e.Message} -> {e.WhatToDo}");
        }
    }

    static async Task<bool> Cancelled(PretendSite site, BuildOptions options, string step, double from)
    {
        using var stop = new CancellationTokenSource();
        using var builder = Builder(site);
        try
        {
            double begin = -1;
            await builder.Build(options, new Quiet(s =>
            {
                if (!s.Title.StartsWith(step)) return;
                if (begin < 0) begin = s.Fraction;
                if (from == 0 || s.Fraction > begin) stop.Cancel();
            }), stop.Token);
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    sealed class Quiet(Action<BuildStep>? each = null) : IProgress<BuildStep>
    {
        BuildStep last = new("", 0);
        public void Report(BuildStep step)
        {
            if (step.Fraction < last.Fraction) throw new InvalidOperationException($"the bar went back: {last} then {step}");
            last = step;
            each?.Invoke(step);
        }
    }

    void Check(string what, bool ok, string? more = null)
    {
        if (ok) good++; else bad++;
        Console.WriteLine($"{(ok ? "good" : "BAD ")}  {what}{(more == null ? "" : ": " + more)}");
    }

    static bool Throws(Action what)
    {
        try { what(); return false; }
        catch (InvalidDataException) { return true; }
    }

    void MakeSmallApk(string to, Action<List<(string, byte[])>>? change = null, bool storeLibraries = false)
    {
        using var real = new ZipFiles(apk);
        List<(string, byte[])> items = real.Items.Where(i => i.Name is "AndroidManifest.xml" or "resources.arsc" or "assets/project.binary" or "lib/arm64-v8a/libc++_shared.so" || i.Name.StartsWith("res/"))
            .Select(i => (i.Name, real.Read(i))).ToList();
        var code = new byte[3_000_000];
        new Random(1).NextBytes(code);
        Encoding.Unicode.GetBytes("1.0.0+" + PretendSite.Commit).CopyTo(code, ZipFiles.MostPiece * 5 - 20); // across the edge of two pieces
        items.Add(("lib/arm64-v8a/libRocketFoundry.so", code));
        items.Add(("assets/some music", code[..2_000_000]));
        items.Add(("META-INF/MANIFEST.MF", [1]));
        items.Add(("META-INF/A.version", [1]));
        change?.Invoke(items);
        using var w = new ApkWriter(to);
        foreach (var (name, data) in items) w.Add(name, data, compress: !name.EndsWith(".arsc") && !(storeLibraries && name.EndsWith(".so")));
        w.Finish();
    }

    void MakePcZip(string to, string net, Action<ModuleDefinition>? change = null)
    {
        using var z = new ZipArchive(File.Create(to), ZipArchiveMode.Create);
        void Add(string name, byte[] data) { using Stream s = z.CreateEntry(name, CompressionLevel.Fastest).Open(); s.Write(data); }
        const string f = "data_RocketFoundry_windows_x86_64/";
        Add("RocketFoundry.exe", new byte[5_000_000]);
        Add(f + "System.Runtime.dll", [1]);              // Microsoft's: must not be fetched
        Add(f + "System.Private.CoreLib.dll", [1]);
        Add(f + "listed.dll", [1]);                      // named as a Windows library
        Add(f + "native.dll", [77, 90, 1, 2, 3]);        // not named, so it has to be looked at
        Add(f + "sub/inner.dll", [1]);
        foreach (string file in Directory.GetFiles(pcDlls, "*.dll"))
        {
            byte[] data = File.ReadAllBytes(file);
            if (change != null && Path.GetFileName(file) == "RocketFoundry.dll")
            {
                var finder = new DefaultAssemblyResolver();
                finder.AddSearchDirectory(pcDlls);
                using ModuleDefinition m = ModuleDefinition.ReadModule(new MemoryStream(data), new ReaderParameters { AssemblyResolver = finder });
                change(m);
                m.Attributes |= ModuleAttributes.ILOnly;
                var s = new MemoryStream();
                m.Write(s);
                data = s.ToArray();
            }
            Add(f + Path.GetFileName(file), data);
        }
        Add(f + "RocketFoundry.runtimeconfig.json", Encoding.UTF8.GetBytes($$$"""{"runtimeOptions":{"includedFrameworks":[{"name":"Microsoft.NETCore.App","version":"{{{net}}}"}]}}"""));
        Add(f + "RocketFoundry.deps.json", Encoding.UTF8.GetBytes("""{"targets":{"a":{"b":{"native":{"listed.dll":{}}}}}}"""));
    }

    /// <summary>Turns extractNativeLibs off: the attribute's number is known, and its value is true.</summary>
    static byte[] WithoutExtracting(byte[] manifest)
    {
        if (!new Manifest(manifest).ExtractsLibraries) throw new InvalidOperationException("already off");
        for (int i = 0; i < manifest.Length - 4; i += 4)
        {
            if (BitConverter.ToUInt32(manifest, i) != uint.MaxValue) continue;
            var changed = (byte[])manifest.Clone();
            changed.AsSpan(i, 4).Clear();
            try
            {
                if (!new Manifest(changed).ExtractsLibraries) return changed;
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or IndexOutOfRangeException) { }
        }
        throw new InvalidOperationException("not found");
    }
}
