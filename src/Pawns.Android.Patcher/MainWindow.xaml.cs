// SPDX-License-Identifier: MPL-2.0
using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Pawns.Android.Patcher.Pages;
using Pawns.Android.Patcher.Services;

namespace Pawns.Android.Patcher;

/// <summary>One window with three steps: make the app, put it on the phone, done.</summary>
public partial class MainWindow : Window
{
    readonly Session session;
    readonly MakePage make;
    readonly PhonePage phone;
    readonly DonePage done;
    readonly DispatcherTimer phones = new() { Interval = TimeSpan.FromSeconds(3) };
    bool closing;

    internal MainWindow(Session session)
    {
        this.session = session;
        InitializeComponent();
        make = new MakePage(session, this);
        phone = new PhonePage(session, this);
        done = new DonePage(session, this);

        // At 150 % a small laptop has less room than the window would like.
        Rect screen = SystemParameters.WorkArea;
        Width = Math.Clamp(screen.Width - 20, MinWidth, Width);
        Height = Math.Clamp(screen.Height - 20, MinHeight, Height);

        session.Changed += Refresh;
        session.Progressed += ShowWork;
        session.PhonesChanged += Refresh;
        phones.Tick += async (_, _) => await LookForPhones();
        StateChanged += (_, _) => MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        PreviewKeyDown += OnScrollKey;
        Closed += (_, _) => phones.Stop();
        Refresh();
        NavMake.IsChecked = true;
    }

    IStep Page => (IStep)PageHost.Content;

    // ---- The steps -------------------------------------------------------------------------------------

    public void GoToMake() => NavMake.IsChecked = true;
    public void GoToPhone() => NavPhone.IsChecked = true;
    public void GoToDone() => NavDone.IsChecked = true;

    void OnNav(object sender, RoutedEventArgs e)
    {
        (IStep page, string title) = sender == NavPhone ? (phone, "Put it on your phone") : sender == NavDone ? (done, "Done") : ((IStep)make, "Make the app");
        PageHost.Content = page;
        PageTitle.Text = title;
        page.Refresh();
        page.Opened();

        // Phones only matter on the last two steps.
        phones.IsEnabled = page != make;
        if (page != make) _ = LookForPhones();
    }

    async Task LookForPhones()
    {
        if (WindowState != WindowState.Minimized) await session.LookForPhones();
    }

    /// <summary>The app was just put on the phone, so the last step says how that went.</summary>
    /// <param name="backup">The worlds from before, or null.</param>
    internal void ShowInstalled(string? loader, Exception? trouble, MadeBackup? backup)
    {
        done.Installed(loader, trouble, backup);
        Refresh();
        GoToDone();
    }

    /// <summary>Lets the player pick the copy of their key, and goes back to step 1 because the app has to be made again with it.</summary>
    internal void UseSavedKey()
    {
        try { if (!Keys.UseSaved(session)) return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Keys.InvalidKeyException)
        {
            Page.Show(Problem.From(e, "taking over your key"));
            return;
        }
        Page.Show(null);
        make.KeyTaken();
        Refresh();
        GoToMake();
    }

    internal void Refresh()
    {
        bool idle = session.Now == null;
        NavMake.IsEnabled = idle || NavMake.IsChecked == true;
        NavPhone.IsEnabled = session.Last is { FileIsHere: true } && (idle || NavPhone.IsChecked == true);
        NavDone.IsEnabled = session.Last is { HandedOver: true } && (idle || NavDone.IsChecked == true);
        NavPhone.ToolTip = session.Last is { FileIsHere: true } ? null : "Make the app first";
        ToolTipService.SetShowOnDisabled(NavPhone, true);
        SpaceButton.IsEnabled = idle;
        (PageHost.Content as IStep)?.Refresh();
        ShowWork();
    }

    void ShowWork()
    {
        (PageHost.Content as IStep)?.ShowWork();
        Taskbar.ProgressState = session.Now == null ? TaskbarItemProgressState.None
            : session.Now.Step.Fraction == null ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
        Taskbar.ProgressValue = session.Now?.Step.Fraction ?? 0;
    }

    internal void Show(Problem problem) => Page.Show(problem);

    // ---- The rows at the bottom of the sidebar ---------------------------------------------------------

    async void OnFreeSpace(object sender, RoutedEventArgs e)
    {
        string cache = session.Folders.Cache;
        long size = await Task.Run(() => Sizes.Folder(cache));
        if (size == 0)
        {
            Ask.Confirm(new Question("Nothing to free up", "There are no downloads on this computer.", "OK", cancel: null));
            return;
        }
        bool yes = Ask.Confirm(new Question($"Free up {Sizes.Text(size)}?",
            "This deletes the downloaded game files and the finished app file from this computer. The app on your phone, your key and your backups stay.\n\n" +
            "The next time you make the app, everything is downloaded again.", "Delete the downloads", "Keep them"));
        if (!yes) return;
        await session.Do("freeing up space", "", "Some of the downloads stay on this computer.", (_, _) =>
        {
            Directory.Delete(cache, recursive: true);
            return Task.CompletedTask;
        });
        // Without the app's file there is nothing to put on a phone.
        if (NavPhone.IsChecked == true && !NavPhone.IsEnabled) GoToMake();
        Page.Show(session.Problem);
        make.LookAgain();
    }

    void OnGuide(object sender, RoutedEventArgs e) => Ask.OpenGuide();

    void OnAbout(object sender, RoutedEventArgs e) => Ask.Confirm(About());

    internal static Question About() => new("Pawns Mod Loader for Android",
        $"Patcher version {App.Version}. Made by Pawn, a fan of the game. It isn't made or supported by the developers of Rocket Foundry.\n\n" +
        "It is free and open source, under the Mozilla Public License 2.0. The license, and those of the libraries it uses, are in the same folder as this program. " +
        $"The source code is at {Ask.ProjectPage}.\n\n" +
        "It sends nothing about you, your computer or your phone to anyone.", "OK", cancel: null);

    // ---- The window ------------------------------------------------------------------------------------

    /// <summary>Asks before closing in the middle of something, and then lets the work stop in good order.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing || session.Now is not { } work) return;
        e.Cancel = true;
        if (!Ask.Confirm(CloseQuestion(work)) || closing) return;
        closing = true;
        if (session.Now == null) { Dispatcher.BeginInvoke(Close); return; }   // it finished while the question was open

        session.Changed += () => Dispatcher.BeginInvoke(Close);
        session.Stop();
        // Something that doesn't react must not keep the window open for good.
        var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        limit.Tick += (_, _) => { limit.Stop(); Close(); };
        limit.Start();
    }

    internal static Question CloseQuestion(Session.Work work) => new("Stop and close?", $"The patcher is still {work.Doing}. {work.Closing}", "Stop and close", "Go on");

    /// <summary>The text of a step can be moved with the keyboard, wherever in the window you are.</summary>
    void OnScrollKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.PageUp or Key.PageDown) || (PageHost.Content as FrameworkElement)?.FindName("Scroller") is not ScrollViewer text) return;
        if (e.Key == Key.PageUp) text.PageUp(); else text.PageDown();
        e.Handled = true;
    }

    void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { OnMaximize(sender, e); return; }
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();
}
