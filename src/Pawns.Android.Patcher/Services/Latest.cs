// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading;
using System.Windows.Threading;

namespace Pawns.Android.Patcher.Services;

/// <summary>
/// Passes progress on to the window, only the newest one each time. A download reports far more often than a window can
/// draw, and with .NET's own Progress every single report would wait in line.
/// </summary>
sealed class Latest<T> : IProgress<T> where T : class
{
    readonly Dispatcher window;
    readonly Action<T> show;
    T? newest;

    public Latest(Dispatcher window, Action<T> show)
    {
        this.window = window;
        this.show = show;
    }

    public void Report(T value)
    {
        if (Interlocked.Exchange(ref newest, value) != null) return;   // the window hasn't fetched the last one yet and will get this one instead
        window.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (Interlocked.Exchange(ref newest, null) is { } now) show(now);
        });
    }
}
