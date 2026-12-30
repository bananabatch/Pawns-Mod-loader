// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

public partial class SettingsPage : UserControl
{
    bool loading;

    public SettingsPage()
    {
        InitializeComponent();
        BuildSwatches();
        loading = true;
        OpacitySlider.Value = Math.Round((1 - Shell.Settings.Opacity) * 100);
        OpacityValue.Text = $"{OpacitySlider.Value:0}%";
        loading = false;
        Loaded += (_, _) => { Refresh(); if (TestBuild.Unlocked) _ = LookAtTestBuild(null); };
    }

    void BuildSwatches()
    {
        Swatches.Children.Clear();
        foreach (var p in Themes.All)
        {
            var preview = new Grid { Width = 132, Height = 72 };
            preview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            preview.ColumnDefinitions.Add(new ColumnDefinition());
            var side = new Border { Background = Themes.Brush(p.Sidebar) };
            side.Child = new Ellipse(p.Accent);
            var body = new Border { Background = Themes.Brush(p.Window), Padding = new Thickness(8) };
            var lines = new StackPanel();
            lines.Children.Add(new Border { Height = 6, Width = 54, Background = Themes.Brush(p.Text, 0.85), HorizontalAlignment = HorizontalAlignment.Left });
            lines.Children.Add(new Border { Height = 18, Background = Themes.Brush(p.Surface), Margin = new Thickness(0, 7, 0, 0) });
            lines.Children.Add(new Border { Height = 8, Width = 30, Background = Themes.Brush(p.Accent), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 7, 0, 0) });
            body.Child = lines;
            Grid.SetColumn(body, 1);
            preview.Children.Add(side);
            preview.Children.Add(body);

            var label = new TextBlock { Text = p.Name, FontSize = 13, Margin = new Thickness(2, 7, 0, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var content = new StackPanel();
            content.Children.Add(preview);
            content.Children.Add(label);

            var button = new RadioButton
            {
                GroupName = "Theme",
                Content = content,
                Tag = p.Id,
                IsChecked = p.Id == Shell.Settings.Theme,
                Margin = new Thickness(0, 0, 12, 12),
                Cursor = System.Windows.Input.Cursors.Hand,
                Template = SwatchTemplate(),
            };
            System.Windows.Automation.AutomationProperties.SetName(button, p.Name + " colour scheme");
            button.Checked += OnTheme;
            Swatches.Children.Add(button);
        }
    }

    static ControlTemplate SwatchTemplate()
    {
        var template = new ControlTemplate(typeof(RadioButton));
        var border = new FrameworkElementFactory(typeof(Border), "Ring");
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.PaddingProperty, new Thickness(4));
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = border;
        var check = new Trigger { Property = RadioButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "Ring"));
        template.Triggers.Add(check);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("HoverBg"), "Ring"));
        template.Triggers.Add(hover);
        return template;
    }

    public void Refresh()
    {
        var game = Shell.Game;
        GamePath.Text = game?.GameDir ?? (Shell.Searching ? "Looking for it…" : "Not found. Choose the folder with RocketFoundry.exe in it.");
        ModsPath.Text = game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot;

        var state = Shell.Loader;
        (string word, string colour, string info) = state switch
        {
            LoaderState.On => ("On.", "GoodBrush",
                "The loader is injected into the game. Code mods you allow run every time Rocket Foundry starts."),
            LoaderState.Outdated => ("Update ready.", "WarnBrush",
                "The loader is on, and this manager has a newer version of it. Update to get the fixes."),
            LoaderState.Off => ("Off.", "WarnBrush",
                "The loader is installed but not injected, so the game runs unmodified. Switch it back on any time."),
            LoaderState.RemovedByUpdate => ("Needs a re-inject.", "WarnBrush",
                "Updating Rocket Foundry takes the loader out. Inject again to switch it back on. The mods you allowed stay allowed."),
            LoaderState.NotInstalled => ("Not installed.", "WarnBrush",
                "Install the loader into the game to run code mods. The game's original file is backed up first."),
            _ => ("No game.", "BadBrush", "Choose the game's folder below first."),
        };
        LoaderWord.Text = word;
        LoaderWord.Foreground = (Brush)FindResource(colour);
        LoaderInfo.Text = info;

        LoaderOnButton.Content = state switch
        {
            LoaderState.NotInstalled => "Install into game",
            LoaderState.Outdated => "Update loader",
            LoaderState.On => "Re-inject",
            _ => "Inject into game",
        };
        LoaderOnButton.IsEnabled = state != LoaderState.NoGame;
        LoaderOffButton.IsEnabled = state is LoaderState.On or LoaderState.Outdated;
        ShowTestBuild();
    }

    // ---- The test builds -----------------------------------------------------------------------------

    List<TestBuild.Opened> testBuilds = new();
    bool testBusy;
    string? installing;                                  // the salt of the build that is being downloaded

    /// <summary>The password box, and below it a line for every build that is open here.</summary>
    void ShowTestBuild()
    {
        TestPassword.IsEnabled = !testBusy;
        TestUnlock.IsEnabled = !testBusy && TestPassword.Password.Trim().Length > 0;
        TestUnlock.Content = testBusy && installing == null ? "Checking…" : "Unlock";
        TestBuilds.Children.Clear();
        foreach (var build in testBuilds)
        {
            var (about, action, canInstall) = TestBuild.Describe(build, installing == build.Salt);
            AddTestLine(about, action, canInstall && !testBusy, () => InstallTestBuild(build), () => LockTestBuild(build));
        }
        if (testBuilds.Count == 0 && TestBuild.Unlocked)
            AddTestLine(testBusy ? "Looking for the newest one…" : "A test build is unlocked on this computer.", "Try again", !testBusy, () => _ = LookAtTestBuild(null), null);
    }

    void AddTestLine(string text, string action, bool enabled, Action act, Action? forget)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 3, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        if (forget != null)
        {
            var close = new Button
            {
                Style = (Style)FindResource("GhostButton"), Content = "Lock", Margin = new Thickness(0, 0, 8, 0), IsEnabled = !testBusy,
                ToolTip = "Asks for the password again next time. A test build you installed stays.",
            };
            close.Click += (_, _) => forget();
            buttons.Children.Add(close);
        }
        var button = new Button { Style = (Style)FindResource("PrimaryButton"), Content = action, MinWidth = 96, IsEnabled = enabled };
        button.Click += (_, _) => act();
        buttons.Children.Add(button);
        var line = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        line.Children.Add(buttons);
        line.Children.Add(new TextBlock { Style = (Style)FindResource("Body"), Text = text });
        TestBuilds.Children.Add(line);
    }

    void SayAboutTestBuild(string? problem)
    {
        TestProblem.Text = problem ?? "";
        TestProblem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Asks what test builds there are, with the password just typed and the keys from before.</summary>
    async Task LookAtTestBuild(string? password)
    {
        if (testBusy) return;
        testBusy = true;
        SayAboutTestBuild(null);
        ShowTestBuild();
        bool wrong = false;
        try
        {
            testBuilds = await TestBuild.Look(password);
            if (password != null) TestPassword.Clear();
        }
        catch (Exception e)
        {
            wrong = password != null;
            SayAboutTestBuild(TestBuild.Problem(e, password != null));
        }
        testBusy = false;
        ShowTestBuild();
        if (!wrong) return;
        TestPassword.Focus();   // it was off while checking; now another try can be typed right away
        TestPassword.SelectAll();
    }

    void OnTestPassword(object sender, RoutedEventArgs e)
    {
        TestPasswordHint.Visibility = TestPassword.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        TestUnlock.IsEnabled = !testBusy && TestPassword.Password.Trim().Length > 0;
    }

    void OnTestKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && TestUnlock.IsEnabled) OnTestUnlock(sender, e);
    }

    void OnTestUnlock(object sender, RoutedEventArgs e) => _ = LookAtTestBuild(TestPassword.Password.Trim());

    void LockTestBuild(TestBuild.Opened build)
    {
        TestBuild.Lock(build);
        testBuilds.Remove(build);
        SayAboutTestBuild(null);
        ShowTestBuild();
    }

    async void InstallTestBuild(TestBuild.Opened build)
    {
        if (testBusy || !Shell.RequireGameClosed("install the test build")) return;
        (testBusy, installing) = (true, build.Salt);
        SayAboutTestBuild(null);
        ShowTestBuild();
        string? temp = null;
        try
        {
            (var now, temp) = await TestBuild.Download(build);
            if (testBuilds.IndexOf(build) is >= 0 and var at) testBuilds[at] = now;
            Shell.InstallModFile(temp);
        }
        catch (Exception ex)
        {
            SayAboutTestBuild(TestBuild.Problem(ex, false));
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            (testBusy, installing) = (false, null);
            ShowTestBuild();
        }
    }

    void OnTheme(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string id }) return;
        Shell.Settings.Theme = id;
        Shell.Settings.Save();
        Themes.Apply(id, Shell.Settings.Opacity);
        Shell.NotifyChanged();
    }

    void OnOpacity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValue == null) return;
        OpacityValue.Text = $"{e.NewValue:0}%";
        if (loading) return;
        Shell.Settings.Opacity = 1 - e.NewValue / 100;
        Shell.Settings.Save();
        Themes.Apply(Shell.Settings.Theme, Shell.Settings.Opacity);
    }

    void OnLoaderOn(object sender, RoutedEventArgs e) => Shell.SwitchLoaderOn();
    void OnLoaderOff(object sender, RoutedEventArgs e) => Shell.SwitchLoaderOff();
    void OnUninstall(object sender, RoutedEventArgs e) => Shell.UninstallEverything();

    void OnChangeGame(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the Rocket Foundry folder (with RocketFoundry.exe in it)" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string? dir = Game.Validate(dialog.FolderName);
        if (dir == null)
        {
            Dialog.Info("That isn't the Rocket Foundry folder", "Choose the folder that has RocketFoundry.exe and the data_RocketFoundry_windows_x86_64 folder in it.");
            return;
        }
        Shell.SetGame(dir);
    }

    void OnOpenGame(object sender, RoutedEventArgs e)
    {
        if (Shell.Game != null) Shell.OpenFolder(Shell.Game.GameDir);
    }

    void OnOpenMods(object sender, RoutedEventArgs e) => Shell.OpenFolder(ModsPath.Text);

    /// <summary>The accent dot on a theme swatch.</summary>
    sealed class Ellipse : Border
    {
        public Ellipse(string hex)
        {
            Width = 12;
            Height = 12;
            CornerRadius = new CornerRadius(6);
            Background = Themes.Brush(hex);
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 9, 0, 0);
        }
    }
}
