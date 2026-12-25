// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Pawns.Android.Patcher.Services;
using Pawns.Manager.Services;

namespace Pawns.Android.Patcher;

public partial class App : Application
{
    Mutex? onlyOne;

    public static string Version => typeof(App).Assembly.GetName().Version!.ToString(3);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, problem) => { problem.SetObserved(); Log.Write("In the background: " + problem.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, problem) => Log.Write("The patcher had to stop: " + problem.ExceptionObject);
        if (BuildOnly.Wanted(e.Args)) { Shutdown(BuildOnly.Run(e.Args)); return; }
        Themes.Apply("graphite", 0.95);

#if DEBUG
        if (Demo.DemoRun.Wanted(e.Args)) { Demo.DemoRun.Start(this, e.Args); return; }
#endif

        // Two of them would work on the same files.
        onlyOne = new Mutex(initiallyOwned: true, "PawnsAndroidPatcher", out bool first);
        if (!first)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Ask.Confirm(new Question("It is already open", "The patcher is open in another window. Close that one first if you want to start again.", "OK", cancel: null));
            Shutdown();
            return;
        }

        Folders folders = Folders.Real();
        Log.Open(folders.Log);
        Open(new Session(Parts.Builder(), Parts.Phone(folders.Tools), folders, Dispatcher));
    }

    internal MainWindow Open(Session session)
    {
        var window = new MainWindow(session);
        MainWindow = window;
        window.Show();
        return window;
    }

    /// <summary>A mistake in the window itself. It is shown, and the window stays open.</summary>
    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var problem = Problem.From(e.Exception, "using the patcher");
        if (MainWindow is MainWindow { IsVisible: true } window) window.Show(problem);
        else Ask.Confirm(new Question("Something went wrong", problem.What + "\n\n" + e.Exception.Message, "OK", cancel: null));
    }
}
