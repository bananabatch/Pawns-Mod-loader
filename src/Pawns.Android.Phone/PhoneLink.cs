// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>
/// The phone, reached through adb. Everything it does names one phone and one of the game's two apps; nothing else on the
/// phone is listed, read or changed, and nothing is ever uninstalled. Finding and pairing phones is in this file.
/// </summary>
public sealed partial class PhoneLink : IPhoneLink
{
    static readonly TimeSpan Short = TimeSpan.FromSeconds(20), Long = TimeSpan.FromMinutes(2);

    readonly IAdbSource source;
    readonly IClock clock;
    bool looked;

    /// <param name="cache">adb is kept here, in platform-tools. It keeps running after this program and can keep the folder in use until then.</param>
    public PhoneLink(string cache) : this(new AdbTool(cache), new RealClock()) { }
    internal PhoneLink(IAdbSource source, IClock clock) => (this.source, this.clock) = (source, clock);

    public bool HasTool => source.Here;
    public Task GetTool(IProgress<PhoneStep> progress, CancellationToken cancel) => source.Get(progress, cancel);

    /// <remarks>
    /// Phones that were paired before come back through adb itself, which checks that it knows them. "adb connect" doesn't:
    /// it lets in anything at that address, so it is only for the one the player just paired with or typed in.
    /// </remarks>
    public async Task<IReadOnlyList<Phone>> Phones(CancellationToken cancel)
    {
        IAdb adb = await source.Open(cancel);
        List<Phone> phones = await Look(adb, cancel);
        // adb needs a moment after its start to notice what is plugged in.
        for (int i = 0; i < 3 && !looked && phones.Count == 0; i++)
        {
            await clock.Wait(TimeSpan.FromSeconds(1), cancel);
            phones = await Look(adb, cancel);
        }
        looked = true;
        return phones;
    }

    [GeneratedRegex(@"^(\S+):(\d{1,5})$")] private static partial Regex AddressAndPort();

    /// <returns>The part before the colon.</returns>
    static string MustBeAddress(string address) => AddressAndPort().Match(address) is { Success: true } parts && !address.StartsWith('-')
        ? parts.Groups[1].Value
        : throw new PhoneException("That is not a complete address.", "Copy it from the phone exactly as it is shown there. It looks like 192.168.1.20:37123, with the part after the colon.");

