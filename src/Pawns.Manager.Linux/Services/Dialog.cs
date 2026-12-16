// SPDX-License-Identifier: MPL-2.0
namespace Pawns.Manager.Services;

/// <summary>Questions and messages. The caller waits for the answer, as on Windows, while the window keeps drawing.</summary>
public static class Dialog
{
    public static bool Confirm(string title, string message, string confirmText, bool danger = false, string cancelText = "Cancel") =>
        Show(title, message, confirmText, cancelText, danger);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false);

    static bool Show(string title, string message, string confirmText, string? cancelText, bool danger)
    {
        var dialog = Adw.AlertDialog.New(title, message);
        if (cancelText != null) dialog.AddResponse("cancel", cancelText);
        dialog.AddResponse("ok", confirmText);
        if (cancelText != null) dialog.SetResponseAppearance("ok", danger ? Adw.ResponseAppearance.Destructive : Adw.ResponseAppearance.Suggested);
        dialog.CloseResponse = cancelText != null ? "cancel" : "ok";
        dialog.DefaultResponse = danger ? "cancel" : "ok";

        bool yes = false;
        var wait = GLib.MainLoop.New(null, false);
        dialog.OnResponse += (_, e) => { yes = e.Response == "ok"; wait.Quit(); };
        dialog.Present(Shell.Window!.Widget);
        wait.Run();
        return yes;
    }
}
