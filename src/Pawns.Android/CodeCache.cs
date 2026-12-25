// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Pawns.Android;

/// <summary>
/// After code in memory was changed, an ARM processor may still run the old version from its cache. Android has no
/// library call for refreshing it, so this is the usual routine as machine code: write back each data line, drop each
/// instruction line, then wait until every core has seen it.
/// </summary>
public static unsafe class CodeCache
{
    static readonly uint[] Code =
    {
        0xD53B0023, // mrs  x3, ctr_el0        line sizes
        0xD3504C64, // ubfx x4, x3, #16, #4
        0xD2800085, // mov  x5, #4
        0x9AC420A5, // lsl  x5, x5, x4         data line in bytes
        0xD10004A6, // sub  x6, x5, #1
        0x8A260007, // bic  x7, x0, x6
        0xD50B7B27, // dc   cvau, x7
        0x8B0500E7, // add  x7, x7, x5
        0xEB0100FF, // cmp  x7, x1
        0x54FFFFA3, // b.lo dc
        0xD5033B9F, // dsb  ish
        0x92400C64, // and  x4, x3, #15
        0xD2800085, // mov  x5, #4
        0x9AC420A5, // lsl  x5, x5, x4         instruction line in bytes
        0xD10004A6, // sub  x6, x5, #1
        0x8A260007, // bic  x7, x0, x6
        0xD50B7527, // ic   ivau, x7
        0x8B0500E7, // add  x7, x7, x5
        0xEB0100FF, // cmp  x7, x1
        0x54FFFFA3, // b.lo ic
        0xD5033B9F, // dsb  ish
        0xD5033FDF, // isb
        0xD65F03C0, // ret
    };

    [DllImport("libc", SetLastError = true)] static extern nint mmap(nint addr, nuint length, int prot, int flags, int fd, nint offset);
    [DllImport("libc", SetLastError = true)] static extern int mprotect(nint addr, nuint length, int prot);

    static readonly nint Routine = Make();

    static nint Make()
    {
        nuint size = (nuint)Environment.SystemPageSize;
        nint page = mmap(0, size, 1 | 2, 0x22, -1, 0); // read + write, private + anonymous
        if (page is 0 or -1) throw new Win32Exception(Marshal.GetLastPInvokeError(), "no memory for the cache routine");
        Code.AsSpan().CopyTo(new Span<uint>((void*)page, Code.Length));
        if (mprotect(page, size, 1 | 4) != 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "the cache routine could not be made runnable"); // read + run
        return page;
    }

    public static void Flush(nint address, nuint size) =>
        ((delegate* unmanaged<nuint, nuint, void>)Routine)((nuint)address, (nuint)address + size);
}
