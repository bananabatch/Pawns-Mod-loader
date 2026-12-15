// SPDX-License-Identifier: MPL-2.0
using System;
using System.Windows;
using System.Windows.Threading;
using Pawns.Manager.Services;

namespace Pawns.Manager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        Shell.Init();
        Themes.Apply(Shell.Settings.Theme, Shell.Settings.Opacity);

        var window = new MainWindow();
        Shell.Window = window;
        MainWindow = window;
        window.Show();
        _ = Shell.SearchForGame();
        _ = Shell.CheckForNewerLoader();

        // Opening a .spacemod with the manager (or dropping it on the exe) installs it.
        foreach (string arg in e.Args)
            if (arg.EndsWith(".spacemod", StringComparison.OrdinalIgnoreCase)) Shell.InstallModFile(arg);
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Dialog.Info("Something went wrong", e.Exception.Message);
    }
}
