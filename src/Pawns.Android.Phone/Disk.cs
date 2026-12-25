// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Phone;

static class Disk
{
    /// <summary>
    /// A virus scanner, Windows' search or OneDrive may still be reading files that were just written, and Windows doesn't
    /// rename a folder as long as one in it is open.
    /// </summary>
    public static async Task MoveFolder(string from, string to, int tries, TimeSpan pause, IClock clock, CancellationToken cancel)
    {
        for (int i = 1; ; i++)
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (i < tries && e is IOException or UnauthorizedAccessException) { await clock.Wait(pause, cancel); }
    }
}
