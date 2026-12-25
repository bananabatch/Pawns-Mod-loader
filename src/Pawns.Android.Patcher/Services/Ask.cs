// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Pawns.Android.Patcher.Services;

/// <summary>Everything that opens another window: questions, file pickers, Explorer and the browser. In one place so the demo can answer for the player.</summary>
static class Ask
{
    public const string ProjectPage = "https://github.com/bananabatch/Pawns-Mod-loader";
    public const string AdbPage = "https://developer.android.com/tools/releases/platform-tools";
    public const string ModsPage = "https://github.com/bananabatch/pawns-marketplace/tree/main/mods";

    public static Func<Question, bool> Confirm { get; set; } = question =>
    {
        if (Application.Current.MainWindow is { IsVisible: true } owner && owner != question) question.Owner = owner;
        else question.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return question.ShowDialog() == true;
    };

    /// <summary>Title and filter in, the picked file out, or null.</summary>
    public static Func<string, string, string?> OpenFile { get; set; } = (title, filter) =>
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    };

    /// <summary>Title, filter and suggested name in, the chosen place out, or null.</summary>
    public static Func<string, string, string, string?> SaveFile { get; set; } = (title, filter, name) =>
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = name, AddExtension = true };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    };

    public static void Browse(string page) => Start(new ProcessStartInfo(page) { UseShellExecute = true });
    /// <summary>The guide that came with this program, which fits its version. Only our own builds don't have it beside them.</summary>
    public static void OpenGuide()
    {
        string guide = Path.Combine(AppContext.BaseDirectory, "Guide.txt");
        if (File.Exists(guide)) Start(new ProcessStartInfo(guide) { UseShellExecute = true });
        else Browse(ProjectPage);
    }
    public static void OpenFolder(string folder) => Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    public static void ShowInFolder(string file) => Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\""));

    public static void OpenLog()
    {
        if (Log.File is { } log && File.Exists(log)) Start(new ProcessStartInfo("notepad.exe", $"\"{log}\""));
    }

    static void Start(ProcessStartInfo what)
    {
        try { Process.Start(what)?.Dispose(); }
        catch (Exception e)
        {
            Log.Write($"Could not open {what.FileName}: {e.Message}");
            Confirm(new Question("That didn't open", $"Windows could not open {what.FileName}.\n\n{e.Message}", "OK", cancel: null));
        }
    }
}
