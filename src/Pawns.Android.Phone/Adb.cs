// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

/// <param name="TimedOut">adb took longer than it was given and was stopped; the rest is what it had said until then.</param>
sealed record AdbAnswer(int ExitCode, string Output, string Error, bool TimedOut = false);

/// <summary>Runs one adb command. The tests put made-up answers behind this.</summary>
interface IAdb
{
    /// <param name="line">Gets every line while the command runs, for adb's own percentages.</param>
    /// <param name="read">Gets how many bytes adb has read from this computer's disk so far, about once a second.</param>
    Task<AdbAnswer> Run(IReadOnlyList<string> args, TimeSpan limit, CancellationToken cancel, Action<string>? line = null, Action<long>? read = null);
}

/// <summary>Where the adb to use comes from.</summary>
interface IAdbSource
{
    bool Here { get; }
    Task Get(IProgress<PhoneStep> progress, CancellationToken cancel);
    /// <summary>Checks adb, makes sure its background part runs, and hands it over.</summary>
    Task<IAdb> Open(CancellationToken cancel);
}

/// <summary>Time, so the tests don't have to wait for real.</summary>
interface IClock
{
    TimeSpan Now { get; }
    Task Wait(TimeSpan time, CancellationToken cancel);
}

sealed class RealClock : IClock
{
    readonly Stopwatch watch = Stopwatch.StartNew();
    public TimeSpan Now => watch.Elapsed;
    public Task Wait(TimeSpan time, CancellationToken cancel) => Task.Delay(time, cancel);
}

/// <summary>The real adb.exe, always hidden.</summary>
sealed class AdbProgram(string path) : IAdb
{
    public async Task<AdbAnswer> Run(IReadOnlyList<string> args, TimeSpan limit, CancellationToken cancel, Action<string>? line = null, Action<long>? read = null)
    {
        cancel.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        // Someone who once searched for a fault in adb may still have this on; it would fill the answers with adb's own talk.
        info.Environment.Remove("ADB_TRACE");

        using var process = new Process { StartInfo = info };
        process.Start();
        // "adb shell" waits for what is typed otherwise.
        process.StandardInput.Close();

        // Both at the same time, or adb stops when the one nobody reads is full.
        var output = new Collected(line);
        var error = new Collected(line);
        Task reading = Task.WhenAll(output.Read(process.StandardOutput), error.Read(process.StandardError));

        var clock = Stopwatch.StartNew();
        bool timedOut = false;
        try
        {
            Task exit = process.WaitForExitAsync(cancel);
            while (await Task.WhenAny(exit, Task.Delay(Shorter(TimeSpan.FromSeconds(1), limit - clock.Elapsed), cancel)) != exit)
            {
                cancel.ThrowIfCancellationRequested();
                if (clock.Elapsed >= limit) { timedOut = true; break; }
                if (read != null && BytesRead(process) is long bytes) read(bytes);
            }
            if (!timedOut) await exit;
        }
        finally
        {
            // Only this one call. Its background part may be in use by other programs, so the rest of the tree stays.
            if (!process.HasExited) try { process.Kill(entireProcessTree: false); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        // If adb had to start its background part, that one keeps our pipes open forever. What was said is here by now.
        await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None));
        return new AdbAnswer(timedOut ? -1 : process.ExitCode, output.ToString(), error.ToString(), timedOut);
    }

    /// <summary>
    /// Starts adb's background part on its own: it goes on after this program and must not hold on to our pipes. Windows
    /// passes them along with every normal start, but not when its shell does the starting.
    /// </summary>
    public async Task StartServer(CancellationToken cancel)
    {
        // Brings a phone back that was paired before. It is adb's own default today, but was not always.
        Environment.SetEnvironmentVariable("ADB_MDNS_AUTO_CONNECT", "adb-tls-connect");
        ProcessStartInfo info = OperatingSystem.IsWindows()
            ? new(path, "start-server") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }
            : new("/bin/sh") { ArgumentList = { "-c", "exec \"$0\" start-server </dev/null >/dev/null 2>&1", path }, UseShellExecute = false };
        using Process? process = Process.Start(info);
        if (process == null) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
    }

    static TimeSpan Shorter(TimeSpan a, TimeSpan b) => b <= TimeSpan.Zero ? TimeSpan.Zero : a < b ? a : b;

    sealed class Collected(Action<string>? line)
    {
        readonly StringBuilder all = new();
        readonly StringBuilder last = new();

        public async Task Read(StreamReader reader)
        {
            var buffer = new char[4096];
            try
            {
                for (int n; (n = await reader.ReadAsync(buffer)) > 0;)
                {
                    lock (all) all.Append(buffer, 0, n);
                    if (line == null) continue;
                    // adb writes over its own line for progress, so a carriage return ends one too.
                    foreach (char c in buffer.AsMemory(0, n).ToArray())
                    {
                        if (c is not ('\r' or '\n')) { last.Append(c); continue; }
                        if (last.Length > 0) line(last.ToString());
                        last.Clear();
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        public override string ToString() { lock (all) return all.ToString(); }
    }

    /// <summary>
    /// adb says nothing while it sends an app, but the system counts what a program reads. For "adb install" that is the
    /// app file and little else.
    /// </summary>
    static long? BytesRead(Process process)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return GetProcessIoCounters(process.Handle, out IoCounters io) ? (long)io.ReadBytes : null;
            if (!OperatingSystem.IsLinux()) return null;
            foreach (string line in File.ReadLines($"/proc/{process.Id}/io"))
                if (line.StartsWith("rchar:")) return long.Parse(line.AsSpan(6), NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes; }

    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);
}
