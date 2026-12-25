// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Pawns.Android.Builder;
using Pawns.Android.Patcher.Services;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Pages;

/// <summary>Step 1: says what this is and what is new, and makes the app.</summary>
public partial class MakePage : UserControl, IStep
{
    /// <summary>What there is to do, from the newest version and the app that was made last.</summary>
    enum Need { FirstApp, NewGame, NewLoader, NewPatcher, FileIsGone, Nothing }

    readonly Session session;
    readonly MainWindow window;
    GameOffer? offer;
    long still;
    bool looking, keyChosen;
    string note = "";

    internal MakePage(Session session, MainWindow window)
    {
        this.session = session;
        this.window = window;
        InitializeComponent();
        AppName.Text = "“" + session.AppName + "”";
    }

    public void Opened()
    {
        if (offer == null) _ = LookUp();
        else MainButton.Focus();
    }

    /// <summary>Asks the official site which version is the newest.</summary>
    async Task LookUp()
    {
        if (looking) return;
        looking = true;
        Trouble.Show(null);
        Refresh();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            BuildOptions options = session.Options;
            (offer, still) = await Task.Run(async () =>
            {
                GameOffer newest = await session.Builder.LookUp(limit.Token);
                return (newest, session.Builder.StillToDownload(newest, options));
            });
            Log.Write($"The newest version is {offer.Version} ({offer.Commit}), {Sizes.Text(still)} to download");
        }
        catch (Exception e)
        {
            Trouble.Show(Problem.From(e, "looking up the newest version"));
        }
        looking = false;
        Refresh();
        if (IsVisible) MainButton.Focus();
    }

    /// <summary>What is in the cache or where the APK comes from has changed, so less or more has to be downloaded.</summary>
    internal async void LookAgain()
    {
        Refresh();
        if (offer is not { } newest) return;
        BuildOptions options = session.Options;
        still = await Task.Run(() => session.Builder.StillToDownload(newest, options));
        Refresh();
    }

    Need WhatToDo()
    {
        if (session.Last is not { } last || offer == null) return Need.FirstApp;
        if (!last.IsCommit(offer.Commit)) return Need.NewGame;
        if (LoaderHere() is { } here && Version.TryParse(last.LoaderVersion, out var there) && here > there) return Need.NewLoader;
        if (Version.TryParse(App.Version, out var patcher) && Version.TryParse(last.Patcher, out var before) && patcher > before) return Need.NewPatcher;
        return last.FileIsHere ? Need.Nothing : Need.FileIsGone;
    }

    /// <summary>The version of the loader that came with this patcher, or null when it can't be told.</summary>
    Version? LoaderHere()
    {
        string file = Path.Combine(session.Folders.Payload, "Pawns.Loader.dll");
        if (!File.Exists(file)) return null;
        string text = (FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "").Split('+', '-')[0];
        return Version.TryParse(text, out var version) ? version : null;
    }

    public void Refresh()
    {
        bool idle = session.Now == null;
        Idle.Visibility = Seen(idle);
        StopButton.Visibility = Seen(!idle);
        MainButton.Visibility = Seen(idle);

        Need need = WhatToDo();
        bool nothing = offer != null && need == Need.Nothing;
        LastApp? last = session.Last;
        News.Text = offer == null ? looking ? "Looking up the newest version of the game…" : ""
            : need switch
            {
                Need.NewGame when last!.GameVersion == offer.Version =>
                    $"There is a newer build of Rocket Foundry {offer.Version} than the one in your modded app. Make the app again to update it. Your mods and worlds on the phone stay.",
                Need.NewGame =>
                    $"Rocket Foundry {offer.Version} is out, and your modded app is still {last!.GameVersion}. Make the app again to update it. Your mods and worlds on the phone stay.",
                Need.NewLoader =>
                    $"This patcher comes with Pawns Mod Loader {LoaderHere()}, and your modded app still has {last!.LoaderVersion}. Make the app again to update it. Your mods and worlds on the phone stay.",
                Need.NewPatcher =>
                    "This patcher is newer than the one that made your modded app. Make the app again to get what is new in it. Your mods and worlds on the phone stay.",
                Need.FileIsGone =>
                    $"The newest version is still Rocket Foundry {offer.Version}, the same as in your modded app. Make the app again if you want to put it on a phone.",
                Need.Nothing =>
                    $"Your modded app is up to date: Rocket Foundry {last!.GameVersion} with Pawns Mod Loader {last.LoaderVersion}. " +
                    (last.HandedOver ? "If it is on your phone already, there is nothing to do." : "The next step is to put it on your phone."),
                _ => $"The newest version of the game is {offer.Version}.",
            };
        News.Visibility = Seen(News.Text.Length > 0);
        News.FontWeight = offer != null && last != null ? FontWeights.SemiBold : FontWeights.Normal;
        Note.Text = note;
        Note.Visibility = Seen(note.Length > 0);

        // The first build makes a key right at its start. As long as no app came out of it, a saved one can still take its
        // place; after that the phone page says when it is the wrong one.
        KeyLine.Visibility = Seen(!keyChosen && (session.Last == null || !File.Exists(session.Folders.KeyFile)));
        Downloads.Visibility = Seen(offer != null && !nothing);
        if (offer != null)
        {
            string host = Uri.TryCreate(offer.ApkUrl, UriKind.Absolute, out var apk) ? apk.Host : "the official site";
            GameFiles.Text = session.OwnApk == null ? $"The official Android game and parts of the official PC game from {host}" : $"Parts of the official PC game from {host}";
            HowMuch.Text = still <= 0
                ? "All of it is on this computer already, so nothing has to be downloaded this time."
                : $"That is about {Sizes.Text(still)} in all. It stays on this computer, so the next time goes quicker.";
        }
        PickLine.Visibility = Seen(session.OwnApk == null && still > 0);
        PickedLine.Visibility = Seen(session.OwnApk != null);
        PickedName.Text = Path.GetFileName(session.OwnApk ?? "");

        MainButton.IsEnabled = !looking;
        MainButton.Content = looking ? "Make the app" : offer == null ? "Try again" : need switch
        {
            Need.Nothing => "Next step",
            Need.NewGame or Need.NewLoader or Need.NewPatcher => "Make the new version",
            Need.FileIsGone => "Make it again",
            _ => "Make the app",
        };
        AgainButton.Visibility = Seen(idle && nothing);
    }

    public void ShowWork()
    {
        Work.Show(session.Now);
        StopButton.IsEnabled = session.Now is { Stopping: false };
    }

    void IStep.Show(Problem? problem) => Trouble.Show(problem);

    /// <summary>Says why the app has to be made again.</summary>
    internal void KeyTaken()
    {
        keyChosen = true;
        note = session.Last == null ? "Your saved key is in use now. The app you make here is signed with it."
            : "Your saved key is in use now. Make the app again, so that it is signed with that key.";
        LookAgain();
    }

    async void OnMain(object sender, RoutedEventArgs e)
    {
        if (offer == null) await LookUp();
        else if (WhatToDo() == Need.Nothing) window.GoToPhone();
        else await Make();
    }

    async void OnAgain(object sender, RoutedEventArgs e) => await Make();

    async Task Make()
    {
        note = "";
        Trouble.Show(null);
        BuildResult? made = null;
        BuildOptions options = session.Options;
        string meanwhile = (still > 0 ? "This takes a few minutes, most of it for the download." : "This takes a minute or two.") + " You can use your computer for other things in the meantime.";
        var ending = await session.Do("making the app", meanwhile, "What has been downloaded so far is kept, and nothing on your phone changes.", async (progress, cancel) =>
        {
            if (!Directory.Exists(options.Payload))
                throw new PatcherException("Some of the patcher's own files are missing.", "Unzip the whole folder you downloaded, then open PawnsAndroidPatcher.exe inside it.");
            made = await session.Builder.Build(options, new Steps(progress), cancel);
        });

        if (ending == Session.Ending.Done && made != null)
        {
            Log.Write($"Made {made.GameVersion} ({made.Commit}) with loader {made.LoaderVersion}{(made.AlreadyThere ? ", nothing had changed" : "")}");
            session.Remember(new LastApp
            {
                Apk = made.Apk,
                GameVersion = made.GameVersion,
                Commit = made.Commit,
                LoaderVersion = made.LoaderVersion,
                Patcher = App.Version,
                Package = made.Package,
                OfficialPackage = made.OfficialPackage,
                HandedOver = session.Last is { HandedOver: true } before && before.Package == made.Package,
            });
            LookAgain();
            window.GoToPhone();
            return;
        }
        if (ending == Session.Ending.Cancelled) note = "Stopped. What was downloaded so far is kept for the next try, and nothing on your phone has changed.";
        Trouble.Show(session.Problem);
        LookAgain();
        MainButton.Focus();
    }

    /// <summary>The builder's steps in the form the window shows.</summary>
    sealed class Steps : IProgress<BuildStep>
    {
        readonly IProgress<PhoneStep> window;
        public Steps(IProgress<PhoneStep> window) => this.window = window;
        public void Report(BuildStep step) => window.Report(new PhoneStep(step.Title, step.Fraction, step.Detail));
    }

    void OnUseKey(object sender, RoutedEventArgs e) => window.UseSavedKey();

    void OnStop(object sender, RoutedEventArgs e) => session.Stop();

    void OnPick(object sender, RoutedEventArgs e)
    {
        if (Ask.OpenFile("Choose the official APK of Rocket Foundry", "Android apps (*.apk)|*.apk") is not { } file) return;
        session.OwnApk = file;
        LookAgain();
    }

    void OnUnpick(object sender, RoutedEventArgs e)
    {
        session.OwnApk = null;
        LookAgain();
    }

    static Visibility Seen(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
}