    public async Task Pair(string address, string code, CancellationToken cancel)
    {
        address = address.Trim();
        code = new string(code.Where(c => !char.IsWhiteSpace(c)).ToArray());
        string host = MustBeAddress(address);
        if (code.Length != 6 || !code.All(char.IsAsciiDigit))
            throw new PhoneException("The pairing code has six digits.", "Copy it from the same window on the phone that shows the address.");

        IAdb adb = await source.Open(cancel);
        AdbAnswer answer = await adb.Run(new[] { "pair", address, code }, TimeSpan.FromSeconds(40), cancel);
        if (!(answer.Output + answer.Error).Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new PhoneException("The phone and this computer could not be paired.",
                "Use the address and the code from the window \"Pair device with pairing code\", and keep it open. The address behind that window is another one, and the code is new every time. Both have to be on the same Wi-Fi.",
                Detail(answer, new[] { address, code }));

        // adb connects by itself, but it may take it a while to notice the phone.
        for (TimeSpan start = clock.Now; clock.Now - start < TimeSpan.FromSeconds(20); await clock.Wait(TimeSpan.FromSeconds(1), cancel))
            if ((await Look(adb, cancel)).Any(p => p.OverWifi && p.State != PhoneState.Offline) || await ConnectPaired(adb, host, cancel)) return;
    }

    public async Task Connect(string address, CancellationToken cancel)
    {
        address = address.Trim();
        MustBeAddress(address);
        IAdb adb = await source.Open(cancel);
        AdbAnswer answer = await Connect(adb, address, cancel);
        if (!IsConnected(answer))
            throw new PhoneException("The phone didn't answer at that address.",
                "Use the address on the Wireless debugging page itself, not the one from the window with the code. It is a new one each time Wireless debugging is switched on. Both have to be on the same Wi-Fi.",
                Detail(answer, new[] { address }));
    }

    // A Wi-Fi name can hold a space, "adb-ABC-xyz (2)._adb-tls-connect._tcp", so the known words for the state show where it ends.
    [GeneratedRegex(@"^(?<serial>\S.*?)\s+(?<state>device|unauthorized|authorizing|offline|connecting|no permissions|recovery|rescue|sideload|bootloader|host|unknown|detached)(?=\s|$|;|\()(?<rest>.*)$")]
    private static partial Regex DeviceLine();
    [GeneratedRegex(@"\bmodel:(\S+)")] private static partial Regex ModelInLine();
    [GeneratedRegex(@"^adb-(.+)-[^-]+\._adb")] private static partial Regex SerialInName();
    [GeneratedRegex(@"^(\S+:\d+|.+\._adb(-tls-connect)?\._tcp\.?)$")] private static partial Regex WifiName();
    [GeneratedRegex(@"\d+\s+\d+\s+(\d+)\s+\d+%")] private static partial Regex FreeBlocks();

    static bool IsWifi(string serial) => WifiName().IsMatch(serial);

    /// <summary>The phone's own serial number as far as adb's name for it gives it away. An address doesn't.</summary>
    static string? OwnSerial(string serial) => SerialInName().Match(serial) is { Success: true } m ? m.Groups[1].Value : IsWifi(serial) ? null : serial;

    async Task<List<Phone>> Look(IAdb adb, CancellationToken cancel)
    {
        AdbAnswer answer = await adb.Run(new[] { "devices", "-l" }, Short, cancel);
        if (answer.TimedOut || answer.ExitCode != 0)
            throw new PhoneException("adb, the tool that talks to the phone, did not answer.", "Try again. If it keeps happening, restart the computer.", Detail(answer, Array.Empty<string>()));

        var found = new List<(string? Id, Phone Phone)>();
        foreach (string line in Text.Lines(answer.Output))
        {
            if (line.StartsWith('*') || line.StartsWith("List of devices") || DeviceLine().Match(line) is not { Success: true } m) continue;
            string serial = m.Groups["serial"].Value;
            string model = ModelInLine().Match(m.Groups["rest"].Value) is { Success: true } n ? n.Groups[1].Value.Replace('_', ' ') : "Phone";
            var phone = new Phone(serial, model, "", -1, IsWifi(serial), m.Groups["state"].Value is "unauthorized" or "authorizing" ? PhoneState.NotAllowed : PhoneState.Offline);
            found.Add(m.Groups["state"].Value == "device" ? await Ask(adb, phone, cancel) : (OwnSerial(serial), phone));
        }

        // One phone on a cable and on Wi-Fi is one phone. The way that works wins, then the cable.
        bool anyReady = found.Any(f => f.Phone.State == PhoneState.Ready);
        return found
            // An old Wi-Fi connection that doesn't say whose it is. With a phone at hand it only confuses.
            .Where(f => !(anyReady && f.Id == null && f.Phone.State == PhoneState.Offline))
            .GroupBy(f => f.Id ?? f.Phone.Serial, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Select(f => f.Phone with { Id = f.Id ?? "" }).OrderBy(Order).ThenBy(p => p.OverWifi).First())
            .OrderBy(Order).ThenBy(p => p.OverWifi)
            .ToList();

        static int Order(Phone p) => p.State switch { PhoneState.Ready => 0, PhoneState.TooOld or PhoneState.Not64Bit => 1, PhoneState.NotAllowed => 2, _ => 3 };
    }

    static readonly string[] Properties =
    {
        "ro.serialno", "ro.product.marketname", "ro.product.manufacturer", "ro.product.model",
        "ro.build.version.release", "ro.build.version.sdk", "ro.product.cpu.abilist",
    };

    async Task<(string? Id, Phone Phone)> Ask(IAdb adb, Phone phone, CancellationToken cancel)
    {
        ShellAnswer answer;
        try { answer = await Shell(adb, phone, $"for n in {string.Join(' ', Properties)}; do echo \"$n=$(getprop $n)\"; done; df -k /data", Short, cancel); }
        catch (PhoneException) { return (OwnSerial(phone.Serial), phone with { State = PhoneState.Offline }); }

        var known = new Dictionary<string, string>();
        foreach (string line in Text.Lines(answer.Output))
            if (line.IndexOf('=') is > 0 and int at) known.TryAdd(line[..at], line[(at + 1)..].Trim());
        string Known(string name) => known.GetValueOrDefault(name, "");

        int.TryParse(Known("ro.build.version.sdk"), NumberStyles.None, CultureInfo.InvariantCulture, out int sdk);
        PhoneState state = sdk == 0 ? PhoneState.Offline
            : sdk < 29 ? PhoneState.TooOld
            : !Known("ro.product.cpu.abilist").Split(',').Contains("arm64-v8a") ? PhoneState.Not64Bit
            : PhoneState.Ready;
        string id = Known("ro.serialno");
        return (id.Length > 0 ? id : OwnSerial(phone.Serial), phone with
        {
            Model = ModelName(Known("ro.product.marketname"), Known("ro.product.manufacturer"), Known("ro.product.model"), phone.Model),
            AndroidVersion = Known("ro.build.version.release"),
            FreeBytes = Free(answer.Output) ?? -1,
            State = state,
        });
    }

    static long? Free(string df) => FreeBlocks().Match(df) is { Success: true } m && long.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out long blocks) ? blocks * 1024 : null;

    static string ModelName(string market, string maker, string model, string fallback)
    {
        if (market.Length > 0) return market;
        if (model.Length == 0) return fallback;
        if (maker.Length == 0 || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) return model;
        return char.ToUpperInvariant(maker[0]) + maker[1..] + " " + model;
    }

    /// <summary>Connects to the phone that was just paired, in case adb sees it on the network but doesn't do so by itself.</summary>
    static async Task<bool> ConnectPaired(IAdb adb, string host, CancellationToken cancel)
    {
        AdbAnswer seen = await adb.Run(new[] { "mdns", "services" }, TimeSpan.FromSeconds(10), cancel);
        foreach (string address in Text.Lines(seen.Output).Where(l => l.Contains("_adb-tls-connect")).Select(l => l.TrimEnd().Split(' ', '\t')[^1]).Distinct())
            if (AddressAndPort().Match(address) is { Success: true } m && m.Groups[1].Value == host && IsConnected(await Connect(adb, address, cancel))) return true;
        return false;
    }

    static Task<AdbAnswer> Connect(IAdb adb, string address, CancellationToken cancel) => adb.Run(new[] { "connect", address }, TimeSpan.FromSeconds(12), cancel);

    /// <summary>adb calls it a success either way; only the words tell.</summary>
    static bool IsConnected(AdbAnswer answer) =>
        answer.Output.Contains("connected to", StringComparison.OrdinalIgnoreCase) && !answer.Output.Contains("failed", StringComparison.OrdinalIgnoreCase);
}
