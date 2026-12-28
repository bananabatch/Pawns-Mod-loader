// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Builder;

/// <summary>
/// Makes the modded app. In the cache folder are:
///   downloads   the official app, named after its checksum; .part while it is not complete, so a stopped download goes on later
///   pc          the game's DLLs from the PC version, by build
///   runtime     Microsoft's .NET for phones
///   out         the finished app and, beside it, what it was made of
/// </summary>
public sealed class AppBuilder : IAppBuilder, IDisposable
{
    readonly Web web;

    public AppBuilder() : this(new Web()) { }
    internal AppBuilder(Web web) => this.web = web;
    public void Dispose() => web.Dispose();

    /// <summary>What a finished app was made of (Id), and what there is to say about it.</summary>
    sealed record BuildRecord(string Id, string GameVersion, string Commit, string LoaderVersion, string OfficialPackage);

    static string Downloaded(BuildOptions o, GameOffer offer) => Path.Combine(o.Cache, "downloads", offer.ApkSha256 + ".apk");
    static string PcFolder(BuildOptions o, GameOffer offer) => Path.Combine(o.Cache, "pc", offer.Commit);
    static string RuntimeFolder(BuildOptions o) => Path.Combine(o.Cache, "runtime");
    static bool HasRuntime(BuildOptions o) => Directory.Exists(RuntimeFolder(o)) && Directory.EnumerateFiles(RuntimeFolder(o), "*.nupkg").Any();
    static string Finished(BuildOptions o) => Path.Combine(Path.GetFullPath(o.Cache), "out", o.Package + ".apk");
    static string RecordOf(string apk) => apk + ".json";

    public Task<GameOffer> LookUp(CancellationToken cancel) => Explain(() => Site.LookUp(web, cancel));

    public long StillToDownload(GameOffer offer, BuildOptions options)
    {
        try
        {
            if (File.Exists(options.KeyFile) && File.Exists(Finished(options)))
            {
                using X509Certificate2 key = SigningKey.Load(options.KeyFile);
                if (LoadRecord(Finished(options))?.Id == Id(offer, options, OurFiles.Read(options.Payload), SigningKey.Fingerprint(key.RawData))) return 0;
            }
        }
        catch (Exception e) when (e is PatcherException or IOException or UnauthorizedAccessException)
        {
            // Build says what is wrong. Here it only means there is no finished app to go by.
        }
        string apk = Downloaded(options, offer), part = apk + ".part";
        long bytes = options.OfficialApk != null || File.Exists(apk) ? 0 : File.Exists(part) ? Math.Max(0, offer.ApkBytes - new FileInfo(part).Length) : offer.ApkBytes;
        if (!PcGame.IsKept(PcFolder(options, offer))) bytes += Site.GuessPcPart(offer);
        if (!HasRuntime(options)) bytes += Site.GuessRuntime;
        return bytes;
    }

    // On a thread of its own, because much of this is work and not waiting, and the caller may be a window.
    public Task<BuildResult> Build(BuildOptions options, IProgress<BuildStep> progress, CancellationToken cancel) =>
        Task.Run(() => Explain(() => Make(options, progress, cancel)), cancel);

