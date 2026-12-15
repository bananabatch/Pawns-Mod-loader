// SPDX-License-Identifier: MPL-2.0
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Pawns.Manager.Services;

/// <summary>Small dialogs drawn in the manager's own style.</summary>
public static class Dialog
{
    public static bool Confirm(string title, string message, string confirmText, bool danger = false, string cancelText = "Cancel") =>
        Show(title, message, confirmText, cancelText, danger);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false);

    static bool Show(string title, string message, string confirmText, string? cancelText, bool danger)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 460,
            ShowInTaskbar = false,
            Title = title,
            WindowStartupLocation = Shell.Window?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
        };
        if (Shell.Window?.IsVisible == true) window.Owner = Shell.Window;

        bool result = false;
        var confirm = new Button
        {
            Content = confirmText,
            Style = (Style)Application.Current.FindResource(danger ? "DangerButton" : "PrimaryButton"),
            IsDefault = true,
            MinWidth = 96,
        };
        confirm.Click += (_, _) => { result = true; window.Close(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        if (cancelText != null)
        {
            var cancel = new Button { Content = cancelText, Style = (Style)Application.Current.FindResource("GhostButton"), IsCancel = true, MinWidth = 88, Margin = new Thickness(0, 0, 10, 0) };
            cancel.Click += (_, _) => window.Close();
            buttons.Children.Add(cancel);
        }
        else
        {
            confirm.IsCancel = true;
        }
        buttons.Children.Add(confirm);

        var body = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = FontWeights.Light,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
        });
        body.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 13,
            LineHeight = 19,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.FindResource("SubTextBrush"),
        });
        body.Children.Add(buttons);

        var frame = new Border
        {
            Background = (Brush)Application.Current.FindResource("SidebarBg"),
            BorderBrush = danger ? (Brush)Application.Current.FindResource("BadBrush") : (Brush)Application.Current.FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(16),
            Child = body,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.55 },
        };
        frame.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        window.Content = frame;
        window.ShowDialog();
        return result;
    }
}
