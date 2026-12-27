// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gtk;
using Pawns.Install;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

sealed class SettingsPage : Page
{
    static readonly (string Id, string Name)[] colours = { ("system", "Same as the desktop"), ("light", "Light"), ("dark", "Dark") };

    readonly Adw.ActionRow loader, game, mods;
    readonly Button on, off;

    readonly Adw.PasswordEntryRow testPassword = Adw.PasswordEntryRow.New();
    readonly Adw.ActionRow test;
    readonly Label testProblem = Ui.Text("", "error");
    readonly Button testUnlock, testLock, testInstall;
    Marketplace.Listing? testBuild;
    bool testBusy;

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
        test = Ui.Row("");
        test.SubtitleLines = 0;
        testLock = Ui.Button("Lock", LockTestBuild);
        testLock.TooltipText = "Asks for the password again next time. A test build you installed stays.";
        testInstall = Ui.Button("", () => _ = InstallTestBuild(), "suggested-action");
        test.AddSuffix(testLock);
        test.AddSuffix(testInstall);
        testProblem.Visible = false;

        var remove = Ui.Row("Uninstall Pawns Mod Loader", "Takes the loader out of the game, restores the original game file and deletes the loader's settings. Your mods stay installed.");
        remove.AddSuffix(Ui.Button("Uninstall completely", () => Shell.UninstallEverything(), "destructive-action"));

        Widget = Ui.Scroll(Ui.Column(24,
            Ui.Group("Appearance", "", colour),
            Ui.Group("Pawns Mod Loader in the game", "While it is on, the game's usage statistics and crash reports aren't sent, so trouble caused by mods doesn't end up with the game's developers. Your own choices in the game's settings come back when you switch the loader off.", loader),
            Ui.Group("Game", "", game, mods),
            Ui.Column(8, Ui.Group("Pawns test build", "Early builds for testers. You need the password for them.", testPassword, test), testProblem),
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

    /// <summary>The password box while it is locked, the build and its button once it isn't.</summary>
    void ShowTestBuild()
    {
        bool open = TestBuild.Unlocked;
        testPassword.Visible = !open;
        test.Visible = open;
        testPassword.Sensitive = !testBusy;
        testUnlock.Label = testBusy ? "Checking…" : "Unlock";
        testUnlock.Sensitive = !testBusy && testPassword.GetText().Trim().Length > 0;
        if (!open) return;
        (string about, testInstall.Label, testInstall.Sensitive) = TestBuild.Describe(testBuild, testBusy);
        string[] lines = about.Split('\n', 2);
        test.Title = lines[0];
        test.Subtitle = lines.Length > 1 ? lines[1] : "";
        testLock.Sensitive = !testBusy;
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

    void LockTestBuild()
    {
        TestBuild.Lock();
        testBuild = null;
        SayAboutTestBuild(null);
        ShowTestBuild();
    }

    /// <summary>Asks what test build there is, with the password just typed or the key from last time.</summary>
    async Task LookAtTestBuild(string? password)
    {
        if (testBusy) return;
        (testBusy, testBuild) = (true, null);
        SayAboutTestBuild(null);
        ShowTestBuild();
        try
        {
            testBuild = await TestBuild.Look(password);
            testPassword.SetText("");
        }
        catch (Exception e)
        {
            SayAboutTestBuild(TestBuild.Problem(e, password != null));
        }
        testBusy = false;
        ShowTestBuild();
        if (password == null || TestBuild.Unlocked) return;
        testPassword.GrabFocus();   // it was off while checking; now another try can be typed right away
        testPassword.SelectRegion(0, -1);
    }

    async Task InstallTestBuild()
    {
        if (testBuild == null) { await LookAtTestBuild(null); return; }
        if (testBusy || !Shell.RequireGameClosed("install the test build")) return;
        testBusy = true;
        SayAboutTestBuild(null);
        ShowTestBuild();
        string? temp = null;
        try
        {
            (testBuild, temp) = await TestBuild.Download();
            Shell.InstallModFile(temp);
        }
        catch (Exception e)
        {
            SayAboutTestBuild(TestBuild.Problem(e, false));
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            testBusy = false;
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
