// SPDX-License-Identifier: MPL-2.0
using Pawns.Android.Patcher.Services;

namespace Pawns.Android.Patcher.Pages;

/// <summary>One of the three steps.</summary>
interface IStep
{
    /// <summary>The step is on screen now.</summary>
    void Opened();
    /// <summary>Shows how things are.</summary>
    void Refresh();
    /// <summary>Shows how far the work is. Called often.</summary>
    void ShowWork();
    void Show(Problem? problem);
}
