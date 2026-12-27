// SPDX-License-Identifier: MPL-2.0
// Tries src/Pawns.Android.Phone with made-up answers. No phone and no adb are used.
//
//     dotnet run --project dev/android/PhoneTest [-- --tools platform-tools.zip] [--only group] [--apk some.apk]
//
// --tools also unpacks and checks Google's real download from a file on this computer; it is never started.
// --apk only prints the certificate of an app file, to compare with what Google's apksigner says about it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Phone;

namespace PhoneTest;

static partial class Program
{
    static int good, bad;
    static string only = "";
    internal static string Work = Path.Combine(AppContext.BaseDirectory, "work");

    static async Task<int> Main(string[] args)
    {
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "adb") return PretendAdb.Run(args);

        string? tools = null;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            if (args[i] == "--tools") tools = args[i + 1];
            if (args[i] == "--work") Work = Path.GetFullPath(args[i + 1]);
            if (args[i] == "--only") only = args[i + 1];
            if (args[i] == "--apk")
            {
                using FileStream file = File.OpenRead(args[i + 1]);
                byte[]? certificate = ApkFile.Certificate(file);
                Console.WriteLine(certificate == null ? "no signature found" : $"SHA-256 {Convert.ToHexString(SHA256.HashData(certificate)).ToLowerInvariant()}, Android shows {ApkFile.KeyNumber(args[i + 1]):x}, on the phone {ApkFile.SizeOnPhone(args[i + 1]) / 1_000_000} MB");
                return 0;
            }
        }
        // A pretend adb of a test that was cut off goes away by itself within a few seconds.
        for (int i = 0; Directory.Exists(Work); i++)
            try { Directory.Delete(Work, true); } catch (Exception e) when (i < 20 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(1000); }
        Directory.CreateDirectory(Work);

        await Group("texts", () => { Texts(); return Task.CompletedTask; });
        await Group("finding", Finding);
        await Group("pairing", Pairing);
        await Group("installed", InstalledApps);
        await Group("installing", Installing);
        await Group("starting", Starting);
        if (FolderPhone.Sh == null) Console.WriteLine("No shell found on this computer, so the lines for the phone were not tried.");
        else
        {
            await Group("backup", BackingUp);
            await Group("packing", Packing);
            await Group("worlds", CopyingWorlds);
        }
        await Group("report", Reports);
        await Group("running", RunningAdb);
        await Group("getting", () => GettingAdb(tools));

        try { Directory.Delete(Work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine("Something still uses " + Work); }
        Console.WriteLine($"{good} good, {bad} bad");
        return bad == 0 ? 0 : 1;
    }

    static async Task Group(string name, Func<Task> tests)
    {
        if (only.Length > 0 && only != name) return;
        var clock = Stopwatch.StartNew();
        try { await tests(); } catch (Exception e) { bad++; Console.WriteLine($"BAD  {name} stopped\n     {e}"); }
        Console.WriteLine($"{name}: {clock.Elapsed.TotalSeconds:0.0} s");
    }

    static void Is(string what, bool ok, object? got = null)
    {
        if (ok) { good++; return; }
        bad++;
        Console.WriteLine("BAD  " + what + (got == null ? "" : "\n     got: " + got));
    }

    static void Same<T>(string what, T wanted, T got) => Is(what, EqualityComparer<T>.Default.Equals(wanted, got), $"{got} instead of {wanted}");

    /// <summary>One test. Whatever it throws is a fault, and so is a call that breaks the rules in <see cref="FakeAdb"/>.</summary>
    static async Task Try(string name, FakeAdb adb, Func<PhoneLink, Task> test)
    {
        try { await test(new PhoneLink(adb, new FakeClock())); good++; }
        catch (Exception e) { bad++; Console.WriteLine($"BAD  {name}\n     {e}"); }
        foreach (string broken in adb.Broken) Is($"{name}: rules", false, broken);
    }

    /// <summary>Runs something that should end with a message for the player, and looks at that message.</summary>
    static async Task<PhoneException?> Fails(string what, Func<Task> action, string message, string todo = "")
    {
        try { await action(); }
        catch (PhoneException e)
        {
            Is(what, e.Message.Contains(message, StringComparison.OrdinalIgnoreCase) && e.WhatToDo.Contains(todo, StringComparison.OrdinalIgnoreCase), e.Message + " / " + e.WhatToDo);
            Is(what + ": no serial number, code or path in it", !(e.Message + e.WhatToDo + e.InnerException).Contains("SERIAL", StringComparison.OrdinalIgnoreCase) && !(e.Message + e.WhatToDo).Contains("Exception"), e.ToString());
            return e;
        }
        Is(what, false, "nothing went wrong");
        return null;
    }

    static readonly Phone Ready = new("SERIAL123", "Example One", "16", 50_000_000_000, false, PhoneState.Ready);
    const string Modded = FakeAdb.Modded, Normal = FakeAdb.Normal;

    static void Texts()
    {
        Same("quote", @"'a'\''b $(x) `y`'", Text.Quote("a'b $(x) `y`"));
        foreach (string name in new[] { "", "a", "a.b;reboot", "a.b c", "a..b", "a.b/../c", "a.b\n", "../a.b" })
            try { Text.Package(name); Is("package name refused", false, name); } catch (ArgumentException) { good++; }
        Same("package name", "io.example.a_b.c2", Text.Package("io.example.a_b.c2"));

        string hidden = Text.WithoutPrivate("""
            12-25 23:05:59.123 D Net: SERIAL123 at 192.168.1.20:37123 and 10.0.0.7, adb-SERIAL123-aBc._adb-tls-connect._tcp
            link fe80::1a2b:3cff:fe4d:5e6f%wlan0, 2001:0db8:85a3:0000:0000:8a2e:0370:7334, card 02:00:5e:10:00:ff, someone@example.org
            System.Runtime, Version=9.0.0.0, Culture=neutral; std::string a::b; loader 1.5.3; game 0.8.20; [23:05:59.123] INFO serial123
            """, new[] { "SERIAL123", "adb-SERIAL123-aBc._adb-tls-connect._tcp" });
        foreach (string gone in new[] { "SERIAL123", "serial123", "192.168", "37123", "10.0.0.7", "fe80", "5e6f", "2001:", "7334", "02:00", "example.org" }) Is("taken out: " + gone, !hidden.Contains(gone), hidden);
        foreach (string kept in new[] { "23:05:59.123 D Net", "Version=9.0.0.0", "std::string", "1.5.3", "0.8.20", "[23:05:59.123] INFO" }) Is("kept: " + kept, hidden.Contains(kept), hidden);
    }

    static string About(string serial, string sdk = "36", string android = "16", string abis = "arm64-v8a,armeabi-v7a", string market = "", string maker = "example", string model = "EX-1", string free = "144371188") => $"""
        ro.serialno={serial}
        ro.product.marketname={market}
        ro.product.manufacturer={maker}
        ro.product.model={model}
        ro.build.version.release={android}
        ro.build.version.sdk={sdk}
        ro.product.cpu.abilist={abis}
        Filesystem       1K-blocks     Used Available Use% Mounted on
        /dev/block/dm-53 240136192 95632860 {free} 40% /data/user/0
        """;

    static async Task Finding()
    {
        FakeAdb adb = new FakeAdb().On("devices -l", "List of devices attached\n\n").On("mdns services", "List of discovered mdns services\n");
        await Try("no phone", adb, async link =>
        {
            Same("no phone", 0, (await link.Phones(default)).Count);
            try { PhoneHelp.TheOne(await link.Phones(default)); Is("none is said", false); } catch (PhoneException e) { Is("none is said", e.Message == "No phone found."); }
        });

        adb = new FakeAdb().On("devices -l", "* daemon not running; starting now at tcp:5037\r\n* daemon started successfully\r\nList of devices attached\r\nSERIAL123              device product:x model:EX_1 device:x transport_id:1\r\n\r\n")
            .Shell("getprop", About("SERIAL123").ReplaceLineEndings("\r\n"));
        await Try("one phone, Windows line ends", adb, async link =>
        {
            Phone phone = PhoneHelp.TheOne(await link.Phones(default));
            Same("all of it", new Phone("SERIAL123", "Example EX-1", "16", 144371188L * 1024, false, PhoneState.Ready) { Id = "SERIAL123" }, phone);
            Is("its text has no serial number", !phone.ToString().Contains("SERIAL"));
            Is("no network search with a phone at hand", !adb.Calls.Any(c => c[0] is "mdns" or "connect"));
        });

        const string wifi = "adb-SERIAL123-xYzAbC (2)._adb-tls-connect._tcp";
        adb = new FakeAdb().On("devices -l", $"""
            List of devices attached
            {wifi} device product:x model:EX_1 device:x transport_id:4
            SERIAL123              device product:x model:EX_1 device:x transport_id:1
            192.168.1.20:41235     offline transport_id:3
            """).Shell("getprop", About("SERIAL123", market: "Example Phone 1 Pro"));
        await Try("one phone in three ways", adb, async link =>
        {
            var phones = await link.Phones(default);
            Same("counts once", 1, phones.Count);
            Is("the cable wins", phones[0] is { OverWifi: false, Serial: "SERIAL123", Model: "Example Phone 1 Pro" }, phones[0].Serial);
            Is("asked by its name with the space", adb.Calls.Any(c => c[0] == "-s" && c[1] == wifi));
            Is("known again over Wi-Fi", phones[0].IsSame(phones[0] with { Serial = wifi, OverWifi = true }) && !phones[0].IsSame(phones[0] with { Id = "SERIAL9" }));
        });

        adb = new FakeAdb().On("devices -l", $"""
            List of devices attached
            {wifi} device product:x model:EX_1 device:x transport_id:4
            SERIAL123              unauthorized transport_id:1
            """).Shell("getprop", About("SERIAL123"));
        await Try("the way that works wins over the cable", adb, async link => Is("Wi-Fi", (await link.Phones(default)) is [{ OverWifi: true, State: PhoneState.Ready }]));

        adb = new FakeAdb().On("devices -l", """
            List of devices attached
            SERIAL1                unauthorized transport_id:1
            SERIAL2                offline
            SERIAL3                device model:Old_One
            SERIAL4                device model:Small_One
            SERIAL5                device model:Silent_One
            SERIAL6                no permissions (missing udev rules? user is in the plugdev group); see [http://developer.android.com/tools/device.html]
            SERIAL7                authorizing transport_id:9
            """).On("mdns services", "ERROR: mdns daemon unavailable", exit: 1)
            .On(a => a[0] == "-s" && a[1] == "SERIAL3", _ => new(0, About("SERIAL3", "28", "9") + "\n@end 0", ""))
            .On(a => a[0] == "-s" && a[1] == "SERIAL4", _ => new(0, About("SERIAL4", abis: "armeabi-v7a,armeabi") + "\n@end 0", ""))
            .On(a => a[0] == "-s" && a[1] == "SERIAL5", _ => new(-1, "ro.serialno=SER", "", TimedOut: true));
        await Try("every state", adb, async link =>
        {
            var phones = (await link.Phones(default)).ToDictionary(p => p.Serial, p => p.State);
            Same("not allowed", PhoneState.NotAllowed, phones["SERIAL1"]);
            Same("offline", PhoneState.Offline, phones["SERIAL2"]);
            Same("Android 9", PhoneState.TooOld, phones["SERIAL3"]);
            Same("32-bit", PhoneState.Not64Bit, phones["SERIAL4"]);
            Same("no answer", PhoneState.Offline, phones["SERIAL5"]);
            Same("Linux without the right", PhoneState.Offline, phones["SERIAL6"]);
            Same("just asking", PhoneState.NotAllowed, phones["SERIAL7"]);
        });

        adb = new FakeAdb().On("devices -l", "List of devices attached\nSERIAL1\tdevice\nSERIAL2\tdevice\n")
            .On(a => a[0] == "-s", a => new(0, About(a[1], model: a[1] == "SERIAL1" ? "One" : "Two") + "\n@end 0", ""));
        await Try("two phones, short list", adb, async link =>
        {
            var phones = await link.Phones(default);
            Same("both", 2, phones.Count);
            await Fails("pick one", () => { PhoneHelp.TheOne(phones); return Task.CompletedTask; }, "2 phones connected: Example One, Example Two", "Pick");
        });

        // Anybody on the same network can announce such a phone. Only adb's own connecting checks that it knows it.
        adb = new FakeAdb().On("devices -l", "List of devices attached\n")
            .On("mdns services", "List of discovered mdns services\nadb-SERIAL9-a\t_adb-tls-connect._tcp\t192.168.1.30:5000\n").On("connect", "connected to 192.168.1.30:5000");
        await Try("a phone nobody paired", adb, async link =>
        {
            Same("not in the list", 0, (await link.Phones(default)).Count);
            Is("not connected to", !adb.Calls.Any(c => c[0] == "connect"));
        });

        adb = new FakeAdb().On("devices", "", "adb: failed to check server version: cannot connect to daemon", 1);
        await Try("adb itself fails", adb, link => Fails("said", () => link.Phones(default), "did not answer"));
    }

    static async Task Pairing()
    {
        FakeAdb adb = new FakeAdb().On("pair 192.168.1.20:41000 123456", "Successfully paired to 192.168.1.20:41000 [guid=adb-SERIAL123-xYzAbC]\n")
            .On("devices -l", "List of devices attached\nadb-SERIAL123-xYzAbC._adb-tls-connect._tcp device\n").Shell("getprop", About("SERIAL123"));
        await Try("pairing", adb, async link => { await link.Pair(" 192.168.1.20:41000 ", "123 456", default); });

        const string seen = "List of discovered mdns services\nadb-SERIAL9-a\t_adb-tls-connect._tcp\t192.168.1.30:5000\nadb-SERIAL123-xYzAbC (2)\t_adb-tls-connect._tcp\t192.168.1.20:37123\nadb-SERIAL123-xYzAbC\t_adb-tls-pairing._tcp\t192.168.1.20:41000\n";
        adb = new FakeAdb().On("pair", "Successfully paired to 192.168.1.20:41000 [guid=adb-SERIAL123-xYzAbC]\n").On("devices -l", "List of devices attached\n").On("mdns services", seen)
            .On("connect 192.168.1.20:37123", "connected to 192.168.1.20:37123\n");
        await Try("adb doesn't connect by itself", adb, async link =>
        {
            await link.Pair("192.168.1.20:41000", "123456", default);
            Is("only to the phone that was paired", adb.Calls.Where(c => c[0] == "connect").Select(c => c[1]).SequenceEqual(new[] { "192.168.1.20:37123" }));
        });
        adb = new FakeAdb().On("pair", "Successfully paired to 192.168.1.20:41000\n").On("devices -l", "List of devices attached\n").On("mdns services", "List of discovered mdns services\n");
        await Try("paired, but the search finds nothing", adb, async link =>
        {
            await link.Pair("192.168.1.20:41000", "123456", default);
            Same("looks for a while", 20, adb.Calls.Count(c => c[0] == "mdns"));
        });
        adb = new FakeAdb().On("connect 192.168.1.20:37123", "connected to 192.168.1.20:37123\n").On("connect 192.168.1.20:41000", "failed to connect to 192.168.1.20:41000\n");
        await Try("the address typed in", adb, async link =>
        {
            await link.Connect(" 192.168.1.20:37123 ", default);
            PhoneException? e = await Fails("wrong one", () => link.Connect("192.168.1.20:41000", default), "didn't answer at that address", "Wireless debugging page itself");
            Is("the address stays out of the log", e?.InnerException is { } inner && !inner.Message.Contains("192.168"), e?.InnerException?.Message);
            await Fails("no port", () => link.Connect("192.168.1.20", default), "not a complete address");
        });

        adb = new FakeAdb().On("pair", "Failed: Wrong password or connection was dropped.\n", exit: 1);
        await Try("wrong code", adb, async link =>
        {
            PhoneException? e = await Fails("wrong code", () => link.Pair("192.168.1.20:41000", "000001", default), "could not be paired", "Pair device with pairing code");
            Is("address and code stay out of the log", e?.InnerException is { } inner && !inner.Message.Contains("192.168") && !inner.Message.Contains("000001"));
        });
        adb = new FakeAdb();
        await Try("typed wrongly", adb, async link =>
        {
            await Fails("no port", () => link.Pair("192.168.1.20", "123456", default), "not a complete address");
            await Fails("an option as address", () => link.Pair("-a:12", "123456", default), "not a complete address");
            await Fails("short code", () => link.Pair("192.168.1.20:41000", "12345", default), "six digits");
            Same("adb was not asked", 0, adb.Calls.Count);
        });
    }

    static readonly byte[] KeyA = Encoding.ASCII.GetBytes("certificate A").Concat(new byte[] { 200, 255, 0, 128 }).ToArray(), KeyB = Encoding.ASCII.GetBytes("certificate B");

    static string Dump(string version, byte[] key, string more = "") => $$"""
          Package [{{Modded}}] (b7c1d2):
              versionName={{version}}
              signatures=PackageSignatures{3f1c2ab version:2, signatures:[{{TestApk.Number(key)}}], past signatures:[]}
              User 0: ceDataInode=123 installed=true hidden=false suspended=false
          {{more}}
        """;

    static async Task InstalledApps()
    {
        string a = TestApk.Make(Path.Combine(Work, "a.apk"), Modded, KeyA), b = TestApk.Make(Path.Combine(Work, "b.apk"), Modded, KeyB, version3: true), none = TestApk.Make(Path.Combine(Work, "none.apk"), Modded, null);
        Same("key number", TestApk.Number(KeyA), $"{ApkFile.KeyNumber(a):x}");
        Same("key number, version 3", TestApk.Number(KeyB), $"{ApkFile.KeyNumber(b):x}");
        Is("no signature", ApkFile.KeyNumber(none) == null);
        File.WriteAllText(Path.Combine(Work, "text.apk"), "not an app at all, but long enough to look at");
        Is("not an app", ApkFile.KeyNumber(Path.Combine(Work, "text.apk")) == null && ApkFile.KeyNumber(Path.Combine(Work, "missing.apk")) == null);
        byte[] cut = File.ReadAllBytes(a);
        cut[cut.AsSpan().IndexOf(KeyA) - 4] = 255;
        File.WriteAllBytes(Path.Combine(Work, "cut.apk"), cut);
        Is("a damaged block", ApkFile.KeyNumber(Path.Combine(Work, "cut.apk")) == null);

        string dump = Dump("0.8.20 + Pawns 1.6", KeyA);
        FakeAdb adb = new FakeAdb().Shell("dumpsys package", () => dump);
        await Try("installed", adb, async link =>
        {
            Same("same key", new InstalledApp("0.8.20 + Pawns 1.6", true), await link.Installed(Ready, Modded, a, default));
            Same("another key", new InstalledApp("0.8.20 + Pawns 1.6", false), await link.Installed(Ready, Modded, b, default));
            Same("nothing to compare", new InstalledApp("0.8.20 + Pawns 1.6", null), await link.Installed(Ready, Modded, null, default));
            Same("file without a signature", new InstalledApp("0.8.20 + Pawns 1.6", null), await link.Installed(Ready, Modded, none, default));
            dump = Dump("2", KeyA, $"Package [{Modded}] (1a2b):\n    versionName=1\n").ReplaceLineEndings("\r\n");
            Same("the first one counts", new InstalledApp("2", true), await link.Installed(Ready, Modded, a, default));
            dump = $"  Package [{Modded}.other] (1a2b):\n    versionName=9\n";
            Is("another app with a longer name", await link.Installed(Ready, Modded, a, default) == null);
            dump = $"  Package [{Modded}] (1a2b):\n    versionName=3\n    signatures=[something new]\n";
            Same("can't be told", new InstalledApp("3", null), await link.Installed(Ready, Modded, a, default));
            dump = Dump("4", KeyA).Replace("installed=true", "installed=false");
            Same("removed, data kept", new InstalledApp("4", true, OnlyData: true), await link.Installed(Ready, Modded, a, default));
            Same("removed, data and another key kept", new InstalledApp("4", false, OnlyData: true), await link.Installed(Ready, Modded, b, default));
            dump += "\n      User 10: ceDataInode=9 installed=true hidden=false\n";
            Same("another user of the phone still has it", new InstalledApp("4", true), await link.Installed(Ready, Modded, a, default));
            dump = "";
            Is("not there", await link.Installed(Ready, Modded, a, default) == null);
        });
        adb = new FakeAdb().Dead("shell", "error: device 'SERIAL123' not found");
        await Try("cable out", adb, link => Fails("lost", () => link.Installed(Ready, Modded, null, default), "connection to the phone was lost", "cable"));
        adb = new FakeAdb().On(c => c.Contains("shell"), _ => new(0, "  Package [" + Modded + "] (1):\n   versionName=1", ""));
        await Try("cut off in the middle", adb, link => Fails("half an answer is none", () => link.Installed(Ready, Modded, null, default), "connection to the phone was lost"));
        adb = new FakeAdb().Dead("shell", "error: device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set");
        await Try("no longer allowed", adb, link => Fails("said", () => link.Installed(Ready, Modded, null, default), "has not allowed", "tap Allow"));
        adb = new FakeAdb();
        await Try("not ready", adb, async link =>
        {
            foreach (var (state, text) in new[] { (PhoneState.NotAllowed, "not allowed"), (PhoneState.Offline, "does not answer"), (PhoneState.TooOld, "Android 9"), (PhoneState.Not64Bit, "32-bit") })
                await Fails("not ready: " + state, () => link.Installed(Ready with { State = state, AndroidVersion = "9" }, Modded, null, default), text);
            Same("adb was not asked", 0, adb.Calls.Count);
        });
    }

    static async Task Installing()
    {
        string apk = TestApk.Make(Path.GetFullPath(Path.Combine(Work, "my app's file.apk")), Modded, KeyA);
        FakeAdb Phone(string output, string error = "", int exit = 0, string free = "50000000") => new FakeAdb()
            .Shell("df -k", "Filesystem 1K-blocks Used Available Use% Mounted on\n/dev/block/dm-5 100000000 1 " + free + " 50% /data").Shell("pidof", "")
            .On(a => a[2] == "install", a => new AdbAnswer(exit, output, error.Replace("{apk}", a[^1])));

        FakeAdb adb = Phone("Performing Streamed Install\r\nSuccess\r\n");
        long size = new FileInfo(apk).Length;
        adb.DuringInstall = (_, read) => read!(size / 2);
        await Try("install", adb, async link =>
        {
            var steps = new Steps();
            await link.Install(Ready, apk, Modded, steps, default);
            Is("half sent is shown", steps.All.Any(s => s.Fraction is > 0.4 and < 0.6 && s.Detail!.Contains(" of ")));
            Is("the file is one word", adb.Calls.Any(c => c.SequenceEqual(new[] { "-s", "SERIAL123", "install", "-r", "--user", "current", apk })));
        });
        adb = Phone("Performing Streamed Install\nSuccess\n");
        await Try("install without numbers", adb, async link =>
        {
            adb.DuringInstall = (_, _) => { };
            var steps = new Steps();
            await link.Install(Ready, apk, Modded, steps, default);
            Is("the clock runs", steps.All.Any(s => s.Fraction == null && s.Detail == "0:01"));
        });
        adb = Phone("Success\n");
        adb.DuringInstall = (line, _) => line!("[ 37%] /data/local/tmp/x.apk");
        await Try("install with adb's own numbers", adb, async link =>
        {
            var steps = new Steps();
            await link.Install(Ready, apk, Modded, steps, default);
            Is("shown", steps.All.Any(s => s.Fraction == 0.37));
        });

        foreach (var (code, message, todo) in new[]
        {
            ("INSTALL_FAILED_UPDATE_INCOMPATIBLE: Existing package " + Modded + " signatures do not match newer version; ignoring!", "another key", "backup"),
            ("INSTALL_FAILED_INSUFFICIENT_STORAGE", "not enough free space", "Free up"),
            ("INSTALL_FAILED_USER_RESTRICTED: Install canceled by user", "does not let this computer", "up to you"),
            ("INSTALL_FAILED_VERSION_DOWNGRADE: Downgrade detected", "newer version", "newest"),
            ("INSTALL_FAILED_ABORTED: User rejected permissions", "stopped on the phone", "tap Install"),
            ("INSTALL_FAILED_VERIFICATION_FAILURE: Install not allowed", "Play Protect", "up to you"),
            ("INSTALL_FAILED_VERIFICATION_TIMEOUT", "Play Protect", "up to you"),
            ("INSTALL_PARSE_FAILED_NO_CERTIFICATES: Failed collecting certificates", "damaged", "patcher"),
            ("INSTALL_FAILED_NO_MATCHING_ABIS: Failed to extract native libraries", "32-bit", ""),
            ("INSTALL_FAILED_OLDER_SDK", "too old", "Android 10"),
            ("INSTALL_FAILED_SOMETHING_NEW: what", "did not accept the game (INSTALL_FAILED_SOMETHING_NEW)", ""),
        })
        {
            adb = Phone("Performing Streamed Install\n", $"adb: failed to install {{apk}}: Failure [{code}]\n", 1);
            await Try("refused: " + code, adb, async link =>
            {
                PhoneException? e = await Fails(code, () => link.Install(Ready, apk, Modded, new Steps(), default), message, todo);
                Is("only the key is the key's fault", e?.OtherKey == code.Contains("UPDATE_INCOMPATIBLE"));
                Is("this computer's folders stay out of the log", e?.InnerException?.Message.Contains("my app's") == false, e?.InnerException?.Message);
            });
        }
        await Try("older adb writes the failure to the output and calls it fine", Phone("Failure [INSTALL_FAILED_ABORTED]\n"), link => Fails("still noticed", () => link.Install(Ready, apk, Modded, new Steps(), default), "stopped on the phone"));
        await Try("cable out while installing", Phone("", "adb: failed to install {apk}: \nadb: error: failed to read copy response", 1), link => Fails("lost", () => link.Install(Ready, apk, Modded, new Steps(), default), "lost. The game on the phone is still the one from before", "cable"));
        adb = Phone("").On(a => a[2] == "install", _ => new(-1, "Performing Streamed Install", "", true));
        await Try("no end", adb, link => Fails("too long", () => link.Install(Ready, apk, Modded, new Steps(), default), "too long"));
        adb = Phone("Success", free: "300000");
        await Try("full phone", adb, async link =>
        {
            await Fails("said before sending", () => link.Install(Ready, apk, Modded, new Steps(), default), "not enough free space", "Free up about");
            Is("nothing was sent", !adb.Calls.Any(c => c.Contains("install")));
        });
        adb = Phone("Success", free: "not known");
        await Try("space not known", adb, link => link.Install(Ready, apk, Modded, new Steps(), default));
        adb = Phone("Success");
        await Try("another app", adb, async link =>
        {
            await Fails("refused", () => link.Install(Ready, TestApk.Make(Path.Combine(Work, "other.apk"), "org.example.bank", KeyA), Modded, new Steps(), default), "not the modded game");
            await Fails("no zip", () => link.Install(Ready, Path.Combine(Work, "text.apk"), Modded, new Steps(), default), "can't be read");
            await Fails("not there", () => link.Install(Ready, Path.Combine(Work, "nowhere.apk"), Modded, new Steps(), default), "can't be read");
            Same("the phone was not asked", 0, adb.Calls.Count);
        });
        int asked = 0;
        adb = Phone("Success").Shell("pidof", () => ++asked < 4 ? Modded : "");
        await Try("game open, then closed", adb, async link =>
        {
            var steps = new Steps();
            await link.Install(Ready, apk, Modded, steps, default);
            Is("asks to close it", steps.Said("Close the game on the phone"));
        });
        adb = Phone("Success").Shell("pidof", Modded);
        await Try("game stays open", adb, async link =>
        {
            await Fails("gives up", () => link.Install(Ready, apk, Modded, new Steps(), default), "still open", "swipe");
            Is("nothing was sent", !adb.Calls.Any(c => c.Contains("install")));
        });
    }

    static async Task Starting()
    {
        const long now = 1_790_000_000;
        static string Status(long at, int pid, bool ready = true) => $$"""{ "loaderVersion": "1.6.0", "processId": {{pid}}, "gameReady": {{(ready ? "true" : "false")}}, "updatedUtc": "{{DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime:o}}", "mods": [ { "id": "a.b" } ] }""";
        const string open = "  mDreamingLockscreen=false\n      showing=true\n      mIsShowing=false\n  mWakefulness=Awake\n";
        FakeAdb Phone(Func<int, string> look, string before = "", string start = "Starting: Intent { cmp=x/com.godot.game.GodotAppLauncher }") { int n = 0; return new FakeAdb().Shell("dumpsys window policy", open).Shell("date +%s", $"now={now}\npid={before}").Shell("am start", start).Shell("status.json", () => look(n++)); }

        await Try("starts", Phone(n => n == 0 ? "pid=\n" + Status(now - 5000, 77) : n < 3 ? "pid=99\n" + Status(now - 5000, 77) : n < 6 ? "pid=99\n" + Status(now + 5, 99, false) : "pid=99\n" + Status(now + 12, 99)),
            async link => Same("version", "1.6.0", await link.StartAndCheck(Ready, Modded, new Steps(), default)));
        await Try("the old file doesn't count", Phone(_ => "pid=99\n" + Status(now - 5000, 99)), async link => Same("nothing", null, await link.StartAndCheck(Ready, Modded, new Steps(), default)));
        await Try("no file", Phone(_ => "pid=99"), async link => Same("nothing", null, await link.StartAndCheck(Ready, Modded, new Steps(), default)));
        await Try("half a file", Phone(n => n < 2 ? "pid=99\n{ \"gameReady\": tr" : "pid=99 100\r\n" + Status(now + 5, 100).ReplaceLineEndings("\r\n")), async link => Same("waits", "1.6.0", await link.StartAndCheck(Ready, Modded, new Steps(), default)));
        await Try("open already", Phone(_ => "pid=99\n" + Status(now - 5000, 99), before: "99"), async link => Same("fine too", "1.6.0", await link.StartAndCheck(Ready, Modded, new Steps(), default)));
        await Try("closes by itself", Phone(n => n < 3 ? "pid=99" : "pid="), link => Fails("said", () => link.StartAndCheck(Ready, Modded, new Steps(), default), "closed by itself", "report"));
        await Try("not installed", Phone(_ => "", start: "Starting: Intent { cmp=x }\nError type 3\nError: Activity class {x} does not exist."), link => Fails("said", () => link.StartAndCheck(Ready, Modded, new Steps(), default), "not on this phone", "Install"));
        int looks = 0;
        FakeAdb adb = Phone(_ => "pid=99\n" + Status(now + 5, 99)).Shell("dumpsys window policy", () => ++looks switch { 1 => open.Replace("Awake", "Asleep"), 2 or 3 => open.Replace("mIsShowing=false", "mIsShowing=true"), _ => open });
        await Try("locked, then unlocked", adb, async link =>
        {
            var steps = new Steps();
            Same("starts", "1.6.0", await link.StartAndCheck(Ready, Modded, steps, default));
            Is("said", steps.Said("Unlock the phone"));
        });
        adb = Phone(_ => "").Shell("dumpsys window policy", "mIsShowing=true\nmWakefulness=Awake");
        await Try("stays locked", adb, async link =>
        {
            await Fails("said", () => link.StartAndCheck(Ready, Modded, new Steps(), default), "locked", "Unlock");
            Is("not started", !adb.Calls.Any(c => c[^1].Contains("am start")));
        });
        adb = Phone(_ => "pid=99\n" + Status(now + 5, 99)).Shell("dumpsys window policy", "");
        await Try("lock can't be told", adb, async link => Same("tried anyway", "1.6.0", await link.StartAndCheck(Ready, Modded, new Steps(), default)));
    }
}
