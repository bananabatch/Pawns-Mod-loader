// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;

namespace PhonePatcher;

/// <summary>Hands the finished game to Android's own installer, which asks the player.</summary>
static class GameInstaller
{
    public static void Hand(Context context, string apk, string package, Action<double> progress)
    {
        PackageInstaller installer = context.PackageManager!.PackageInstaller;
        foreach (PackageInstaller.SessionInfo old in installer.MySessions) // left over from a try that was cut off
            try { installer.AbandonSession(old.SessionId); } catch (Java.Lang.SecurityException) { }

        long size = new FileInfo(apk).Length;
        var wanted = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        wanted.SetAppPackageName(package);
        wanted.SetSize(size);
        int id = installer.CreateSession(wanted);
        using PackageInstaller.Session session = installer.OpenSession(id);
        try
        {
            using (FileStream from = File.OpenRead(apk))
            using (Stream to = session.OpenWrite("game", 0, size))
            {
                var buffer = new byte[1 << 20];
                long done = 0;
                int read;
                while ((read = from.Read(buffer)) > 0)
                {
                    to.Write(buffer, 0, read);
                    progress((double)(done += read) / size);
                }
                session.Fsync(to);
            }
            var answer = new Intent(context, typeof(InstallAnswer)).SetPackage(context.PackageName);
            // Android writes its answer into the intent, so this one has to be changeable. It names our own receiver.
            // Before Android 12 every such intent was changeable, and there was no word for it.
            PendingIntentFlags changeable = OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0;
            session.Commit(PendingIntent.GetBroadcast(context, id, answer, PendingIntentFlags.UpdateCurrent | changeable)!.IntentSender);
        }
        catch
        {
            session.Abandon();
            throw;
        }
    }
}

/// <summary>Android's answer: ask the player, done, or why not.</summary>
[BroadcastReceiver(Exported = false)]
public sealed class InstallAnswer : BroadcastReceiver
{
    /// <summary>The question Android wants shown. The page shows it, because an app in the background may not.</summary>
    public static Intent? Question { get; set; }

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null || intent == null) return;
        var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
        string says = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? "";
        if (status == PackageInstallStatus.PendingUserAction)
        {
#pragma warning disable CA1422 // the newer call needs Android 13
            Question = (Intent?)intent.GetParcelableExtra(Intent.ExtraIntent);
#pragma warning restore CA1422
            MainActivity.AskNow();
            return;
        }
        Android.Util.Log.Info("PawnsPatcher", $"install: {status} {says}");
        Maker.InstallEnded(status == PackageInstallStatus.Success ? null : Why(status, says));
    }

    static Problem Why(PackageInstallStatus status, string says)
    {
        string details = $"{status}: {says}";
        if (says.Contains("UPDATE_INCOMPATIBLE") || status == PackageInstallStatus.FailureConflict)
            return new("The modded game on your phone was signed with another key, so Android won't put this one over it.",
                "If you made it on a PC or before you removed this app, choose “Use a key you saved” and take the key from there. If the key is gone, "
                + "export your worlds in the game, remove the old modded game (don't keep its data) and install this one.", details);
        if (says.Contains("VERSION_DOWNGRADE"))
            return new("The modded game on your phone is newer than this one.", "Close this app, open it again and make the newest version.", details);
        if (status == PackageInstallStatus.FailureStorage || says.Contains("STORAGE"))
            return new("There isn't enough free space to install the game.", "Make about 1 GB of room and try again.", details);
        if (says.Contains("verif", StringComparison.OrdinalIgnoreCase) || status == PackageInstallStatus.FailureBlocked)
            return new("Android blocked the game, because it doesn't know who made it.",
                "You made it yourself, so there is no maker Google could know. Android has a setting for installing such apps. The first time it can make you wait a day. "
                + "Google explains it on the page behind “About Android's block”. Installing from a PC works without it.", details);
        if (status == PackageInstallStatus.FailureAborted)
            return new("The game was not installed.", "Tap Install again when you are ready. Play Protect may warn you, because it doesn't know this app: you made it yourself just now.", details);
        return new("Android didn't install the game.", "Try once more. If it happens again, copy the details and tell us.", details);
    }
}
