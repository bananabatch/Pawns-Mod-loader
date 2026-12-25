// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.Globalization;

namespace Pawns.Android.Builder;

/// <summary>Turns the steps of a build into one bar that only goes forward.</summary>
/// <param name="total">The sizes of all steps together, in megabytes to download. Work on this computer counts as if it were a download too.</param>
sealed class Meter(IProgress<BuildStep> to, double total)
{
    readonly Stopwatch since = Stopwatch.StartNew();
    double before, size;
    string title = "";

    public void Begin(string title, double size)
    {
        before = Math.Min(total, before + this.size);
        (this.title, this.size) = (title, size);
        Report(0, null);
    }

    public void At(double fraction, string? detail = null)
    {
        if (since.ElapsedMilliseconds >= 100) Report(fraction, detail); // more often than anyone can read would only slow things down
    }

    public void Bytes(long have, long all) => At(all == 0 ? 1 : (double)have / all, string.Create(CultureInfo.InvariantCulture, $"{have / 1e6:0} of {all / 1e6:0} MB"));

    void Report(double fraction, string? detail)
    {
        since.Restart();
        to.Report(new BuildStep(title, Math.Clamp((before + size * Math.Clamp(fraction, 0, 1)) / total, 0, 1), detail));
    }
}
