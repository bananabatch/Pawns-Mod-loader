// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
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
[Activity(MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity
{
    const string Guide = "https://github.com/bananabatch/Pawns-Mod-loader/blob/android/docs/ANDROID.md";
    const string Mods = "https://github.com/bananabatch/pawns-marketplace/tree/main/mods";
    const string Releases = "https://github.com/bananabatch/Pawns-Mod-loader/releases";
    const string AboutBlock = "https://support.google.com/android/answer/17065026";
    const int SaveKey = 1, OpenKey = 2, AllowInstalls = 3, Answer = 4;

    static readonly Color Text = Color.ParseColor("#ECEEF1"), Soft = Color.ParseColor("#A4A9B1"), Accent = Color.ParseColor("#E2792F"), Line = Color.ParseColor("#3A3E45"),
        Panel = Color.ParseColor("#1D1F23"), Bad = Color.ParseColor("#F0837C");

    static MainActivity? front;
    LinearLayout page = null!;
    TextView? step, detail;
    ProgressBar? bar;

    protected override void OnCreate(Bundle? saved)
    {
        base.OnCreate(saved);
        page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(page);
        SetContentView(scroll);
        // Android 15 draws apps behind its bars, so the page keeps clear of them itself.
        scroll.SetOnApplyWindowInsetsListener(new Insets(page, Dp(22)));
        Maker.Changed += Show;
        Draw();
        if (Maker.Now == Step.Looking) Maker.LookUp();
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
        if (onlyProgress && step != null) ShowProgress();
        else Draw();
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

        Add("Pawns Patcher", 26, Text, bottom: 14);
        if (Maker.Problem is { } problem) Problem(problem);

        switch (Maker.Now)
        {
            case Step.Looking:
                Add("Looking for the newest version of the game…", 16, Soft);
                break;
            case Step.Making:
                Working("You can turn the screen off or open another app. This goes on by itself.");
                Button("Cancel", Maker.Cancel);
                break;
            case Step.Installing:
                Working(null);
                break;
            case Step.Made:
                Add("The modded game is ready.", 18, Text);
                Add("It gets its own icon, “Modded RF (Pawns)”, beside the normal game. The normal game and its worlds stay as they are.", 16, Soft);
                Add("Android asks whether you want to install it. It may also warn you, because it only knows apps from makers that are registered with Google, and this one was just made on your phone.", 16, Soft);
                Button("Install", TryInstall, main: true);
                Link("About Android's block for unknown apps", () => Open(AboutBlock));
                break;
            default:
                if (Maker.Offer == null) Button("Try again", Maker.LookUp, main: true);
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

    void First()
    {
        Add("Rocket Foundry with code mods, made right here on your phone. No PC needed.", 18, Text);
        Add("The normal Rocket Foundry for Android can't run code mods. This app makes a second one that can. It takes the official game, adds Pawns Mod Loader and installs it beside the normal one, which stays as it is, with its worlds.", 16, Soft);
        Needs();
        Button("Make the modded game", TryMake, main: true);
        if (!File.Exists(Maker.KeyFile)) Link("Did you make it before, on a PC or another phone? Use a key you saved", PickKey);
        else Link("Use a key you saved", PickKey);
    }

    void Newer(string version)
    {
        Add(version == Maker.Offer!.Version ? "There is a newer mod loader for your modded game." : $"Rocket Foundry {Maker.Offer.Version} is out. Your modded game is {version}.", 18, Text);
        Add("Your worlds, your mods and what you allowed stay. Some mods may need an update from their makers before they work with a new version of the game.", 16, Soft);
        if (!File.Exists(Maker.KeyFile))
        {
            // Made on a PC, on another phone or before this app was removed. With a new key, Android would refuse to update it.
            Add("Your modded game was signed with a key this app doesn't have. Take that key first, or Android won't put the new version over it.", 16, Accent);
            Button("Use the key you saved", PickKey);
        }
        Needs();
        Button("Make the new version", TryMake, main: true);
        Button("Open the modded game", OpenGame);
        KeyLinks();
    }

    void Ready(string version)
    {
        Add($"Your modded game is up to date ({version}).", 18, Text);
        Add("To add mods, download a mod file (it ends in .spacemod), open the modded game, tap CODE MODS and then ADD A MOD.", 16, Soft);
        Button("Open the modded game", OpenGame, main: true);
        Button("Get free mods", () => Open(Mods));
        Add("When a new version of the game comes out, open this app again and make the new one.", 16, Soft, top: 16);
        KeyLinks();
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
        Add("The modded game is signed with a key that was made on this phone. Without it the game can't be updated. Save a copy somewhere safe, and don't give it to anyone.", 15, Soft);
        Link("Save a copy of my key", () => StartActivityForResult(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/x-pkcs12")!.PutExtra(Intent.ExtraTitle, "Pawns phone key.pfx"), SaveKey));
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
            () => StartActivityForResult(new Intent(Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + PackageName)), AllowInstalls));
    }

    void OpenGame()
    {
        if (Maker.OpenGame is { } game) StartActivity(game);
    }

    void PickKey() => StartActivityForResult(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*"), OpenKey);

    protected override void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (request == AllowInstalls && PackageManager!.CanRequestPackageInstalls()) Maker.Install();
        if (request == Answer) page.PostDelayed(Maker.StopWaiting, 1500); // the answer itself comes to InstallAnswer, usually before this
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
                Toast.MakeText(this, "The next game is made with this key", ToastLength.Long)!.Show();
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
        // The key from before is kept beside it: it may still be needed for the game that is installed now.
        if (File.Exists(Maker.KeyFile)) File.Move(Maker.KeyFile, Path.ChangeExtension(Maker.KeyFile, $".before-{DateTime.UtcNow:yyyyMMdd-HHmmss}.pfx"));
        File.WriteAllBytes(Maker.KeyFile + ".part", data.ToArray());
        File.Move(Maker.KeyFile + ".part", Maker.KeyFile);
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

    void Button(string text, Action pressed, bool main = false)
    {
        var button = new Button(this) { Text = text, TextSize = 17, Background = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(Color.Argb(60, 255, 255, 255)), Box(main ? Accent : Panel, main ? Accent : Line), null) };
        button.SetAllCaps(false);
        button.SetTextColor(Color.White);
        button.SetMinHeight(Dp(54));
        button.StateListAnimator = null;
        button.Click += (_, _) => pressed();
        page.AddView(button, Wide(Dp(10), Dp(6)));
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
        readonly View page;
        readonly int edge;
        public Insets(View page, int edge) => (this.page, this.edge) = (page, edge);

        public WindowInsets OnApplyWindowInsets(View? view, WindowInsets? insets)
        {
#pragma warning disable CA1422, CA1416 // the newer calls need Android 11, and these still say the same
            page.SetPadding(edge + insets!.SystemWindowInsetLeft, edge + insets.SystemWindowInsetTop, edge + insets.SystemWindowInsetRight, edge + insets.SystemWindowInsetBottom);
#pragma warning restore CA1422, CA1416
            return insets;
        }
    }
}
