// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Pawns.Install;

/// <summary>
/// Starts macOS's own small programs and waits for them. Not with .NET's Process.Start: that splits the running program in two
/// for a moment, and while a window is being drawn that can freeze the app for good (dotnet/macios issue 26844).
/// </summary>
public static class MacProgram
{
    /// <summary>Runs a program and returns its exit code. What it prints goes nowhere.</summary>
    public static int Run(string program, params string[] args) => Wait(program, Start("/dev/null", false, program, args));

    /// <summary>Starts a program and returns at once. The task ends with its exit code.</summary>
    public static Task<int> Begin(string program, params string[] args)
    {
        int id = Start("/dev/null", false, program, args);
        return Task.Run(() => Wait(program, id));
    }

    /// <summary>Runs a program and returns what it printed.</summary>
    public static string Read(string program, params string[] args) => Read(false, program, args);

    /// <summary>The same with its error messages, which is where Apple's programs say most.</summary>
    public static string ReadAll(string program, params string[] args) => Read(true, program, args);

    static string Read(bool errorsToo, string program, string[] args)
    {
        string file = Path.GetTempFileName();
        try
        {
            Wait(program, Start(file, errorsToo, program, args));
            return File.ReadAllText(file);
        }
        finally { File.Delete(file); }
    }

    static int Wait(string program, int id)
    {
        const int Interrupted = 4;
        int status;
        while (waitpid(id, out status, 0) < 0)
            if (Marshal.GetLastPInvokeError() is var error && error != Interrupted) throw new IOException($"{program}: {Marshal.GetPInvokeErrorMessage(error)}");
        return (status & 0x7f) == 0 ? (status >> 8) & 0xff : -1;   // -1: something stopped it
    }

    /// <summary>Returns the new program's process id.</summary>
    static int Start(string output, bool errorsToo, string program, string[] args)
    {
        const int ReadOnly = 0, WriteOnly = 1;
        const short ResetSignals = 0x04, NoneBlocked = 0x08, KeepFilesToMyself = 0x4000;
        IntPtr files = default, how = default;
        var argv = args.Prepend(program).Select(Marshal.StringToCoTaskMemUTF8).Append(IntPtr.Zero).ToArray();
        Check(posix_spawn_file_actions_init(ref files));
        Check(posix_spawnattr_init(ref how));
        try
        {
            Check(posix_spawn_file_actions_addopen(ref files, 0, "/dev/null", ReadOnly, 0));
            Check(posix_spawn_file_actions_addopen(ref files, 1, output, WriteOnly, 0));
            Check(errorsToo ? posix_spawn_file_actions_adddup2(ref files, 1, 2) : posix_spawn_file_actions_addopen(ref files, 2, "/dev/null", WriteOnly, 0));
            uint none = 0, broken = 1u << 12;   // SIGPIPE, which .NET ignores
            Check(posix_spawnattr_setsigmask(ref how, ref none));
            Check(posix_spawnattr_setsigdefault(ref how, ref broken));
            Check(posix_spawnattr_setflags(ref how, ResetSignals | NoneBlocked | KeepFilesToMyself));
            Check(posix_spawn(out int id, program, ref files, ref how, argv, Marshal.ReadIntPtr(_NSGetEnviron())));
            return id;
        }
        finally
        {
            posix_spawn_file_actions_destroy(ref files);
            posix_spawnattr_destroy(ref how);
            foreach (var text in argv) Marshal.FreeCoTaskMem(text);
        }

        void Check(int error)
        {
            if (error != 0) throw new IOException($"{program} didn't start: {Marshal.GetPInvokeErrorMessage(error)}");
        }
    }

    const string Lib = "/usr/lib/libSystem.B.dylib";
    [DllImport(Lib)] static extern IntPtr _NSGetEnviron();
    [DllImport(Lib)] static extern int posix_spawn(out int id, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, ref IntPtr files, ref IntPtr how, IntPtr[] argv, IntPtr environment);
    [DllImport(Lib)] static extern int posix_spawn_file_actions_init(ref IntPtr files);
    [DllImport(Lib)] static extern int posix_spawn_file_actions_destroy(ref IntPtr files);
    [DllImport(Lib)] static extern int posix_spawn_file_actions_addopen(ref IntPtr files, int to, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, ushort mode);
    [DllImport(Lib)] static extern int posix_spawn_file_actions_adddup2(ref IntPtr files, int from, int to);
    [DllImport(Lib)] static extern int posix_spawnattr_init(ref IntPtr how);
    [DllImport(Lib)] static extern int posix_spawnattr_destroy(ref IntPtr how);
    [DllImport(Lib)] static extern int posix_spawnattr_setflags(ref IntPtr how, short flags);
    [DllImport(Lib)] static extern int posix_spawnattr_setsigmask(ref IntPtr how, ref uint signals);
    [DllImport(Lib)] static extern int posix_spawnattr_setsigdefault(ref IntPtr how, ref uint signals);
    [DllImport(Lib, SetLastError = true)] static extern int waitpid(int id, out int status, int options);
}
