// SPDX-License-Identifier: MPL-2.0
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Pawns.Android.Patcher.Services;

namespace Pawns.Android.Patcher.Controls;

/// <summary>What went wrong and what to do about it, at the top of a step.</summary>
public partial class ProblemBox : UserControl
{
    Problem? problem;

    public ProblemBox() => InitializeComponent();

    /// <param name="now">What to show, or null for nothing.</param>
    internal void Show(Problem? now)
    {
        if (now == problem) return;
        problem = now;
        Visibility = now == null ? Visibility.Collapsed : Visibility.Visible;
        if (now == null) return;
        What.Text = now.What;
        ToDo.Text = now.ToDo;
        Copied.Text = "";
        BringIntoView();
        // Otherwise a screen reader wouldn't say it.
        UIElementAutomationPeer.CreatePeerForElement(What)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    void OnCopy(object sender, RoutedEventArgs e)
    {
        if (problem == null) return;
        try
        {
            Clipboard.SetText(problem.Details);
            Copied.Text = " (copied)";
        }
        catch (ExternalException)
        {
            // Another program is holding the clipboard right now.
            Copied.Text = " (the clipboard is busy, try again)";
        }
    }

    void OnLog(object sender, RoutedEventArgs e) => Ask.OpenLog();
}
