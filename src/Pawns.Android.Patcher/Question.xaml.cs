// SPDX-License-Identifier: MPL-2.0
using System.Windows;
using System.Windows.Input;

namespace Pawns.Android.Patcher;

/// <summary>A small question in the program's own style. Enter and Escape both pick the answer that changes nothing.</summary>
public partial class Question : Window
{
    /// <param name="cancel">The text of the other button, or null when there is nothing to choose.</param>
    public Question(string title, string message, string yes, string? cancel)
    {
        InitializeComponent();
        Title = Heading.Text = title;
        Message.Text = message;
        YesButton.Content = yes;
        if (cancel == null)
        {
            NoButton.Visibility = Visibility.Collapsed;
            YesButton.IsDefault = YesButton.IsCancel = true;
        }
        else
        {
            NoButton.Content = cancel;
            NoButton.IsDefault = true;
        }
        Loaded += (_, _) => (cancel == null ? YesButton : NoButton).Focus();
    }

    void OnYes(object sender, RoutedEventArgs e)
    {
        try { DialogResult = true; }
        catch (System.InvalidOperationException) { Close(); }   // shown without waiting for an answer
    }

    void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
