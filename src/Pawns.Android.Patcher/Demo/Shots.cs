// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pawns.Android.Builder;
using Pawns.Android.Patcher.Pages;
using Pawns.Android.Patcher.Services;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Demo;

/// <summary>
/// Walks through every state of the window by pressing its own buttons, checks what should be there and saves a picture of each.
/// OwnDesktop keeps it away from whoever is working at the same computer.
/// </summary>
sealed class Shots
{
    const double Scale = 1.5;
    /// <summary>What is left of a 1366 x 768 screen at 150 %.</summary>
    static readonly Size Small = new(900, 444);

    readonly App app;
    readonly Folders folders;
    readonly string target;
    readonly List<string> report = new();
    readonly List<string> asked = new();
    /// <summary>Opens a question the way players get it and presses one of its buttons.</summary>
    Func<Question, Func<Question, Button>, bool> reallyAsk = null!;
    bool answer = true;
    string? pick;

    DemoBuilder builder = new();
    DemoPhone phone = new();
    MainWindow window = null!;
    Session session = null!;
    int bad;

    Shots(App app, Folders folders, string target) => (this.app, this.folders, this.target) = (app, folders, target);

    public static async void Take(App app, Folders folders, string target)
    {
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Directory.CreateDirectory(target);
        var shots = new Shots(app, folders, target);
        var confirm = Ask.Confirm;
        shots.reallyAsk = (question, button) =>
        {
            question.Loaded += (_, _) => app.Dispatcher.BeginInvoke(() => Click(button(question)));
            return confirm(question);
        };
        Ask.Confirm = question => { shots.asked.Add(question.Title); return shots.answer; };
        Ask.OpenFile = (_, _) => shots.pick;
        Ask.SaveFile = (_, _, name) => Path.Combine(folders.Home, name);
        try
        {
            await shots.Step1();
            await shots.Step2();
            await shots.Step3();
            await shots.Rest();
        }
        catch (Exception e)
        {
            shots.bad++;
            shots.report.Add("STOPPED: " + e);
            shots.Render(shots.window, "99 stopped here");
        }
        shots.report.Add(shots.bad == 0 ? "All fine." : $"{shots.bad} wrong.");
        File.WriteAllLines(Path.Combine(target, "report.txt"), shots.report);
        app.Shutdown(shots.bad == 0 ? 0 : 1);
    }

    MakePage Make => (MakePage)window.PageHost.Content;
    PhonePage Phone => (PhonePage)window.PageHost.Content;
    DonePage Done => (DonePage)window.PageHost.Content;

    // ---- The three steps -------------------------------------------------------------------------------

