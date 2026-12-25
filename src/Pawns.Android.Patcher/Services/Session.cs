// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pawns.Android.Builder;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Services;

/// <summary>What the three steps share: the parts that do the work, the phones, and the one piece of work that is going on.</summary>
sealed class Session
{
    public enum Ending { Done, Cancelled, Failed }

    /// <summary>A piece of work that takes a while.</summary>
    /// <param name="Doing">To go after "while", such as "making the app".</param>
    /// <param name="Meanwhile">What the player can or should do until it is finished.</param>
    /// <param name="Closing">What happens to it when the window is closed now.</param>
    public sealed record Work(string Doing, string Meanwhile, string Closing, CancellationTokenSource Stop)
    {
        public PhoneStep Step { get; set; } = new("Getting ready");
        public bool Stopping { get; set; }
    }

    readonly Dispatcher window;
    bool looking;
    string lastPhoneProblem = "";

    public Session(IAppBuilder builder, IPhoneLink link, Folders folders, Dispatcher window)
    {
        Builder = builder;
        Link = link;
        Folders = folders;
        this.window = window;
        Last = LastApp.Load(folders.LastApp);
    }

    public IAppBuilder Builder { get; }
    public IPhoneLink Link { get; }
    public Folders Folders { get; }

    /// <summary>The app that was made last, today or another day.</summary>
    public LastApp? Last { get; private set; }

    public void Remember(LastApp app)
    {
        Last = app;
        app.Save(Folders.LastApp);
    }

    /// <summary>An official APK the player picked, or null to download it.</summary>
    public string? OwnApk { get; set; }

    public BuildOptions Options => new() { Cache = Folders.Cache, Payload = Folders.Payload, KeyFile = Folders.KeyFile, OfficialApk = OwnApk };

    /// <summary>What the app is called on the phone.</summary>
    public string AppName => Options.Label;

    // ---- Work ------------------------------------------------------------------------------------------

    /// <summary>What is going on, or null. There is never more than one thing at a time.</summary>
    public Work? Now { get; private set; }
    /// <summary>Why the last work ended with Failed.</summary>
    public Problem? Problem { get; private set; }

    /// <summary>Work started or ended.</summary>
    public event Action? Changed;
    /// <summary>The work got further.</summary>
    public event Action? Progressed;

    public async Task<Ending> Do(string doing, string meanwhile, string closing, Func<IProgress<PhoneStep>, CancellationToken, Task> job)
    {
        if (Now != null) return Ending.Cancelled;
        using var stop = new CancellationTokenSource();
        var work = new Work(doing, meanwhile, closing, stop);
        Now = work;
        Problem = null;
        Log.Write("Started " + doing);
        Changed?.Invoke();

        string step = "";
        var progress = new Latest<PhoneStep>(window, now =>
        {
            if (Now != work || work.Stopping) return;
            if (now.Title != step) Log.Write("  " + (step = now.Title));
            work.Step = now;
            Progressed?.Invoke();
        });

        Ending ending;
        try
        {
            await Task.Run(() => job(progress, stop.Token));
            ending = Ending.Done;
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // Whatever it says, it stopped because the player wanted it to.
            ending = Ending.Cancelled;
        }
        catch (Exception e)
        {
            Problem = Problem.From(e, doing);
            ending = Ending.Failed;
        }
        Log.Write($"Ended {doing}: {ending}");
        Now = null;
        Changed?.Invoke();
        return ending;
    }

    public void Stop()
    {
        if (Now is not { Stopping: false } work) return;
        work.Stopping = true;
        work.Step = new PhoneStep("Stopping");
        Progressed?.Invoke();
        work.Stop.Cancel();
    }

    // ---- Phones ----------------------------------------------------------------------------------------

    /// <summary>Whether adb is here. Null until that was looked up, which goes through the running programs and so takes a moment.</summary>
    public bool? HasTool { get; private set; }
    public IReadOnlyList<Phone.Phone> Phones { get; private set; } = Array.Empty<Phone.Phone>();
    /// <summary>Why the phones can't be looked up, or null.</summary>
    public Problem? PhoneProblem { get; private set; }

    /// <summary>The phone everything is done with. One the player chose stays chosen while it is away, so that nothing goes to another one by itself.</summary>
    public Phone.Phone? Chosen { get; private set; }
    bool byPlayer;
    public Phone.Phone? Ready => Chosen is { State: PhoneState.Ready } phone ? phone : null;

    public event Action? PhonesChanged;

    public void Choose(Phone.Phone? phone)
    {
        byPlayer = phone != null;
        if (Chosen == phone) return;
        Chosen = phone;
        PhonesChanged?.Invoke();
    }

    /// <summary>Looks which phones are connected. Called every few seconds, so it never does so twice at once or during other work.</summary>
    public async Task LookForPhones()
    {
        if (looking || Now != null) return;
        looking = true;
        bool tool = false;
        IReadOnlyList<Phone.Phone> phones = Array.Empty<Phone.Phone>();
        Problem? problem = null;
        try
        {
            // Long, because each phone is asked about itself and one on slow Wi-Fi may let it wait.
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            (tool, phones) = await Task.Run(async () =>
            {
                bool here = Link.HasTool;
                return (here, here ? await Link.Phones(limit.Token) : phones);
            });
        }
        catch (Exception e)
        {
            // The same thing would go wrong every few seconds; the log needs it once.
            problem = e.Message == lastPhoneProblem ? PhoneProblem : Problem.From(e, "looking for phones");
            lastPhoneProblem = e.Message;
            tool = true;
        }
        finally { looking = false; }
        if (problem == null) lastPhoneProblem = "";

        foreach (var phone in phones)
        {
            Log.Hide(phone.Serial, "(phone)");
            Log.Hide(phone.Id, "(phone)");
            // Over Wi-Fi the name has the serial number in the middle or is the phone's address.
            foreach (string part in phone.Serial.Split('-', ':', '.').Where(p => p.Length >= 8)) Log.Hide(part, "(phone)");
        }

        // The same phone stays chosen. With several to pick from the player has to say which one.
        var chosen = Chosen is { } before ? phones.FirstOrDefault(before.IsSame) : null;
        var ready = phones.Where(p => p.State == PhoneState.Ready).ToList();
        if (byPlayer) chosen ??= Chosen! with { State = PhoneState.Offline };
        else if (chosen is not { State: PhoneState.Ready } && ready.Count == 1) chosen = ready[0];

        bool changed = tool != HasTool || problem != PhoneProblem || chosen != Chosen || !phones.SequenceEqual(Phones);
        HasTool = tool;
        Phones = phones;
        PhoneProblem = problem;
        Chosen = chosen;
        if (changed) PhonesChanged?.Invoke();
    }
}
