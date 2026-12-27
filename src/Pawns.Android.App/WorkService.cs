// SPDX-License-Identifier: MPL-2.0
using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace PhonePatcher;

/// <summary>
/// Keeps the work going while the screen is off or another app is open: Android asks for a notification in return, and it shows
/// how far the work is.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class WorkService : Service
{
    const string Channel = "work";
    const int Id = 1;
    PowerManager.WakeLock? awake;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        NotificationManager manager = Manager;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "Making the modded game", NotificationImportance.Low));
        StartForeground(Id, Note(), ForegroundService.TypeDataSync);
        if (Maker.Now != Step.Making)
        {
            // Android brought the service back after ending the app. The player can start again; what was downloaded is still there.
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        awake = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "PawnsPatcher:work");
        awake!.Acquire(3 * 60 * 60 * 1000);
        Maker.Changed += Show;
        Maker.Run(() =>
        {
            Maker.Changed -= Show;
            if (awake is { IsHeld: true }) awake.Release();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
            if (Maker.Now == Step.Made || Maker.Problem != null) manager.Notify(Id + 1, Done());
        });
        return StartCommandResult.NotSticky;
    }

    NotificationManager Manager => (NotificationManager)GetSystemService(NotificationService)!;

    void Show(bool onlyProgress)
    {
        if (Maker.Now == Step.Making) Manager.Notify(Id, Note());
    }

    Notification.Builder Base => new Notification.Builder(this, Channel)
        .SetSmallIcon(Resource.Drawable.pawn)!
        .SetContentIntent(PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable))!;

    Notification Note() => Base.SetContentTitle(Maker.Progress.Title)!.SetContentText(Maker.Progress.Detail ?? "")!
        .SetProgress(1000, (int)(Maker.Progress.Fraction * 1000), false)!.SetOngoing(true)!.SetOnlyAlertOnce(true)!.Build()!;

    Notification Done() => Base.SetContentTitle(Maker.Problem == null ? "The modded game is ready to install" : "The modded game could not be made")!
        .SetContentText(Maker.Problem?.Message ?? "Tap to go on.")!.SetAutoCancel(true)!.Build()!;
}
