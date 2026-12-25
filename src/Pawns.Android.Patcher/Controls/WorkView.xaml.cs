// SPDX-License-Identifier: MPL-2.0
using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Pawns.Android.Patcher.Services;

namespace Pawns.Android.Patcher.Controls;

/// <summary>How far the work is.</summary>
public partial class WorkView : UserControl
{
    public WorkView() => InitializeComponent();

    /// <param name="work">What is going on, or null to show nothing.</param>
    internal void Show(Session.Work? work)
    {
        bool starting = work != null && Visibility != Visibility.Visible;
        Visibility = work == null ? Visibility.Collapsed : Visibility.Visible;
        if (work == null) return;

        bool newStep = Step.Text != work.Step.Title;
        Step.Text = work.Step.Title;
        Bar.IsIndeterminate = work.Step.Fraction == null;
        Bar.Value = Math.Clamp(work.Step.Fraction ?? 0, 0, 1);
        Percent.Text = work.Step.Fraction == null ? "" : $"{Math.Floor(Bar.Value * 100)} %";
        Detail.Text = work.Step.Detail ?? "";
        Meanwhile.Text = work.Meanwhile;
        // The button that started it is gone now. Not on to Cancel, or pressing Enter twice would stop it again.
        if (starting) Focus();
        if (newStep) UIElementAutomationPeer.CreatePeerForElement(Step)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
