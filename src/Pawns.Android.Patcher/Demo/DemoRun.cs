// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using Pawns.Android.Patcher.Services;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Demo;

/// <summary>
/// The window with a pretend builder and a pretend phone. Debug builds only:
///   --demo                 to click through. The phone turns up after a while, first not allowed and then ready.
///   --demo --shots folder  saves a picture of every state there and closes by itself. It does so on a desktop of its own, so nothing appears on the screen.
/// Its files go to a "demo" folder beside the program and never to the player's real ones.
/// </summary>
static class DemoRun
{
    public static bool Wanted(string[] args) => args.Contains("--demo");

    public static void Start(App app, string[] args)
    {
        int shots = Array.IndexOf(args, "--shots");
        string? target = shots >= 0 && shots + 1 < args.Length ? Path.GetFullPath(args[shots + 1]) : null;
        if (target != null && !args.Contains("--over-there"))
        {
            app.Shutdown(OwnDesktop.Run($"--demo --shots \"{target}\" --over-there"));
            return;
        }

        string home = Path.Combine(AppContext.BaseDirectory, "demo");
        if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
        var folders = new Folders(home, Path.Combine(home, "key", "phone-key.pfx"), Path.Combine(home, "backups"), Path.Combine(home, "app"));
        Directory.CreateDirectory(folders.Payload);
        Log.Open(folders.Log);

        if (target != null)
        {
            Shots.Take(app, folders, target);
            return;
        }

        var phone = new DemoPhone();
        phone.Answers.Enqueue(Array.Empty<Phone.Phone>());
        phone.Answers.Enqueue(Array.Empty<Phone.Phone>());
        phone.Answers.Enqueue(new[] { DemoPhone.Good with { State = PhoneState.NotAllowed } });
        phone.Answers.Enqueue(new[] { DemoPhone.Good with { State = PhoneState.NotAllowed } });
        phone.Answers.Enqueue(new[] { DemoPhone.Good });
        app.Open(new Session(new DemoBuilder(), phone, folders, app.Dispatcher));
    }
}
