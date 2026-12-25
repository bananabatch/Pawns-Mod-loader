// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Pawns.Android.Patcher.Services;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Pages;

/// <summary>Step 3: whether it worked, and everything that comes after.</summary>
public partial class DonePage : UserControl, IStep
{
    /// <summary>How the app got on the phone, as far as this window knows.</summary>
    enum Start { NotSeen, Answered, Silent }

    const string Meanwhile = "Leave the phone connected and unlocked.";

    readonly Session session;
    readonly MainWindow window;

    Start start;
    /// <summary>How often the loader didn't answer. After the second time, trying the same again is no advice any more.</summary>
    int silent;
    string loader = "", worlds = "", key = "", report = "";
    MadeBackup? backup;
    bool nothingFound;
    Problem? problem;

    internal DonePage(Session session, MainWindow window)
    {
        this.session = session;
        this.window = window;
        InitializeComponent();
        AppName.Text = "“" + session.AppName + "”";
    }

    /// <summary>The app was just put on the phone.</summary>
    /// <param name="version">The loader's version if it answered, or null.</param>
    /// <param name="saved">The backup of the worlds from before, or null.</param>
    internal void Installed(string? version, Exception? trouble, MadeBackup? saved)
    {
        backup = saved;
        nothingFound = false;
        start = version == null ? Start.Silent : Start.Answered;
        silent = version == null && trouble == null ? 1 : 0;
        loader = version ?? "";
        worlds = "";
        problem = trouble == null ? null : Problem.From(trouble, "starting the app");
        Scroller.ScrollToTop();
    }

    public void Opened() => MainButton.Focus();

    public void Refresh()
    {
        bool idle = session.Now == null, ready = session.Ready != null, stuck = start == Start.Silent && silent > 1;
        Idle.Visibility = Seen(idle);
        StopButton.Visibility = Seen(!idle);
        MainButton.Visibility = Seen(idle);
        Trouble.Show(problem);

        How.Text = start switch
        {
            Start.Answered => $"It works. The app is on your phone, it started, and the mod loader in it answered{(loader.Length > 0 ? $" (version {loader})" : "")}.",
            Start.Silent when stuck => "The app is on your phone, but the mod loader in it still doesn't answer. Close the game on the phone and start it once by hand. If CODE MODS is on the main menu, everything works.",
            Start.Silent => "The app is on your phone, but the mod loader in it hasn't answered yet. Unlock the phone and look: if CODE MODS is on the main menu, everything works. If not, press Check again.",
            _ => $"This is how it goes on once “{session.AppName}” is on your phone.",
        };
        StuckLine.Visibility = Seen(stuck);
        PhoneLine.Text = ready ? $"Connected: {session.Ready!.Model}."
            : session.Chosen is { } away ? $"{away.Model} isn't ready right now. To copy or back up worlds or to save a report, connect it again, or choose another phone in step 2."
            : session.Phones.Any(p => p.State == PhoneState.Ready) ? "There is more than one phone. Choose yours in step 2 first."
            : "To copy or back up worlds or to save a report, connect your phone the way it says in step 2.";

        NoBackupLine.Visibility = Seen(nothingFound);
        BackupName.Text = backup?.Folder;
        BackupHas.Text = backup?.WhatIsInIt;
        BackupHow.Text = backup?.More(session.Last?.Package ?? "");
        BackupSays.Visibility = Seen(backup != null);
        BackupButton.IsEnabled = ready;

        // Without the normal game's name there is nowhere to copy from. Only a damaged record lacks it.
        WorldsButton.IsEnabled = ready && session.Last is { OfficialPackage.Length: > 0 };
        WorldsSay.Text = worlds;
        WorldsSay.Visibility = Seen(worlds.Length > 0);
        KeyButton.IsEnabled = File.Exists(session.Folders.KeyFile);
        KeySays.Text = key;
        ReportButton.IsEnabled = ready;
        ReportName.Text = Path.GetFileName(report);
        ReportLine.Visibility = Seen(report.Length > 0);

        MainButton.Content = start == Start.Silent ? "Check again" : "Close";
        MainButton.IsEnabled = start != Start.Silent || ready;
    }

    public void ShowWork()
    {
        Work.Show(session.Now);
        StopButton.IsEnabled = session.Now is { Stopping: false };
    }

    void IStep.Show(Problem? now)
    {
        problem = now;
        Refresh();
    }

