// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

public partial class AboutPage : UserControl
{
    const string SourceUrl = "https://github.com/bananabatch/Pawns-Mod-loader";

    public AboutPage()
    {
        InitializeComponent();
        VersionLine.Text = $"Pawns Mod Loader {Shell.Version}, for Rocket Foundry.";
    }

    void OnSettings(object sender, RoutedEventArgs e) => Shell.Window?.ShowSettings();

    void OnSource(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(SourceUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Shell.Toast("Could not open the link: " + ex.Message); }
    }
}
