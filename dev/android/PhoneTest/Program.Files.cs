// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Phone;

namespace PhoneTest;

static partial class Program
{
    static readonly DateTime Older = new(2026, 11, 3, 10, 20, 30, DateTimeKind.Utc);

    static async Task BackingUp()
    {
        var phone = new FolderPhone(Path.Combine(Work, "phone 1"));
        string folder = Path.Combine(Work, "back ups");
        await Try("nothing to back up", phone, async link =>
        {
            Is("no folder", await link.BackUp(Ready, Modded, folder, false, new Steps(), default) == null);
            phone.Write(Modded, "PawnsModLoader/status.json", "{}");
            Is("only what is left out", await link.BackUp(Ready, Modded, folder, false, new Steps(), default) == null);
            Is("no empty folder is made", !Directory.Exists(folder));
        });

        string[] kept = { "saves/It's $HOME & \u00e9toile.json", "saves/-r.json", "settings.json", "manual_saves/.worlds/ab/one.json", "world_mods/ff/content/a.b/1.0/mod.json", "a.mod.settings.json", ".nomedia" };
        string[] leftOut = { "mods/a.b/mod.json", "PawnsModLoader/loader.log", "shader_cache/x", "thumbnail_cache/x.bin", "logs/godot.log", "vulkan/p", ".write-probe-77", "settings.json.tmp" + new string('a', 32) };
        foreach (string path in kept) phone.Write(Modded, path, "text of " + path, Older);
        foreach (string path in leftOut) phone.Write(Modded, path, "x");
        await Try("back up", phone, async link =>
        {
            var steps = new Steps();
            string? done = await link.BackUp(Ready, Modded, folder, false, steps, default);
            Is("named after the time", done != null && Regex.IsMatch(Path.GetFileName(done), @"^\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d$"), done);
            Dictionary<string, string> there = InBackup(done!);
            foreach (string path in kept) Same("kept: " + path, "text of " + path, there.GetValueOrDefault(path));
            Same("nothing else but the note", kept.Length + 1, there.Count);
            Is("only the mods kept with worlds are packed", Directory.GetFiles(done!, "*.tar", SearchOption.AllDirectories) is [var tar] && tar == Path.Combine(done!, "world_mods.tar") && !Directory.Exists(Path.Combine(done!, "world_mods")));
            Is("the note is for players", File.ReadAllText(Path.Combine(done!, "Read this before you share the backup.txt")) is var note && note.Contains("community_identity.json") && note.Contains(@"Android\media\" + Modded) && note.Contains("world_mods.tar"));
            Is("its time is kept", File.GetLastWriteTimeUtc(Path.Combine(done!, kept[0])) == Older, File.GetLastWriteTimeUtc(Path.Combine(done!, kept[0])));
            Is("ends at the full amount", steps.All[^1].Fraction == 1);
            Is("the worlds in it", Backups.WorldsIn(done!).Order().SequenceEqual(new[] { "-r", "It's $HOME & \u00e9toile" }), string.Join(" | ", Backups.WorldsIn(done!)));

            phone.Write(Modded, "Read this before you share the backup.txt", "from a backup that was put back");
            Same("nothing changed, so it is used again", done, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
            string? forGood = await link.BackUp(Ready, Modded, folder, true, new Steps(), default);
            Is("one to keep gets its own", forGood != done && forGood!.EndsWith(" (kept)"), forGood);
            Same("and is used again as well", forGood, await link.BackUp(Ready, Modded, folder, true, new Steps(), default));
            phone.Write(Modded, "settings.json", "text of settings.json", Older.AddSeconds(1));
            Is("a new time counts as a change", await link.BackUp(Ready, Modded, folder, true, new Steps(), default) != forGood);
            phone.Write(Modded, "settings.json", "text of settings.json", Older);
        });
        await Forgetting();
        int before = Directory.GetDirectories(folder).Length;
        phone.PullFails = from => from.EndsWith("/manual_saves");
        await Try("one folder can't be copied", phone, async link =>
        {
            phone.Write(Modded, "settings.json", "changed");
            await Fails("said", () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), "could not be made completely");
            Same("nothing half is left", before, Directory.GetDirectories(folder).Length);
        });
        phone.PullFails = _ => false;
        // Sizes that don't fit what arrives: a file that was still being written.
        phone.Extra = "stat() { command stat \"$@\" | sed 's/^\\([0-9]*\\) \\(.*settings.json\\)$/1\\1 \\2/'; }; find() { command find \"$1\" -type f | while read -r f; do stat -c '%s %Y %n' \"$f\"; done; }";
        await Try("another size", phone, async link =>
        {
            await Fails("said", () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), "not the same as what is on the phone (2 of 7");
            Same("nothing half is left", before, Directory.GetDirectories(folder).Length);
        });
        phone.Extra = "";
        phone.Running = Modded;
        await Try("game open", phone, link => Fails("said", () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), "still open"));
        phone.Running = "";

        // Restarted and not unlocked yet: adb answers, but there is no storage.
        string storage = Path.Combine(phone.Root, "sdcard");
        Directory.Move(storage, storage + " away");
        await Try("locked after a restart", phone, async link =>
        {
            await Fails("back up", () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), "storage can't be read yet", "Unlock");
            await Fails("copy worlds", () => link.CopyWorlds(Ready, Normal, Modded, new Steps(), default), "storage can't be read yet", "Unlock");
        });
        Directory.Move(storage + " away", storage);

