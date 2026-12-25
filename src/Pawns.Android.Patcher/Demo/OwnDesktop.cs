// SPDX-License-Identifier: MPL-2.0
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Pawns.Android.Patcher.Demo;

/// <summary>
/// Runs this program on a Windows desktop of its own that nobody sees. Placing the windows outside the screen isn't enough:
/// as soon as a control in them gets the focus, they take the keyboard away from whoever is working at the computer.
/// </summary>
static class OwnDesktop
{
    const string Name = "PawnsPatcherShots";
    const uint AllAccess = 0x000F01FF;

    /// <summary>Starts the program again over there with the same arguments and waits for it.</summary>
    /// <returns>Its exit code.</returns>
    public static int Run(string arguments)
    {
        IntPtr desktop = CreateDesktop(Name, null, IntPtr.Zero, 0, AllAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var how = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = Name };
            // The command line is a buffer that Windows may write into.
            char[] line = $"\"{Environment.ProcessPath}\" {arguments}\0".ToCharArray();
            if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref how, out Started started)) throw new Win32Exception();
            WaitForSingleObject(started.Process, uint.MaxValue);
            GetExitCodeProcess(started.Process, out int code);
            CloseHandle(started.Process);
            CloseHandle(started.Thread);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string? program, [In, Out] char[] line, IntPtr process, IntPtr thread, bool inherit, int flags, IntPtr environment, string? folder, ref Startup how, out Started started);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}
