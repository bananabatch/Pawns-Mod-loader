// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using Gtk;
using Pawns.Install;

namespace Pawns.Manager.Services;

public static partial class Shell
{
    static void Busy(string text, Action work) => work();   // done before anyone could read it
    static bool CopyIsReady() => true;                       // only Macs have a copy

    const string LoaderMissing = "The loader's files are missing from this program. Install Pawns Mod Loader again.";
    const string HowToDeleteManager = "You can remove this app now, or open it again any time to reinstall.";

    static void Quit() => Gio.Application.GetDefault()?.Quit();

    public static void ChooseModFiles() => _ = Ui.Try(async () =>
    {
        var filter = FileFilter.New();
        filter.Name = "Rocket Foundry mods";
        foreach (string kind in new[] { "*.spacemod", "*.zip", "*.dll", "*.cs" }) filter.AddPattern(kind);
        var dialog = FileDialog.New();
        dialog.Title = "Add a mod";
        dialog.DefaultFilter = filter;
        var files = await dialog.OpenMultipleAsync(Window!.Widget);
        if (files == null) return;
        for (uint i = 0; i < files.GetNItems(); i++)
            if (Gio.FileHelper.NewFromPointer(files.GetItem(i), true).GetPath() is { } path) InstallModFile(path);
    });

    public static void OpenFolder(string path) => _ = Ui.Try(async () =>
    {
        Directory.CreateDirectory(path);
        await FileLauncher.New(Gio.FileHelper.NewForPath(path)).LaunchAsync(Window!.Widget);
    }, "Could not open the folder");

    /// <summary>Mods dropped on the window.</summary>
    public static void Dropped(GObject.Value value)
    {
        // A list of files, as GLib keeps it: each link holds a file and the next link.
        IntPtr link = GetFiles(value.GetBoxed());
        while (link != IntPtr.Zero)
        {
            string? path = Gio.FileHelper.NewFromPointer(Marshal.ReadIntPtr(link), false).GetPath();
            link = Marshal.ReadIntPtr(link, IntPtr.Size);
            if (path != null && ModFile.CanAdd(path)) Ui.Later(() => InstallModFile(path));
        }
    }

    [DllImport("libgtk-4.so.1", EntryPoint = "gdk_file_list_get_files")] static extern IntPtr GetFiles(IntPtr list);
}
