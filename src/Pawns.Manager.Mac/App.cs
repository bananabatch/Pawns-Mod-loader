// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using AppKit;
using Foundation;
using Pawns.Install;
using Pawns.Manager.Services;

namespace Pawns.Manager;

static class App
{
    static AppDelegate? keep;   // macOS doesn't hold on to it

    static void Main(string[] args)
    {
        StartLog.Begin();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine(e.ExceptionObject);
            StartLog.Say($"{e.ExceptionObject}");
        };
        // Init also makes "await" come back to the window's thread.
        NSApplication.Init();
        ObjCRuntime.Runtime.MarshalManagedException += (_, e) => Ui.Failed(e.Exception);
        NSApplication.SharedApplication.Delegate = keep = new AppDelegate();
        NSApplication.Main(args);
    }
}

[Register("PawnsAppDelegate")]
sealed class AppDelegate : NSApplicationDelegate
{
    /// <summary>Mods the app was opened with: macOS hands them over before there is a window.</summary>
    readonly List<string> waiting = new();

    public override void WillFinishLaunching(NSNotification notification) => Ui.Safely(MainMenu.Build);

    public override void DidFinishLaunching(NSNotification notification)
    {
        try
        {
            Host.Init();
            Shell.Init();
            Ui.ApplyColours();
            Shell.Window = new MainWindow();
            Shell.Window.Present();
        }
        catch (Exception e)
        {
            // Without a window there is nothing to go on with, and an app that only sits in the Dock helps nobody.
            StartLog.Say(e.ToString());
            Dialog.Info("Pawns Mod Loader couldn't start", $"{e.Message}\n\nMore about it is in this file, which is worth sending along when you ask for help:\n{ManagerSettings.MacLog}");
            NSApplication.SharedApplication.Terminate(null);
            return;
        }
        StartLog.Say("the window is there" + (Shell.Game == null ? ", the game isn't found yet" : ""));
        Ui.Later(() => StartLog.Say("ready"));
        Ui.Run(Shell.SearchForGame);
        Ui.Run(Shell.ReadNews);
        Install(waiting);
    }

    static void Install(IEnumerable<string> paths)
    {
        foreach (string path in paths) Ui.Later(() => Shell.InstallModFile(path));
    }

    /// <summary>A mod was double-clicked in the Finder, or dropped on the app's icon.</summary>
    public override void OpenUrls(NSApplication application, NSUrl[] urls)
    {
        var paths = new List<string>();
        foreach (var url in urls)
            if (url.IsFileUrl && url.Path is { } path && ModFile.CanAdd(path)) paths.Add(path);
        if (Shell.Window == null) waiting.AddRange(paths);
        else Install(paths);
    }

    /// <summary>Clicking the app in the Dock.</summary>
    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        Shell.Window?.Present();
        return true;
    }

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;
    public override bool SupportsSecureRestorableState(NSApplication application) => true;
}
