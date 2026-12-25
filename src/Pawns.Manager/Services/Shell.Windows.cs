// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Pawns.Manager.Services;

public static partial class Shell
{
    static void Busy(string text, Action work) => work();   // done before anyone could read it
    static bool CopyIsReady() => true;                       // only Macs have a copy

    const string LoaderMissing = "The loader folder that belongs next to PawnsModLoader.exe isn't there. If you opened the program from inside the zip, unzip all of it first.";
    const string HowToDeleteManager = "You can delete this manager's folder now, or open it again any time to reinstall.";

    static void Quit() => Application.Current.Shutdown();

    public static void ChooseModFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add a mod",
            Filter = "Mods (*.spacemod, *.zip, *.dll, *.cs)|*.spacemod;*.zip;*.dll;*.cs|All files (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(Window) != true) return;
        foreach (string file in dialog.FileNames) InstallModFile(file);
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            Toast("Could not open the folder: " + e.Message);
        }
    }
}
