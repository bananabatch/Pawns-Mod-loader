// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Pawns.Android.Phone;

/// <summary>Whether a Windows program was signed by Google and not changed since. Asks Windows, like the file's Properties window does.</summary>
static class Signature
{
    /// <summary>Always true on other systems: their adb isn't signed in a way they can check, so there the download over https has to do.</summary>
    public static bool IsGoogles(string path)
    {
        if (!OperatingSystem.IsWindows()) return true;
        using X509Certificate2? signer = Signer(path);
        // The whole name of the organisation, because "Not Google LLC" is easy to get too.
        return signer?.SubjectName.EnumerateRelativeDistinguishedNames(reversed: false)
            .Any(n => !n.HasMultipleElements && n.GetSingleElementType().Value == "2.5.4.10" && n.GetSingleElementValue() == "Google LLC") == true;
    }

    /// <summary>Who signed it, or null when there is no signature or Windows doesn't accept it.</summary>
    static X509Certificate2? Signer(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var file = new FileToCheck { Size = Marshal.SizeOf<FileToCheck>(), Path = path };
        IntPtr filePointer = Marshal.AllocHGlobal(file.Size);
        try
        {
            Marshal.StructureToPtr(file, filePointer, false);
            var data = new TrustData { Size = Marshal.SizeOf<TrustData>(), Ui = 2 /* none */, Kind = 1 /* a file */, File = filePointer, State = 1 /* verify */ };
            try
            {
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return null;
                IntPtr signer = WTHelperGetProvSignerFromChain(WTHelperProvDataFromStateData(data.StateData), 0, false, 0);
                IntPtr certificate = signer == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer, 0);
                // CRYPT_PROVIDER_CERT: its size first, then the certificate.
                return certificate == IntPtr.Zero ? null : new X509Certificate2(Marshal.ReadIntPtr(certificate, IntPtr.Size));
            }
            finally
            {
                data.State = 2; // done with it
                WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            }
        }
        finally
        {
            Marshal.DestroyStructure<FileToCheck>(filePointer);
            Marshal.FreeHGlobal(filePointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileToCheck
    {
        public int Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public int Size;
        public IntPtr PolicyCallback, SipClient;
        public int Ui, Revocation, Kind;
        public IntPtr File;
        public int State;
        public IntPtr StateData, Url;
        public int Flags, Context;
        public IntPtr Settings;
    }

    [DllImport("wintrust.dll")] static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, int signer, bool counter, int counterSigner);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, int certificate);
}