    async Task<BuildResult> Make(BuildOptions o, IProgress<BuildStep> progress, CancellationToken cancel)
    {
        CheckOptions(o);
        Directory.CreateDirectory(o.Cache);
        using FileStream alone = OnlyOne(o.Cache);

        progress.Report(new BuildStep("Looking up the current version of the game", 0));
        GameOffer offer = await LookUp(cancel);
        OurFiles ours = OurFiles.Read(o.Payload);
        using X509Certificate2 key = SigningKey.LoadOrMake(o.KeyFile);
        string certificate = SigningKey.Fingerprint(key.RawData), id = Id(offer, o, ours, certificate), final = Finished(o);

        // How long the work here takes, as megabytes that could be downloaded in that time.
        const double reading = 5, converting = 40, writing = 20, signing = 2, checking = 10;
        long toFetch = StillToDownload(offer, o);
        double pcPart = PcGame.IsKept(PcFolder(o, offer)) ? 1 : Site.GuessPcPart(offer) / 1e6, netPart = HasRuntime(o) ? 1 : Site.GuessRuntime / 1e6,
            appPart = Math.Max(reading, toFetch / 1e6 - pcPart - netPart);
        var meter = new Meter(progress, appPart + 1 + netPart + pcPart + converting + writing + signing + checking);
        meter.Begin(o.OfficialApk != null || File.Exists(Downloaded(o, offer)) ? "Reading the phone version of the game" : "Downloading the phone version of the game", appPart);
        if (o.OfficialApk != null) CheckPicked(o.OfficialApk, offer, cancel);
        if (LoadRecord(final) is { } record && record.Id == id && IsWhole(final, certificate, cancel))
        {
            progress.Report(new BuildStep("Everything is up to date", 1));
            return new BuildResult(final, record.GameVersion, record.Commit, record.LoaderVersion, o.Package, record.OfficialPackage, AlreadyThere: true);
        }

        // The PC version's DLLs take about twice their packed size, and the finished app is a little bigger than the official one.
        NeedSpace(o.Cache, toFetch + Site.GuessPcPart(offer) + offer.ApkBytes * 11 / 10);

        string official = o.OfficialApk ?? await Download(offer.ApkUrl, offer.ApkBytes, offer.ApkSha256, Downloaded(o, offer), meter.Bytes, cancel);
        using var apk = new ZipFiles(official);
        var manifest = new Manifest(apk.Read(AppLayout.Manifest));
        string oldPackage = manifest.Package;
        if (oldPackage == o.Package) throw new PatcherException("The modded game can't have the same package name as the normal one.", "Choose another package name.");
        CheckLayout(apk, offer.Commit, cancel);

        meter.Begin("Looking through the PC version of the game", 1);
        var (pack, files) = await PcGame.Get(web, offer, PcFolder(o, offer), async version =>
        {
            meter.Begin("Getting Microsoft's .NET for phones", netPart);
            var (url, sha256, bytes) = Site.Runtime(version);
            string file = await Download(url, bytes, sha256, Path.Combine(RuntimeFolder(o), sha256 + ".nupkg"), meter.Bytes, cancel);
            meter.Begin("Getting the game's code from the PC version", pcPart);
            return new ZipFiles(file);
        }, meter.Bytes, cancel);
        using ZipFiles runtime = pack;

        meter.Begin("Making the game's code fit for the phone", converting);
        List<(string Name, byte[] Data)> dlls = Convert(runtime, files, oldPackage, offer, o, meter, cancel);
        dlls.AddRange(ours.Dlls);

        Directory.CreateDirectory(Path.GetDirectoryName(final)!);
        NeedSpace(o.Cache, offer.ApkBytes * 11 / 10);
        string part = final + ".part";
        try
        {
            meter.Begin("Putting the app together", writing);
            Write(part, apk, manifest, runtime, dlls, ours, o, meter, cancel);
            meter.Begin("Signing the app with your key", signing);
            ApkSignature.Sign(part, key, cancel);
            meter.Begin("Checking the finished app", checking);
            ApkCheck.Run(part, o, oldPackage, certificate, files.Keys, cancel);

            // The note about the old app goes first and the one about the new app comes last, so a note never stands beside the wrong app.
            File.Delete(RecordOf(final));
            File.Move(part, final, overwrite: true);
        }
        finally
        {
            File.Delete(part);
        }
        var made = new BuildRecord(id, offer.Version, offer.Commit, ours.LoaderVersion, oldPackage);
        File.WriteAllText(RecordOf(final), JsonSerializer.Serialize(made));
        RemoveOld(o, offer);
        progress.Report(new BuildStep("The app is ready", 1));
        return new BuildResult(final, made.GameVersion, made.Commit, made.LoaderVersion, o.Package, oldPackage, AlreadyThere: false);
    }

    static void CheckOptions(BuildOptions o)
    {
        // Android's own rule for package names, with room for the endings Android and the game add.
        if (o.Package.Length > 100 || !Regex.IsMatch(o.Package, @"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$"))
            throw new PatcherException($"\"{o.Package}\" can't be the package name of an app.", "Use small letters, numbers and dots, such as com.example.game.");
        // A test build also runs a loader from shared storage, so it must never replace a player's app.
        if (o.TestBuild && o.Package == new BuildOptions { Cache = "", Payload = "", KeyFile = "" }.Package)
            throw new PatcherException("A test build can't have the package name of the players' app.", "Give it a name of its own.");
        if (string.IsNullOrWhiteSpace(o.Label)) throw new PatcherException("The app needs a name.", "Give it one.");
    }

    static FileStream OnlyOne(string cache)
    {
        try
        {
            return new FileStream(Path.Combine(cache, "in use"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException e)
        {
            throw new PatcherException("The modded game is already being built.", OperatingSystem.IsAndroid() ? "Wait a minute, then try again." : "Wait until the other window is done.", e);
        }
    }

    /// <summary>The same id means the same app would come out. The builder's own code counts too, so a newer patcher builds anew.</summary>
    /// <summary>Tells apart what different versions of the patcher make out of the same game: another loader, or other changes to the game.</summary>
    public static string MadeBy(BuildOptions options) => System.Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(typeof(AppBuilder).Module.ModuleVersionId + "\n" + OurFiles.Read(options.Payload).Checksum)))[..16];