    async void OnMain(object sender, RoutedEventArgs e)
    {
        if (start != Start.Silent) { window.Close(); return; }
        if (session.Ready is not { } phone || session.Last is not { } last) return;
        problem = null;
        string? answer = null;
        var ending = await session.Do("starting the app", Meanwhile, "The app stays on the phone.", async (progress, cancel) =>
            answer = await session.Link.StartAndCheck(phone, last.Package, progress, cancel));
        problem = session.Problem;
        if (answer != null) (start, loader) = (Start.Answered, answer);
        else if (ending == Session.Ending.Done) silent++;
        Refresh();
        MainButton.Focus();
    }

    async void OnWorlds(object sender, RoutedEventArgs e)
    {
        if (session.Ready is not { } phone || session.Last is not { } last) return;
        problem = null;
        worlds = "";
        (int Copied, int Skipped) result = default;
        var ending = await session.Do("copying your worlds", Meanwhile, "What is copied already stays in the modded app.", async (progress, cancel) =>
            result = await session.Link.CopyWorlds(phone, last.OfficialPackage, last.Package, progress, cancel));
        problem = session.Problem;
        if (ending == Session.Ending.Done)
            worlds = result switch
            {
                (0, 0) => "There was nothing to copy: the normal game has no worlds or craft on this phone.",
                (0, _) => $"Nothing new to copy: all {result.Skipped} worlds and craft are in the modded app already.",
                (_, 0) => $"{result.Copied} worlds and craft were copied. You see them the next time you start the modded app.",
                _ => $"{result.Copied} worlds and craft were copied, and {result.Skipped} were skipped because the modded app has them already. You see them the next time you start it.",
            };
        else if (ending == Session.Ending.Cancelled) worlds = "Stopped. What was copied until then is in the modded app.";
        Refresh();
        WorldsButton.Focus();
    }

    async void OnBackUp(object sender, RoutedEventArgs e)
    {
        if (session.Ready is not { } phone || session.Last is not { } last) return;
        problem = null;
        backup = null;
        string? folder = null;
        // One made on purpose is kept for good. The app may be removed next.
        var ending = await session.Do("copying the worlds to this computer", Meanwhile, "The backup isn't complete then.", async (progress, cancel) =>
            folder = await session.Link.BackUp(phone, last.Package, session.Folders.Backups, keep: true, progress, cancel));
        problem = session.Problem;
        nothingFound = ending == Session.Ending.Done && folder == null;
        if (folder != null) backup = MadeBackup.From(folder);
        Refresh();
        // How it went is said at the top.
        MainButton.Focus();
        Scroller.ScrollToTop();
    }

    void OnToReport(object sender, RoutedEventArgs e)
    {
        ReportButton.Focus();
        ReportButton.BringIntoView();
    }

    void OnSaveKey(object sender, RoutedEventArgs e)
    {
        problem = null;
        try
        {
            if (Keys.SaveCopy(session.Folders) is { } place) key = $"Saved as {Path.GetFileName(place)}. ";
        }
        catch (Exception trouble) when (trouble is IOException or UnauthorizedAccessException)
        {
            problem = Problem.From(trouble, "saving the key");
        }
        Refresh();
    }

    async void OnReport(object sender, RoutedEventArgs e)
    {
        if (session.Ready is not { } phone || session.Last is not { } last) return;
        if (Ask.SaveFile("Save a report", "Zip file (*.zip)|*.zip", $"Modded Rocket Foundry report {DateTime.Now:yyyy-MM-dd}.zip") is not { } place) return;
        problem = null;
        var ending = await session.Do("saving the report", Meanwhile, "There is no report then.", async (progress, cancel) =>
        {
            progress.Report(new PhoneStep("Saving the report"));
            await session.Link.SaveReport(phone, last.Package, place, cancel);
            AddLog(place);
        });
        problem = session.Problem;
        if (ending == Session.Ending.Done) report = place;
        Refresh();
        ReportButton.Focus();
    }

    /// <summary>What the patcher itself did belongs in the report too.</summary>
    static void AddLog(string zip)
    {
        if (Log.File is not { } log || !File.Exists(log)) return;
        using var file = ZipFile.Open(zip, ZipArchiveMode.Update);
        file.CreateEntryFromFile(log, "patcher.log");
    }

    void OnOpenBackup(object sender, RoutedEventArgs e) => Ask.OpenFolder(backup!.Folder);
    void OnMods(object sender, RoutedEventArgs e) => Ask.Browse(Ask.ModsPage);
    void OnGuide(object sender, RoutedEventArgs e) => Ask.OpenGuide();
    void OnShowReport(object sender, RoutedEventArgs e) => Ask.ShowInFolder(report);
    void OnProject(object sender, RoutedEventArgs e) => Ask.Browse(Ask.ProjectPage);
    void OnStop(object sender, RoutedEventArgs e) => session.Stop();

    static Visibility Seen(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
}
