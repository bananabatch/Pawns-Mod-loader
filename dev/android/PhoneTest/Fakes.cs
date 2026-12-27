// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Phone;

namespace PhoneTest;

/// <summary>Time that passes as soon as somebody waits for it.</summary>
sealed class FakeClock : IClock
{
    public TimeSpan Now { get; private set; }
    /// <summary>What happens on this computer while somebody waits.</summary>
    public Action? Meanwhile;
    public Task Wait(TimeSpan time, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        Now += time;
        Meanwhile?.Invoke();
        return Task.Delay(1, CancellationToken.None);
    }
}

sealed class Steps : IProgress<PhoneStep>
{
    public readonly List<PhoneStep> All = new();
    public void Report(PhoneStep value) { lock (All) All.Add(value); }
    public bool Said(string text) { lock (All) return All.Any(s => s.Title.Contains(text) || s.Detail?.Contains(text) == true); }
}

/// <summary>A disk that is slow, or full after so many bytes.</summary>
sealed class BadDisk(TimeSpan pause, long room) : MemoryStream
{
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancel = default)
    {
        await Task.Delay(pause, cancel);
        if (Length + bytes.Length > room) throw new IOException("There is not enough space on the disk.");
        Write(bytes.Span);
    }
}

/// <summary>
/// Plays adb. Only knows what a test told it, and holds every call against the rules: one phone by name, only the game's
/// two apps, nothing removed, none of the phone's checks switched off.
/// </summary>
class FakeAdb : IAdb, IAdbSource
{
    public const string Modded = "org.example.modded.game", Normal = "org.example.normal";
    public readonly List<string[]> Calls = new();
    public readonly List<string> Broken = new();
    readonly List<(Func<string[], bool> Fits, Func<string[], AdbAnswer> Answer)> known = new();

    public bool Here => true;
    public Task Get(IProgress<PhoneStep> progress, CancellationToken cancel) => Task.CompletedTask;
    public Task<IAdb> Open(CancellationToken cancel) => Task.FromResult<IAdb>(this);

    /// <summary>The newest rule wins, so a test can change its mind.</summary>
    public FakeAdb On(Func<string[], bool> fits, Func<string[], AdbAnswer> answer) { known.Insert(0, (fits, answer)); return this; }
    public FakeAdb On(string start, string output, string error = "", int exit = 0) =>
        On(a => string.Join(' ', a).StartsWith(start), _ => new AdbAnswer(exit, output, error));
    /// <summary>A line for the phone's shell that holds this text. The mark for a complete answer comes by itself.</summary>
    public FakeAdb Shell(string part, Func<string> output, int exit = 0) =>
        On(a => a.Length == 4 && a[2] == "shell" && a[3].Contains(part), _ => new AdbAnswer(0, output() + $"\n@end {exit}\n", ""));
    public FakeAdb Shell(string part, string output, int exit = 0) => Shell(part, () => output, exit);
    public FakeAdb Dead(string part, string error, int exit = 1, string output = "") =>
        On(a => string.Join(' ', a).Contains(part), _ => new AdbAnswer(exit, output, error));

    public Action<Action<string>?, Action<long>?>? DuringInstall;

    public async Task<AdbAnswer> Run(IReadOnlyList<string> args, TimeSpan limit, CancellationToken cancel, Action<string>? line = null, Action<long>? read = null)
    {
        string[] call = args.ToArray();
        lock (Calls) Calls.Add(call);
        Check(call, limit);
        await Task.Yield();
        if (call.Contains("install") && DuringInstall != null)
        {
            DuringInstall(line, read);
            await Task.Delay(30, CancellationToken.None);
        }
        foreach (var (fits, answer) in known)
            if (fits(call)) return answer(call);
        Broken.Add("nobody expected: " + string.Join(' ', call));
        return new AdbAnswer(1, "", "unknown command");
    }

    public async Task<AdbAnswer> Save(IReadOnlyList<string> args, Stream to, TimeSpan limit, CancellationToken cancel, Action<long>? arrived = null)
    {
        string[] call = args.ToArray();
        lock (Calls) Calls.Add(call);
        Check(call, limit);
        await Task.Yield();
        return Save(call, to, arrived);
    }

    protected virtual AdbAnswer Save(string[] call, Stream to, Action<long>? arrived)
    {
        Broken.Add("nobody expected: " + string.Join(' ', call));
        return new AdbAnswer(1, "", "unknown command");
    }

    static readonly string[] Words =
    {
        "uninstall", "pm ", "cmd package", "list packages", "force-stop", "pm clear", "settings ", "kill-server", "--user", "setprop",
        "content ", "screencap", "input ", "svc ", "reboot", "tcpip", "root ", "screenrecord", "verifier", "bypass",
    };

    static readonly Regex Packing = new(@"^cd '/sdcard/Android/media/[^']+' && tar -cf - '(\./-|[^-'/]|'\\'')([^'/]|'\\'')*' 2>/dev/null; e=\$\?; echo; echo ""@end \$e""$");