    static string Id(GameOffer offer, BuildOptions o, OurFiles ours, string certificate)
    {
        string all = string.Join('\n', offer.ApkSha256, offer.Commit, offer.Version, o.Package, o.Label, o.TestBuild, certificate, typeof(AppBuilder).Module.ModuleVersionId, ours.Checksum);
        return System.Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all)));
    }

    static BuildRecord? LoadRecord(string apk)
    {
        try
        {
            return File.Exists(apk) && File.Exists(RecordOf(apk)) ? JsonSerializer.Deserialize<BuildRecord>(File.ReadAllText(RecordOf(apk))) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null;
        }
    }

    static bool IsWhole(string apk, string certificate, CancellationToken cancel)
    {
        try
        {
            return SigningKey.Fingerprint(ApkSignature.Verify(apk, cancel)) == certificate;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false; // damaged in any way: it is simply made again
        }
    }

    static void CheckPicked(string file, GameOffer offer, CancellationToken cancel)
    {
        if (!File.Exists(file)) throw new PatcherException($"The app file you picked isn't there: {file}", "Pick it again, or let the patcher download the game.");
        if (new FileInfo(file).Length != offer.ApkBytes || Sha256(file, null, cancel) != offer.ApkSha256)
            throw new PatcherException($"The file you picked isn't the official phone version of the current game, {offer.Version} (64-bit).",
                "Older, changed or 32-bit files don't work. Pick the file you got from the game's own site, or let the patcher download it.");
    }

    async Task<string> Download(string url, long size, string sha256, string file, Action<long, long> progress, CancellationToken cancel)
    {
        if (File.Exists(file))
        {
            if (Sha256(file, progress, cancel) == sha256) return file;
            File.Delete(file);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string part = file + ".part";
        for (int attempt = 1; ; attempt++)
        {
            bool resumed;
            await using (var to = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1 << 20))
            {
                if (to.Length > size) to.SetLength(0);
                resumed = to.Length > 0;
                to.Position = to.Length;
                await using Stream from = web.Open(url, size).Part(to.Position, size - to.Position);
                var buffer = new byte[1 << 18];
                for (int n; (n = await from.ReadAsync(buffer, cancel)) > 0;)
                {
                    to.Write(buffer, 0, n);
                    progress(to.Position, size);
                }
            }
            if (Sha256(part, null, cancel) == sha256)
            {
                File.Move(part, file, overwrite: true);
                return file;
            }
            File.Delete(part);
            // What was left from last time may have been bad. A fresh download that is wrong too is something else.
            if (!resumed || attempt > 1) throw new PatcherException("What was downloaded is not the file the site describes, so it isn't used.", "Try again. If it happens every time, something between you and the site changes your downloads, such as a virus scanner or a proxy.");
        }
    }

    static string Sha256(string file, Action<long, long>? progress, CancellationToken cancel)
    {
        using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        for (int n; (n = from.Read(buffer)) > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, n);
            progress?.Invoke(from.Position, from.Length);
        }
        return System.Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>The app is still built the way this patcher expects, and it is the build the site says.</summary>
    static void CheckLayout(ZipFiles apk, string commit, CancellationToken cancel)
    {
        ZipItem game = apk.Find(AppLayout.CompiledGame) ?? throw NewerNeeded("its code isn't where it used to be");
        if (apk.Items.Any(i => i.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || i.Name.EndsWith("/" + AppLayout.Mono, StringComparison.Ordinal)))
            throw NewerNeeded("it already comes with .NET");
        if (!Contains(apk, game, commit, cancel))
            throw new PatcherException("The phone version on the game's site is not from the build the site says it is.", "The site is probably being updated. Try again later.");
    }

    static PatcherException NewerNeeded(string what) =>
        new($"This version of the game needs a newer patcher: {what}.", "Look for a newer version of the patcher. Until there is one, keep playing the modded game you have.");

    /// <summary>Looks for the build's stamp in the library. It is 170 MB, so it is searched while it is unpacked.</summary>
    static bool Contains(ZipFiles apk, ZipItem item, string commit, CancellationToken cancel)
    {
        byte[] narrow = Encoding.UTF8.GetBytes("+" + commit), wide = Encoding.Unicode.GetBytes("+" + commit);
        var window = new byte[wide.Length + ZipFiles.MostPiece];
        int kept = 0;
        bool found = false;
        apk.Walk(item, piece =>
        {
            cancel.ThrowIfCancellationRequested();
            if (found) return;
            // The end of the last piece stays in front, in case the stamp lies across both.
            piece.CopyTo(window.AsSpan(kept));
            Span<byte> now = window.AsSpan(0, kept + piece.Length);
            found = now.IndexOf(narrow) >= 0 || now.IndexOf(wide) >= 0;
            kept = Math.Min(now.Length, wide.Length - 1);
            now[^kept..].CopyTo(window);
        });
        return found;
    }

    static List<(string, byte[])> Convert(ZipFiles runtime, Dictionary<string, string> files, string oldPackage, GameOffer offer, BuildOptions o, Meter meter, CancellationToken cancel)
    {
        var result = new List<(string, byte[])>();
        foreach (ZipItem item in runtime.Items.Where(i => i.Name.EndsWith(".dll", StringComparison.Ordinal)))
            if (item.Name.StartsWith(AppLayout.PackDlls, StringComparison.Ordinal) || item.Name == AppLayout.PackNative + "System.Private.CoreLib.dll")
                result.Add((item.Name[(item.Name.LastIndexOf('/') + 1)..], runtime.Read(item)));
        Dictionary<string, byte[]> net = result.ToDictionary(x => x.Item1, x => x.Item2);

        using var others = new DllFinder(name => net.GetValueOrDefault(name) ?? (files.TryGetValue(name, out string? file) ? File.ReadAllBytes(file) : null));
        var game = new GameDlls(oldPackage, o.Package, offer.Commit, offer.Version, o.TestBuild, others);
        int done = 0;
        foreach (var (name, file) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            result.Add((name, game.Convert(name, File.ReadAllBytes(file))));
            meter.At((double)++done / files.Count, $"{done} of {files.Count} files");
        }
        game.CheckAllDone();
        return result;
    }

    static void Write(string to, ZipFiles apk, Manifest manifest, ZipFiles runtime, List<(string Name, byte[] Data)> dlls, OurFiles ours, BuildOptions o, Meter meter, CancellationToken cancel)
    {
        bool compressLibraries = manifest.ExtractsLibraries;
        var resources = new ResourceTable(apk.Read(AppLayout.Resources));
        if (resources.Package != manifest.Package) throw new InvalidDataException("the resources belong to another app");
        // Files in every size for each part of the icon. The drawing instructions (.xml) that put the parts together stay.
        Dictionary<string, string> icons = manifest.Icon is { } number
            ? resources.Files(number, AppLayout.IconParts).Where(f => !f.File.EndsWith(".xml", StringComparison.Ordinal)).ToDictionary(f => f.File, f => f.Name) : [];
        if (icons.Count == 0) throw NewerNeeded("its icon isn't where it used to be");

        using var app = new ApkWriter(to);
        double done = 0, all = apk.Items.Sum(i => (double)i.Packed);
        foreach (ZipItem item in apk.Items)
        {
            cancel.ThrowIfCancellationRequested();
            if (item.Name == AppLayout.Manifest) app.Add(item.Name, manifest.Change(o.Package, o.Label, sees: BuildOptions.PhonePatcher), compress: true);
            else if (item.Name == AppLayout.Resources) app.Add(item.Name, resources.WithPackage(o.Package), compress: false); // newer Androids refuse it compressed
            else if (icons.TryGetValue(item.Name, out string? icon)) app.Add(item.Name, ours.Icons[icon], compress: false);
            else if (item.Name != AppLayout.CompiledGame && !IsOldSignature(item.Name)) app.Copy(apk, item);
            meter.At((done += item.Packed) / all);
        }

        foreach (ZipItem item in runtime.Items.Where(i => i.Name.StartsWith(AppLayout.PackNative, StringComparison.Ordinal)))
        {
            cancel.ThrowIfCancellationRequested();
            string name = item.Name[AppLayout.PackNative.Length..];
            if (name.Contains('/')) continue;
            if (name.EndsWith(".so", StringComparison.Ordinal)) app.Add(AppLayout.Libraries + name, runtime.Read(item), compressLibraries);
            // .NET's encryption asks Android for help through a little Java code. Android loads classes.dex, classes2.dex and so on, without gaps.
            if (name.EndsWith(".dex", StringComparison.Ordinal)) app.Add(NextDex(apk), runtime.Read(item), compress: false);
        }
        foreach (var (name, data) in dlls.OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            app.Add(AppLayout.Dlls + name, data, compress: false);
        }
        app.Finish();
    }

    static string NextDex(ZipFiles apk)
    {
        int n = 2;
        while (apk.Find($"classes{n}.dex") != null) n++;
        return $"classes{n}.dex";
    }

    static bool IsOldSignature(string name) => Regex.IsMatch(name, @"^META-INF/([^/]+\.(SF|RSA|DSA|EC)|MANIFEST\.MF)$", RegexOptions.IgnoreCase);

    /// <summary>Downloads for older versions of the game. The site doesn't have those any more, but nothing here needs them either.</summary>
    static void RemoveOld(BuildOptions o, GameOffer offer)
    {
        try
        {
            string downloads = Path.Combine(o.Cache, "downloads"), pc = Path.Combine(o.Cache, "pc");
            if (Directory.Exists(downloads))
                foreach (string file in Directory.GetFiles(downloads))
                    if (Regex.IsMatch(Path.GetFileName(file), @"^[0-9a-f]{64}\.apk(\.part)?$") && !Path.GetFileName(file).StartsWith(offer.ApkSha256, StringComparison.Ordinal)) File.Delete(file);
            foreach (string folder in Directory.GetDirectories(pc))
                if (Regex.IsMatch(Path.GetFileName(folder), "^[0-9a-f]{40}$") && Path.GetFileName(folder) != offer.Commit) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Some space stays used until the next build. That is no reason to call this one failed.
        }
    }

    internal static void NeedSpace(string folder, long bytes)
    {
        long free;
        try
        {
            free = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(folder))! : Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return; // a network folder, for example. Then a full disk is noticed when it is full.
        }
        if (free < bytes + (100 << 20)) throw NoSpace($"about {Math.Ceiling((bytes + (100 << 20)) / 1e8) / 10:0.0} GB is needed and {free / 1e9:0.0} GB is free");
    }

    static PatcherException NoSpace(string detail, Exception? inner = null) =>
        new($"There isn't enough free space: {detail}.", "Make some room and try again. What has been downloaded so far is kept.", inner);

    /// <summary>Turns whatever goes wrong into something a player can be told.</summary>
    static async Task<T> Explain<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception e) when (e is not (PatcherException or OperationCanceledException))
        {
            const int diskFull = unchecked((int)0x80070070), handleDiskFull = unchecked((int)0x80070027), diskFullOnAPhone = 28;
            throw e switch
            {
                IOException { HResult: diskFull or handleDiskFull or diskFullOnAPhone } => NoSpace("it is full", e),
                IOException or UnauthorizedAccessException => new PatcherException($"A file couldn't be read or written: {e.Message}", OperatingSystem.IsAndroid() ? "Try once more. If it happens again, restart the phone." : "Close other programs that may be using it, such as a virus scan or a backup, and try again.", e),
                HttpRequestException => new PatcherException("The connection to the download site doesn't work right now.", "Check your internet connection and try again.", e),
                _ => new PatcherException($"The patcher ran into something it can't handle: {e.Message}", "Try once more. If it happens again, look for a newer version of the patcher, or send the details to the people who make it.", e),
            };
        }
    }

    /// <summary>The files that come with the patcher and go into the app.</summary>
    sealed record OurFiles(List<(string Name, byte[] Data)> Dlls, Dictionary<string, byte[]> Icons, string LoaderVersion, string Checksum)
    {
        public static OurFiles Read(string folder)
        {
            List<(string, byte[])> dlls = AppLayout.OurDlls.Select(n => (n, Load(folder, n))).ToList();
            Dictionary<string, byte[]> icons = AppLayout.IconParts.ToDictionary(n => n, n => Load(Path.Combine(folder, "icon"), n + ".png"));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (byte[] file in dlls.Select(d => d.Item2).Concat(icons.Values)) hash.AppendData(SHA256.HashData(file));
            using var loader = Mono.Cecil.AssemblyDefinition.ReadAssembly(new MemoryStream(dlls[0].Item2));
            string version = loader.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == nameof(AssemblyInformationalVersionAttribute))?.ConstructorArguments[0].Value as string ?? loader.Name.Version.ToString(3);
            return new(dlls, icons, version.Split('+')[0], System.Convert.ToHexStringLower(hash.GetHashAndReset()));
        }

        static byte[] Load(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            if (File.Exists(path)) return File.ReadAllBytes(path);
            throw new PatcherException($"One of the patcher's own files is missing: {name}", OperatingSystem.IsAndroid() ? "Download the patcher again and install it over this one." : "Download the patcher again and unpack all of it. A virus scanner may have taken the file away.");
        }
    }
}