    async Task Step1()
    {
        var gate = new TaskCompletionSource();
        Open(new DemoBuilder { Gate = gate.Task });
        await Save("10 looking up");
        gate.SetResult();
        await Until(() => Make.MainButton.IsEnabled);
        Check("the first app can be made", Make.MainButton.Content is "Make the app" && !window.NavPhone.IsEnabled && !window.NavDone.IsEnabled);
        await Save("11 first time");
        await Save("11 first time, small screen", Small);
        await Save("11 first time, small screen, end", Small, scroll: 1);
        pick = Path.Combine(folders.Home, "RocketFoundry-Android-arm64.apk");
        Click("Choose the file");
        await Until(() => Make.HowMuch.Text.Contains("79 MB"));
        await Save("12 own apk");
        Click("Download it instead");
        await Until(() => Make.HowMuch.Text.Contains("478 MB"));

        builder.Pace = 0;
        builder.HoldAt = 0.35;
        Click(Make.MainButton);
        await Until(() => Make.Work.Percent.Text.StartsWith("35"));
        Check("other steps wait while it works", !window.NavPhone.IsEnabled && !window.SpaceButton.IsEnabled);
        await Save("13 making");
        answer = false;
        window.Close();
        Check("closing asks first and can be taken back", asked.LastOrDefault() == "Stop and close?" && window.IsVisible && session.Now != null);
        answer = true;
        Click(Make.StopButton);
        await Until(() => session.Now == null);
        Check("cancel is not an error", session.Problem == null && Make.Note.Text.StartsWith("Stopped"));
        Check("a saved key can still be chosen after a stopped first try", File.Exists(folders.KeyFile) && Make.KeyLine.IsVisible);
        await Save("14 cancelled");

        builder.HoldAt = 2;
        builder.BuildFails = new PatcherException("The phone version and the PC version on the site don't belong together right now.", "That happens for a short while when an update comes out. Try again in an hour or so.");
        Click(Make.MainButton);
        await Until(() => session.Problem != null);
        await Save("15 builder says no");
        builder.BuildFails = new InvalidOperationException("Sequence contains no matching element");
        Click(Make.MainButton);
        await Until(() => session.Problem?.What.Contains("unexpected") == true);
        await Save("16 unexpected error");
        string details = session.Problem!.Details;
        Check("the details have what a helper needs", details.Contains("no matching element") && details.Contains(App.Version) && details.Contains("making the app"));

        builder.BuildFails = null;
        Click(Make.MainButton);
        await Until(() => window.PageHost.Content is PhonePage);
        Check("it goes on to step 2 by itself", window.NavPhone.IsChecked == true && session.Last is { FileIsHere: true, HandedOver: false });

        Open(new DemoBuilder { LookUpFails = new PatcherException("The official site can't be reached.", "Check your internet connection, then try again.") }, keep: true);
        await Until(() => Make.MainButton.IsEnabled);
        Check("without internet step 2 still works", window.NavPhone.IsEnabled && Make.MainButton.Content is "Try again");
        await Save("17 no internet");
        builder.LookUpFails = null;
        builder.Still = 0;
        Click(Make.MainButton);
        await Until(() => Make.MainButton.Content is "Next step");
        await Save("18 up to date");

        Open(new DemoBuilder { Version = "0.8.21", Commit = "2222222bbbb", Still = 455_000_000 }, keep: true);
        await Until(() => Make.MainButton.Content is "Make the new version");
        await Save("19 new game version");

        // A new computer, with the key from the old one.
        File.Delete(folders.KeyFile);
        pick = Path.Combine(folders.Home, "from the old computer.pfx");
        MakeKey(pick);
        Open(new DemoBuilder { Pace = 0 });
        await Until(() => Make.MainButton.IsEnabled && Make.KeyLine.IsVisible);
        Click("Use the key you saved there");
        await Until(() => Make.Note.IsVisible);
        Check("a saved key can be used before the first app", File.Exists(folders.KeyFile) && !Make.KeyLine.IsVisible);
        await Save("19 new computer, saved key");
        Click(Make.MainButton);
        await Until(() => window.PageHost.Content is PhonePage);
    }

