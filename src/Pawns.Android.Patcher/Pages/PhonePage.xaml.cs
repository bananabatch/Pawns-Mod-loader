// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pawns.Android.Patcher.Services;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Pages;

/// <summary>Step 2: finds the phone and puts the app on it, or saves the app as a file.</summary>
public partial class PhonePage : UserControl, IStep
{
    /// <summary>A phone in the list.</summary>
    public sealed record Row(string Serial, string Name, string Says)
    {
        /// <summary>For screen readers, which read the whole row at once.</summary>
        public override string ToString() => $"{Name}. {Says}";
    }

    /// <summary>What is known about the modded app on the chosen phone. OtherKey is only what Android said itself when it refused the update.</summary>
    enum OnPhone { NoPhone, Looking, NotThere, There, OtherKey, CantTell }

    const string NothingFound = "No worlds were found in the app on the phone. If you haven't played in it yet, that is fine. If you have, its worlds are somewhere the patcher can't reach";

    const string Meanwhile = "Leave the phone connected and unlocked, and have a look at it now and then: it may ask you something.";

    readonly Session session;
    readonly MainWindow window;

    OnPhone app;
    InstalledApp? installed;
    /// <summary>The phone and app this is about. Null when it has to be looked up again.</summary>
    string? lookedAt;
    /// <summary>The phone and app for which Android said so. That holds until the old app is gone or another one was made.</summary>
    string? refused;
    bool filling, showConnect, showAddress, offerWithoutBackup, notFound;
    string note = "", savedFile = "";
    MadeBackup? backup;
    Problem? problem;

    internal PhonePage(Session session, MainWindow window)
    {
        this.session = session;
        this.window = window;
        InitializeComponent();
        OldName.Text = LeftoverName.Text = "“" + session.AppName + "”";
        OnWay(this, new RoutedEventArgs());
    }

    public void Opened()
    {
        MainButton.Focus();
        _ = LookAtApp();
    }

    public void Refresh()
    {
        bool idle = session.Now == null, tool = session.HasTool != false;
        bool ready = session.Ready != null, anyReady = session.Phones.Any(p => p.State == PhoneState.Ready);
        if (session.Phones.Count > 0) notFound = false;
        if (session.Phones.Any(p => p.OverWifi && p.State == PhoneState.Ready)) showAddress = false;

        Idle.Visibility = Seen(idle);
        StopButton.Visibility = Seen(!idle);
        MainButton.Visibility = Seen(idle);
        Trouble.Show(problem ?? session.PhoneProblem);
        Note.Text = note;
        Note.Visibility = Seen(note.Length > 0);
        WithoutBackup.Visibility = Seen(offerWithoutBackup && ready);

        ToolPanel.Visibility = Seen(!tool);
        PhonesPanel.Visibility = Seen(tool);
        FillList();
        PhonesSay.Text = session.HasTool == null ? "Looking for phones…"
            : notFound ? "The phone is paired, but this computer can't find it on the network."
            : session.Phones.Count == 0 ? "No phone is connected yet. Here is how to do it. The phone shows up here by itself."
            : ready ? "This is the phone the app goes on:"
            : anyReady && session.Chosen is { } away ? $"{away.Model} isn't ready right now. Connect it again, or choose another phone."
            : anyReady ? "There is more than one phone. Choose the one the app should go on."
            : "This phone isn't ready yet:";

        AppSays.Text = AppText();
        AppSays.Visibility = Seen(ready && AppSays.Text.Length > 0);
        SavedKeyLine.Visibility = Seen(ready && (app == OnPhone.OtherKey || app == OnPhone.There && installed!.SameKey == false));
        RemoveLine.Visibility = Seen(ready && app == OnPhone.OtherKey && !installed!.OnlyData);
        LeftoverLine.Visibility = Seen(ready && app == OnPhone.OtherKey && installed!.OnlyData);
        BackupName.Text = backup?.Folder;
        BackupHas.Text = backup?.WhatIsInIt;
        BackupHow.Text = backup?.More(session.Last?.Package ?? "");
        BackupSays.Visibility = Seen(backup != null);

        AnotherLine.Visibility = Seen(anyReady && !showConnect);
        ConnectPanel.Visibility = Seen(session.HasTool == true && (!anyReady || showConnect));
        AddressPanel.Visibility = Seen(showAddress);
        SavedName.Text = Path.GetFileName(savedFile);
        SavedLine.Visibility = Seen(savedFile.Length > 0);

        MainButton.Content = !tool ? "Download adb (8 MB)" : app switch
        {
            OnPhone.There when ready => installed!.OnlyData ? "Back up and install" : "Back up and update",
            OnPhone.OtherKey when ready => "Check again",
            _ => "Install",
        };
        MainButton.IsEnabled = !tool || ready && app is not (OnPhone.NoPhone or OnPhone.Looking) && session.Last is { FileIsHere: true };

        // Not IsVisible, which is still false right after the step was opened.
        if (idle && window.PageHost.Content == this) _ = LookAtApp();
    }

