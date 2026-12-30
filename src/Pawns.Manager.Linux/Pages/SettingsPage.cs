// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gtk;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class SettingsPage : Page
{
    static readonly (string Id, string Name)[] colours = { ("system", "Same as the desktop"), ("light", "Light"), ("dark", "Dark") };

    readonly Adw.ActionRow loader, game, mods;
    readonly Button on, off;

    readonly Adw.PasswordEntryRow testPassword = Adw.PasswordEntryRow.New();
    readonly Adw.PreferencesGroup testGroup;
    readonly List<Adw.ActionRow> testRows = new();
    readonly Label testProblem = Ui.Text("", "error");
    readonly Button testUnlock;
    List<TestBuild.Opened> testBuilds = new();
    bool testBusy;
    string? installing;                                  // the salt of the build that is being downloaded

    public SettingsPage()
    {
        var colour = Adw.ComboRow.New();
        colour.Title = "Colours";
        colour.Subtitle = "Of this window, not of the game";
        colour.Model = StringList.New(colours.Select(c => c.Name).ToArray());
        colour.Selected = (uint)Math.Max(0, Array.FindIndex(colours, c => c.Id == Shell.Settings.Theme));
        colour.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected" || colour.Selected >= colours.Length) return;
            Shell.Settings.Theme = colours[colour.Selected].Id;
            Shell.Settings.Save();
            Ui.ApplyColours();
        };

        loader = Ui.Row("");
        on = Ui.Button("", () => Shell.SwitchLoaderOn(), "suggested-action");
        off = Ui.Button("Un-inject", () => Shell.SwitchLoaderOff());
        off.TooltipText = "Restores the game's original file. The loader stays here so you can switch it back on any time.";
        loader.AddSuffix(off);
        loader.AddSuffix(on);

        game = Ui.Row("Rocket Foundry folder");
        game.SubtitleSelectable = true;
        game.AddSuffix(Ui.Button("Change…", ChangeGame));
        game.AddSuffix(Ui.IconButton("folder-open-symbolic", "Open the game's folder", () => { if (Shell.Game != null) Shell.OpenFolder(Shell.Game.GameDir); }));
        mods = Ui.Row("Mods folder");
        mods.SubtitleSelectable = true;
        mods.AddSuffix(Ui.IconButton("folder-open-symbolic", "Open the mods folder", () => Shell.OpenFolder(mods.Subtitle!)));

        testPassword.Title = "Password";
        testUnlock = Ui.Button("Unlock", Unlock, "suggested-action");
        testPassword.AddSuffix(testUnlock);
        testPassword.OnEntryActivated += (_, _) => Unlock();
        testPassword.OnNotify += (_, e) => { if (e.Pspec.GetName() == "text") testUnlock.Sensitive = !testBusy && testPassword.GetText().Trim().Length > 0; };
        testGroup = Ui.Group("Pawns test build", "Early builds for testers. Each has its own password, and the one you type opens yours.", testPassword);
        testProblem.Visible = false;

        var remove = Ui.Row("Uninstall Pawns Mod Loader", "Takes the loader out of the game, restores the original game file and deletes the loader's settings. Your mods stay installed.");
        remove.AddSuffix(Ui.Button("Uninstall completely", () => Shell.UninstallEverything(), "destructive-action"));

        Widget = Ui.Scroll(Ui.Column(24,
            Ui.Group("Appearance", "", colour),
            Ui.Group("Pawns Mod Loader in the game", "While it is on, the game's usage statistics and crash reports aren't sent, so trouble caused by mods doesn't end up with the game's developers. Your own choices in the game's settings come back when you switch the loader off.", loader),
            Ui.Group("Game", "", game, mods),
            Ui.Column(8, testGroup, testProblem),
            Ui.Group("Remove", "", remove)));
    }

    public override Widget Widget { get; }

    public override void Opened()
    {
        Refresh();
        if (TestBuild.Unlocked) _ = LookAtTestBuild(null);
    }

    public override void Refresh()
    {
        ShowTestBuild();
        game.Subtitle = Shell.Game?.GameDir ?? (Shell.Searching ? "Looking for it…" : $"Not found. Choose the folder with {Game.ExeName} in it.");
        mods.Subtitle = Shell.Game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot;
        var state = Shell.Loader;
        (loader.Title, loader.Subtitle, on.Label) = state switch
        {
            LoaderState.On => ("On", "The loader is injected into the game. Code mods you allow run every time Rocket Foundry starts.", "Re-inject"),
            LoaderState.Outdated => ("Update ready", "The loader is on, and this app has a newer version of it. Update to get the fixes.", "Update loader"),
            LoaderState.Off => ("Off", "The loader is installed but not injected, so the game runs unmodified. Switch it back on any time.", "Inject into game"),
            LoaderState.RemovedByUpdate => ("Needs a re-inject", "Updating Rocket Foundry takes the loader out. Inject again to switch it back on. The mods you allowed stay allowed.", "Inject into game"),
            LoaderState.NotInstalled => ("Not installed", "Install the loader into the game to run code mods. The game's original file is backed up first.", "Install into game"),
            _ => ("No game", "Choose the game's folder below first.", "Inject into game"),
        };
        on.Sensitive = state != LoaderState.NoGame;
        off.Visible = state is LoaderState.On or LoaderState.Outdated;
    }

    /// <summary>The password box, and below it a row for every build that is open here.</summary>
    void ShowTestBuild()
    {
        testPassword.Sensitive = !testBusy;
        testUnlock.Label = testBusy && installing == null ? "Checking…" : "Unlock";
        testUnlock.Sensitive = !testBusy && testPassword.GetText().Trim().Length > 0;
        foreach (var row in testRows) testGroup.Remove(row);
        testRows.Clear();
        foreach (var build in testBuilds)
        {
            var (about, action, canInstall) = TestBuild.Describe(build, installing == build.Salt);
            AddTestRow(about, action, canInstall && !testBusy, () => _ = InstallTestBuild(build), () => LockTestBuild(build));
        }
        if (testBuilds.Count == 0 && TestBuild.Unlocked)
            AddTestRow(testBusy ? "Looking for the newest one…" : "A test build is unlocked on this computer.", "Try again", !testBusy, () => _ = LookAtTestBuild(null), null);
    }

    void AddTestRow(string about, string action, bool enabled, Action act, Action? forget)
    {
        string[] lines = about.Split('\n', 2);
        var row = Ui.Row(lines[0], lines.Length > 1 ? lines[1] : "");
        row.SubtitleLines = 0;
        if (forget != null)
        {
            var close = Ui.Button("Lock", forget);
            close.TooltipText = "Asks for the password again next time. A test build you installed stays.";
            close.Sensitive = !testBusy;
            row.AddSuffix(close);
        }
        var button = Ui.Button(action, act, "suggested-action");
        button.Sensitive = enabled;
        row.AddSuffix(button);
        testGroup.Add(row);
        testRows.Add(row);
    }

    void SayAboutTestBuild(string? problem)
    {
        testProblem.SetText(problem ?? "");
        testProblem.Visible = problem != null;
    }

    void Unlock()
    {
        if (testPassword.GetText().Trim() is { Length: > 0 } password) _ = LookAtTestBuild(password);
    }

    void LockTestBuild(TestBuild.Opened build)
    {
        TestBuild.Lock(build);
        testBuilds.Remove(build);
        SayAboutTestBuild(null);
        ShowTestBuild();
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
            if (password != null) testPassword.SetText("");
        }
        catch (Exception e)
        {
            wrong = password != null;
            SayAboutTestBuild(TestBuild.Problem(e, password != null));
        }
        testBusy = false;
        ShowTestBuild();
        if (!wrong) return;
        testPassword.GrabFocus();   // it was off while checking; now another try can be typed right away
        testPassword.SelectRegion(0, -1);
    }

    async Task InstallTestBuild(TestBuild.Opened build)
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
        catch (Exception e)
        {
            SayAboutTestBuild(TestBuild.Problem(e, false));
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            (testBusy, installing) = (false, null);
            ShowTestBuild();
        }
    }

    static void ChangeGame() => _ = Ui.Try(async () =>
    {
        var dialog = FileDialog.New();
        dialog.Title = "Choose the Rocket Foundry folder";
        if (await dialog.SelectFolderAsync(Shell.Window!.Widget) is not { } folder) return;
        if (Game.Validate(folder.GetPath()) is not { } dir)
            Dialog.Info("That isn't the Rocket Foundry folder", $"Choose the folder that has {Game.ExeName} and the data_RocketFoundry_linuxbsd_x86_64 folder in it.");
        else if (dir.StartsWith("/run/", StringComparison.Ordinal) && dir.Contains("/doc/"))
            // A stand-in the desktop makes for folders the Flatpak has no access to. The game can't start from there.
            Dialog.Info("This app isn't allowed to use that folder", "Move the game into your home folder, or allow the folder in an app like Flatseal, then choose it again.");
        else
            Shell.SetGame(dir);
    });
}
