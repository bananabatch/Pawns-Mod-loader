// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>One zip with what is needed to find out why the game or a mod doesn't work on a phone.</summary>
public sealed partial class PhoneLink
{
    const int MostText = 3_000_000;

    [GeneratedRegex(@"\b(?:userId|appId)=(\d+)")] private static partial Regex AppNumber();

    public async Task SaveReport(Phone phone, string package, string zip, CancellationToken cancel)
    {
        MustBeReady(phone);
        Text.Package(package);
        InstalledApp? installed = await Installed(phone, package, null, cancel);
        ShellAnswer serial = await Shell(phone, "getprop ro.serialno", Short, cancel);
        List<string> hide = Serials(phone).Append(serial.Output.Trim()).ToList();

        var files = new List<(string Name, string Text)>();
        foreach (string name in new[] { "loader.log", "loader.log.previous", "status.json" })
        {
            ShellAnswer file = await Shell(phone, $"tail -c {MostText} {Text.Quote($"{Media}{package}/{LoaderFolder}/{name}")} 2>/dev/null", TimeSpan.FromMinutes(1), cancel);
            if (file.ExitCode == 0) files.Add((name, file.Output));
        }
        string? log = await GameLog(phone, package, cancel);
        if (log != null) files.Add(("phone.log", log.Length > MostText ? log[^MostText..] : log));

        long free = await FreeSpace(phone, cancel);
        files.Insert(0, ("about.txt", $"""
            Made:       {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC
            Phone:      {phone.Model}, Android {phone.AndroidVersion}
            Free space: {(free < 0 ? "not known" : Text.Size(free))}
            App:        {(installed == null ? "not installed" : installed.OnlyData ? $"removed, but the data of {installed.Version} was kept" : installed.Version)}
            Missing:    {string.Join(", ", new[] { "loader.log", "status.json", "phone.log" }.Except(files.Select(f => f.Name)).DefaultIfEmpty("nothing"))}

            Serial numbers and addresses were taken out.
            """));

        string half = zip + ".part";
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(zip)) is { } folder) Directory.CreateDirectory(folder);
            using (var archive = new ZipArchive(File.Create(half), ZipArchiveMode.Create))
                foreach (var (name, text) in files)
                {
                    using var to = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                    to.Write(Text.WithoutPrivate(text, hide));
                }
            File.Move(half, zip, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(half); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            throw new PhoneException("The report could not be saved on this computer.", "Pick another folder, or close the program that has the file open.", e);
        }
    }

    /// <summary>
    /// The phone's log holds lines of every app, so it is only asked for the game's: by the app's own number, which also
    /// covers a game that crashed, or on phones that don't know that yet by the running process. Null when neither works.
    /// </summary>
    async Task<string?> GameLog(Phone phone, string package, CancellationToken cancel)
    {
        ShellAnswer about = await Shell(phone, $"dumpsys package {package} | grep -E '^ *(userId|appId)='", Short, cancel);
        if (AppNumber().Match(about.Output) is { Success: true } m)
        {
            ShellAnswer log = await Shell(phone, $"logcat -d -v threadtime --uid={m.Groups[1].Value} 2>/dev/null", Long, cancel);
            if (log.ExitCode == 0) return log.Output;
        }
        string[] pids = (await Shell(phone, $"pidof {package}", Short, cancel)).Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var all = new StringBuilder();
        foreach (string pid in pids.Where(p => p.All(char.IsAsciiDigit)))
        {
            ShellAnswer log = await Shell(phone, $"logcat -d -v threadtime --pid={pid} 2>/dev/null", Long, cancel);
            if (log.ExitCode == 0) all.Append(log.Output).Append('\n');
        }
        return all.Length > 0 ? all.ToString() : null;
    }
}
