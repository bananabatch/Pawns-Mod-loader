// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Demo;

/// <summary>Pretends to be adb with a phone. Debug builds only.</summary>
sealed class DemoPhone : IPhoneLink
{
    public static Phone.Phone Good => new("PRETEND0001", "Pretend Phone 7", "16", 23_400_000_000, OverWifi: false, PhoneState.Ready);

    public bool HasTool { get; set; }
    /// <summary>What Phones answers one after the other. The last one stays.</summary>
    public Queue<IReadOnlyList<Phone.Phone>> Answers { get; } = new();
    public Exception? PhonesFail { get; set; }
    public InstalledApp? App { get; set; }
    public Exception? ToolFails { get; set; }
    public Exception? PairFails { get; set; }
    public Exception? ConnectFails { get; set; }
    public Exception? BackUpFails { get; set; }
    /// <summary>What the backup holds. Null for an app in which nothing is found.</summary>
    public string[]? InBackup { get; set; } = { "saves/One.json", "saves/Two.json", "saves/Two.scenario.json", "settings.json", "community_identity.json" };
    public Exception? InstallFails { get; set; }
    /// <summary>Whether Android really finds another key, whatever App says. Null: it is as App says.</summary>
    public bool? OtherKey { get; set; }
    public string? Loader { get; set; } = "1.6.0";
    public (int, int) Worlds { get; set; } = (12, 3);
    /// <summary>The work whose title starts with this stays halfway until it is cancelled.</summary>
    public string Hold { get; set; } = "-";
    public int Pace { get; set; } = 40;

    async Task Work(string title, IProgress<PhoneStep> progress, CancellationToken cancel, int megabytes = 0)
    {
        for (int i = 0; i <= 50; i++)
        {
            progress.Report(megabytes == 0 ? new PhoneStep(title) : new PhoneStep(title, i / 50.0, $"{megabytes * i / 50} of {megabytes} MB"));
            if (i == 25 && title.StartsWith(Hold)) await Task.Delay(Timeout.Infinite, cancel);
            if (Pace > 0) await Task.Delay(Pace, cancel);
        }
    }

    public async Task GetTool(IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        await Work("Downloading adb from Google", progress, cancel, 8);
        if (ToolFails != null) throw ToolFails;
        HasTool = true;
    }

    public Task<IReadOnlyList<Phone.Phone>> Phones(CancellationToken cancel)
    {
        if (PhonesFail != null) throw PhonesFail;
        return Task.FromResult(Answers.Count switch { 0 => Array.Empty<Phone.Phone>(), 1 => Answers.Peek(), _ => Answers.Dequeue() });
    }

    public async Task Pair(string address, string code, CancellationToken cancel)
    {
        await Task.Delay(Pace * 20, cancel);
        if (PairFails != null) throw PairFails;
    }

    public async Task Connect(string address, CancellationToken cancel)
    {
        await Task.Delay(Pace * 20, cancel);
        if (ConnectFails != null) throw ConnectFails;
    }

    public async Task<InstalledApp?> Installed(Phone.Phone phone, string package, string? apkToCompare, CancellationToken cancel)
    {
        await Task.Delay(Pace * 10, cancel);
        return App;
    }

    public async Task Install(Phone.Phone phone, string apk, string package, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        await Work("Copying the app to the phone", progress, cancel, 416);
        if (InstallFails != null) throw InstallFails;
        if (OtherKey ?? App?.SameKey == false) throw new PhoneException("The app on the phone has another key.", "Use that key.") { OtherKey = true };
        App = new InstalledApp("0.8.20", true);
    }

    public async Task<string?> StartAndCheck(Phone.Phone phone, string package, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        await Work("Starting the app on the phone", progress, cancel);
        return Loader;
    }

    public async Task<string?> BackUp(Phone.Phone phone, string package, string folder, bool keep, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        await Work("Backing up the worlds to this computer", progress, cancel, 38);
        if (BackUpFails != null) throw BackUpFails;
        if (InBackup == null) return null;
        string made = Path.Combine(folder, "2026-01-01 12.00.00" + (keep ? " (kept)" : ""));
        if (Directory.Exists(made)) Directory.Delete(made, recursive: true);
        foreach (string file in InBackup)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(made, file))!);
            File.WriteAllText(Path.Combine(made, file), "");
        }
        return made;
    }

    public async Task<(int Copied, int Skipped)> CopyWorlds(Phone.Phone phone, string fromPackage, string toPackage, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        await Work("Copying your worlds", progress, cancel, 38);
        return Worlds;
    }

    public Task SaveReport(Phone.Phone phone, string package, string zip, CancellationToken cancel)
    {
        using var file = ZipFile.Open(zip, ZipArchiveMode.Create);
        file.CreateEntry("loader.log");
        return Task.CompletedTask;
    }
}
