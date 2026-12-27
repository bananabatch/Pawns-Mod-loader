// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Reflection;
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

/// <summary>
/// What the app is doing. It lives as long as the process and not as long as the screen, so turning the phone or leaving the
/// app changes nothing. Everything here is used on the main thread; only the work itself runs elsewhere.
/// </summary>
static class Maker
{
    static readonly Handler Main = new(Looper.MainLooper!);
    static CancellationTokenSource? stop;
    static long lastShown;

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
    static readonly string GamePackage = new BuildOptions { Cache = "", Payload = "", KeyFile = "" }.Package;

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
    static string LoaderHere => AssemblyName.GetAssemblyName(Path.Combine(Payload, "Pawns.Loader.dll")).Version?.ToString(3) ?? "";

    /// <summary>Whether the installed game is older than what could be made now: the game itself, or our loader in it.</summary>
    public static bool IsNewer => Installed is { } version && Offer != null && (version != Offer.Version || Notes.GetString("loader", null) is { } loader && loader != LoaderHere);

    public static long StillToDownload { get; private set; }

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
        if (Now is Step.Making or Step.Installing || stop != null) return;
        Set(Step.Looking);
        try
        {
            Offer = await Task.Run(async () =>
            {
                UnpackPayload();
                using var builder = new AppBuilder();
                GameOffer offer = await builder.LookUp(CancellationToken.None);
                StillToDownload = builder.StillToDownload(offer, Options);
                return offer;
            });
            Set(Result == null ? Step.Home : Step.Made);
        }
        catch (Exception e)
        {
            Set(Step.Home, Explain(e));
        }
    }

    /// <summary>Starts the work. The service only keeps Android from putting the app to sleep meanwhile.</summary>
    public static void Start()
    {
        if (Now == Step.Making) return;
        Progress = new BuildStep("Starting", 0);
        Result = null;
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
            finished();
        }
        if (Now == Step.Home && Problem == null) LookUp(); // how much is left to download has changed
    }

    public static void Cancel() => stop?.Cancel();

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
                if (Now != Step.Making) return;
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
            Set(Step.Made, e is IOException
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

    public static void InstallEnded(Problem? problem)
    {
        if (problem != null)
        {
            Set(Result == null ? Step.Home : Step.Made, problem);
            return;
        }
        Notes.Edit()!.PutString("loader", LoaderHere)!.Apply();
        // The finished file is as big as the game and Android has its own copy now.
        if (Result is { } made) try { File.Delete(made.Apk); File.Delete(made.Apk + ".json"); } catch (IOException) { }
        Result = null;
        Set(Step.Home);
    }

    /// <summary>The player closed Android's question without an answer.</summary>
    public static void StopWaiting()
    {
        if (Now == Step.Installing && Progress.Fraction >= 1) Set(Step.Made);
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
