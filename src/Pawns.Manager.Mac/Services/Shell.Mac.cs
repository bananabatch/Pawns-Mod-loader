// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using UniformTypeIdentifiers;

namespace Pawns.Manager.Services;

public static partial class Shell
{
    const string LoaderMissing = "The loader's files are missing from this app. Download Pawns Mod Loader again.";
    const string HowToDeleteManager = "You can move this app to the Trash now, or open it again any time to reinstall.";

    static void Quit() => NSApplication.SharedApplication.Terminate(null);

    /// <summary>Before the game starts. After an update of the game its copy is made again without asking, because the player's
    /// own game isn't touched by it.</summary>
    static bool CopyIsReady()
    {
        if (Game.IsUpdating)
        {
            // Starting now would clean up the files the update still needs.
            Dialog.Info("Rocket Foundry is being updated", "Wait until the game opens again and quit it. Then start it from here.");
            return false;
        }
        return Loader != LoaderState.RemovedByUpdate || SwitchLoaderOn();
    }

    /// <summary>Waits until macOS has opened the game, and says so when it didn't.</summary>
    public static async Task WasOpened(string app, Task<int> open)
    {
        int code = await open;
        NotifyChanged();
        if (code == 0) return;
        string why = await Task.Run(() => string.Join("\n", new[]
        {
            Pawns.Install.MacProgram.ReadAll("/usr/sbin/spctl", "-a", "-vv", "-t", "exec", app),
            Pawns.Install.MacProgram.ReadAll("/usr/bin/codesign", "--verify", "--deep", "--strict", "-vv", app),
            Pawns.Install.MacProgram.ReadAll("/usr/bin/xattr", "-l", app, Path.Combine(app, Game.ExeName)),
            // What macOS itself wrote down about it. Only administrators can read that.
            string.Join("\n", Pawns.Install.MacProgram.Read("/usr/bin/log", "show", "--last", "2m", "--style", "compact", "--info", "--predicate", "process == \"syspolicyd\"")
                .Split('\n').Where(line => line.Contains("foundry", StringComparison.OrdinalIgnoreCase) || line.Contains("Prompt shown") || line.Contains("ejection")).TakeLast(20)),
        }));
        StartLog.Say($"macOS didn't open the game ({code}):\n{why}");
        Dialog.Info("macOS didn't open the game", Pawns.Install.MacCopy.IsCopy(app)
            ? $"This was the copy with the loader. Your own Rocket Foundry is fine, and so are your saves.\n\nIn Settings you can choose \"Make the copy again\" and try once more. If that doesn't help, please send us this file:\n{ManagerSettings.MacLog}"
            : "Try to open Rocket Foundry from the Finder. If that doesn't work either, download the game again.");
    }

    /// <summary>The player moved or deleted the game's app.</summary>
    public static void ForgetGame()
    {
        Game = null;
        NotifyChanged();
        Ui.Run(SearchForGame);
    }

    /// <summary>
    /// Runs something that takes a few seconds beside the window's own thread, with a small panel that says so. Nothing else
    /// can be clicked meanwhile. Returns when it is done, and throws what it threw.
    /// </summary>
    static void Busy(string text, Action work)
    {
        var task = Task.Run(work);
        // Often it is quick, and a panel that is gone before anyone can read it only flickers.
        if (!((IAsyncResult)task).AsyncWaitHandle.WaitOne(200))
        {
            var app = NSApplication.SharedApplication;
            var panel = BusyPanel(text);
            nint session = app.BeginModalSession(panel);
            try
            {
                while (!task.IsCompleted)
                {
                    app.RunModalSession(session);
                    NSRunLoop.Main.RunUntil(NSRunLoopMode.ModalPanel, NSDate.FromTimeIntervalSinceNow(0.05));
                }
            }
            finally
            {
                app.EndModalSession(session);
                panel.OrderOut(null);
            }
        }
        task.GetAwaiter().GetResult();   // throws the error itself, with where it came from
    }

    static NSPanel BusyPanel(string text)
    {
        const double Width = 340, Height = 84;
        var panel = new NSPanel(new CGRect(0, 0, Width, Height), NSWindowStyle.Titled | NSWindowStyle.FullSizeContentView, NSBackingStore.Buffered, false)
        {
            Title = "Pawns Mod Loader",
            TitleVisibility = NSWindowTitleVisibility.Hidden,
            TitlebarAppearsTransparent = true,
            MovableByWindowBackground = true,
            HidesOnDeactivate = false,
        };
        var spinner = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, Indeterminate = true, Frame = new CGRect(24, (Height - 32) / 2, 32, 32), AccessibilityLabel = text };
        var label = new Label(text, Ui.Font, NSColor.Label);
        double wide = Width - 74 - 24, tall = label.HeightFor(wide);
        label.Frame = new CGRect(74, (Height - tall) / 2, wide, tall);
        panel.ContentView!.AddSubview(spinner);
        panel.ContentView.AddSubview(label);
        spinner.StartAnimation(null);

        panel.Center();
        if (Window is { } window)
            panel.SetFrameOrigin(new CGPoint(window.Frame.X + (window.Frame.Width - panel.Frame.Width) / 2, window.Frame.Y + (window.Frame.Height - panel.Frame.Height) * 0.62));
        panel.MakeKeyAndOrderFront(null);   // before it becomes modal, or macOS moves it to the middle of the screen
        return panel;
    }

    public static void ChooseModFiles()
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Message = "Choose the mods to add";
        panel.Prompt = "Add";
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = true;
        panel.AllowedContentTypes = new[] { "spacemod", "zip", "dll", "cs" }.Select(UTType.CreateFromExtension).OfType<UTType>().ToArray();
        if (panel.RunModal() != (nint)(long)NSModalResponse.OK) return;
        foreach (string path in panel.Urls.Select(u => u.Path).OfType<string>().ToList()) InstallModFile(path);
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            if (!NSWorkspace.SharedWorkspace.OpenUrl(NSUrl.CreateFileUrl(path, true, null))) throw new IOException("the Finder didn't open " + path);
        }
        catch (Exception e)
        {
            Toast("Could not open the folder: " + e.Message);
        }
    }

    /// <summary>Opens the folder something is in, with it selected.</summary>
    public static void ShowInFinder(string path) => NSWorkspace.SharedWorkspace.ActivateFileViewer(new[] { NSUrl.CreateFileUrl(path) });

    /// <summary>Mods that came before the app knew where the game is. Null once it has looked.</summary>
    static List<string>? waiting = new();

    /// <summary>What goes on once the window is there.</summary>
    public static async Task Start()
    {
        try { await SearchForGame(); }
        finally
        {
            var paths = waiting ?? new();
            waiting = null;
            Add(paths);
        }
        await ReadNews();
    }

    /// <summary>Mods dropped on the window or opened with the app. Installing asks questions, some of them about the game, so a drag
    /// has to be over first, and the first search too.</summary>
    public static void Add(IEnumerable<string> paths)
    {
        if (waiting != null) waiting.AddRange(paths);
        else foreach (string path in paths) Ui.Later(() => InstallModFile(path));
    }
}
