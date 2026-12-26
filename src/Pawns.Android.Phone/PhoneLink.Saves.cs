// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <summary>The player's worlds: a copy on this computer, and a copy from the normal game into the modded one.</summary>
public sealed partial class PhoneLink
{
    /// <summary>Not worth keeping: mods can be downloaded again, the rest the game or its engine makes anew. Our note comes along when a backup is put back.</summary>
    static bool LeftOut(string name) =>
        name.ToLowerInvariant() is var n && (n is "mods" or "logs" or "vulkan" or "installation" || n == LoaderFolder.ToLowerInvariant() || n == Backups.Note.ToLowerInvariant()
            || n.EndsWith("cache") || n.StartsWith("cache") || n.StartsWith("sentr") /* the crash reporter's */
            || n.StartsWith(".write-probe-") || n.StartsWith(".pawns-probe-") || HalfWritten().IsMatch(n));
    [GeneratedRegex(@"\.tmp[0-9a-f]{32}$")] private static partial Regex HalfWritten();

    /// <summary>
    /// The game's own copies of the mods that worlds were saved with. Their paths, with a long key, a mod's name and the
    /// folders in it, are nearly always too long for Windows, so this one is always packed.
    /// </summary>
    const string KeptMods = "world_mods";

    public async Task<string?> BackUp(Phone phone, string package, string folder, bool keep, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        MustBeReady(phone);
        string root = Media + Text.Package(package);
        const string title = "Copying your worlds to this computer";
        if (!await HasFolder(phone, root, cancel)) return null;
        await WaitUntilClosed(phone, new[] { package }, progress, cancel);
        progress.Report(new PhoneStep(title, 0));

        List<PhoneFile> files = await ToKeep(phone, root, cancel);
        if (files.Count == 0) return null;
        long bytes = files.Sum(f => f.Size);

        try
        {
            // A second try, for example because the phone refused the app, needs no copy of its own.
            string made = Backups.Same(folder, files, keep) ?? await Pull();
            string done = Backups.FinalName(made);
            if (made != done)
                try { await Disk.MoveFolder(made, done, 20, TimeSpan.FromMilliseconds(500), clock, cancel); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new PhoneException($"The backup is complete, but another program is still reading it, so its folder keeps the name “{Path.GetFileName(made)}” for now.",
                        "Wait a minute, then try again. Nothing has to be copied a second time.", e);
                }
            progress.Report(new PhoneStep(title, 1, $"{files.Count} files, {Text.Size(bytes)}"));
            return done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PhoneException("The backup could not be saved on this computer.", "Check that there is free space and that the folder can be written to, then try again.", e);
        }

        async Task<string> Pull()
        {
            Directory.CreateDirectory(folder);
            MustFitHere(folder, bytes);
            string half = Backups.NewFolder(folder, keep);
            try
            {
                IAdb adb = await source.Open(cancel);
                long before = 0;
                foreach (var entry in files.GroupBy(f => f.Path.Split('/')[0]))
                {
                    long size = entry.Sum(f => f.Size);
                    void Show(double part) => progress.Report(new PhoneStep(title, bytes == 0 ? 1 : (before + size * part) / bytes, $"{Text.Size((long)(before + size * part))} of {Text.Size(bytes)}"));
                    Show(0);
                    // Slow Wi-Fi and thousands of small files both have to fit in.
                    TimeSpan limit = TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(size / 200_000.0 + entry.Count() * 0.2);
                    if (entry.Key == KeptMods || !entry.All(f => Backups.FitsHere(f, half)))
                    {
                        // What tar adds to each file is about this much. It only moves the bar.
                        double whole = size + entry.Count() * 1800.0;
                        await Pack(adb, phone, root, entry.Key, Backups.NewTar(half, entry.Key, files), limit, arrived => Show(Math.Min(1, arrived / whole)), cancel);
                        before += size;
                        continue;
                    }
                    AdbAnswer answer = await adb.Run(new[] { "-s", phone.Serial, "pull", $"{root}/{entry.Key}", Path.Combine(half, entry.Key) }, limit, cancel,
                        line => { if (Percent().Match(line) is { Success: true } m) Show(Math.Min(1, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0)); });
                    if (answer.ExitCode != 0)
                        throw IsLost(answer) ? Lost(phone, answer) : NotComplete("Check that there is free space on this computer, then try again.", Detail(answer, Serials(phone)));
                    before += size;
                }
                Compare(files, half);
                // The game may have been opened again since the start. The player may remove the app after this, so nothing
                // that was saved meanwhile may be missing.
                if (!(await ToKeep(phone, root, cancel)).ToHashSet().SetEquals(files))
                    throw new PhoneException("Something on the phone changed while it was copied, so the backup was not kept.", CloseAndTryAgain);
                Backups.Complete(half, package);
                return half;
            }
            catch
            {
                try { Directory.Delete(half, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    /// <summary>
    /// All files that belong in a backup. A .tar from an earlier one, put back without unpacking it, is one of them: what is
    /// in it may be nowhere else.
    /// </summary>
    async Task<List<PhoneFile>> ToKeep(Phone phone, string root, CancellationToken cancel)
    {
        ShellAnswer top = await Shell(phone, $"cd {Text.Quote(root)} && {{ for f in * .[!.]*; do [ -e \"$f\" ] && printf '%s\\n' \"$f\"; done; true; }}", Short, cancel);
        if (top.ExitCode != 0) throw NotAllRead();
        return await Files(phone, root, Text.Lines(top.Output).Where(n => !LeftOut(n)), cancel);
    }

    const string CloseAndTryAgain = "Make sure the game is closed on the phone, then try again.";
    static PhoneException NotComplete(string whatToDo, Exception detail) => new("The backup could not be made completely, so it was not kept.", whatToDo, detail);

    /// <summary>
    /// Copies a folder to this computer as one .tar. adb can't write paths that Windows doesn't allow, and in there they
    /// don't matter.
    /// </summary>
    static async Task Pack(IAdb adb, Phone phone, string root, string name, string tar, TimeSpan limit, Action<long> arrived, CancellationToken cancel)
    {
        // What tar complains about would end up in the middle of the archive. adb also doesn't say how tar ended, or that the
        // phone got lost halfway, so here too the last line tells that it is complete. It is cut off again.
        string script = $"cd {Text.Quote(root)} && tar -cf - {Text.Quote(name.StartsWith('-') ? "./" + name : name)} 2>/dev/null{SayEnd}";
        using var file = new FileStream(tar, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        AdbAnswer answer = await adb.Save(new[] { "-s", phone.Serial, "exec-out", script }, file, limit, cancel, arrived);
        var last = new byte[Math.Min(file.Length, 20)];
        file.Seek(-last.Length, SeekOrigin.End);
        file.ReadExactly(last);
        Match end = End().Match(Encoding.Latin1.GetString(last));
        if (!end.Success) throw Lost(phone, answer);
        if (end.Groups[1].Value != "0") throw NotComplete(CloseAndTryAgain, new InvalidOperationException($"tar on the phone ended with {end.Groups[1].Value}"));
        file.SetLength(file.Length - last.Length + end.Index);
    }

    static void MustFitHere(string folder, long bytes)
    {
        long free;
        try { free = new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; } // a folder on another computer doesn't tell
        if (free < bytes + 50_000_000)
            throw new PhoneException($"There is not enough free space on this computer for the backup. It needs {Text.Size(bytes + 50_000_000)}.", "Free up some space, then try again.");
    }

    static void Compare(List<PhoneFile> files, string folder)
    {
        List<PhoneFile> here;
        try { here = Backups.FilesIn(folder, files); }
        catch (InvalidDataException e) { throw NotComplete(CloseAndTryAgain, e); }
        HashSet<(string, long)> sizes = here.Select(f => (f.Path, f.Size)).ToHashSet();
        int wrong = 0;
        foreach (PhoneFile file in files)
        {
            if (!sizes.Contains((file.Path, file.Size))) { wrong++; continue; }
            // The game sorts worlds by the time they were last played. What is packed has its time already.
            if (Backups.CopyOf(file, folder) is not { Exists: true } copy) continue;
            try { copy.LastWriteTimeUtc = DateTimeOffset.FromUnixTimeSeconds(file.Time).UtcDateTime; } catch (Exception e) when (e is ArgumentException or IOException) { }
        }
        int extra = here.Count - (files.Count - wrong);
        if (wrong > 0 || extra > 0)
            throw new PhoneException($"The backup is not the same as what is on the phone ({wrong} of {files.Count} files are missing or have another size), so it was not kept.", CloseAndTryAgain);
    }

    /// <summary>
    /// Copies one file or folder on the phone, under a name of our own first: with the cable pulled out halfway, half a
    /// world must not look like a whole one, because the next try would skip it. Sizes are compared before it gets its real
    /// name, and what is there already is never touched. -p keeps the times, which the game sorts by;
    /// a phone that can't do that still copies.
    /// </summary>
    static readonly string CopyOne = """
        n() { if [ -d "$1" ]; then (cd "$1" && find . -type f -exec stat -c '%s %n' {} + | sort | cksum); else stat -c %s "$1"; fi; }
        c() { a="$s/$2"; b="$t/$2"; h="$b.pawns-half"
        if [ -e "$b" ]; then echo "has $1"; return; fi
        mkdir -p "${b%/*}" && rm -rf "$h" && { cp -Rp "$a" "$h" || { rm -rf "$h"; cp -R "$a" "$h"; }; } && [ "$(n "$a")" = "$(n "$h")" ] && [ ! -e "$b" ] && mv "$h" "$b" && echo "ok $1" && return
        rm -rf "$h"; echo "bad $1"; }

        """.Replace("\r", ""); // however this file was checked out, the phone's shell only knows the short line end

    [GeneratedRegex("""^\s*\{[^{}\[\]]*?"name"\s*:\s*("(?:[^"\\]|\\.)*")""")] private static partial Regex NameInWorld();

    public async Task<(int Copied, int Skipped)> CopyWorlds(Phone phone, string fromPackage, string toPackage, IProgress<PhoneStep> progress, CancellationToken cancel)
    {
        MustBeReady(phone);
        string from = Media + Text.Package(fromPackage), to = Media + Text.Package(toPackage);
        if (from == to) throw new ArgumentException("Both are the same app.", nameof(toPackage));
        const string title = "Copying your worlds and craft";
        if (!await HasFolder(phone, from, cancel)) return (0, 0);
        // The app has to make this folder itself; Android may not let it write to one that somebody else made.
        if (!await HasFolder(phone, to, cancel)) throw new PhoneException("The modded game has not been started on this phone yet.", "Start it once, wait for the main menu, close it, then try again.");
        await WaitUntilClosed(phone, new[] { fromPackage, toPackage }, progress, cancel);

        progress.Report(new PhoneStep(title, null, "Looking for worlds"));
        List<PhoneFile> files = await Files(phone, from, Worlds.Folders, cancel);
        IEnumerable<string> there = (await Files(phone, to, Worlds.Folders, cancel)).Select(f => f.Path);
        Worlds.Plan plan = Worlds.Make(files.Select(f => (f.Path, f.Size)), there, await Names(phone, from, files, cancel));
        if (plan.Main.Count == 0) return (0, plan.Skipped);
        await MustFit(phone, plan.Bytes, cancel);

        long done = 0;
        var failed = new HashSet<string>();
        void Show() => progress.Report(new PhoneStep(title, plan.Bytes == 0 ? null : Math.Min(1, (double)done / plan.Bytes), $"{Text.Size(done)} of {Text.Size(plan.Bytes)}"));
        async Task<int> Copy(IReadOnlyList<Worlds.Piece> pieces)
        {
            int copied = 0;
            string head = $"s={Text.Quote(from)}; t={Text.Quote(to)}\n{CopyOne}";
            for (int next = 0; next < pieces.Count;)
            {
                // As many as fit in one line, but not so many that nothing moves on the screen for long.
                var script = new StringBuilder(head);
                int first = next;
                long bytes = 0;
                int count = 0;
                do
                {
                    script.Append(CultureInfo.InvariantCulture, $"c {next} {Text.Quote(pieces[next].Path)}\n");
                    bytes += pieces[next].Bytes;
                    count += pieces[next].Files;
                    next++;
                } while (next < pieces.Count && script.Length < 3000 && bytes < 100_000_000 && count < 1000);
                Show();
                ShellAnswer answer = await Shell(phone, script + "true", TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(bytes / 5_000_000.0 + count * 0.1), cancel);
                HashSet<string> said = Text.Lines(answer.Output).Select(l => l.Trim()).ToHashSet();
                for (int i = first; i < next; i++)
                {
                    if (said.Contains($"ok {i}")) copied++;
                    else if (!said.Contains($"has {i}")) failed.Add(pieces[i].For ?? pieces[i].Path);
                }
                done += bytes;
            }
            return copied;
        }
        await Copy(plan.Companions);
        // Without what belongs to it a world waits for the next try. Mods kept with worlds can belong to any of them.
        bool modMissing = failed.Any(f => f.StartsWith("world_mods/"));
        List<Worlds.Piece> main = plan.Main.Where(p => !failed.Contains(p.Path) && !(modMissing && p.Path.StartsWith("saves/"))).ToList();
        int total = await Copy(main);
        if (failed.Count > 0)
            throw new PhoneException($"{total} of {plan.Main.Count} worlds and craft were copied, the others could not be.",
                "Nothing that was there before was changed. Check that the phone has free space, then try again. It goes on with the ones that are missing.");
        done = plan.Bytes;
        Show();
        return (total, plan.Skipped);
    }

    /// <summary>The names as the worlds have them inside. Only the first few hundred letters of each file are read.</summary>
    async Task<Dictionary<string, string>> Names(Phone phone, string root, List<PhoneFile> files, CancellationToken cancel)
    {
        var names = new Dictionary<string, string>();
        List<string> worlds = files.Select(f => f.Path).Where(p => p.StartsWith("saves/") && p.IndexOf('/', 6) < 0 && p.EndsWith(".json")).ToList();
        foreach (List<string> batch in Batches(worlds.Select(w => Text.Quote("./" + w))))
        {
            ShellAnswer answer = await Shell(phone, $"cd {Text.Quote(root)} && for f in {string.Join(' ', batch)}; do printf '\\n@file %s\\n' \"$f\"; head -c 600 \"$f\"; done; true", Long, cancel);
            foreach (string part in answer.Output.Split("\n@file ./").Skip(1))
            {
                int end = part.IndexOf('\n');
                if (end < 0 || NameInWorld().Match(part[(end + 1)..].TrimStart('\uFEFF')) is not { Success: true } m) continue;
                try { names[part[..end].TrimEnd('\r')] = JsonSerializer.Deserialize<string>(m.Groups[1].Value)!; } catch (JsonException) { }
            }
        }
        return names;
    }
}
