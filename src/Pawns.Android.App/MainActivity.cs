// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Net;
using Android.OS;
using Android.Provider;
using Android.Util;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;

namespace PhonePatcher;

/// <summary>The one page of the app. It shows what <see cref="Maker"/> is doing and what the player can do next.</summary>
[Activity(MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public sealed partial class MainActivity : Activity
{
    const string Guide = "https://github.com/bananabatch/Pawns-Mod-loader/blob/android/docs/ANDROID.md";
    const string Releases = "https://github.com/bananabatch/Pawns-Mod-loader/releases";
    const string AboutBlock = "https://support.google.com/android/answer/17065026";
    const int SaveKey = 1, OpenKey = 2, AllowInstalls = 3, Answer = 4;

    static readonly Color Text = Color.ParseColor("#ECEEF1"), Soft = Color.ParseColor("#A4A9B1"), Accent = Color.ParseColor("#E2792F"), Line = Color.ParseColor("#3A3E45"),
        Panel = Color.ParseColor("#1D1F23"), Bad = Color.ParseColor("#F0837C"), Good = Color.ParseColor("#7FC98B");

    static MainActivity? front;
    LinearLayout page = null!;
    ScrollView scroll = null!;
    TextView? step, detail;
    ProgressBar? bar;

    protected override void OnCreate(Bundle? saved)
    {
        base.OnCreate(saved);
        page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(page);
        SetContentView(scroll);
        page.SetPadding(Dp(22), Dp(22), Dp(22), Dp(22));
        // Android 15 draws apps behind its bars, so this keeps clear of them itself. What scrolls away ends below the clock and not under it.
        scroll.SetOnApplyWindowInsetsListener(new Insets(scroll));
        Maker.Changed += Show;
        Draw();
        if (Maker.Now == Step.Looking || Maker.Now == Step.Home && Maker.Offer == null && Maker.Problem == null) Maker.LookUp();
    }

    protected override void OnDestroy()
    {
        Maker.Changed -= Show;
        base.OnDestroy();
    }

    protected override void OnResume()
    {
        base.OnResume();
        front = this;
        Maker.Refresh();
        AskNow();
    }

    protected override void OnPause()
    {
        if (front == this) front = null;
        base.OnPause();
    }

    /// <summary>Shows Android's "Do you want to install this app?" as soon as the page is in front.</summary>
    public static void AskNow()
    {
        if (front == null || InstallAnswer.Question is not { } question) return;
        InstallAnswer.Question = null;
        front.StartActivityForResult(question, Answer);
    }

    void Show(bool onlyProgress)
    {
        if (!onlyProgress) Draw();
        else if (step != null) ShowProgress(); // not when the marketplace is open
    }

    void ShowProgress()
    {
        step!.Text = Maker.Progress.Title;
        detail!.Text = Maker.Progress.Detail ?? "";
        bar!.Progress = (int)(Maker.Progress.Fraction * 1000);
    }

    // ---- What is on the page ---------------------------------------------------------------------------

    void Draw()
    {
        page.RemoveAllViews();
        step = detail = null;
        bar = null;
        Window!.ClearFlags(WindowManagerFlags.KeepScreenOn);
        if (onMods)
        {
            DrawMods();
            return;
        }

        Add("Pawns Patcher", 26, Text, bottom: 14);
        if (Maker.Problem is { } problem) Problem(problem);

        switch (Maker.Now)
        {
            case Step.Looking:
                Add("Looking for the newest version of the game…", 16, Soft);
                WithoutInternet();
                break;
            case Step.Making:
                Working("You can turn the screen off or open another app. This goes on by itself.");
                Button("Cancel", Maker.Cancel);
                Add("Meanwhile you can pick mods for it.", 16, Soft, top: 12);
                ModsButton();
                break;
            case Step.Installing:
                Working(Maker.Progress.Fraction < 1 ? "Stay on this page until Android asks you." : null);
                if (Maker.Progress.Fraction >= 1) Link("Nothing happens? Go back", Maker.StopWaiting);
                break;
            case Step.Made:
                Add("The modded game is ready.", 18, Text);
                Add("It gets its own icon, “Modded RF (Pawns)”, beside the normal game. The normal game and its worlds stay as they are.", 16, Soft);
                Add("Android asks whether you want to install it. It may also warn you, because it only knows apps from makers that are registered with Google, and this one was just made on your phone.", 16, Soft);
                if (Maker.Installed != null) Add("Save and close the modded game first if it is open. Android closes it for the update.", 16, Soft);
                Button("Install", TryInstall, main: true);
                Link("About Android's block for unknown apps", () => Open(AboutBlock));
                break;
            default:
                if (Maker.Offer == null)
                {
                    Button("Try again", Maker.LookUp, main: true);
                    WithoutInternet();
                }
                else if (Maker.Installed is not { } version) First();
                else if (Maker.IsNewer) Newer(version);
                else Ready(version);
                break;
        }

        Add("", 8, Soft);
        Add($"Version {PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName}, a test version. This is a fan project. It isn't made or supported by the developers of Rocket Foundry, so please don't send them problems with the modded game.", 13, Soft, top: 18);
        Link("Guide and help", () => Open(Guide));
        Link("Newer versions of this app", () => Open(Releases));
        Link("Licenses", Licenses);
    }

    /// <summary>What works without knowing the newest version.</summary>
    void WithoutInternet()
    {
        if (Maker.Installed == null) return;
        Button("Open the modded game", OpenGame);
        ModsButton();
        KeyLinks();
    }

    void First()
    {
        Add("Rocket Foundry with code mods, made right here on your phone. No PC needed.", 18, Text);
        Add("The normal Rocket Foundry for Android can't run code mods. This app makes a second one that can. It takes the official game, adds Pawns Mod Loader and installs it beside the normal one, which stays as it is, with its worlds.", 16, Soft);
        Needs();
        Button(Maker.MadeBefore ? "Go on to installing" : "Make the modded game", TryMake, main: true);
        ModsButton();
        if (!File.Exists(Maker.KeyFile)) Link("Did you make it before, on a PC or another phone? Use a key you saved", PickKey);
        else Link("Use a key you saved", PickKey);
        FreeUp();
    }

    void Newer(string version)
    {
        Add(version == Maker.Offer!.Version ? "There is an improved version of your modded game." : $"Rocket Foundry {Maker.Offer.Version} is out. Your modded game is {version}.", 18, Text);
        Add("Your worlds, your mods and what you allowed stay. Some mods may need an update from their makers before they work with a new version of the game.", 16, Soft);
        OtherKey();
        Needs();
        Button(Maker.MadeBefore ? "Go on to installing" : "Make the new version", TryMake, main: true);
        Button("Open the modded game", OpenGame);
        ModsButton();
        KeyLinks();
        FreeUp();
    }

    /// <summary>The game was made on a PC, on another phone or before this app was removed. With this app's key, Android would refuse to update it.</summary>
    void OtherKey()
    {
        if (Maker.Key is not (KeyFit.NoKey or KeyFit.Other)) return;
        Add("Your modded game was signed with a key this app doesn't have. Take that key first, or Android won't put a new version over it. "
            + "If the key is gone, export your worlds in the game and remove it (don't keep its data). Then you can make it anew.", 16, Accent);
        Button("Use the key you saved", PickKey);
    }

    void Ready(string version)
    {
        Add($"Your modded game is up to date ({version}).", 18, Text);
        Button("Open the modded game", OpenGame, main: true);
        ModsButton();
        Add("In the game, your mods are under CODE MODS on the main menu. There you can also add a mod file (it ends in .spacemod) from your phone.", 16, Soft);
        Add("When a new version of the game comes out, open this app again and make the new one.", 16, Soft, top: 16);
        OtherKey();
        KeyLinks();
        FreeUp();
    }

    void FreeUp()
    {
        if (Maker.Kept is > 20_000_000 and var kept) Link($"Free up {Size(kept)}", () => Ask("Delete the downloads?", "Your modded game, its worlds and your key stay. The next time, everything is downloaded again.", "Delete", Maker.FreeSpace));
    }

    void Needs()
    {
        long left = Maker.StillToDownload;
        string text = left > 5_000_000
            ? $"It downloads about {Size(left)} from the game's own site and from Microsoft, and needs about 2.5 GB of free space while it works."
            : "Everything is downloaded already.";
        Add(text, 16, Soft);
        if (left > 5_000_000 && ((ConnectivityManager)GetSystemService(ConnectivityService)!).IsActiveNetworkMetered)
            Add("Your phone says that this connection may cost money. Better use Wi-Fi.", 16, Accent);
    }

    void KeyLinks()
    {
        if (!File.Exists(Maker.KeyFile)) return;
        Add("Your key", 16, Text, top: 18);
        Add("Only this app has the key your modded game is signed with. If you remove Pawns Patcher or clear its storage, the key is gone and the game can't be updated any more. Save a copy first, and don't give it to anyone.", 15, Soft);
        Link("Save a copy of my key", () => AskAndroid(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/x-pkcs12")!.PutExtra(Intent.ExtraTitle, "Pawns phone key.pfx"), SaveKey));
        if (KeyBefore is { } before) Link("Go back to the key from before", () => Ask("Go back to the key from before?", "The key you use now is kept, so you can change back again.", "Go back", () => Swap(before)));
        Link("Use a key you saved", PickKey);
    }

    void Working(string? note)
    {
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        step = Add("", 18, Text);
        bar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        page.AddView(bar, Wide(Dp(10), Dp(10)));
        detail = Add("", 16, Soft);
        ShowProgress();
        if (note != null) Add(note, 15, Soft, top: 8);
    }

    void Problem(Problem problem)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical, Background = Box(Panel, Bad) };
        box.SetPadding(Dp(16), Dp(14), Dp(16), Dp(8));
        page.AddView(box, Wide(0, Dp(18)));
        Add(problem.Message, 16, Text, into: box);
        Add(problem.WhatToDo, 15, Soft, into: box);
        Link("Copy the details", () =>
        {
            ((ClipboardManager)GetSystemService(ClipboardService)!).PrimaryClip = ClipData.NewPlainText("Pawns Patcher", problem.Details);
            Toast.MakeText(this, "Copied", ToastLength.Short)!.Show();
        }, box);
    }

    // ---- What the buttons do ---------------------------------------------------------------------------

    void TryMake()
    {
        // Without this the notification stays hidden, but the work goes on all the same.
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions(new[] { Android.Manifest.Permission.PostNotifications }, 0);
        Maker.Start();
    }

    void TryInstall()
    {
        if (PackageManager!.CanRequestPackageInstalls())
        {
            Maker.Install();
            return;
        }
        Ask("Allow this app to install the game?", "Android asks for this once. On the next page, switch on “Allow from this source” for Pawns Patcher and come back. You can switch it off again afterwards.", "Go there",
            () => AskAndroid(new Intent(Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + PackageName)), AllowInstalls));
    }

    void OpenGame()
    {
        if (Maker.OpenGame is { } game) StartActivity(game);
    }

    void PickKey() => AskAndroid(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*"), OpenKey);

    protected override void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (request == AllowInstalls)
        {
            if (PackageManager!.CanRequestPackageInstalls()) Maker.Install();
            else Maker.Say(new Problem("Android doesn't let this app install the game yet.",
                "Tap Install to go to that page again. If the switch there is grey, your phone blocks apps from outside the Play Store. On Samsung phones that is Auto Blocker, on a child's phone it is the parents' choice. Whether to change that is up to you.", "CanRequestPackageInstalls is false"));
        }
        if (request == Answer) Maker.Answered(); // the answer itself comes to InstallAnswer
        if (result != Result.Ok || data?.Data is not { } file) return;
        try
        {
            if (request == SaveKey)
            {
                using Stream to = ContentResolver!.OpenOutputStream(file, "wt")!;
                to.Write(File.ReadAllBytes(Maker.KeyFile));
                Toast.MakeText(this, "Your key is saved", ToastLength.Long)!.Show();
            }
            else if (request == OpenKey)
            {
                using Stream from = ContentResolver!.OpenInputStream(file)!;
                TakeKey(from);
                Maker.Say(null);
                Toast.MakeText(this, "From now on this key is used", ToastLength.Long)!.Show();
                Maker.LookUp();
            }
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Maker.Say(request == SaveKey
                ? new Problem("The key could not be saved there.", "Choose another place and try again.", e.ToString())
                : new Problem("This isn't a key of the patcher.", "Pick the file you saved with “Save a copy of my key”. It ends in .pfx. Your key was not changed.", e.ToString()));
        }
    }

    static void TakeKey(Stream from)
    {
        var data = new MemoryStream();
        var buffer = new byte[4096];
        for (int read; (read = from.Read(buffer)) > 0;)
        {
            data.Write(buffer, 0, read);
            if (data.Length > 100_000) throw new CryptographicException("much too big for a key");
        }
        using (X509Certificate2 key = X509CertificateLoader.LoadPkcs12(data.ToArray(), "", X509KeyStorageFlags.EphemeralKeySet))
        using (RSA rsa = key.GetRSAPrivateKey() ?? throw new CryptographicException("no private key in it"))
            if (rsa.KeySize < 2048) throw new CryptographicException("the key is too short");

        Directory.CreateDirectory(Path.GetDirectoryName(Maker.KeyFile)!);
        string part = Maker.KeyFile + ".part";
        using (FileStream to = File.Create(part))
        {
            data.WriteTo(to);
            to.Flush(flushToDisk: true);
        }
        KeepKey();
        File.Move(part, Maker.KeyFile, overwrite: true); // so there is always a key
    }

    // The key from before is kept: it may still be needed for the game that is installed now.
    const string Before = "phone-key.before-";

    static void KeepKey()
    {
        if (File.Exists(Maker.KeyFile)) File.Copy(Maker.KeyFile, Path.Combine(Path.GetDirectoryName(Maker.KeyFile)!, $"{Before}{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.pfx"));
    }

    static string? KeyBefore => Directory.Exists(Path.GetDirectoryName(Maker.KeyFile)) ? Directory.GetFiles(Path.GetDirectoryName(Maker.KeyFile)!, Before + "*").OrderBy(f => f, StringComparer.Ordinal).LastOrDefault() : null;

    void Swap(string before)
    {
        try
        {
            KeepKey();
            File.Move(before, Maker.KeyFile, overwrite: true);
            Maker.LookUp();
        }
        catch (IOException e) { Maker.Say(Maker.Explain(e)); }
    }

    void Licenses()
    {
        string Read(string name) { using var r = new StreamReader(Assets!.Open(name)); return r.ReadToEnd(); }
        var text = new TextView(this) { Text = Read("THIRD-PARTY-NOTICES.txt") + "\n\nPawns Patcher itself:\n\n" + Read("LICENSE.txt"), TextSize = 12 };
        text.SetPadding(Dp(20), Dp(12), Dp(20), Dp(12));
        var scroll = new ScrollView(this);
        scroll.AddView(text);
        new AlertDialog.Builder(this).SetTitle("Licenses")!.SetView(scroll)!.SetPositiveButton("Close", (_, _) => { })!.Show();
    }

    /// <summary>Opens a page of Android that gives an answer. Not every phone has all of them.</summary>
    void AskAndroid(Intent page, int request)
    {
        try { StartActivityForResult(page, request); }
        catch (ActivityNotFoundException e) { Maker.Say(new Problem("This needs a page of Android that your phone doesn't have.", "The patcher for Windows works without it.", e.ToString())); }
    }

    void Open(string address)
    {
        try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address))); }
        catch (ActivityNotFoundException) { Toast.MakeText(this, address, ToastLength.Long)!.Show(); }
    }

    void Ask(string title, string text, string yes, Action then) =>
        new AlertDialog.Builder(this).SetTitle(title)!.SetMessage(text)!.SetNegativeButton("Cancel", (_, _) => { })!.SetPositiveButton(yes, (_, _) => then())!.Show();

    // ---- Building blocks -------------------------------------------------------------------------------

    static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : $"{bytes / 1e6:0} MB";

    int Dp(float dp) => (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, dp, Resources!.DisplayMetrics);

    static LinearLayout.LayoutParams Wide(int top, int bottom) => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = top, BottomMargin = bottom };

    TextView Add(string text, float size, Color color, float top = 0, float bottom = 10, LinearLayout? into = null)
    {
        var view = new TextView(this) { Text = text, TextSize = size };
        view.SetTextColor(color);
        view.SetLineSpacing(0, 1.15f);
        (into ?? page).AddView(view, Wide(Dp(top), Dp(bottom)));
        return view;
    }

    void Button(string text, Action pressed, bool main = false, LinearLayout? into = null)
    {
        var button = new Button(this) { Text = text, TextSize = 17, Background = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(Color.Argb(60, 255, 255, 255)), Box(main ? Accent : into != null ? Line : Panel, main ? Accent : Line), null) };
        button.SetAllCaps(false);
        button.SetTextColor(Color.White);
        button.SetMinHeight(Dp(54));
        button.StateListAnimator = null;
        button.Click += (_, _) => pressed();
        (into ?? page).AddView(button, Wide(Dp(10), Dp(6)));
    }

    void Link(string text, Action pressed, LinearLayout? into = null)
    {
        var view = new TextView(this) { Text = text, TextSize = 16, Clickable = true, Focusable = true, Gravity = GravityFlags.CenterVertical };
        view.SetTextColor(Accent);
        view.SetMinHeight(Dp(48));
        view.Click += (_, _) => pressed();
        (into ?? page).AddView(view, Wide(0, 0));
    }

    GradientDrawable Box(Color fill, Color line)
    {
        var box = new GradientDrawable();
        box.SetColor(fill);
        box.SetStroke(Dp(1), line);
        box.SetCornerRadius(Dp(4));
        return box;
    }

    sealed class Insets : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        readonly View all;
        public Insets(View all) => this.all = all;

        public WindowInsets OnApplyWindowInsets(View? view, WindowInsets? insets)
        {
#pragma warning disable CA1422, CA1416 // the newer calls need Android 11, and these still say the same
            all.SetPadding(insets!.SystemWindowInsetLeft, insets.SystemWindowInsetTop, insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom);
#pragma warning restore CA1422, CA1416
            return insets;
        }
    }
}