    public void ShowWork()
    {
        Work.Show(session.Now);
        StopButton.IsEnabled = session.Now is { Stopping: false };
    }

    void IStep.Show(Problem? now)
    {
        problem = now;
        Refresh();
    }

    // ---- The phones ------------------------------------------------------------------------------------

    void FillList()
    {
        var rows = session.Phones.Select(p => new Row(p.Serial, p.Model, Describe(p))).ToList();
        int chosen = rows.FindIndex(r => r.Serial == session.Chosen?.Serial);
        filling = true;
        // Left alone while nothing changes, or the keyboard would lose its place in the list every few seconds.
        if (List.ItemsSource is not List<Row> shown || !shown.SequenceEqual(rows))
        {
            bool here = List.IsKeyboardFocusWithin;
            List.ItemsSource = rows;
            List.SelectedIndex = chosen;
            if (here)
            {
                List.UpdateLayout();
                (List.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, chosen)) as ListBoxItem)?.Focus();
            }
        }
        List.SelectedIndex = chosen;
        filling = false;
        List.Visibility = Seen(rows.Count > 0);
    }

    static string Describe(Phone.Phone phone) => phone.State switch
    {
        PhoneState.NotAllowed => "Look at the phone and tap Allow. If it doesn't ask anything, unplug it and plug it in again.",
        PhoneState.Offline => phone.OverWifi
            ? "It doesn't answer. Unlock it, and switch Wireless debugging off and on again."
            : "It doesn't answer. Unlock it, then unplug it and plug it in again.",
        PhoneState.TooOld => $"It has Android {phone.AndroidVersion}, and the app needs Android 10 or newer.",
        PhoneState.Not64Bit => "This is a 32-bit phone. Code mods need a 64-bit one.",
        _ => $"Android {phone.AndroidVersion}, {(phone.OverWifi ? "over Wi-Fi" : "with a cable")}" + (phone.FreeBytes > 0 ? $", {Sizes.Text(phone.FreeBytes)} free" : ""),
    };

    void OnChoose(object sender, SelectionChangedEventArgs e)
    {
        if (filling || List.SelectedItem is not Row row) return;
        Clear();
        backup = null;
        session.Choose(session.Phones.FirstOrDefault(p => p.Serial == row.Serial));
    }

    // ---- The app on the phone --------------------------------------------------------------------------

    /// <summary>Which app would go on which phone.</summary>
    static string Pairing(Phone.Phone phone, LastApp made) => $"{(phone.Id.Length > 0 ? phone.Id : phone.Serial)}|{made.Package}|{File.GetLastWriteTimeUtc(made.Apk).Ticks}";

    /// <summary>Looks whether the modded app is on the chosen phone. Does so once per phone and app, because it takes a moment.</summary>
    async Task LookAtApp()
    {
        string now = session.Ready is { } ready && session.Last is { FileIsHere: true } made ? Pairing(ready, made) : "";
        if (now == lookedAt || session.Now != null) return;
        lookedAt = now;
        installed = null;
        if (now.Length == 0) { app = OnPhone.NoPhone; Refresh(); return; }

        app = OnPhone.Looking;
        Refresh();
        OnPhone found;
        InstalledApp? there = null;
        var (phone, last) = (session.Ready!, session.Last!);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            there = await Task.Run(() => session.Link.Installed(phone, last.Package, last.Apk, limit.Token));
            if (there == null) refused = null;
            found = there == null ? OnPhone.NotThere : refused == now ? OnPhone.OtherKey : OnPhone.There;
        }
        catch (Exception e)
        {
            // Installing looks again and then says what is wrong.
            Log.Write("Could not look for the app on the phone: " + e);
            found = OnPhone.CantTell;
        }
        if (now != lookedAt) return;   // another phone was chosen meanwhile
        installed = there;
        app = found;
        Refresh();
    }

    string AppText() => app switch
    {
        OnPhone.Looking => "Looking whether the modded app is on it already…",
        OnPhone.NotThere => $"“{session.AppName}” isn't on this phone yet. It is put beside the normal game, which isn't touched.",
        OnPhone.There => (installed!.OnlyData
                ? $"“{session.AppName}” was removed from this phone, but its data was kept. That is backed up to this computer first, then the app you made goes on the phone and finds it again."
                : $"“{session.AppName}” is on this phone already, version {installed.Version}. Its worlds are backed up to this computer first, then the app you made goes over it. Mods and worlds stay.") +
            installed.SameKey switch
            {
                true => "",
                false => " It looks like it was signed with another key, though. That happens when it was made on another computer, or when the key on this one got lost. If that is right, the phone refuses the update and nothing changes.",
                null => " It can't be told beforehand whether it has the same key. If it doesn't, the phone refuses the update and nothing changes.",
            },
        OnPhone.OtherKey when installed!.OnlyData => $"“{session.AppName}” was removed from this phone, but its data was kept, and because of that Android still asks for the key it was signed with. The app you made has another one, so it doesn't go in.",
        OnPhone.OtherKey => $"“{session.AppName}” is on this phone already, but it was signed with another key, so Android doesn't let this one take its place. That happens when it was made on another computer, or when the key on this one got lost.",
        OnPhone.CantTell => "It couldn't be found out whether the modded app is on this phone already. Installing looks again.",
        _ => "",
    };

    async void OnMain(object sender, RoutedEventArgs e)
    {
        if (session.HasTool == false) await GetTool();
        else if (app == OnPhone.OtherKey) { Clear(); lookedAt = null; await LookAtApp(); }
        else await Install(withBackup: true);
    }

    async void OnWithoutBackup(object sender, RoutedEventArgs e) => await Install(withBackup: false);

    void Clear()
    {
        problem = null;
        note = "";
        offerWithoutBackup = notFound = false;
    }

    async Task GetTool()
    {
        Clear();
        var ending = await session.Do("downloading adb", "", "It is downloaded again the next time.", session.Link.GetTool);
        problem = session.Problem;
        if (ending == Session.Ending.Done) await session.LookForPhones();
        Refresh();
        MainButton.Focus();
    }

    async Task Install(bool withBackup)
    {
        if (session.Ready is not { } phone || session.Last is not { FileIsHere: true } last) return;
        // An earlier backup stays on show. After the old app was removed by hand it is the only copy of its worlds.
        Clear();
        // From here on it is about this phone, even if it is unplugged and another one is there.
        session.Choose(phone);
        bool isOn = false, backingUp = false, nothingFound = false, otherKey = false;
        string? loader = null;
        Exception? startTrouble = null;
        var link = session.Link;

        var ending = await session.Do("putting the app on the phone", Meanwhile, "The normal game on it isn't touched either way.", async (progress, cancel) =>
        {
            // Looked at again, because the app may have been removed or replaced since.
            progress.Report(new PhoneStep("Looking at the phone"));
            var there = await link.Installed(phone, last.Package, last.Apk, cancel);
            string? made = null;
            if (there != null && withBackup)
            {
                backingUp = true;
                made = await link.BackUp(phone, last.Package, session.Folders.Backups, keep: false, progress, cancel);
                backingUp = false;
                if (made != null) backup = MadeBackup.From(made);
                else if (!there.OnlyData) { nothingFound = true; return; }
            }
            // The key's number is only our own guess. Android knows for certain, and changes nothing when it says no.
            try { await link.Install(phone, last.Apk, last.Package, progress, cancel); }
            catch (PhoneException e) when (e.OtherKey)
            {
                Log.Write("The phone says that its app has another key");
                otherKey = true;
                // The old app may have to go now, and then this is the only copy of its worlds.
                if (made != null) backup = MadeBackup.From(Backups.Keep(made));
                return;
            }
            isOn = true;
            if (made != null) Backups.ForgetOld(session.Folders.Backups, made);
            try { loader = await link.StartAndCheck(phone, last.Package, progress, cancel); }
            catch (Exception e) when (e is not OperationCanceledException) { startTrouble = e; }
        });

        lookedAt = null;
        refused = otherKey ? Pairing(phone, last) : null;
        if (isOn)
        {
            session.Remember(last with { HandedOver = true });
            window.ShowInstalled(loader, startTrouble, backup);
            backup = null;
            return;
        }
        problem = session.Problem;
        offerWithoutBackup = nothingFound || backingUp && ending == Session.Ending.Failed;
        if (ending == Session.Ending.Cancelled) note = "Stopped. Nothing on the phone has changed, unless it was already installing the app.";
        if (nothingFound) note = NothingFound + ". So no backup was made now, and the app wasn't updated yet.";
        Refresh();
        MainButton.Focus();
    }

    // ---- When the key is another one -------------------------------------------------------------------

    async void OnBackUp(object sender, RoutedEventArgs e)
    {
        if (session.Ready is not { } phone || session.Last is not { } last) return;
        Clear();
        string? folder = null;
        var ending = await session.Do("copying the worlds to this computer", Meanwhile, "The backup isn't complete then.", async (progress, cancel) =>
            folder = await session.Link.BackUp(phone, last.Package, session.Folders.Backups, keep: true, progress, cancel));
        problem = session.Problem;
        if (ending == Session.Ending.Cancelled) note = "Stopped. The backup isn't complete, so don't remove the app yet.";
        else if (ending == Session.Ending.Done && folder == null) note = NothingFound + ", so don't remove the app.";
        backup = folder == null ? null : MadeBackup.From(folder);
        Refresh();
    }

    void OnOpenBackup(object sender, RoutedEventArgs e) => Ask.OpenFolder(backup!.Folder);

    void OnGuide(object sender, RoutedEventArgs e) => Ask.OpenGuide();

    void OnUseKey(object sender, RoutedEventArgs e) => window.UseSavedKey();

    // ---- Connecting ------------------------------------------------------------------------------------

    void OnWay(object sender, RoutedEventArgs e)
    {
        if (WifiPanel == null) return;   // still being built
        CablePanel.Visibility = Seen(ByCable.IsChecked == true);
        WifiPanel.Visibility = Seen(ByWifi.IsChecked == true);
        PairSays.Text = "";
        PairSays.Visibility = Visibility.Collapsed;
    }

    void OnAnother(object sender, RoutedEventArgs e)
    {
        showConnect = true;
        Refresh();
        ByCable.Focus();
    }

    async void OnPair(object sender, RoutedEventArgs e) => await Pair();

    async void OnPairKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Pair();
    }

    static string AddressIn(TextBox box) => string.Concat(box.Text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>What is wrong with an address, or empty.</summary>
    static string WrongWith(string address) =>
        address.LastIndexOf(':') is >= 1 and int colon && ushort.TryParse(address[(colon + 1)..], out _) ? "" : "The address needs both parts, with the colon between them, for example 192.168.1.20:37123.";

    async Task Pair()
    {
        string address = AddressIn(Address), code = string.Concat(Code.Text.Where(char.IsAsciiDigit));
        string wrong = WrongWith(address) is { Length: > 0 } both ? both
            : code.Length != 6 ? "The pairing code has six digits." : "";
        PairSays.Text = wrong;
        PairSays.Visibility = Seen(wrong.Length > 0);
        if (wrong.Length > 0) return;

        Log.Hide(address, "(address)");
        Log.Hide(code, "(code)");
        Clear();
        var ending = await session.Do("pairing with the phone", "Leave the window with the code open on the phone.", "The phone isn't paired then.", async (progress, cancel) =>
        {
            progress.Report(new PhoneStep("Pairing with the phone"));
            await session.Link.Pair(address, code, cancel);
        });
        problem = session.Problem;
        if (ending == Session.Ending.Done)
        {
            // The phone shows other ones each time.
            Address.Text = Code.Text = "";
            await session.LookForPhones();
            // Pairing waited for it a while already, so it won't turn up by itself any more.
            notFound = showAddress = !session.Phones.Any(p => p.OverWifi || p.State == PhoneState.Ready);
        }
        Refresh();
        if (ending == Session.Ending.Done) return;
        Code.Focus();
        Code.SelectAll();
    }

    void OnTypeAddress(object sender, RoutedEventArgs e)
    {
        showAddress = true;
        Refresh();
        PhoneAddress.Focus();
    }

    async void OnConnect(object sender, RoutedEventArgs e) => await Connect();

    async void OnConnectKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Connect();
    }

    async Task Connect()
    {
        string address = AddressIn(PhoneAddress), wrong = WrongWith(address);
        ConnectSays.Text = wrong;
        ConnectSays.Visibility = Seen(wrong.Length > 0);
        if (wrong.Length > 0) return;

        Log.Hide(address, "(address)");
        Clear();
        var ending = await session.Do("connecting to the phone", "Leave the phone unlocked, with Wireless debugging on.", "The phone isn't connected then.", async (progress, cancel) =>
        {
            progress.Report(new PhoneStep("Connecting to the phone"));
            await session.Link.Connect(address, cancel);
        });
        problem = session.Problem;
        if (ending == Session.Ending.Done) await session.LookForPhones();
        Refresh();
        if (ending == Session.Ending.Done) return;
        PhoneAddress.Focus();
        PhoneAddress.SelectAll();
    }

    // ---- The app as a file -----------------------------------------------------------------------------

    async void OnSaveFile(object sender, RoutedEventArgs e)
    {
        if (session.Last is not { FileIsHere: true } last) return;
        if (Ask.SaveFile("Save the app file", "Android app (*.apk)|*.apk", $"Modded Rocket Foundry {last.GameVersion}.apk") is not { } place) return;
        Clear();
        var ending = await session.Do("saving the app file", "", "The file isn't complete then.", (progress, cancel) => Copy(last.Apk, place, progress, cancel));
        problem = session.Problem;
        if (ending == Session.Ending.Done)
        {
            savedFile = place;
            session.Remember(last with { HandedOver = true });
        }
        window.Refresh();
        if (ending == Session.Ending.Done) SavedLine.BringIntoView();
    }

    static async Task Copy(string from, string to, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        string part = to + ".part";
        try
        {
            await using (var source = File.OpenRead(from))
            await using (var target = File.Create(part))
            {
                var block = new byte[1 << 20];
                long all = source.Length, done = 0;
                for (int n; (n = await source.ReadAsync(block, cancel)) > 0;)
                {
                    await target.WriteAsync(block.AsMemory(0, n), cancel);
                    done += n;
                    progress.Report(new PhoneStep("Saving the app file", (double)done / all, $"{done / 1_000_000} of {all / 1_000_000} MB"));
                }
            }
            File.Move(part, to, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { }
            throw;
        }
    }

    void OnShowSaved(object sender, RoutedEventArgs e) => Ask.ShowInFolder(savedFile);
    void OnGoOn(object sender, RoutedEventArgs e) => window.GoToDone();
    void OnTerms(object sender, RoutedEventArgs e) => Ask.Browse(Ask.AdbPage);
    void OnStop(object sender, RoutedEventArgs e) => session.Stop();

    static Visibility Seen(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
}