    void Check(string[] call, TimeSpan limit)
    {
        string all = string.Join(' ', call);
        void Must(bool good, string rule) { if (!good) Broken.Add(rule + ": " + all); }
        Must(limit > TimeSpan.Zero && limit <= TimeSpan.FromHours(12), "every call has a time limit");
        if (call[0] is "devices" or "mdns" or "connect" or "pair") return;
        Must(call.Length >= 4 && call[0] == "-s" && call[1].Length > 0, "a call names its phone");
        Must(call[2] is "shell" or "install" or "pull" or "exec-out", "only these are used");
        string asked = call[2] == "install" ? all.Replace(" --user current ", " ") : all; // the only thing that is ever said about users
        foreach (string word in Words) Must(!asked.Contains(word), $"never '{word.Trim()}'");
        // Whether the phone's storage is there at all is the only other thing that may be asked about it.
        foreach (Match path in Regex.Matches(all.Replace("|| [ -d '/sdcard/Android' ] ||", ""), "/sdcard[^' ]*")) Must(Regex.IsMatch(path.Value, $"^/sdcard/Android/media/({Regex.Escape(Modded)}|{Regex.Escape(Normal)})(/|$)"), "only the two apps' folders");
        if (call[2] == "install") Must(call.Length == 7 && call[3..6].SequenceEqual(new[] { "-r", "--user", "current" }), "install over the old one, only for the current user, and nothing else");
        if (call[2] == "pull") Must(call.Length == 5, "pull one thing");
        if (call[2] == "exec-out") Must(call.Length == 4 && Packing.IsMatch(call[3]), "only a folder is packed, and nothing else gets into the archive");
        if (call[2] != "shell") return;
        Must(call.Length == 4, "the line for the phone is one word");
        foreach (Match m in Regex.Matches(all, @"dumpsys (\S+)( \S+)?")) Must(m.Value is "dumpsys window policy" or "dumpsys power |" || m.Value == "dumpsys package " + Modded, "dumpsys only for our app");
        foreach (Match m in Regex.Matches(all, "logcat[^;]*")) Must(m.Value.Contains("--uid=") || m.Value.Contains("--pid="), "logcat only for our app");
        foreach (Match m in Regex.Matches(all, @"\brm [^;&]*")) Must(m.Value.Trim() == "rm -rf \"$h\"", "only our own half copy is removed");
    }
}

/// <summary>
/// A phone made of a folder on this computer and a real shell. The lines meant for the phone run in it as they are; only
/// the storage's place is changed, and the tools a computer doesn't have are played.
/// </summary>
sealed class FolderPhone : FakeAdb
{
    public static readonly string? Sh = new[] { @"C:\Program Files\Git\bin\sh.exe", "/bin/sh" }.FirstOrDefault(File.Exists);
    public readonly string Root;
    /// <summary>More shell for this phone, for example a cp that fails.</summary>
    public string Extra = "";
    public string Running = "";
    public long FreeKb = 50_000_000;
    public Func<string, bool> PullFails = _ => false;
    /// <summary>Gets every file that was just copied to this computer.</summary>
    public Action<string> Pulled = _ => { };
    /// <summary>What becomes of an archive on its way to this computer. Gets all of it and the stream it belongs in.</summary>
    public Func<byte[], Stream, AdbAnswer>? Packs;

    public FolderPhone(string root)
    {
        Root = root;
        Directory.CreateDirectory(Path.Combine(root, "sdcard", "Android", "media"));
        On(a => a.Length == 4 && a[2] == "shell", a => Execute(a[3]));
        On(a => a.Length == 5 && a[2] == "pull", a => Pull(a[3], a[4]));
    }

    public string Folder(string package) => Path.Combine(Root, "sdcard", "Android", "media", package);

    protected override AdbAnswer Save(string[] call, Stream to, Action<long>? arrived)
    {
        var all = new MemoryStream();
        AdbAnswer answer = Execute(call[3], all);
        if (Packs != null) return Packs(all.ToArray(), to);
        arrived?.Invoke(all.Length / 2);
        all.WriteTo(to);
        return answer;
    }

    AdbAnswer Execute(string script, Stream? bytes = null)
    {
        string root = Root.Replace('\\', '/');
        string tools = $$"""
            pidof() { case " {{Running}} " in *" $1 "*) echo 4242;; *) return 1;; esac; }
            df() { echo 'Filesystem 1K-blocks Used Available Use% Mounted on'; echo '/dev/block/dm-5 100000000 1 {{FreeKb}} 50% /data'; }
            {{Extra}}

            """.Replace("\r", "");
        var info = new ProcessStartInfo(Sh!) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true };
        // From a file: on Windows a line this long, with this many quotes, is not certain to reach a program unchanged.
        string file = Path.Combine(Root, "line.sh");
        File.WriteAllText(file, tools + script.Replace("/sdcard/", root + "/sdcard/"), new UTF8Encoding(false));
        info.ArgumentList.Add(file.Replace('\\', '/'));
        info.Environment["LC_ALL"] = "C.UTF-8";
        info.Environment["MSYS_NO_PATHCONV"] = "1";
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = "";
        if (bytes == null) output = process.StandardOutput.ReadToEnd(); else process.StandardOutput.BaseStream.CopyTo(bytes);
        process.WaitForExit();
        return new AdbAnswer(process.ExitCode, output, error.Result);
    }

    AdbAnswer Pull(string from, string to)
    {
        if (PullFails(from)) return new AdbAnswer(1, "", "adb: error: failed to copy '" + from + "': No space left on device");
        string source = Path.Combine(Root, from.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        // .NET gets along with long paths, adb on Windows doesn't.
        AdbAnswer TooLong(string path) => new(1, "", $"adb: error: cannot create '{path}': Not a directory");
        if (File.Exists(source))
        {
            if (to.Length >= 260) return TooLong(to);
            File.Copy(source, to);
            Pulled(to);
            return new AdbAnswer(0, "1 file pulled", "");
        }
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(source, file));
            if (target.Length >= 260) return TooLong(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
            Pulled(target);
        }
        return new AdbAnswer(0, "[100%] done", "");
    }

    public void Write(string package, string path, string text, DateTime? time = null)
    {
        string file = Path.Combine(Folder(package), path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text, new UTF8Encoding(false));
        if (time != null) File.SetLastWriteTimeUtc(file, time.Value);
    }

    public string? Read(string package, string path) => Path.Combine(Folder(package), path) is var f && File.Exists(f) ? File.ReadAllText(f) : null;
}
