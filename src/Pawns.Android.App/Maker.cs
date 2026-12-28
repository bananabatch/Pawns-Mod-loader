// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Pawns.Android.Builder;

namespace PhonePatcher;

enum Step
{
    /// <summary>Asking the game's site for the newest version.</summary>
    Looking,
    /// <summary>Waiting for the player: make the game, make the new version, or nothing to do.</summary>
    Home,
    Making,
    /// <summary>The game is made and can be installed.</summary>
    Made,
    /// <summary>Handing it to Android, or Android is asking the player.</summary>
    Installing,
}

sealed record Problem(string Message, string WhatToDo, string Details);

/// <summary>Whether the key in this app fits the modded game that is installed. If it doesn't, Android refuses every update.</summary>
enum KeyFit { NoGame, NoKey, Other, Fits }

/// <summary>
/// What the app is doing. It lives as long as the process and not as long as the screen, so turning the phone or leaving the
/// app changes nothing. Everything here is used on the main thread; only the work itself runs elsewhere.
/// </summary>
static class Maker
{
    static readonly Handler Main = new(Looper.MainLooper!);
    static CancellationTokenSource? stop;
    static long lastShown, lastLookUp;
    static bool looking;

    public static Step Now { get; private set; } = Step.Looking;
    public static GameOffer? Offer { get; private set; }
    public static BuildStep Progress { get; private set; } = new("", 0);
    public static BuildResult? Result { get; private set; }
    public static Problem? Problem { get; private set; }

    /// <summary>Something changed that the page shows. True when only the progress did.</summary>
    public static event Action<bool>? Changed;

    static Context App => Application.Context;
    static string Files => App.FilesDir!.AbsolutePath;
    static string Work => Path.Combine(Files, "work");
    static string Payload => Path.Combine(Files, "payload");
    public static string KeyFile => Path.Combine(Files, "key", "phone-key.pfx");
    public static readonly string GamePackage = new BuildOptions { Cache = "", Payload = "", KeyFile = "" }.Package;

    public static BuildOptions Options => new() { Cache = Work, Payload = Payload, KeyFile = KeyFile };

    /// <summary>The version of the modded game on this phone, or null.</summary>
    public static string? Installed
    {
        get
        {
            try { return App.PackageManager!.GetPackageInfo(GamePackage, 0)?.VersionName; }
            catch (PackageManager.NameNotFoundException) { return null; }
        }
    }

    public static Intent? OpenGame => App.PackageManager!.GetLaunchIntentForPackage(GamePackage);

    static ISharedPreferences Notes => App.GetSharedPreferences("notes", FileCreationMode.Private)!;
    static string madeHere = ""; // what a game would be made by now

    /// <summary>Whether the installed game is older than what could be made now: the game itself, or what this patcher does to it. A game from a PC says nothing about the second.</summary>
    public static bool IsNewer => Installed is { } version && Offer != null && (version != Offer.Version
        || (Notes.GetString("made by", null) ?? Notes.GetString("loader", null)) is { } before && before != madeHere);

    public static long StillToDownload { get; private set; }

    /// <summary>The game was made before, but the app was closed since. Making it again only takes a look at the file.</summary>
    public static bool MadeBefore { get; private set; }

    public static KeyFit Key { get; private set; }

