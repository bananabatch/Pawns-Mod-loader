// SPDX-License-Identifier: MPL-2.0
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>What is installed, installing over it, and seeing whether it starts.</summary>
public sealed partial class PhoneLink
{
    [GeneratedRegex(@"signatures:\[([0-9a-fA-F]+)\]")] private static partial Regex KeyInDump();
    [GeneratedRegex(@"^User \d+:.*\binstalled=(true|false)\b")] private static partial Regex UserInDump();

    public async Task<InstalledApp?> Installed(Phone phone, string package, string? apkToCompare, CancellationToken cancel)
    {
        MustBeReady(phone);
        Text.Package(package);
        ShellAnswer answer = await Shell(phone, $"dumpsys package {package} | grep -E '^ *(Package [[]|versionName=|signatures=|User [0-9]+:)'", Short, cancel);

        string? version = null;
        uint? key = null;
        bool inside = false, isThere = false, wasRemoved = false;
        foreach (string line in Text.Lines(answer.Output).Select(l => l.Trim()))
        {
            if (line.StartsWith("Package ["))
            {
                // The first one is the app as it is now. Another one with the same name would be a version that came with the phone.
                if (inside) break;
                inside = line.StartsWith($"Package [{package}]", StringComparison.Ordinal);
                if (inside) version = "";
            }
            else if (!inside) continue;
            else if (line.StartsWith("versionName=")) version = line["versionName=".Length..];
            else if (KeyInDump().Match(line) is { Success: true } m && line.StartsWith("signatures=") && uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint number)) key = number;
            // A phone can have several users, and the app is there as long as one of them has it.
            else if (UserInDump().Match(line) is { Success: true } user)
            {
                if (user.Groups[1].Value == "true") isThere = true; else wasRemoved = true;
            }
        }
        if (version == null) return null;
        uint? wanted = apkToCompare == null ? null : ApkFile.KeyNumber(apkToCompare);
        return new InstalledApp(version, key != null && wanted != null ? key == wanted : null, OnlyData: wasRemoved && !isThere);
    }

    [GeneratedRegex(@"\b(INSTALL_[A-Z_]+)")] private static partial Regex InstallCode();
    [GeneratedRegex(@"^\[\s*(\d{1,3})%\]")] private static partial Regex Percent();

    public async Task Install(Phone phone, string apk, string package, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        MustBeReady(phone);
        Text.Package(package);
        apk = Path.GetFullPath(apk);
        long size, needed;
        try
        {
            if (!ApkFile.IsPackage(apk, package)) throw new PhoneException("This file is not the modded game, so it was not installed.", "Make the app again with the patcher.");
            size = new FileInfo(apk).Length;
            needed = ApkFile.SizeOnPhone(apk);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new PhoneException("The app file can't be read.", "Make the app again with the patcher.", e);
        }
        progress.Report(new PhoneStep("Checking the phone"));
        await MustFit(phone, needed, cancel);
        await WaitUntilClosed(phone, new[] { package }, progress, cancel);

        IAdb adb = await source.Open(cancel);
        double sent = 0;
        // -r keeps the app's worlds and settings. Nothing here may switch off one of the phone's own checks.
        // Without --user it would also go into every other space of the phone, such as a work profile or a secure folder. Nobody would
        // look for it there, and as long as one copy is left, Android refuses a game with another key.
        Task<AdbAnswer> run = adb.Run(new[] { "-s", phone.Serial, "install", "-r", "--user", "current", apk }, TimeSpan.FromMinutes(30), cancel,
            line => { if (Percent().Match(line) is { Success: true } m) sent = Math.Max(sent, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0); },
            read => sent = Math.Max(sent, Math.Min(1, (double)read / size)));
        TimeSpan start = clock.Now, allSent = TimeSpan.Zero;
        while (!run.IsCompleted)
        {
            string time = Text.Clock(clock.Now - start);
            if (sent < 0.995)
            {
                // Without a number from the system there is only the clock to show that something happens.
                progress.Report(sent > 0
                    ? new PhoneStep("Sending the game to the phone", sent, $"{Text.Size((long)(size * sent))} of {Text.Size(size)}, {time}")
                    : new PhoneStep("Sending the game to the phone", null, time));
            }
            else
            {
                if (allSent == TimeSpan.Zero) allSent = clock.Now;
                progress.Report(new PhoneStep("The phone installs the game", null, clock.Now - allSent > TimeSpan.FromSeconds(15) ? time + ". Look at the phone, it may be asking something." : time));
            }
            await Task.WhenAny(run, clock.Wait(TimeSpan.FromSeconds(1), CancellationToken.None));
        }
        AdbAnswer answer = await run;
        string said = answer.Output + "\n" + answer.Error;
        if (answer.ExitCode == 0 && Text.Lines(answer.Output).Any(l => l.Trim() == "Success")) return;
        throw InstallProblem(phone, answer with { Output = answer.Output.Replace(apk, "<app file>"), Error = answer.Error.Replace(apk, "<app file>") }, said, needed);
    }

    static PhoneException InstallProblem(Phone phone, AdbAnswer answer, string said, long needed)
    {
        string code = InstallCode().Match(said) is { Success: true } m ? m.Groups[1].Value : "";
        bool Has(string word) => said.Contains(word, StringComparison.OrdinalIgnoreCase);
        (string what, string todo)? known = code switch
        {
            "INSTALL_FAILED_UPDATE_INCOMPATIBLE" or "INSTALL_FAILED_SHARED_USER_INCOMPATIBLE" => ("The modded game on the phone was signed with another key, so this one can't go over it. Nothing on the phone was changed.",
                "Use the key from the computer that made the installed one. Without it, that game has to be removed by hand first, and its worlds are lost with it, so make a backup before you do. If the phone then asks whether to keep the app's data, don't keep it: Android would go on asking for the old key."),
            "INSTALL_FAILED_INSUFFICIENT_STORAGE" => ("There is not enough free space on the phone.",
                $"Free up some space, for example by moving videos, so that about {Text.Size(needed + Spare)} are free. Then try again."),
            "INSTALL_FAILED_USER_RESTRICTED" => ("The phone does not let this computer install apps.",
                "Some phones ask for a few seconds on their own screen: try again and watch it. Phones from Xiaomi, Redmi and POCO have a switch of their own for it, \"Install via USB\" in the developer options. Whether to switch that on is up to you."),
            "INSTALL_FAILED_VERSION_DOWNGRADE" => ("The phone already has a newer version of the modded game. Nothing was changed.",
                "Make the app again with the newest game version, then install that one."),
            "INSTALL_FAILED_VERIFICATION_FAILURE" or "INSTALL_FAILED_VERIFICATION_TIMEOUT" => ("The phone's own check, Google Play Protect, did not let the game in.",
                "Try again and look at the phone: it shows why, and may offer to install it anyway. Apps that don't come from the Play Store are often stopped like this. Whether to allow it is up to you."),
            "INSTALL_FAILED_ABORTED" => ("The installation was stopped on the phone.",
                "Try again with the phone unlocked. If it asks whether to install the game, tap Install."),
            "INSTALL_FAILED_OLDER_SDK" => ("The phone's Android is too old for the game.", "The game needs Android 10 or newer. Look in the phone's settings for a system update."),
            "INSTALL_FAILED_NO_MATCHING_ABIS" or "INSTALL_FAILED_CPU_ABI_INCOMPATIBLE" => ("This phone is a 32-bit one. Code mods need a 64-bit phone.", "Use another phone. This can't be changed with a setting."),
            "INSTALL_FAILED_INVALID_APK" => ("The phone says that the app file is damaged.", "Make the app again with the patcher, then try again."),
            _ when code.StartsWith("INSTALL_PARSE_FAILED") => ("The phone says that the app file is damaged.", "Make the app again with the patcher, then try again."),
            _ when code.Contains("VERIF") || code.Contains("BLOCKED") || Has("Play Protect") => ("The phone's own checks did not let the game in.",
                "Try again and look at the phone: it may show why. Whether to allow the game is up to you."),
            _ => null,
        };
        if (known == null && Has("not enough space")) known = ("There is not enough free space on the phone.", $"Free up some space, so that about {Text.Size(needed + Spare)} are free. Then try again.");
        if (known is var (happened, next)) return new PhoneException(happened, next, Detail(answer, Serials(phone))) { OtherKey = code is "INSTALL_FAILED_UPDATE_INCOMPATIBLE" or "INSTALL_FAILED_SHARED_USER_INCOMPATIBLE" };
        if (code.Length == 0 && IsLost(answer))
        {
            PhoneException lost = Lost(phone, answer);
            return new PhoneException(lost.Message + " The game on the phone is still the one from before.", lost.WhatToDo, lost.InnerException);
        }
        return new PhoneException("The phone did not accept the game" + (code.Length > 0 ? $" ({code})." : "."), "Restart the phone and try again. If it stays like this, send the log file to the people who make the loader.", Detail(answer, Serials(phone)));
    }

    public async Task<string?> StartAndCheck(Phone phone, string package, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        MustBeReady(phone);
        Text.Package(package);
        await WaitUntilUnlocked(phone, progress, cancel);

        // The phone's own clock, because the loader writes that one down and the two may differ.
        ShellAnswer before = await Shell(phone, $"echo \"now=$(date +%s)\"; echo \"pid=$(pidof {package})\"", Short, cancel);
        long started = long.TryParse(Value(before.Output, "now"), out long now) ? now : long.MaxValue;
        string[] running = Pids(before.Output);

        ShellAnswer start = await Shell(phone, $"am start -n {package}/com.godot.game.GodotAppLauncher 2>&1", Short, cancel);
        if (start.Output.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            throw new PhoneException("The modded game is not on this phone.", "Install it first.");
        if (Text.Lines(start.Output).Any(l => l.StartsWith("Error", StringComparison.OrdinalIgnoreCase)))
            throw new PhoneException("The phone did not start the game.", "Tap the game's icon on the phone and see whether it opens.", new InvalidOperationException(Text.WithoutPrivate(start.Output, Serials(phone))));

        string status = Text.Quote($"{Media}{package}/{LoaderFolder}/status.json");
        int gone = 0;
        bool seen = false;
        for (TimeSpan from = clock.Now; clock.Now - from < TimeSpan.FromSeconds(90); await clock.Wait(TimeSpan.FromSeconds(2), cancel))
        {
            progress.Report(new PhoneStep("Starting the game on the phone", null, Text.Clock(clock.Now - from) + ". The first start takes longer."));
            ShellAnswer look = await Shell(phone, $"echo \"pid=$(pidof {package})\"; cat {status} 2>/dev/null", Short, cancel);
            string[] pids = Pids(look.Output);
            if (pids.Length > 0) (seen, gone) = (true, 0);
            else if (seen && ++gone >= 3)
                throw new PhoneException("The game closed by itself while it was starting.", "Start it once more. If it keeps happening, save a report, it holds what the phone wrote down about it.");

            int json = look.Output.IndexOf('{');
            if (json < 0) continue;
            try
            {
                using JsonDocument read = JsonDocument.Parse(look.Output[json..]);
                JsonElement root = read.RootElement;
                if (!root.TryGetProperty("gameReady", out JsonElement ready) || ready.ValueKind != JsonValueKind.True) continue;
                string pid = root.TryGetProperty("processId", out JsonElement p) ? p.ToString() : "";
                // The file of an earlier start stays there. This one is from the game that runs now: it was open before, or it wrote it since.
                bool fresh = root.TryGetProperty("updatedUtc", out JsonElement t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTimeOffset(out DateTimeOffset at) && at.ToUnixTimeSeconds() >= started;
                if (pids.Contains(pid) && (fresh || running.Contains(pid)))
                    return root.TryGetProperty("loaderVersion", out JsonElement v) ? v.ToString() : "";
            }
            catch (JsonException) { }
        }
        return null;
    }

    static string Value(string output, string name) => Text.Lines(output).FirstOrDefault(l => l.StartsWith(name + "="))?[(name.Length + 1)..].Trim() ?? "";
    static string[] Pids(string output) => Value(output, "pid").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Android starts a game behind the lock screen but doesn't let it draw, so it would never get ready.</summary>
    async Task WaitUntilUnlocked(Phone phone, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        const string script = "dumpsys window policy | grep -E '^ *(showing|mIsShowing)='; dumpsys power | grep -E '^ *mWakefulness='; true";
        for (TimeSpan start = clock.Now; ; await clock.Wait(TimeSpan.FromSeconds(2), cancel))
        {
            // Where a phone words it differently nothing is found, and the start is simply tried.
            string[] lines = Text.Lines((await Shell(phone, script, Short, cancel)).Output).Select(l => l.Trim()).ToArray();
            bool dark = lines.FirstOrDefault(l => l.StartsWith("mWakefulness=")) is { } w && !w.EndsWith("Awake");
            // The second one is only refreshed when somebody asks for it, so it may be old.
            bool locked = (lines.FirstOrDefault(l => l.StartsWith("mIsShowing=")) ?? lines.FirstOrDefault(l => l.StartsWith("showing="))) is { } s && s.EndsWith("=true");
            if (!dark && !locked) return;
            if (clock.Now - start > TimeSpan.FromMinutes(2)) throw new PhoneException("The phone is locked.", "Unlock it, leave the screen on, and try again.");
            progress.Report(new PhoneStep("Unlock the phone", null, "The game starts as soon as the screen is on and unlocked."));
        }
    }
}
