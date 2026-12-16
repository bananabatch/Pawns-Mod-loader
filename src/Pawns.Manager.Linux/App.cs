// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using Pawns.Manager.Services;

namespace Pawns.Manager;

static class App
{
    public const string Id = "io.github.bananabatch.PawnsModLoader";

    static int Main(string[] args)
    {
        var app = Adw.Application.New(Id, Gio.ApplicationFlags.HandlesCommandLine);
        app.OnCommandLine += (_, e) =>
        {
            // Opening the app again, or a mod with it, ends up in the window that is already there.
            if (Shell.Window == null) Start(app);
            Shell.Window!.Present();
            foreach (string arg in e.CommandLine.GetArguments(out int _).Skip(1))
                if (e.CommandLine.CreateFileForArg(arg).GetPath() is { } path && path.EndsWith(".spacemod", StringComparison.OrdinalIgnoreCase))
                    Ui.Later(() => Shell.InstallModFile(path));
            return 0;
        };
        return app.RunWithSynchronizationContext(args.Prepend("pawns-mod-loader").ToArray());
    }

    static void Start(Adw.Application app)
    {
        Host.Init();
        Shell.Init();
        Ui.ApplyColours();
        Shell.Window = new MainWindow(app);
        GLib.UnhandledException.SetHandler(e =>
        {
            Console.Error.WriteLine(e);
            Ui.Later(() => Dialog.Info("Something went wrong", e.Message));
        });
        _ = Shell.SearchForGame();
        _ = Shell.ReadNews();
    }
}