    static KeyFit CompareKeys()
    {
        try
        {
            if (App.PackageManager!.GetPackageInfo(GamePackage, PackageInfoFlags.SigningCertificates)?.SigningInfo?.GetApkContentsSigners()?.FirstOrDefault()?.ToByteArray() is not { } signer) return KeyFit.NoGame;
            if (!File.Exists(KeyFile)) return KeyFit.NoKey;
            using X509Certificate2 key = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(KeyFile), "", X509KeyStorageFlags.EphemeralKeySet);
            return key.RawData.AsSpan().SequenceEqual(signer) ? KeyFit.Fits : KeyFit.Other;
        }
        catch (PackageManager.NameNotFoundException) { return KeyFit.NoGame; }
        catch (CryptographicException) { return KeyFit.Other; } // Build says what is wrong with the file
    }

    static string Finished => Path.Combine(Work, "out", GamePackage + ".apk");

    /// <summary>What downloads and the finished app take up.</summary>
    public static long Kept => Directory.Exists(Work) ? new DirectoryInfo(Work).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;

    static void Set(Step step, Problem? problem = null)
    {
        Now = step;
        Problem = problem;
        Changed?.Invoke(false);
    }

    public static void Say(Problem? problem) => Set(Now, problem);

    public static async void LookUp()
    {
        if (Now is Step.Making or Step.Installing || stop != null || looking) return;
        looking = true;
        lastLookUp = SystemClock.ElapsedRealtime();
        Key = CompareKeys();
        Set(Step.Looking);
        try
        {
            Offer = await Task.Run(async () =>
            {
                UnpackPayload();
                madeHere = AppBuilder.MadeBy(Options);
                using var builder = new AppBuilder();
                GameOffer offer = await builder.LookUp(CancellationToken.None);
                StillToDownload = builder.StillToDownload(offer, Options);
                MadeBefore = StillToDownload == 0 && File.Exists(Finished);
                return offer;
            });
            if (Now == Step.Looking) Set(Result == null ? Step.Home : Step.Made, CutOff());
        }
        catch (Exception e)
        {
            if (Now == Step.Looking) Set(Step.Home, Explain(e));
        }
        finally
        {
            looking = false;
        }
    }

    /// <summary>The page came to the front again: maybe days later, or after the modded game was removed.</summary>
    public static void Refresh()
    {
        if (Now != Step.Home || looking) return;
        if (Offer == null && Problem == null || SystemClock.ElapsedRealtime() - lastLookUp > 10 * 60 * 1000) LookUp();
        else { Key = CompareKeys(); Changed?.Invoke(false); }
    }

    /// <summary>What to say when Android ended the app in the middle of the work, which can happen on phones with little memory.</summary>
    static Problem? CutOff()
    {
        if (!Notes.GetBoolean("making", false)) return null;
        Notes.Edit()!.Remove("making")!.Apply();
        return new Problem("Android closed this app before the game was done.", "What was downloaded is kept, so just start again. If it happens every time, close your other apps first.", "The process ended while a build was running.");
    }

    /// <summary>Starts the work. The service only keeps Android from putting the app to sleep meanwhile.</summary>
    public static void Start()
    {
        if (Now == Step.Making) return;
        Progress = new BuildStep("Starting", 0);
        Result = null;
        stopping = false;
        Notes.Edit()!.PutBoolean("making", true)!.Apply();
        Set(Step.Making);
        App.StartForegroundService(new Intent(App, typeof(WorkService)));
    }

    /// <summary>Called by the service once it is allowed to go on in the background.</summary>
    public static async void Run(Action finished)
    {
        if (stop != null) return;
        using var mine = stop = new CancellationTokenSource();
        try
        {
            // As big as the game, and in the way when space is counted. The first time, not even its folder is there.
            if (File.Exists(Finished + ".part")) File.Delete(Finished + ".part");
            UnpackPayload();
            using var builder = new AppBuilder();
            BuildResult made = await builder.Build(Options, new Steps(), mine.Token);
            Result = made;
            Set(Step.Made);
        }
        catch (System.OperationCanceledException)
        {
            Set(Step.Home);
        }
        catch (Exception e)
        {
            Set(Step.Home, Explain(e));
        }
        finally
        {
            stop = null;
            Notes.Edit()!.Remove("making")!.Apply();
            finished();
        }
        if (Now == Step.Home && Problem == null) LookUp(); // how much is left to download has changed
    }

    static bool stopping;

    public static void Cancel()
    {
        if (stop == null || stopping) return;
        stopping = true; // some steps only stop when they are through, and that can take a few seconds
        stop.Cancel();
        Progress = Progress with { Title = "Stopping…", Detail = null };
        Changed?.Invoke(true);
    }

    /// <summary>Progress comes from another thread and far more often than anyone can read.</summary>
    sealed class Steps : IProgress<BuildStep>
    {
        string title = "";

        public void Report(BuildStep step)
        {
            long now = System.Environment.TickCount64;
            if (step.Title == title && now - lastShown < 250) return;
            title = step.Title;
            lastShown = now;
            Main.Post(() =>
            {
                if (Now != Step.Making || stopping) return;
                Progress = step;
                Changed?.Invoke(true);
            });
        }
    }

    // ---- Installing ------------------------------------------------------------------------------------

    public static async void Install()
    {
        if (Result is not { } made || Now != Step.Made) return;
        Progress = new BuildStep("Handing the game to Android", 0);
        Set(Step.Installing);
        try
        {
            await Task.Run(() => GameInstaller.Hand(App, made.Apk, made.Package, part => new Steps2().Report(part)));
            // From here on Android asks the player and tells InstallAnswer how it went.
            Progress = new BuildStep("Android is asking you", 1, "Say yes to install the modded game.");
            Changed?.Invoke(false);
        }
        catch (Exception e)
        {
            Set(Step.Made, e is IOException or Java.IO.IOException
                ? new Problem("The game could not be handed to Android.", "Most likely there isn't enough free space. Make about 1 GB of room and try again.", e.ToString())
                : Explain(e));
        }
    }

    sealed class Steps2
    {
        public void Report(double part)
        {
            long now = System.Environment.TickCount64;
            if (part < 1 && now - lastShown < 250) return;
            lastShown = now;
            Main.Post(() =>
            {
                if (Now != Step.Installing) return;
                Progress = new BuildStep("Handing the game to Android", part);
                Changed?.Invoke(true);
            });
        }
    }

    /// <param name="useless">This file can never go on this phone, so there is no point in offering it again.</param>
    public static void InstallEnded(Problem? problem, bool useless)
    {
        if (problem != null)
        {
            if (useless) Result = null;
            Key = CompareKeys();
            Set(Result == null ? Step.Home : Step.Made, problem);
            return;
        }
        Notes.Edit()!.PutString("made by", madeHere)!.Apply();
        // The finished file is as big as the game and Android has its own copy now.
        if (Result is { } made) try { File.Delete(made.Apk); File.Delete(made.Apk + ".json"); } catch (IOException) { }
        Result = null;
        WorkService.ForgetNote(App);
        Set(Step.Home);
        LookUp();
    }

    /// <summary>The player has answered Android's question. A no comes back at once, but after a yes Android still has work to do.</summary>
    public static void Answered()
    {
        if (Now != Step.Installing) return;
        Progress = new BuildStep("Android is working on it", 1, "This can take a few minutes. Android may ask you something more.");
        Changed?.Invoke(false);
    }

    /// <summary>The way out when no answer ever comes.</summary>
    public static void StopWaiting()
    {
        if (Now == Step.Installing) Set(Step.Made);
    }

    public static void FreeSpace()
    {
        if (Now is Step.Making or Step.Installing) return;
        try { if (Directory.Exists(Work)) Directory.Delete(Work, recursive: true); }
        catch (IOException e) { Set(Now, new Problem("Not everything could be deleted.", "Close the app, open it again and try once more.", e.ToString())); return; }
        Result = null;
        LookUp();
    }

    // ---- Small things ----------------------------------------------------------------------------------

    static readonly object Unpacking = new();

    /// <summary>Our own files for the modded game travel inside this app. They are unpacked once per version of it.</summary>
    static void UnpackPayload()
    {
        lock (Unpacking)
        {
            string stamp = App.PackageManager!.GetPackageInfo(App.PackageName!, 0)!.LastUpdateTime.ToString();
            string mark = Path.Combine(Payload, "stamp");
            if (File.Exists(mark) && File.ReadAllText(mark) == stamp) return;
            if (Directory.Exists(Payload)) Directory.Delete(Payload, recursive: true);
            Copy("payload", Payload);
            File.WriteAllText(mark, stamp);
        }

        static void Copy(string from, string to)
        {
            string[] inside = App.Assets!.List(from) ?? Array.Empty<string>();
            if (inside.Length == 0)
            {
                using Stream asset = App.Assets.Open(from);
                using FileStream file = File.Create(to);
                asset.CopyTo(file);
                return;
            }
            Directory.CreateDirectory(to);
            foreach (string name in inside) Copy(from + "/" + name, Path.Combine(to, name));
        }
    }

    public static Problem Explain(Exception e)
    {
        Android.Util.Log.Warn("PawnsPatcher", e.ToString());
        return e is PatcherException known
            ? new Problem(known.Message, known.WhatToDo, e.ToString())
            : new Problem("Something went wrong that the patcher doesn't know: " + e.Message, "Try once more. If it happens again, copy the details and tell us.", e.ToString());
    }
}