        if (OperatingSystem.IsWindows()) await HeldFolder(phone);
    }

    /// <summary>What is in a backup, with what is in its .tar files as if they had been unpacked.</summary>
    static Dictionary<string, string> InBackup(string backup)
    {
        var files = new Dictionary<string, string>();
        foreach (string file in Directory.GetFiles(backup, "*", SearchOption.AllDirectories))
        {
            if (!file.EndsWith(".tar")) files.Add(Path.GetRelativePath(backup, file).Replace('\\', '/'), File.ReadAllText(file));
            else foreach (var (path, text) in InTar(file)) files.Add(path, text);
        }
        return files;
    }

    static Dictionary<string, string> InTar(string file)
    {
        var files = new Dictionary<string, string>();
        using var tar = new TarReader(File.OpenRead(file));
        while (tar.GetNextEntry() is { } entry)
            if (entry.EntryType != TarEntryType.Directory) files.Add(entry.Name.StartsWith("./") ? entry.Name[2..] : entry.Name, entry.DataStream is { } data ? new StreamReader(data).ReadToEnd() : "");
        return files;
    }

    /// <summary>Folders whose paths are too long for adb on Windows.</summary>
    static async Task Packing()
    {
        var phone = new FolderPhone(Path.Combine(Work, "phone 5"));
        string folder = Path.Combine(Work, "packed"), mods = Path.Combine(phone.Folder(Modded), "world_mods");
        string mod = $"world_mods/{new string('c', 64)}/content/some.author.some-mod/1.10.0/parts/a part with quite a long name, as mods have them/";
        string picture = mod + "and a picture whose name is not short either, seen from the side \u00e9\u4e16.png";
        Is("this one is too long", Path.Combine(folder, "2026-12-25 10.00.00 (not finished)", picture).Length > 260);
        var texts = new Dictionary<string, string>
        {
            ["saves/World.json"] = "a world", ["settings.json"] = "{}", ["world_mods/x/one block.txt"] = new string('b', 512), ["world_mods/x/empty.txt"] = "",
            [picture] = new string('p', 70_001), [mod + "part.json"] = "It's $HOME",
        };
        foreach (var (path, text) in texts) phone.Write(Modded, path, text, Older);
        string[] Backed() => Directory.Exists(folder) ? Directory.GetDirectories(folder) : Array.Empty<string>();
        bool AllIn(string backup) => InBackup(backup) is var there && there.Count == texts.Count + 1 && texts.All(t => there.GetValueOrDefault(t.Key) == t.Value);

        // Everything that can go wrong first, so that nothing is there yet which could be used again.
        async Task Wrong(string name, string message, string todo, string extra = "", Func<byte[], Stream, AdbAnswer>? packs = null)
        {
            (phone.Extra, phone.Packs) = (extra, packs);
            await Try(name, phone, async link =>
            {
                await Fails(name, () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), message, todo);
                Same(name + ": nothing half is left", 0, Backed().Length);
            });
            (phone.Extra, phone.Packs) = ("", null);
        }
        var nothing = new AdbAnswer(0, "", "");
        await Wrong("the cable is pulled out halfway", "connection to the phone was lost", "cable", packs: (all, to) => { to.Write(all, 0, all.Length / 2); return nothing; });
        await Wrong("only the last line is missing", "connection to the phone was lost", "cable", packs: (all, to) => { to.Write(all, 0, all.Length - 8); return nothing; });
        await Wrong("the phone is gone", "connection to the phone was lost", "cable", packs: (_, _) => new AdbAnswer(1, "", "adb.exe: device 'SERIAL123' not found"));
        await Wrong("the phone wants to be asked again", "has not allowed this computer", "tap Allow", packs: (_, _) => new AdbAnswer(1, "", "error: device unauthorized."));
        await Wrong("the phone is too slow", "took too long", "Unlock", packs: (all, to) => { to.Write(all, 0, 5000); return new AdbAnswer(-1, "", "", true); });
        await Wrong("the disk is full", "could not be saved on this computer", "free space", packs: (all, to) => { to.Write(all, 0, 5000); throw new IOException("There is not enough space on the disk."); });
        await Wrong("the archive is damaged", "could not be made completely", "game is closed", packs: (all, to) => { all.AsSpan(512, 512).Fill((byte)'x'); to.Write(all); return nothing; });
        // The last bytes that are not zero belong to the last file. Without some of them its size in the archive is still right.
        static int End(byte[] all, int line) => all.AsSpan(0, line).LastIndexOfAnyExcept((byte)0) / 512 * 512 + 512;
        static int LastLine(byte[] all) => all.AsSpan().LastIndexOf("\n@end"u8);
        await Wrong("the last file in it is cut", "could not be made completely", "game is closed", packs: (all, to) => { int line = LastLine(all); to.Write(all, 0, End(all, line) - 100); to.Write(all, line, all.Length - line); return nothing; });
        await Wrong("a message got into the last file", "could not be made completely", "game is closed", packs: (all, to) => { int at = End(all, LastLine(all)) - 100; to.Write(all, 0, at); to.Write("tar: a message\n"u8); to.Write(all, at, all.Length - at); return nothing; });
        await Wrong("a world was saved after its folder was copied", "changed while it was copied", "game is closed", packs: (all, to) => { to.Write(all); phone.Write(Modded, "saves/World.json", "played on"); return nothing; });
        phone.Write(Modded, "saves/World.json", "a world", Older);
        await Wrong("a folder can't be read", "could not all be read", "Unlock", "find() { case \"$1\" in ./saves) echo 'Permission denied' >&2; return 1;; *) command find \"$@\";; esac; }");
        await Wrong("the storage goes away", "could not all be read", "Unlock", "cd() { return 1; }");
        await Wrong("tar can't read something", "could not be made completely", "game is closed", "tar() { command tar \"$@\"; return 1; }");
        await Wrong("there is no tar", "could not be made completely", "game is closed", "tar() { return 127; }");
        await Wrong("a file is missing in it", "not the same as what is on the phone (1 of 6", "game is closed", "tar() { command tar --exclude='*.png' \"$@\"; }");
        await Wrong("a file too many is in it", "not the same as what is on the phone (0 of 6", "game is closed", "tar() { command tar \"$@\" settings.json; }");
        await Wrong("a file grew before it was packed", "not the same as what is on the phone (1 of 6", "game is closed", "tar() { echo more >> 'world_mods/x/empty.txt'; command tar \"$@\"; }");
        phone.Write(Modded, "world_mods/x/empty.txt", "", Older);
        using (var stop = new CancellationTokenSource())
        {
            phone.Packs = (all, to) => { to.Write(all, 0, 5000); stop.Cancel(); throw new OperationCanceledException(stop.Token); };
            await Try("stopped by the player", phone, async link =>
            {
                try { await link.BackUp(Ready, Modded, folder, false, new Steps(), stop.Token); Is("stopped", false); } catch (OperationCanceledException) { good++; }
                Same("stopped: nothing half is left", 0, Backed().Length);
            });
            phone.Packs = null;
        }

        // The tar on a phone ends an archive with two empty blocks, the one on a computer fills it up with more.
        phone.Packs = (all, to) =>
        {
            int line = LastLine(all);
            to.Write(all, 0, End(all, line) + 1024);
            to.Write(all, line, all.Length - line);
            return nothing;
        };
        await Try("an archive as a phone makes it", phone, async link => Is("everything is in it", await link.BackUp(Ready, Modded, folder, false, new Steps(), default) is { } done && AllIn(done)));
        phone.Packs = null;
        Directory.Delete(folder, true);

        await Try("a world with a mod", phone, async link =>
        {
            var steps = new Steps();
            string done = (await link.BackUp(Ready, Modded, folder, false, steps, default))!;
            string tar = Path.Combine(done, "world_mods.tar");
            Is("everything is in it", AllIn(done), string.Join(" | ", InBackup(done).Keys));
            Is("only this folder is packed", File.Exists(tar) && File.Exists(Path.Combine(done, "saves", "World.json")) && Directory.GetFiles(done, "*.tar").Length == 1);
            Is("adb never writes a file of it", !phone.Calls.Any(c => c.Contains("pull") && c[3].Contains("world_mods")));
            Is("our last line isn't in the archive", new FileInfo(tar).Length % 512 == 0 && !Encoding.Latin1.GetString(File.ReadAllBytes(tar)).Contains("@end"));
            Is("the bar moves on and ends full", steps.All.Select(s => s.Fraction).OfType<double>().ToList() is var bar && bar.SequenceEqual(bar.Order()) && bar.Count(f => f is > 0.1 and < 1) > 0 && bar[^1] == 1, string.Join(" ", steps.All.Select(s => s.Fraction)));

            Same("nothing changed, so it is used again", done, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));

            // Put back without unpacking it. It can hold what the new folder doesn't have, so it comes along.
            byte[] packed = File.ReadAllBytes(tar);
            string putBack = Path.Combine(phone.Folder(Modded), "world_mods.tar");
            File.WriteAllBytes(putBack, packed);
            string both = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("one that was put back is in the next backup too", both != done && File.ReadAllBytes(Path.Combine(both, "world_mods.tar")).SequenceEqual(packed) && InTar(Path.Combine(both, "world_mods 2.tar")).Count == 4);
            Same("and that one is used again", both, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
            File.Delete(putBack);
            Directory.Delete(both, true);

            phone.Write(Modded, "world_mods/x/empty.txt", "", Older.AddSeconds(1));
            string next = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("a new time in it counts as a change", next != done && AllIn(next));
            phone.Write(Modded, "world_mods/x/empty.txt", "", Older);
            File.WriteAllText(Path.Combine(next, "world_mods.tar"), "damaged later");
            done = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("a damaged one isn't used again", done != next && AllIn(done));
            next = done;
            using (FileStream cut = File.OpenWrite(Path.Combine(next, "world_mods.tar"))) cut.SetLength(End(packed, packed.Length) - 100);
            done = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("one whose last file is cut isn't either", done != next && AllIn(done));

            // Put back as it is, without unpacking it.
            string away = Path.Combine(phone.Root, "away");
            Directory.Move(mods, away);
            File.WriteAllBytes(putBack, packed);
            File.SetLastWriteTimeUtc(putBack, Older.AddDays(1)); // not the second in which the one on this computer was made
            string alone = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("a .tar that is all there is of it is copied as it is", alone != done && Directory.GetFiles(alone, "*.tar").Length == 1 && File.ReadAllBytes(Path.Combine(alone, "world_mods.tar")).SequenceEqual(packed));
            File.SetLastWriteTimeUtc(putBack, Older);
            alone = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Same("and is used again", alone, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
            Directory.Move(away, mods);
            File.Delete(putBack);

            // The way backups were before anything was packed.
            string old = Path.Combine(folder, "2099-01-01 10.00.00");
            foreach (string path in texts.Keys)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(old, path))!);
                File.Copy(Path.Combine(phone.Folder(Modded), path), Path.Combine(old, path));
            }
            File.WriteAllText(Path.Combine(old, "Read this before you share the backup.txt"), "the note");
            Same("an older one without a .tar is used again", old, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
            File.Delete(Path.Combine(old, picture));
            Is("but not when a file is missing", await link.BackUp(Ready, Modded, folder, false, new Steps(), default) is var fresh && fresh != old && AllIn(fresh!));
        });

        // Long names outside of world_mods. The last one is a file of its own that has no room even with .tar behind it.
        string world = "A world with a very long name " + new string('w', 150), top = "long " + new string('n', 200) + ".json";
        folder = Path.Combine(Work, "packed too");
        texts = new()
        {
            ["saves/World.json"] = "a world", [$"saves/{world}.json"] = "another", [$"saves/{world}.scenario.json"] = "a mission", ["saves/.deep/Hidden.json"] = "no world",
            [$"blueprints/{new string('f', 120)}/{new string('g', 60)}/-craft.json"] = "craft", ["blueprints/two.json"] = "craft 2", ["settings.json"] = "{}", [top] = "long", [$"-r it's/{new string('r', 180)}.txt"] = "no option",
        };
        phone = new FolderPhone(Path.Combine(Work, "phone 6"));
        foreach (var (path, text) in texts) phone.Write(Modded, path, text, Older);
        await Try("other long names", phone, async link =>
        {
            string done = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            string[] here = Directory.GetFileSystemEntries(done).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
            Is("everything is in it", AllIn(done), string.Join(" | ", InBackup(done).Keys));
            Is("what fits is not packed", here.Length == 6 && here.Contains("saves.tar") && here.Contains("blueprints.tar") && here.Contains("settings.json") && here.Contains("-r it's.tar") && here.Count(n => n.EndsWith(".tar")) == 4, string.Join(" | ", here));
            Is("no name here is too long", Directory.GetFileSystemEntries(done).All(f => f.Length <= 240), string.Join(" | ", here));
            Is("the worlds in it", Backups.WorldsIn(done).Order().SequenceEqual(new[] { world, "World" }), string.Join(" | ", Backups.WorldsIn(done)));
            Same("nothing changed, so it is used again", done, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
            string held = Backups.Keep(done);
            Is("it can be kept", held.EndsWith(" (kept)") && AllIn(held));
            Same("and is used again as well", held, await link.BackUp(Ready, Modded, folder, true, new Steps(), default));

            // An app that lost its worlds must not push out the last backup that has them.
            Directory.Move(held, done);
            Directory.Delete(Path.Combine(phone.Folder(Modded), "saves"), true);
            string damaged = "";
            for (int i = 0; i < 5; i++)
            {
                phone.Write(Modded, "settings.json", "start " + i, Older.AddMinutes(i));
                string made = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
                if (i == 0) File.WriteAllText(Path.Combine(damaged = made, "saves.tar"), "nobody can tell which worlds were in it");
                Backups.ForgetOld(folder, made);
            }
            Is("the one with the worlds stays, and one that can't be read", AllIn(done) && Directory.Exists(damaged) && Backed().Length == 5, string.Join(" | ", Backed()));
        });

        // saves.tar was put back without unpacking it, and the game has made a new folder beside it. Its worlds are nowhere else.
        folder = Path.Combine(Work, "put back");
        phone = new FolderPhone(Path.Combine(Work, "phone 7"));
        phone.Write(Modded, $"saves/{world}.json", "an old world", Older);
        await Try("worlds that were put back as a .tar", phone, async link =>
        {
            string first = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!, saves = Path.Combine(phone.Folder(Modded), "saves");
            File.Move(Path.Combine(first, "saves.tar"), saves + ".tar");
            Directory.Delete(first, true);
            Directory.Delete(saves, true);
            string other = world.Replace("very", "really");
            phone.Write(Modded, $"saves/{other}.json", "a new world", Older);
            string done = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("the old and the new ones are in it", InBackup(done) is var there && there.GetValueOrDefault($"saves/{world}.json") == "an old world" && there.GetValueOrDefault($"saves/{other}.json") == "a new world", string.Join(" | ", InBackup(done).Keys));
            Is("all of them count", Backups.WorldsIn(done).Order().SequenceEqual(new[] { other, world }.Order()), string.Join(" | ", Backups.WorldsIn(done)));

            // Putting it back stopped halfway.
            File.WriteAllText(saves + ".tar", "half an archive");
            string half = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("one that can't be read doesn't hide the others", Backups.WorldsIn(half).SequenceEqual(new[] { other }), string.Join(" | ", Backups.WorldsIn(half)));
        });

        // A file manager on the phone allows names that Windows doesn't.
        foreach (string path in new[] { "blueprints/Ships etc./one.json", "blueprints/Ships /one.json", "saves/World.json.", "saves/Con.json", "saves/a:b", "saves/a\\b", "music/con/a" })
            Is("doesn't fit on Windows: " + path, !Backups.FitsHere(new(path, 1, 1), folder));
        foreach (string path in new[] { "saves/.deep/World..json", "saves/Is this%003A a w\u00f6rld%003F.json", "saves/Console.json", "saves/My con.json", ".nomedia", "-r it's (2) & more, #1.json" })
            Is("fits on Windows: " + path, Backups.FitsHere(new(path, 1, 1), folder));
        // The letters here are those a shell on Windows shows as : and ?.
        if (!OperatingSystem.IsWindows()) return;
        folder = Path.Combine(Work, "odd names");
        phone = new FolderPhone(Path.Combine(Work, "phone 8"));
        foreach (string path in new[] { "music/Is this\uF03A a song\uF03F.txt", "what\uF03F/a.txt", "saves/World.json" }) phone.Write(Modded, path, "text of " + path, Older);
        await Try("names Windows doesn't allow", phone, async link =>
        {
            string done = (await link.BackUp(Ready, Modded, folder, false, new Steps(), default))!;
            Is("everything is in it", new[] { "music/Is this: a song?.txt", "what?/a.txt", "saves/World.json" }.All(InBackup(done).ContainsKey), string.Join(" | ", InBackup(done).Keys));
            Is("what fits is not packed", File.Exists(Path.Combine(done, "saves", "World.json")) && File.Exists(Path.Combine(done, "what_.tar")) && Directory.GetFiles(done, "*.tar").Length == 2);
            Same("nothing changed, so it is used again", done, await link.BackUp(Ready, Modded, folder, false, new Steps(), default));
        });
    }

    /// <summary>Which backups go after an update that went well.</summary>
    static async Task Forgetting()
    {
        string folder = Path.Combine(Work, "old ones");
        string Made(string name, params string[] worlds)
        {
            string path = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            foreach (string world in worlds.Append("settings"))
            {
                string file = Path.Combine(path, world == "settings" ? "settings.json" : $"saves/{world}.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "text");
            }
            return path;
        }
        string[] Left() => Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal).ToArray();

        // The last copy of three worlds, then an app that was made anew.
        Made("2026-01-01 10.00.00", "One", "Two", "Three");
        Made("2026-01-02 10.00.00", "One", "Two", "Three");
        Made("2026-01-03 10.00.00", "One", "Two");
        Made("2026-01-03 11.00.00 (kept)");
        for (int i = 4; i < 8; i++) Backups.ForgetOld(folder, Made($"2026-01-0{i} 10.00.00", i == 7 ? new[] { "two" } : Array.Empty<string>()));
        Is("a world is never lost with an old backup", Left().SequenceEqual(new[]
            { "2026-01-02 10.00.00", "2026-01-03 10.00.00", "2026-01-03 11.00.00 (kept)", "2026-01-05 10.00.00", "2026-01-06 10.00.00", "2026-01-07 10.00.00" }), string.Join(" | ", Left()));

        Directory.Delete(folder, true);
        Made("my own");
        Made("2026-01-01 10.00.00 before the big trip", "One");
        Made("2026-01-01 10.00.00 (not finished)", "One");
        File.WriteAllText(Path.Combine(Made("2026-01-02 10.00.00 (not finished)", "Two"), "Read this before you share the backup.txt"), "complete, but its folder was held");
        for (int i = 3; i < 7; i++) Made($"2027-01-0{i} 10.00.00", "One");
        Backups.ForgetOld(folder, Made("2026-06-01 10.00.00", "One"));
        Is("the player's own, a complete one without its name and the one just made stay", Left().SequenceEqual(new[]
            { "2026-01-01 10.00.00 before the big trip", "2026-01-02 10.00.00 (not finished)", "2026-06-01 10.00.00", "2027-01-04 10.00.00", "2027-01-05 10.00.00", "2027-01-06 10.00.00", "my own" }), string.Join(" | ", Left()));
        Backups.ForgetOld(Path.Combine(Work, "never made"), "");
        string held = Path.Combine(folder, "2027-01-06 10.00.00");
        Is("one can be marked as kept later", Backups.Keep(held) == held + " (kept)" && Backups.IsKept(held + " (kept)") && Directory.Exists(held + " (kept)") && !Directory.Exists(held));
        Same("only once", held + " (kept)", Backups.Keep(held + " (kept)"));
        Same("and stays as it is when that doesn't work", held, Backups.Keep(held));

        // The same with real backups of an app that lost its worlds.
        var phone = new FolderPhone(Path.Combine(Work, "phone 0"));
        string real = Path.Combine(Work, "real ones");
        phone.Write(Modded, "saves/Mine.json", "a world");
        await Try("back up, then an empty app", phone, async link =>
        {
            string first = (await link.BackUp(Ready, Modded, real, false, new Steps(), default))!;
            File.Delete(Path.Combine(phone.Folder(Modded), "saves", "Mine.json"));
            for (int i = 0; i < 4; i++)
            {
                phone.Write(Modded, "settings.json", "start " + i, Older.AddMinutes(i));
                Backups.ForgetOld(real, (await link.BackUp(Ready, Modded, real, false, new Steps(), default))!);
            }
            Is("the first is still there", File.Exists(Path.Combine(first, "saves", "Mine.json")));
            Same("with the last three", 4, Directory.GetDirectories(real).Length);
        });
    }

    /// <summary>A virus scanner or OneDrive that is still reading what was copied. Windows then doesn't rename the folder.</summary>
    static async Task HeldFolder(FolderPhone phone)
    {
        string folder = Path.Combine(Work, "held");
        FileStream? reader = null;
        phone.Pulled = file => reader ??= new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        int waits = 0;
        var clock = new FakeClock();
        var link = new PhoneLink(phone, clock);
        clock.Meanwhile = () => { if (++waits == 5) reader!.Dispose(); };
        string? done = await link.BackUp(Ready, Modded, folder, false, new Steps(), default);
        Is("waits until the folder is free", waits == 5 && done != null && !done.Contains("not finished") && Directory.Exists(done), $"{waits}, {done}");

        Directory.Delete(folder, true);
        reader = null;
        clock.Meanwhile = null;
        int pulls = phone.Calls.Count(c => c.Contains("pull"));
        await Fails("held for good", () => link.BackUp(Ready, Modded, folder, false, new Steps(), default), "is complete, but another program", "Wait a minute");
        Is("the complete backup stays", Directory.GetDirectories(folder) is [var kept] && kept.EndsWith(" (not finished)") && File.Exists(Path.Combine(kept, "settings.json")));
        int again = phone.Calls.Count(c => c.Contains("pull"));
        reader!.Dispose();
        done = await link.BackUp(Ready, Modded, folder, false, new Steps(), default);
        Is("the next try only gives it its name", again > pulls && phone.Calls.Count(c => c.Contains("pull")) == again && Directory.GetDirectories(folder) is [var only] && only == done && !only.Contains("not finished"), done);
        phone.Pulled = _ => { };
        foreach (string broken in phone.Broken) Is("held: rules", false, broken);
    }

    static string World(string name) => $$"""{ "schemaVersion": 109, "name": {{System.Text.Json.JsonSerializer.Serialize(name)}}, "vessels": [ { "name": "not this one" } ] }""";

    static async Task CopyingWorlds()
    {
        var phone = new FolderPhone(Path.Combine(Work, "phone 2"));
        const string plain = "It's a $(touch x) `test` & more", odd = "Is this: a \"world\"? \u00e9", there = "Already there";
        string mod = "world_mods/" + new string('c', 64), staging = "world_mods/.staging-1";
        void World1(string name, string file)
        {
            string key = Worlds.Key(name);
            phone.Write(Normal, $"saves/{file}.json", World(name), Older);
            phone.Write(Normal, $"previews/{file}.png", "picture");
            phone.Write(Normal, $"manual_saves/.worlds/{key}/one.json", "saved by hand", Older);
            phone.Write(Normal, $"manual_saves/.worlds/{key}/.launch/before.json", "before");
            phone.Write(Normal, $"workbench/{key}/draft.json", "draft");
        }
        World1(plain, plain);
        World1(odd, "Is this%003A a %0022world%0022%003F \u00e9");
        World1(there, there);
        phone.Write(Normal, $"saves/{plain}.scenario.json", "{ \"careerSaveName\": 1 }");
        phone.Write(Normal, $"scenario_runs/{Worlds.Key(odd)}.json", "attempt");
        phone.Write(Normal, mod + "/content/a.b/1.0/mod.json", "{}");
        phone.Write(Normal, mod + "/content/a.b/1.0/parts/x y.png", "png");
        phone.Write(Normal, staging + "/x", "x");
        phone.Write(Normal, "blueprints/-rf.json", "craft 1", Older);
        phone.Write(Normal, "blueprints/My folder/two.json", "craft 2");
        phone.Write(Normal, "blueprints/mine.json", "the normal one");
        phone.Write(Normal, "part_groups/abc.json", "group");
        string[] never = { "community_identity.json", "community_identity.recovery-1", "settings.json", "crash.log", "logs/a.log", "mods/a.b/mod.json", "PawnsModLoader/settings.json", "music/library.json", "saves-backup/a.json", "blueprint_backups/a/1.json", "last_launch.json" };
        foreach (string path in never) phone.Write(Normal, path, "private");

        await Try("copy before the first start", phone, link => Fails("said", () => link.CopyWorlds(Ready, Normal, Modded, new Steps(), default), "has not been started"));
        phone.Write(Modded, "PawnsModLoader/status.json", "{}");
        phone.Write(Modded, $"saves/{there}.json", "my modded one");
        phone.Write(Modded, "blueprints/MINE.json", "my modded craft");
        // Left behind when the cable was pulled out last time.
        phone.Write(Modded, "workbench/" + Worlds.Key(plain) + ".pawns-half/draft.json", "half");

        phone.Running = Normal;
        await Try("copy with a game open", phone, async link =>
        {
            var steps = new Steps();
            await Fails("said", () => link.CopyWorlds(Ready, Normal, Modded, steps, default), "still open");
            Is("asks for both", steps.Said("Close both games"));
        });
        phone.Running = "";
        phone.FreeKb = 100;
        await Try("copy to a full phone", phone, link => Fails("said", () => link.CopyWorlds(Ready, Normal, Modded, new Steps(), default), "not enough free space"));
        phone.FreeKb = 50_000_000;

        // The first try can't copy one world's saves.
        phone.Extra = $"cp() {{ case \"$2\" in */{Worlds.Key(odd)}) return 1;; *) command cp \"$@\";; esac; }}";
        await Try("copy with a fault", phone, async link =>
        {
            await Fails("said", () => link.CopyWorlds(Ready, Normal, Modded, new Steps(), default), "4 of 5 worlds and craft were copied", "Nothing that was there before was changed");
            Is("a world without all its parts is not there yet", phone.Read(Modded, "saves/Is this%003A a %0022world%0022%003F \u00e9.json") == null);
            Is("no half ones are left", !Directory.EnumerateFileSystemEntries(phone.Folder(Modded), "*.pawns-half", SearchOption.AllDirectories).Any());
        });
        phone.Extra = "";
        await Try("copy", phone, async link =>
        {
            var steps = new Steps();
            Same("the rest", (1, 6), await link.CopyWorlds(Ready, Normal, Modded, steps, default));
            Is("ends at the full amount", steps.All[^1].Fraction == 1);
            Same("again changes nothing", (0, 7), await link.CopyWorlds(Ready, Normal, Modded, new Steps(), default));
        });
        foreach (string path in Directory.GetFiles(phone.Folder(Normal), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(phone.Folder(Normal), f).Replace('\\', '/')))
        {
            bool stays = never.Contains(path) || path.Contains(there) || path.Contains(Worlds.Key(there)) || path.StartsWith(staging) || path == "blueprints/mine.json";
            Is((stays ? "not copied: " : "copied: ") + path, stays ? phone.Read(Modded, path) != phone.Read(Normal, path) : phone.Read(Modded, path) == phone.Read(Normal, path));
        }
        Same("the world that was there", "my modded one", phone.Read(Modded, $"saves/{there}.json"));
        Same("the craft that was there", "my modded craft", phone.Read(Modded, "blueprints/mine.json"));
        Is("times are kept", File.GetLastWriteTimeUtc(Path.Combine(phone.Folder(Modded), $"saves/{plain}.json")) == Older && File.GetLastWriteTimeUtc(Path.Combine(phone.Folder(Modded), $"manual_saves/.worlds/{Worlds.Key(plain)}/one.json")) == Older);

        // What a file name with a line break in it would do to the list.
        phone.Extra = "find() { command find \"$@\"; echo '12 1700000000 ./blueprints/../community_identity.json'; }";
        await Try("copy with a forged line", phone, async link =>
        {
            Same("nothing new", (0, 7), await link.CopyWorlds(Ready, Normal, Modded, new Steps(), default));
            Is("the identity stays where it is", phone.Read(Modded, "community_identity.json") == null);
        });

        var empty = new FolderPhone(Path.Combine(Work, "phone 3"));
        await Try("no normal game", empty, async link => Same("nothing", (0, 0), await link.CopyWorlds(Ready, Normal, Modded, new Steps(), default)));

        var many = new FolderPhone(Path.Combine(Work, "phone 4"));
        many.Write(Modded, "settings.json", "{}");
        for (int i = 0; i < 45; i++) many.Write(Normal, $"saves/World with quite a long name so that a few don't fit in one line {i}.json", World("World " + i));
        await Try("copy many", many, async link =>
        {
            Same("all", (45, 0), await link.CopyWorlds(Ready, Normal, Modded, new Steps(), default));
            Is("no line for the phone is too long", many.Calls.All(c => c[^1].Length < 4000), many.Calls.Max(c => c[^1].Length));
        });
    }

    static async Task Reports()
    {
        string zip = Path.Combine(Work, "re port", "report.zip");
        FakeAdb Phone() => new FakeAdb().Shell("dumpsys package", Dump("0.8.20", KeyA) + "\n    userId=10321\n").Shell("getprop ro.serialno", "SERIAL123").Shell("df -k", "a 1 1 5000000 5% /data").Shell("pidof", "501 502")
            .Shell("/loader.log'", "[10:00:00.000] INFO booting\r\nSERIAL123").Shell("/loader.log.previous'", "", 1).Shell("/status.json'", "{\"a\":1}");
        FakeAdb adb = Phone().Shell("logcat", "12-25 10:00:00.000 501 501 E DOTNET: from 192.168.1.20");
        await Try("report", adb, async link =>
        {
            Phone wifi = Ready with { Serial = "adb-SERIAL123-xYz._adb-tls-connect._tcp" };
            await link.SaveReport(wifi, Modded, zip, default);
            var files = Read(zip);
            Is("what is in it", files.Keys.Order().SequenceEqual(new[] { "about.txt", "loader.log", "phone.log", "status.json" }), string.Join(", ", files.Keys));
            Is("no serial number or address", !string.Concat(files.Values).Contains("SERIAL") && !string.Concat(files.Values).Contains("192.168"));
            Is("about", files["about.txt"].Contains("Example One, Android 16") && files["about.txt"].Contains("0.8.20") && files["about.txt"].Contains("Missing:    nothing"), files["about.txt"]);
            Is("asked by the app's number", adb.Calls.Any(c => c[^1].Contains("--uid=10321")) && !adb.Calls.Any(c => c[^1].Contains("--pid")));
            await link.SaveReport(wifi, Modded, zip, default); // over the old one
        });
        adb = Phone().Shell("logcat", "", 1).Shell("--pid=502", "second").Shell("--pid=501", "first");
        await Try("report from a phone without --uid", adb, async link =>
        {
            await link.SaveReport(Ready, Modded, zip, default);
            Is("both processes", Read(zip)["phone.log"] is var log && log.Contains("first") && log.Contains("second"));
        });
        adb = Phone().Shell("logcat", "", 1).Shell("pidof", "", 1);
        await Try("report without a log", adb, async link =>
        {
            await link.SaveReport(Ready, Modded, zip, default);
            Is("says so", Read(zip) is var files && !files.ContainsKey("phone.log") && files["about.txt"].Contains("Missing:    phone.log"));
        });

        static Dictionary<string, string> Read(string zip)
        {
            using ZipArchive archive = ZipFile.OpenRead(zip);
            return archive.Entries.ToDictionary(e => e.FullName, e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); });
        }
    }

    /// <summary>This program once more, under adb's name.</summary>
    static string Pretend(string name, int version)
    {
        string folder = Path.GetFullPath(Path.Combine(Work, name));
        Directory.CreateDirectory(folder);
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
        string adb = Path.Combine(folder, OperatingSystem.IsWindows() ? "adb.exe" : "adb");
        File.Move(Path.Combine(folder, OperatingSystem.IsWindows() ? "PhoneTest.exe" : "PhoneTest"), adb, true);
        File.WriteAllText(Path.Combine(folder, "version.txt"), version.ToString());
        return adb;
    }

    static async Task RunningAdb()
    {
        string path = Pretend("pretend adb", 41);
        var adb = new AdbProgram(path);
        TimeSpan minute = TimeSpan.FromMinutes(1);

        string[] words = { "words", "with space", "", "a\"b\\", @"C:\a folder\", "it's", "$HOME `x` %PATH%", "\u00e9\u4e16", "two\nlines" };
        AdbAnswer answer = await adb.Run(words, minute, default);
        Is("words arrive as they are", answer.ExitCode == 3 && answer.Output == string.Concat(words.Select(w => w.Replace("\n", "\\n") + "\n")), answer.Output);

        var clock = Stopwatch.StartNew();
        answer = await adb.Run(new[] { "flood" }, minute, default);
        Is("much on both sides", answer.ExitCode == 0 && answer.Output.Contains("short 19999") && answer.Error.Contains("short 19999"), clock.Elapsed);
        answer = await adb.Run(new[] { "input" }, minute, default);
        Is("nobody types", answer.Output.Contains("read 0"));

        clock.Restart();
        answer = await adb.Run(new[] { "wait" }, TimeSpan.FromSeconds(3), default);
        Is("a time limit", answer.TimedOut && answer.Output.Contains("started") && clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed);
        using (var stop = new CancellationTokenSource(1500))
        {
            clock.Restart();
            try { await adb.Run(new[] { "wait" }, minute, stop.Token); Is("stopped", false); } catch (OperationCanceledException) { Is("stopped", clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed); }
        }

        string big = Path.Combine(Work, "big.bin");
        using (FileStream file = File.Create(big)) file.SetLength(40 << 20);
        var reads = new List<long>();
        var lines = new List<string>();
        answer = await adb.Run(new[] { "read", big }, minute, default, l => { lock (lines) lines.Add(l); }, r => reads.Add(r));
        if (!OperatingSystem.IsMacOS()) Is("how much was read", reads.Count > 0 && reads[^1] is > 5 << 20 and < 60 << 20 && reads.SequenceEqual(reads.Order()), string.Join(", ", reads));
        Is("lines that write over each other", lines.SequenceEqual(new[] { "[ 50%] half", "[100%] all", "Success" }), string.Join("|", lines));

        clock.Restart();
        answer = await adb.Run(new[] { "leave" }, minute, default);
        Is("a background part that keeps the pipes", answer.ExitCode == 0 && answer.Output.Contains("left one behind") && clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed);
        StopLeftBehind(path);

        await SavingBytes(adb, path);

        clock.Restart();
        await adb.StartServer(default);
        string folder = Path.GetDirectoryName(path)!;
        Is("the background part starts", File.Exists(Path.Combine(folder, "server.txt")) && File.ReadAllText(Path.Combine(folder, "server.txt")) == "adb-tls-connect" && clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed);
        StopLeftBehind(path);
    }

    /// <summary>An answer that is a file has to arrive as it is, to the last byte.</summary>
    static async Task SavingBytes(AdbProgram adb, string path)
    {
        TimeSpan minute = TimeSpan.FromMinutes(1);
        bool Runs()
        {
            try { using Process left = Process.GetProcessById(int.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "bytes.txt")))); return !left.WaitForExit(2000); }
            catch (ArgumentException) { return false; }
        }
        static bool Whole(MemoryStream to, int count) => to.ToArray().AsSpan().SequenceEqual(PretendAdb.Bytes(count));

        var to = new MemoryStream();
        AdbAnswer answer = await adb.Save(new[] { "bytes", "3000001", "end" }, to, minute, default);
        Is("bytes arrive as they are", answer.ExitCode == 0 && Whole(to, 3000001), to.Length);
        Is("and nothing else with them", answer.Output == "" && answer.Error.Trim() == "said beside it", answer.Error);

        to = new BadDisk(TimeSpan.FromSeconds(5), 1 << 20);
        await adb.Save(new[] { "bytes", "3000", "end" }, to, minute, default);
        Is("a slow disk gets all of it", Whole(to, 3000), to.Length);

        var clock = Stopwatch.StartNew();
        to = new BadDisk(TimeSpan.Zero, 200_000);
        try { await adb.Save(new[] { "bytes", "3000001", "end" }, to, minute, default); Is("a full disk is said", false); }
        catch (IOException e) { Is("a full disk is said", e.Message.Contains("not enough space") && clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed); }
        Is("and adb is stopped", !Runs());

        clock.Restart();
        to = new MemoryStream();
        var arrived = new List<long>();
        answer = await adb.Save(new[] { "bytes", "100000", "hang" }, to, TimeSpan.FromSeconds(4), default, arrived.Add);
        Is("a time limit for bytes", answer.TimedOut && Whole(to, 100000) && clock.Elapsed < TimeSpan.FromSeconds(9) && !Runs(), clock.Elapsed);
        Is("how much has come", arrived.Count > 0 && arrived[^1] == 100000 && arrived.SequenceEqual(arrived.Order()), string.Join(", ", arrived));
        using (var stop = new CancellationTokenSource(1500))
        {
            clock.Restart();
            try { await adb.Save(new[] { "bytes", "100000", "hang" }, new MemoryStream(), minute, stop.Token); Is("bytes stopped", false); }
            catch (OperationCanceledException) { Is("bytes stopped", clock.Elapsed < TimeSpan.FromSeconds(5) && !Runs(), clock.Elapsed); }
        }

        clock.Restart();
        to = new MemoryStream();
        await adb.Save(new[] { "bytes", "100000", "leave" }, to, minute, default);
        Is("a background part that keeps the pipe", Whole(to, 100000) && clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed);
        StopLeftBehind(path);
    }

    static void StopLeftBehind(string path)
    {
        string note = Path.Combine(Path.GetDirectoryName(path)!, "stay.txt");
        for (int i = 0; i < 40 && !(File.Exists(note) && new FileInfo(note).Length > 0); i++) Thread.Sleep(100);
        try
        {
            using Process left = Process.GetProcessById(int.Parse(File.ReadAllText(note)));
            if (string.Equals(left.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) { left.Kill(); left.WaitForExit(5000); }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or FormatException) { }
        try { File.Delete(note); } catch (IOException) { }
    }

    /// <summary>Answers like adb's background part, for its version only.</summary>
    static TcpListener Server(string answer)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        _ = Task.Run(async () =>
        {
            while (true)
                try
                {
                    using TcpClient client = await server.AcceptTcpClientAsync();
                    var question = new byte[16];
                    await client.GetStream().ReadExactlyAsync(question);
                    if (Encoding.ASCII.GetString(question) == "000Chost:version") await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
                catch (Exception e) when (e is SocketException or IOException) { }
                catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { return; }
        });
        return server;
    }
    static int Port(TcpListener server) => ((IPEndPoint)server.LocalEndpoint).Port;

    static async Task GettingAdb(string? tools)
    {
        string own = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        File.WriteAllText(Path.Combine(Work, "plain.txt"), "no program");
        byte[] Zip(params string[] names)
        {
            var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
                foreach (string name in names) using (Stream to = zip.CreateEntry(name).Open()) to.Write(Encoding.UTF8.GetBytes("text of " + name));
            return bytes.ToArray();
        }
        AdbTool Tool(string cache, byte[] download, int port, bool trusted = true, params string[] running) => new(Path.Combine(Work, cache))
        {
            Fetch = (url, _) => { Is("from Google", url.StartsWith("https://dl.google.com/android/repository/platform-tools-latest-")); return Task.FromResult<(Stream, long?)>((new MemoryStream(download), download.Length)); },
            Trusted = _ => trusted, Running = () => running, Port = port,
        };

        using TcpListener v41 = Server("OKAY00040029"), v36 = Server("OKAY00040024"), other = Server("HTTP/1.1 400");
        AdbTool tool = Tool("cache 1", Zip("platform-tools/" + own, "platform-tools/NOTICE.txt", "platform-tools/fastboot.exe", "platform-tools/../../out.txt"), Port(v41));
        Is("not there yet", !tool.Here);
        await Fails("said", () => tool.Open(default), "not here yet", "Google");
        var steps = new Steps();
        await tool.Get(steps, default);
        Is("there now", tool.Here && steps.All.Any(s => s.Fraction == 1));
        Is("only what is needed", Directory.GetFiles(Path.Combine(Work, "cache 1"), "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).ToHashSet().SetEquals(new[] { "NOTICE.txt", own }));
        Same("asks the background part", 41, await tool.ServerVersion(default));
        Is("something else on that port", await Tool("x", Array.Empty<byte>(), Port(other)).ServerVersion(default) == null);

        await Fails("a page instead of a zip", () => Tool("cache 2", Encoding.UTF8.GetBytes("<html>please log in</html>"), 1).Get(new Steps(), default), "could not be downloaded", "internet");
        await Fails("no adb in it", () => Tool("cache 2", Zip("platform-tools/NOTICE.txt"), 1).Get(new Steps(), default), "could not be downloaded");
        await Fails("not Google's", () => Tool("cache 2", Zip("platform-tools/" + own), 1, trusted: false).Get(new Steps(), default), "damaged or was changed");
        AdbTool cut = Tool("cache 2", Array.Empty<byte>(), 1);
        cut.Fetch = (_, _) => Task.FromResult<(Stream, long?)>((new MemoryStream(new byte[1000]), 5000));
        await Fails("stops early", () => cut.Get(new Steps(), default), "could not be downloaded");
        cut.Fetch = (_, _) => throw new System.Net.Http.HttpRequestException("no such host");
        await Fails("no internet", () => cut.Get(new Steps(), default), "could not be downloaded");
        Is("nothing is left of those", !Directory.EnumerateFileSystemEntries(Path.Combine(Work, "cache 2")).Any());

        // Two programs that say which version they are, and a background part of either version.
        string old = Pretend("someone's old adb", 36), ours = Pretend("cache 3/platform-tools", 41);
        Is("ours fits", await Tool("cache 3", Array.Empty<byte>(), Port(v41)).Open(default) is AdbProgram);
        AdbTool mixed = Tool("cache 3", Array.Empty<byte>(), Port(v36), true, old);
        IAdb open = await mixed.Open(default);
        Is("theirs is used when ours doesn't fit", (await open.Run(new[] { "version" }, TimeSpan.FromSeconds(20), default)).Output.Contains("1.0.36"));
        Is("and kept", ReferenceEquals(open, await mixed.Open(default)));
        await Fails("nobody fits", () => Tool("cache 3", Array.Empty<byte>(), Port(v36)).Open(default), "another program", "Close programs");
        AdbTool damaged = Tool("cache 3", Array.Empty<byte>(), Port(v36), trusted: false);
        await Fails("a changed adb is not started", () => damaged.Open(default), "damaged", "once more");
        Is("and is gone", !damaged.Here);
        // No background part: ours is started, but this one never opens the door.
        ours = Pretend("cache 4/platform-tools", 41);
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start(); int free = Port(closed); closed.Stop();
        await Fails("does not come up", () => Tool("cache 4", Array.Empty<byte>(), free).Open(default), "did not start", "virus scanner");
        Is("it was tried", File.Exists(Path.Combine(Path.GetDirectoryName(ours)!, "server.txt")));
        StopLeftBehind(ours);

        if (!OperatingSystem.IsWindows()) return;
        Is("Windows' own programs are not Google's", !Signature.IsGoogles(Path.Combine(Environment.SystemDirectory, "kernel32.dll")));
        Is("this program isn't either", !Signature.IsGoogles(Environment.ProcessPath!));
        Is("a file that is no program", !Signature.IsGoogles(Path.Combine(Work, "plain.txt")));
        if (tools == null) return;
        var real = new AdbTool(Path.Combine(Work, "real")) { Running = Array.Empty<string>, Fetch = (_, _) => Task.FromResult<(Stream, long?)>((File.OpenRead(tools), new FileInfo(tools).Length)) };
        await real.Get(new Steps(), default);
        string adb = Path.Combine(Work, "real", "platform-tools", "adb.exe");
        Is("Google's real download", real.Here && Directory.GetFiles(Path.GetDirectoryName(adb)!).Length == 5);
        Is("is signed by Google", Signature.IsGoogles(adb));
        byte[] bytes = File.ReadAllBytes(adb);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(adb, bytes);
        Is("one changed byte is noticed", !Signature.IsGoogles(adb) && !real.Trusted(adb));
    }
}
