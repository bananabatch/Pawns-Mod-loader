// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>
/// Finds adb or gets it from Google. adb has a background part that all programs on a computer share, and an adb of
/// another version stops the running one to start its own. That would cut off whatever the player has open next to us, so
/// an adb that fits the running background part is looked for first, and the background part is never stopped.
/// </summary>
sealed partial class AdbTool(string cache) : IAdbSource
{
    /// <summary>Opens a download: the bytes, and how many there are if the site says so.</summary>
    internal Func<string, CancellationToken, Task<(Stream Bytes, long? Length)>> Fetch = FromTheWeb;
    internal Func<string, bool> Trusted = Remembered(Signature.IsGoogles);
    internal Func<IEnumerable<string>> Running = RunningPrograms;
    internal int Port = int.TryParse(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"), out int port) && port is > 0 and < 65536 ? port : 5037;

    static string SystemName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
    static string FileName => OperatingSystem.IsWindows() ? "adb.exe" : "adb";
    string Folder => Path.Combine(cache, "platform-tools");
    string Own => Path.Combine(Folder, FileName);

    public bool Here => File.Exists(Own) || Running().Any(Trusted);

    /// <summary>The adb that fitted last time, so not every question to the phone starts with this search.</summary>
    (AdbProgram Adb, int Version)? last;

    public async Task<IAdb> Open(CancellationToken cancel)
    {
        int? server = await ServerVersion(cancel);
        if (server != null)
        {
            if (last is { } known && known.Version == server) return known.Adb;
            foreach (string path in (File.Exists(Own) ? new[] { Own } : Array.Empty<string>()).Concat(Running()).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Trusted(path) && await Version(path, cancel) == server)
                {
                    last = (new AdbProgram(path), server.Value);
                    return last.Value.Adb;
                }
            if (File.Exists(Own) && Trusted(Own))
                throw new PhoneException("Another program on this computer is already talking to phones, with an adb that is too old or too new to share.",
                    "Close programs that work with phones, such as Android Studio or a screen mirroring app, then try again. If nothing is open, restart the computer.");
        }
        if (!File.Exists(Own)) throw Missing();
        if (!Trusted(Own))
        {
            // Gone, so that the next try gets a fresh one.
            RemoveFolder(Folder);
            throw new PhoneException("The adb on this computer is damaged or was not made by Google, so it was not used.", "Try again. It is then downloaded from Google once more.");
        }
        var adb = new AdbProgram(Own);
        await adb.StartServer(cancel);
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10);)
        {
            if (await ServerVersion(cancel) is int started)
            {
                last = (adb, started);
                return adb;
            }
            await Task.Delay(250, cancel);
        }
        throw new PhoneException("adb, the tool that talks to the phone, did not start.", "Try again. If it keeps happening, look whether your virus scanner stopped adb.exe, or restart the computer.");
    }

    internal static PhoneException Missing() =>
        new("The tool that talks to the phone is not here yet.", "Let it be downloaded from Google first. It is about 8 MB.");

    public async Task Get(IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        const string title = "Getting adb from Google";
        if (File.Exists(Own) && Trusted(Own)) return;
        string zip = Path.Combine(cache, "platform-tools.zip.part"), fresh = Folder + ".part";
        try
        {
            Directory.CreateDirectory(cache);
            progress.Report(new PhoneStep(title, 0));
            await Download($"https://dl.google.com/android/repository/platform-tools-latest-{SystemName}.zip", zip, title, progress, cancel);
            RemoveFolder(fresh);
            Unpack(zip, fresh);
            string adb = Path.Combine(fresh, FileName);
            if (!File.Exists(adb)) throw new InvalidDataException("There is no adb in the download.");
            // The two libraries are loaded into adb, so they have to be Google's as well.
            if (Directory.GetFiles(fresh).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll").Any(f => !Trusted(f)))
                throw new PhoneException("The download from Google arrived damaged or was changed on the way, so it was not used.", "Try again later, on another network if you can.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(adb, File.GetUnixFileMode(adb) | UnixFileMode.UserExecute);
            RemoveFolder(Folder);
            await Disk.MoveFolder(fresh, Folder, 10, TimeSpan.FromMilliseconds(300), new RealClock(), cancel);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw e is HttpRequestException or HttpIOException or InvalidDataException
                ? new PhoneException("adb could not be downloaded from Google.", "Check the internet connection and try again.", e)
                : new PhoneException("adb could not be saved on this computer.", "Check that there is some free space on the disk, then try again.", e);
        }
        finally
        {
            try { File.Delete(zip); RemoveFolder(fresh); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    async Task Download(string url, string file, string title, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        const long tooMuch = 100_000_000;
        // Not a limit for the whole download, only for silence.
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            silence.CancelAfter(TimeSpan.FromSeconds(40));
            var (bytes, length) = await Fetch(url, silence.Token);
            await using (bytes)
            await using (var to = File.Create(file))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                for (int n; (n = await bytes.ReadAsync(buffer, silence.Token)) > 0;)
                {
                    silence.CancelAfter(TimeSpan.FromSeconds(40));
                    await to.WriteAsync(buffer.AsMemory(0, n), cancel);
                    if ((done += n) > tooMuch) throw new InvalidDataException("The download is far too big.");
                    progress.Report(new PhoneStep(title, length > 0 ? Math.Min(1, (double)done / length.Value) : null, Text.Size(done)));
                }
                if (length != null && length != done) throw new InvalidDataException("The download stopped early.");
            }
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new HttpRequestException("Google's site stopped answering.", e); }
    }

    /// <summary>Only what adb needs. The names are looked up in a list, so nothing in the zip can pick a place of its own.</summary>
    static void Unpack(string zip, string folder)
    {
        string[] wanted = OperatingSystem.IsWindows()
            ? new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt", "source.properties" }
            : new[] { "adb", "NOTICE.txt", "source.properties" };
        Directory.CreateDirectory(folder);
        using var archive = ZipFile.OpenRead(zip);
        foreach (string name in wanted)
        {
            if (archive.GetEntry("platform-tools/" + name) is not { Length: < 100_000_000 } entry) continue;
            using Stream from = entry.Open();
            using var to = File.Create(Path.Combine(folder, name));
            from.CopyTo(to);
        }
    }

    static async Task<(Stream, long?)> FromTheWeb(string url, CancellationToken cancel)
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        HttpResponseMessage answer = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadAsStreamAsync(cancel), answer.Content.Headers.ContentLength);
    }

    /// <summary>Asks the background part for its version in its own language, because adb itself would stop one that doesn't fit.</summary>
    internal async Task<int?> ServerVersion(CancellationToken cancel)
    {
        // Windows takes two seconds to find out that nobody is there, so the list of open doors is looked at first.
        try { if (!IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == Port)) return null; }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", Port, limit.Token);
            NetworkStream stream = client.GetStream();
            await stream.WriteAsync("000Chost:version"u8.ToArray(), limit.Token);
            var answer = new byte[12];
            await stream.ReadExactlyAsync(answer, limit.Token);
            string text = Encoding.ASCII.GetString(answer);
            return text.StartsWith("OKAY0004") && int.TryParse(text.AsSpan(8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int version) ? version : null;
        }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException)
        {
            cancel.ThrowIfCancellationRequested();
            return null;
        }
    }

    [GeneratedRegex(@"Android Debug Bridge version \d+\.\d+\.(\d+)")] private static partial Regex VersionLine();

    static async Task<int?> Version(string path, CancellationToken cancel)
    {
        AdbAnswer answer = await new AdbProgram(path).Run(new[] { "version" }, TimeSpan.FromSeconds(10), cancel);
        return VersionLine().Match(answer.Output) is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    static IEnumerable<string> RunningPrograms()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcessesByName("adb"))
            using (process)
                // Another user's processes don't tell where they are.
                try { if (process.MainModule?.FileName is { } path) found.Add(path); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        return found;
    }

    /// <summary>Checking takes a moment and is asked for often, so the answer is kept for as long as the file stays the same.</summary>
    static Func<string, bool> Remembered(Func<string, bool> check)
    {
        var known = new Dictionary<(string, long, DateTime), bool>();
        return path =>
        {
            var file = new FileInfo(path);
            if (!file.Exists) return false;
            var key = (file.FullName, file.Length, file.LastWriteTimeUtc);
            lock (known)
            {
                if (!known.TryGetValue(key, out bool good)) known[key] = good = check(path);
                return good;
            }
        };
    }

    static void RemoveFolder(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
