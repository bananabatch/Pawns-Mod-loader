// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>What the other parts share: running a line on the phone, and turning adb's errors into something to tell the player.</summary>
public sealed partial class PhoneLink
{
    const string Media = "/sdcard/Android/media/";
    const string LoaderFolder = "PawnsModLoader";

    readonly record struct ShellAnswer(int ExitCode, string Output);

    const string SayEnd = "; e=$?; echo; echo \"@end $e\"";
    [GeneratedRegex(@"\r?\n?@end (\d+)\s*$")] private static partial Regex End();

    async Task<ShellAnswer> Shell(Phone phone, string script, TimeSpan limit, CancellationToken cancel) =>
        await Shell(await source.Open(cancel), phone, script, limit, cancel);

    /// <summary>
    /// Runs a line in the phone's own shell. The last line of the answer says that it is complete: with a cable pulled out
    /// halfway, adb may just stop, and half a list of files must not look like a whole one.
    /// </summary>
    static async Task<ShellAnswer> Shell(IAdb adb, Phone phone, string script, TimeSpan limit, CancellationToken cancel)
    {
        AdbAnswer answer = await adb.Run(new[] { "-s", phone.Serial, "shell", script + SayEnd }, limit, cancel);
        Match end = End().Match(answer.Output);
        if (!end.Success) throw Lost(phone, answer);
        return new ShellAnswer(int.Parse(end.Groups[1].Value, CultureInfo.InvariantCulture), answer.Output[..end.Index]);
    }

    /// <summary>The phone was there a moment ago. Says what adb thinks happened to it.</summary>
    static PhoneException Lost(Phone phone, AdbAnswer answer)
    {
        string said = answer.Error + "\n" + answer.Output;
        PhoneException? known =
            said.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ? PhoneHelp.Problem(phone with { State = PhoneState.NotAllowed }) :
            said.Contains("device offline", StringComparison.OrdinalIgnoreCase) ? PhoneHelp.Problem(phone with { State = PhoneState.Offline }) : null;
        Exception detail = Detail(answer, Serials(phone));
        if (known != null) return new PhoneException(known.Message, known.WhatToDo, detail);
        return answer.TimedOut
            ? new PhoneException("The phone took too long to answer.", "Unlock the phone and keep its screen on, then try again.", detail)
            : new PhoneException("The connection to the phone was lost.", phone.OverWifi
                ? "Check that the phone is still on the same Wi-Fi and that Wireless debugging is on, then try again."
                : "Check the cable, use another USB port if you can, then try again.", detail);
    }

    static bool IsLost(AdbAnswer answer) => answer.TimedOut || LostWords().IsMatch(answer.Error + "\n" + answer.Output);
    [GeneratedRegex(@"device '.*' not found|device offline|unauthorized|no devices|error: closed|protocol fault|connection (reset|aborted)|failed to read copy response|failed to get feature set", RegexOptions.IgnoreCase)]
    private static partial Regex LostWords();

    static IEnumerable<string> Serials(Phone phone) => OwnSerial(phone.Serial) is { } own ? new[] { phone.Serial, own } : new[] { phone.Serial };

    /// <summary>adb's own words, for a log file. Its errors name the phone, so that part is taken out.</summary>
    static Exception Detail(AdbAnswer answer, IEnumerable<string> hide)
    {
        string text = (answer.Error.Trim() + "\n" + answer.Output.Trim()).Trim();
        if (text.Length > 2000) text = text[^2000..];
        return new InvalidOperationException($"adb ended with {(answer.TimedOut ? "no answer in time" : answer.ExitCode)}: {Text.WithoutPrivate(text, hide)}");
    }

    static void MustBeReady(Phone phone)
    {
        if (PhoneHelp.Problem(phone) is { } problem) throw problem;
    }