    async Task Step2()
    {
        OpenOnPhone(new DemoPhone());
        await Until(() => Phone.ToolPanel.IsVisible);
        await Save("20 no adb yet");
        await Save("20 no adb yet, small screen", Small);
        phone.Pace = 0;
        phone.Hold = "Downloading adb";
        Click(Phone.MainButton);
        await Until(() => Phone.Work.Percent.Text.StartsWith("50"));
        await Save("21 getting adb");
        Click(Phone.StopButton);
        await Until(() => session.Now == null);
        phone.Hold = "-";
        phone.ToolFails = new PhoneException("Google's site didn't answer.", "Check your internet connection, then try again.");
        Click(Phone.MainButton);
        await Until(() => session.Problem != null);
        await Save("22 adb failed");
        phone.ToolFails = null;
        Click(Phone.MainButton);
        await Until(() => session.HasTool == true && session.Now == null);
        Check("nothing to install on without a phone", !Phone.MainButton.IsEnabled);
        await Save("23 no phone, cable");
        await Save("23 no phone, cable, end", scroll: 1);

        Phone.ByWifi.IsChecked = true;
        await Save("24 no phone, wifi");
        await Save("24 no phone, wifi, small screen", Small, scroll: 0.5);
        Phone.Address.Text = "192.168.1.20";
        Phone.Code.Text = "12345";
        Click("Pair", button: true);
        Check("an address without a port is caught", Phone.PairSays.Text.Contains("colon"));
        await Save("25 wrong address", scroll: 0.6);
        Phone.Address.Text = "192.168.1.20:37123";
        Click("Pair", button: true);
        Check("a short code is caught", Phone.PairSays.Text.Contains("six digits"));
        Phone.Code.Text = "123 456";
        phone.PairFails = new PhoneException("The phone didn't accept the code.", "Open “Pair device with pairing code” again and type in the new address and code.");
        Click("Pair", button: true);
        await Until(() => session.Problem != null);
        Check("the code can be corrected", Phone.Code.Text == "123 456");
        await Save("26 pairing failed");
        phone.PairFails = null;
        Click("Pair", button: true);
        await Until(() => session.Now == null && Phone.PhonesSay.Text.Contains("paired"));
        Check("a paired phone that isn't found gets a next step", Phone.AddressPanel.IsVisible && Phone.Address.Text == "");
        await Save("27 paired, but not found");
        Phone.PhoneAddress.Text = "192.168.1.20";
        Click("Connect", button: true);
        Check("the phone's address needs both parts too", Phone.ConnectSays.IsVisible && session.Now == null);
        phone.ConnectFails = new PhoneException("The phone didn't answer at that address.", "Use the address on the Wireless debugging page itself.");
        Phone.PhoneAddress.Text = "192.168.1.20:41235";
        Click("Connect", button: true);
        await Until(() => session.Problem != null);
        Check("the address can be corrected", Phone.PhoneAddress.IsVisible && Phone.PhoneAddress.Text == "192.168.1.20:41235");
        await Save("27 wrong phone address");
        phone.ConnectFails = null;
        Click("Connect", button: true);
        await Until(() => session.Now == null && session.Problem == null);
        await Connect(DemoPhone.Good with { OverWifi = true });
        Check("the address isn't asked for any more", Phone.MainButton.IsVisible && !Phone.AddressPanel.IsVisible);
        await Connect();
        Click("type in its address");
        Check("the address can be typed in later too", Phone.PhoneAddress.IsKeyboardFocused);

        var odd = new[]
        {
            DemoPhone.Good with { Serial = "a", Model = "Pretend Phone 5", State = PhoneState.NotAllowed },
            DemoPhone.Good with { Serial = "b", Model = "Pretend Tab", State = PhoneState.Offline, OverWifi = true },
            DemoPhone.Good with { Serial = "c", Model = "Pretend Phone 2", State = PhoneState.TooOld, AndroidVersion = "9" },
            DemoPhone.Good with { Serial = "d", Model = "Pretend Phone Go", State = PhoneState.Not64Bit },
        };
        await Connect(odd.Take(1).ToArray());
        Check("a phone that isn't ready can't be used", !Phone.MainButton.IsEnabled);
        await Save("28 not allowed yet");
        await Connect(odd.Concat(new[] { DemoPhone.Good, DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8", OverWifi = true } }).ToArray());
        Check("with two ready phones the player has to choose", session.Chosen == null || session.Ready == null);
        await Save("29 many phones");
        Phone.List.SelectedIndex = 4;
        await Until(() => Phone.MainButton.IsEnabled);
        Check("the chosen phone is used", session.Ready?.Serial == DemoPhone.Good.Serial);
        await Save("30 many phones, one chosen");
        await Connect(odd.Concat(new[] { DemoPhone.Good with { State = PhoneState.Offline }, DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8", OverWifi = true } }).ToArray());
        Check("the player's choice stays when that phone doesn't answer", session.Chosen?.Serial == DemoPhone.Good.Serial && !Phone.MainButton.IsEnabled && Phone.List.SelectedIndex == 4);
        await Connect(DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8", OverWifi = true });
        Check("and when it is unplugged", session.Chosen?.Serial == DemoPhone.Good.Serial && !Phone.MainButton.IsEnabled && Phone.PhonesSay.Text.StartsWith("Pretend Phone 7 isn't ready"));
        await Save("30 the chosen phone is away");

        await Connect(DemoPhone.Good);
        await Until(() => Phone.MainButton.IsEnabled);
        Check("a first install", Phone.MainButton.Content is "Install");
        await Save("31 ready to install");
        await Save("31 ready to install, small screen", Small);
        Click("Save the app file instead");
        await Until(() => session.Now == null && Phone.SavedLine.IsVisible);
        Check("the saved file is whole", new FileInfo(Path.Combine(folders.Home, "Modded Rocket Foundry 0.8.20.apk")).Length == 3_000_000 && window.NavDone.IsEnabled);
        await Save("32 file saved", scroll: 1);

        phone.App = new InstalledApp("0.8.19", null);
        await Reopen();
        await Until(() => Phone.MainButton.Content is "Back up and update");
        await Save("34 update, key not known");
        phone.App = new InstalledApp("0.8.19", true);
        await Reopen();
        await Until(() => Phone.MainButton.Content is "Back up and update" && Phone.MainButton.IsEnabled);
        await Save("35 update");
        phone.BackUpFails = new PhoneException("The worlds could not be copied from the phone.", "Unlock the phone, check the cable and try again.");
        Click(Phone.MainButton);
        await Until(() => session.Problem != null);
        Check("the app isn't touched when the backup fails", phone.App.Version == "0.8.19" && Phone.WithoutBackup.IsVisible);
        await Save("36 backup failed");
        phone.BackUpFails = null;
        phone.Hold = "Copying the app";
        Click(Phone.MainButton);
        await Until(() => Phone.Work.Percent.Text.StartsWith("50"));
        await Save("37 installing");
        session.Now!.Step = new PhoneStep("Close the game on the phone", null, "Open the list of recent apps and swipe it away. It goes on by itself after that.");
        window.Refresh();
        await Save("37 waiting for the player, small screen", Small);
        Click(Phone.StopButton);
        await Until(() => session.Now == null);
        phone.Hold = "-";
        phone.InstallFails = new PhoneException("The phone has too little space for the app.", "Free up about 1.5 GB on the phone, then try again.");
        Click(Phone.MainButton);
        await Until(() => session.Problem != null);
        await Save("38 install failed");
        phone.InstallFails = null;

        phone.InBackup = null;
        Click(Phone.MainButton);
        await Until(() => session.Now == null && Phone.Note.IsVisible);
        Check("without a backup it asks before it updates", phone.App.Version == "0.8.19" && Phone.WithoutBackup.IsVisible);
        await Save("38 no worlds found");
        phone.InBackup = new DemoPhone().InBackup;

        phone.App = new InstalledApp("0.8.19", false);
        await Reopen();
        await Until(() => Phone.SavedKeyLine.IsVisible);
        Check("the key's number alone doesn't stop an update", Phone.MainButton.Content is "Back up and update" && Phone.MainButton.IsEnabled && !Phone.RemoveLine.IsVisible);
        await Save("39 other key, as it seems");
        Click(Phone.MainButton);
        await Until(() => session.Now == null && Phone.RemoveLine.IsVisible);
        Check("the phone's no brings the way out", session.Problem == null && Phone.MainButton.Content is "Check again" && Phone.BackupSays.IsVisible && phone.App.Version == "0.8.19");
        Check("the backup from before is kept for good", Phone.BackupName.Text.EndsWith("(kept)") && Phone.BackupHow.Text.StartsWith("The patcher never deletes") && Phone.BackupHas.Text.Contains("2 worlds"));
        await Save("39 other key");
        await Save("39 other key, small screen, end", Small, scroll: 1);
        Click(Phone.MainButton);
        await Until(() => Phone.MainButton.Content is "Check again" && Phone.RemoveLine.IsVisible);
        phone.InBackup = null;
        Click("back up its worlds");
        await Until(() => session.Now == null && Phone.Note.IsVisible);
        Check("finding nothing is no reason to remove the app", Phone.Note.Text.EndsWith("don't remove the app.") && !Phone.BackupSays.IsVisible);
        await Save("40 other key, no worlds found");
        phone.InBackup = new[] { "settings.json" };
        Click("back up its worlds");
        await Until(() => session.Now == null && Phone.BackupSays.IsVisible);
        Check("a backup without worlds says so", Phone.BackupHas.Text.Contains("no worlds") && !Phone.BackupHow.Text.Contains("community_identity"));
        phone.InBackup = new DemoPhone().InBackup;
        Click("back up its worlds");
        await Until(() => session.Now == null && Phone.BackupSays.IsVisible);
        await Save("40 other key, backed up");
        phone.App = null;
        Click(Phone.MainButton);
        await Until(() => Phone.MainButton.Content is "Install" && Phone.MainButton.IsEnabled);
        Check("the backup stays on show after the old app is gone", Phone.BackupSays.IsVisible);
        phone.App = new InstalledApp("0.8.19", false, OnlyData: true);
        await Reopen();
        await Until(() => Phone.MainButton.Content is "Back up and install" && Phone.MainButton.IsEnabled);
        await Save("40 removed, data kept");
        Click(Phone.MainButton);
        await Until(() => session.Now == null && Phone.LeftoverLine.IsVisible);
        Check("the data that was kept has a way out of its own", !Phone.RemoveLine.IsVisible && Phone.SavedKeyLine.IsVisible);
        await Save("40 other key, data kept");
        phone.App = null;
        Click(Phone.MainButton);
        await Until(() => Phone.MainButton.Content is "Install" && Phone.MainButton.IsEnabled);
        phone.App = new InstalledApp("0.8.19", null);
        phone.OtherKey = true;
        Click(Phone.MainButton);
        await Until(() => session.Now == null && Phone.RemoveLine.IsVisible);
        Check("a key that couldn't be told is noticed as well", phone.App.Version == "0.8.19" && Phone.SavedKeyLine.IsVisible);

        pick = Path.Combine(folders.Home, "not a key.pfx");
        File.WriteAllText(pick, "hello");
        byte[] before = File.ReadAllBytes(folders.KeyFile);
        Click("use the saved key");
        Check("a file that isn't a key is refused", Phone.Trouble.IsVisible && File.ReadAllBytes(folders.KeyFile).SequenceEqual(before));
        await Save("41 not a key");
        MakeKey(pick, "a password");
        Click("use the saved key");
        Check("a key that can't be opened is refused", Phone.Trouble.IsVisible && File.ReadAllBytes(folders.KeyFile).SequenceEqual(before));
        File.Copy(folders.KeyFile, pick, overwrite: true);
        Click("use the saved key");
        Check("the key in use is recognised", Phone.Trouble.What.Text.Contains("already") && window.PageHost.Content is PhonePage);

        MakeKey(pick);
        Click("use the saved key");
        await Until(() => window.PageHost.Content is MakePage);
        Check("a saved key is taken over and the old one kept", File.ReadAllBytes(folders.KeyFile).SequenceEqual(File.ReadAllBytes(pick)) &&
            Directory.GetFiles(Path.GetDirectoryName(folders.KeyFile)!).Length == 2 && session.Last is { FileIsHere: false } && !window.NavPhone.IsEnabled);
        await Save("42 saved key in use");
        Click(Make.MainButton);
        await Until(() => window.PageHost.Content is PhonePage);
    }

    async Task Step3()
    {
        OpenOnPhone(new DemoPhone { HasTool = true, Pace = 0 });
        await Connect(DemoPhone.Good);
        await Until(() => Phone.MainButton.IsEnabled);
        Click(Phone.MainButton);
        await Until(() => window.PageHost.Content is DonePage && session.Now == null);
        Check("the loader answered", Done.How.Text.StartsWith("It works"));
        await Save("50 done");
        await Save("50 done, middle", scroll: 0.5);
        await Save("50 done, end", scroll: 1);
        await Save("50 done, small screen", Small);

        phone.Hold = "Copying your worlds";
        Click(Done.WorldsButton);
        await Until(() => Done.Work.Percent.Text.StartsWith("50"));
        await Save("51 copying worlds");
        Click(Done.StopButton);
        await Until(() => session.Now == null);
        phone.Hold = "-";
        Click(Done.WorldsButton);
        await Until(() => session.Now == null && Done.WorldsSay.Text.Contains("were copied"));
        Click(Done.KeyButton);
        Click(Done.ReportButton);
        await Until(() => session.Now == null && Done.ReportLine.IsVisible);
        Check("the key's copy is there", File.Exists(Path.Combine(folders.Home, "Modded Rocket Foundry key.pfx")));
        Click(Done.BackupButton);
        await Until(() => session.Now == null && Done.BackupSays.IsVisible);
        Check("one made on purpose is kept for good", Done.BackupName.Text.EndsWith("(kept)") && Done.BackupHow.Text.Contains("community_identity.json"));
        await Save("52 all of it used", new Size(920, 1680));
        await Save("52 all of it used, end", new Size(920, 1680), scroll: 1);
        phone.InBackup = null;
        Click(Done.BackupButton);
        await Until(() => session.Now == null && Done.NoBackupLine.IsVisible);
        Check("no worlds found is said there too", !Done.BackupSays.IsVisible);
        await Save("52 no worlds to back up");
        await Connect(DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8" });
        Check("the phone the app went on stays the one it is about", !Done.WorldsButton.IsEnabled && !Done.BackupButton.IsEnabled && !Done.ReportButton.IsEnabled && Done.PhoneLine.Text.StartsWith("Pretend Phone 7 isn't ready"));
        await Save("53 no phone any more", new Size(920, 1560));

        OpenOnPhone(new DemoPhone { HasTool = true, Pace = 0, Loader = null, App = new InstalledApp("0.8.19", true) });
        await Connect(DemoPhone.Good);
        await Until(() => Phone.MainButton.IsEnabled);
        Click(Phone.MainButton);
        await Until(() => window.PageHost.Content is DonePage && session.Now == null);
        Check("the backup's place is shown", Done.BackupSays.IsVisible);
        await Save("54 update done, loader silent");
        Click(Done.MainButton);
        await Until(() => session.Now == null && Done.StuckLine.IsVisible);
        await Save("54 still silent");
        Click("save a report");
        Check("it leads to the report", Done.ReportButton.IsKeyboardFocused);
        phone.Loader = "1.6.0";
        Click(Done.MainButton);
        await Until(() => Done.How.Text.StartsWith("It works"));

        Open(new DemoBuilder { Still = 0 }, keep: true, new DemoPhone { HasTool = true });
        window.GoToDone();
        await Save("55 opened again later");
        await Connect(DemoPhone.Good, DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8" });
        Check("two phones and no choice yet", Done.PhoneLine.Text.StartsWith("There is more than one phone"));
    }

    // ---- Everything else -------------------------------------------------------------------------------

    async Task Rest()
    {
        Open(new DemoBuilder { Still = 0 }, keep: true);
        await Until(() => Make.MainButton.IsEnabled);
        await app.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("A mistake in the window"));
        await Until(() => Make.Trouble.IsVisible);
        Check("a mistake in the window doesn't close it", window.IsVisible);
        await Save("60 mistake in the window");

        answer = false;
        asked.Clear();
        Click(window.SpaceButton);
        await Until(() => asked.Count > 0);
        Check("nothing is deleted without a yes", session.Last is { FileIsHere: true });
        answer = true;
        builder.Still = 478_000_000;
        Click(window.SpaceButton);
        await Until(() => session.Now == null && session.Last is { FileIsHere: false });
        Check("the key and the log stay", File.Exists(folders.KeyFile) && File.Exists(folders.Log));
        await Until(() => Make.MainButton.Content is "Make it again" && !window.NavPhone.IsEnabled && Make.HowMuch.Text.Contains("478"));
        await Save("61 after freeing up space");

        await SaveQuestion("70 free up space", new Question("Free up 1.3 GB?",
            "This deletes the downloaded game files and the finished app file from this computer. The app on your phone, your key and your backups stay.\n\nThe next time you make the app, everything is downloaded again.",
            "Delete the downloads", "Keep them"));
        await SaveQuestion("71 about", MainWindow.About());
        using var stop = new CancellationTokenSource();
        await SaveQuestion("72 close while working", MainWindow.CloseQuestion(new Session.Work("making the app", "", "What has been downloaded so far is kept, and nothing on your phone changes.", stop)));

        Check("the questions give the answer that was pressed", reallyAsk(new Question("One", "Text", "Yes", "No"), q => q.YesButton) &&
            !reallyAsk(new Question("Two", "Text", "Yes", "No"), q => q.NoButton) && reallyAsk(new Question("Three", "Text", "OK", cancel: null), q => q.YesButton));

        await Keyboards();
        string log = File.ReadAllText(folders.Log);
        Check("no serial number, address or code in the log", !log.Contains("PRETEND0001") && !log.Contains("192.168.1.20") && !log.Contains("123456"));
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Check("no Windows account name in the log", !log.Contains(user, StringComparison.OrdinalIgnoreCase));

        // Closing in the middle of work, with a yes this time.
        Open(new DemoBuilder { HoldAt = 0.5, Pace = 0 }, keep: true);
        await Until(() => Make.MainButton.IsEnabled);
        Click(Make.AgainButton);
        await Until(() => Make.Work.Percent.Text.StartsWith("50"));
        // The question comes up while the window is closing already, so here it is the real one.
        Ask.Confirm = question => reallyAsk(question, q => q.YesButton);
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        await Until(() => closed);
        Check("it stops and closes after a yes", session.Now == null);
    }

    /// <summary>Goes through each step with the Tab key's own order and writes down where it stops.</summary>
    async Task Keyboards()
    {
        // The ring around the control in use only shows after a key was pressed, and nobody presses one here.
        typeof(KeyboardNavigation).GetProperty("AlwaysShowFocusVisual", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, true);

        // The app's file is gone by now, so it is made again first.
        Open(new DemoBuilder { Still = 0, Pace = 0 }, keep: true);
        await Until(() => Make.MainButton.IsEnabled);
        Click(Make.MainButton);
        await Until(() => window.PageHost.Content is PhonePage);
        OpenOnPhone(new DemoPhone { HasTool = true, Pace = 0 });
        await Connect(DemoPhone.Good, DemoPhone.Good with { Serial = "e", Model = "Pretend Phone 8" });
        Click("Show how to connect one");
        Phone.ByWifi.IsChecked = true;
        await TabThrough("step 2", "Phones", "Address", "Code", "Pair", "Save the app file instead", "NavMake", "Close");
        await Save("80 keyboard, link", focus: "Save the app file instead");
        await Save("81 keyboard, phone", focus: "ListBoxItem");
        window.GoToMake();
        await Until(() => Make.MainButton.IsEnabled);
        await TabThrough("step 1", "MainButton", "AgainButton", "NavPhone", "SpaceButton");
        Check("hidden links are left out", !report.Last(r => r.StartsWith("Tab")).Contains("Choose the file"));
        await Save("82 keyboard, button", focus: "MainButton");
        window.GoToDone();
        await Connect(DemoPhone.Good);
        await TabThrough("step 3", "this page", "WorldsButton", "BackupButton", "KeyButton", "the guide", "ReportButton", "Guide");
    }

    async Task TabThrough(string what, params string[] needed)
    {
        await Settle();
        var seen = new List<string>();
        window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        for (int i = 0; i < 60 && Keyboard.FocusedElement is DependencyObject now; i++)
        {
            string name = NameOf(now);
            if (i > 0 && seen[0] == name) break;
            seen.Add(name);
            if (now is UIElement element) element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            else if (now is ContentElement content) content.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        report.Add($"Tab, {what}: {string.Join(" > ", seen)}");
        foreach (string need in needed) Check($"{what}: Tab reaches {need}", seen.Any(s => s.Contains(need) || need == "Phones" && s == "ListBoxItem"));
    }

    static string NameOf(DependencyObject thing) => thing switch
    {
        Hyperlink link => TextOf(link),
        FrameworkElement { Name.Length: > 0 } named => named.Name,
        ContentControl { Content: string text } control when text.Length > 1 => text,
        FrameworkElement other when System.Windows.Automation.AutomationProperties.GetName(other) is { Length: > 0 } said => said,
        _ => thing.GetType().Name,
    };

    static string TextOf(Hyperlink link) => new TextRange(link.ContentStart, link.ContentEnd).Text;

    // ---- Tools -----------------------------------------------------------------------------------------

    void Check(string what, bool fine)
    {
        report.Add((fine ? "ok     " : "WRONG  ") + what);
        if (!fine) bad++;
    }

    /// <param name="keep">Keeps what was made before, like opening the patcher another day.</param>
    void Open(DemoBuilder with, bool keep = false, DemoPhone? and = null)
    {
        window?.Close();
        if (!keep && Directory.Exists(folders.Cache)) Directory.Delete(folders.Cache, recursive: true);
        if (!keep) File.Delete(folders.LastApp);
        builder = with;
        phone = and ?? new DemoPhone();
        session = new Session(builder, phone, folders, app.Dispatcher);
        window = new MainWindow(session) { Width = 920, Height = 660 };
        app.MainWindow = window;
        window.Show();
    }

    void OpenOnPhone(DemoPhone with)
    {
        with.Pace = 0;
        Open(new DemoBuilder { Still = 0 }, keep: true, with);
        window.GoToPhone();
    }

    async Task Connect(params Phone.Phone[] phones)
    {
        phone.Answers.Clear();
        phone.Answers.Enqueue(phones);
        await session.LookForPhones();
        await Settle();
        await Until(() => session.Phones.SequenceEqual(phones));
        await Settle();
    }

    /// <summary>Has the page look at the app on the phone again.</summary>
    async Task Reopen()
    {
        var app = session.Phones.ToArray();
        await Connect();
        await Connect(app);
    }

    static void MakeKey(string file, string password = "")
    {
        using var rsa = RSA.Create(2048);
        using var key = new CertificateRequest("CN=Pretend", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(file, key.Export(X509ContentType.Pkcs12, password));
    }

    static void Click(ButtonBase button)
    {
        if (!button.IsEnabled || !button.IsVisible) throw new InvalidOperationException($"{button.Name} can't be pressed now");
        // What a real press calls. Raising only the event would leave out that some buttons close a question by themselves.
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
    }

    void Click(string text, bool button = false)
    {
        foreach (var thing in Below(window.PageHost))
        {
            if (button && thing is Button { IsVisible: true } b && b.Content is string says && says == text) { Click(b); return; }
            if (!button && thing is Hyperlink link && TextOf(link).Contains(text) && (link.Parent as UIElement)?.IsVisible == true) { link.DoClick(); return; }
        }
        throw new InvalidOperationException($"“{text}” isn't there to click on");
    }

    static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(from))
        {
            if (child is not DependencyObject thing) continue;
            yield return thing;
            foreach (var deeper in Below(thing)) yield return deeper;
        }
    }

    async Task Until(Func<bool> ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string what = "")
    {
        for (int i = 0; i < 400; i++)
        {
            await Settle();
            if (ok()) return;
            await Task.Delay(20);
        }
        throw new TimeoutException("This never happened: " + what);
    }

    async Task Settle() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    async Task Save(string name, Size? size = null, double scroll = 0, string? focus = null)
    {
        (window.Width, window.Height) = size is { } s ? (s.Width, s.Height) : (920, 660);
        await Settle();
        var text = (ScrollViewer)((FrameworkElement)window.PageHost.Content).FindName("Scroller");
        text.ScrollToVerticalOffset(text.ScrollableHeight * scroll);
        if (focus != null)
        {
            var thing = Below(window.PageHost).Concat(Phones()).First(t => NameOf(t) == focus);
            if (thing is UIElement element) element.Focus(); else ((ContentElement)thing).Focus();
        }
        await Settle();
        Render(window, name);
        (window.Width, window.Height) = (920, 660);

        IEnumerable<DependencyObject> Phones() => window.PageHost.Content is PhonePage page && page.List.ItemContainerGenerator.ContainerFromIndex(0) is { } first ? new[] { first } : Array.Empty<DependencyObject>();
    }

    async Task SaveQuestion(string name, Question question)
    {
        question.WindowStartupLocation = WindowStartupLocation.Manual;
        question.Show();
        await Settle();
        Render(question, name);
        question.Close();
    }

    void Render(Window what, string name)
    {
        what.UpdateLayout();
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(60, 72, 84)), null, new Rect(0, 0, what.ActualWidth, what.ActualHeight));   // stands for the desktop behind it
        var picture = new RenderTargetBitmap((int)(what.ActualWidth * Scale), (int)(what.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        picture.Render(drawing);
        picture.Render(what);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(target, name + ".png"));
        png.Save(file);
    }
}