    /// <summary>A game that runs could save in the middle of a copy, and an update would end it without asking. So the player closes it.</summary>
    async Task WaitUntilClosed(Phone phone, string[] packages, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        string script = $"for p in {string.Join(' ', packages)}; do [ -n \"$(pidof $p)\" ] && echo \"$p\"; done; true";
        for (TimeSpan start = clock.Now; ; await clock.Wait(TimeSpan.FromSeconds(2), cancel))
        {
            ShellAnswer answer = await Shell(phone, script, Short, cancel);
            if (answer.Output.Trim().Length == 0) return;
            if (clock.Now - start > TimeSpan.FromMinutes(2))
                throw new PhoneException("The game is still open on the phone.",
                    "Save your flight if you have one going, then open the list of recent apps and swipe the game away. If it stays open, go to the phone's settings, Apps, the game, and tap Force stop.");
            progress.Report(new PhoneStep(packages.Length > 1 ? "Close both games on the phone" : "Close the game on the phone", null,
                "Open the list of recent apps and swipe it away. It goes on by itself after that."));
        }
    }

    async Task<long> FreeSpace(Phone phone, CancellationToken cancel) => Free((await Shell(phone, "df -k /data", Short, cancel)).Output) ?? -1;

    /// <summary>Android gets slow and refuses things when its storage is nearly full, so this much always stays free.</summary>
    const long Spare = 500_000_000;

    async Task MustFit(Phone phone, long bytes, CancellationToken cancel)
    {
        long free = await FreeSpace(phone, cancel);
        if (free >= 0 && free < bytes + Spare)
            throw new PhoneException($"There is not enough free space on the phone. It needs {Text.Size(bytes + Spare)} and has {Text.Size(free)}.",
                $"Free up about {Text.Size(bytes + Spare - free)} on the phone, for example by moving videos, then try again.");
    }

    /// <summary>Cuts a long list into pieces that fit in one line for the phone.</summary>
    static IEnumerable<List<string>> Batches(IEnumerable<string> words, int length = 3000)
    {
        var batch = new List<string>();
        int used = 0;
        foreach (string word in words)
        {
            if (batch.Count > 0 && used + word.Length > length) { yield return batch; batch = new(); used = 0; }
            batch.Add(word);
            used += word.Length + 1;
        }
        if (batch.Count > 0) yield return batch;
    }

    internal sealed record PhoneFile(string Path, long Size, long Time);

    /// <summary>All files in these folders (or these files themselves) under one app's folder.</summary>
    async Task<List<PhoneFile>> Files(Phone phone, string root, IEnumerable<string> names, CancellationToken cancel)
    {
        var files = new List<PhoneFile>();
        foreach (List<string> batch in Batches(names.Select(n => Text.Quote("./" + n))))
        {
            ShellAnswer answer = await Shell(phone, $"cd {Text.Quote(root)} && {{ bad=0; for d in {string.Join(' ', batch)}; do [ ! -e \"$d\" ] || find \"$d\" -type f -exec stat -c '%s %Y %n' {{}} + || bad=1; done; [ $bad = 0 ]; }}", Long, cancel);
            if (answer.ExitCode != 0) throw NotAllRead();
            foreach (string line in Text.Lines(answer.Output))
            {
                string[] parts = line.Split(' ', 3);
                // A file name can hold a line break and so pretend to be a line of its own. No real path here goes up a folder.
                if (parts.Length == 3 && parts[2].StartsWith("./") && !parts[2].Split('/').Contains("..") && long.TryParse(parts[0], out long size) && long.TryParse(parts[1], out long time))
                    files.Add(new PhoneFile(parts[2][2..], size, time));
            }
        }
        return files;
    }

    /// <summary>A folder that can't be listed must not pass for one with nothing in it.</summary>
    static PhoneException NotAllRead() => new("The files on the phone could not all be read.", "Unlock the phone, wait a moment, then try again.");

    /// <summary>
    /// After a restart adb answers before the phone was unlocked once, but its storage only appears then. That must not pass
    /// for an app without worlds.
    /// </summary>
    async Task<bool> HasFolder(Phone phone, string root, CancellationToken cancel)
    {
        string answer = (await Shell(phone, $"[ -d {Text.Quote(root)} ] && echo here || [ -d '/sdcard/Android' ] || echo locked; true", Short, cancel)).Output.Trim();
        if (answer == "locked") throw new PhoneException("The phone's storage can't be read yet, so its worlds can't be seen.", "Unlock the phone, wait a moment, then try again.");
        return answer == "here";
    }
}
