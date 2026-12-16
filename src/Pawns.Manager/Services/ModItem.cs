// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pawns.Shared;

namespace Pawns.Manager.Services;

public enum Tone { Neutral, Good, Warn, Bad }

/// <summary>One installed mod as shown on the Home page.</summary>
public sealed class ModItem
{
    public required PawnsPackage Package { get; init; }
    public string Id => Package.Id;
    public string Name => Package.Name;
    public string Byline => string.IsNullOrWhiteSpace(Package.Author) ? $"{KindLabel}, version {Package.Version}" : $"{KindLabel} by {Package.Author}, version {Package.Version}";
    public string Description => string.IsNullOrWhiteSpace(Package.Description)
        ? (Package.HasCode ? "A code mod." : "A game mod made with the mod creator.")
        : Package.Description;
    public bool HasCode => Package.HasCode;
    public string KindLabel => HasCode ? "Code mod" : "Game mod";

    public ImageSource? Icon { get; init; }
    public string Initials { get; init; } = "";
    public Brush PlaceholderBrush { get; init; } = Brushes.Gray;
    public bool HasIcon => Icon != null;

    public string Status { get; init; } = "";
    public string StatusDetail { get; init; } = "";
    public string StatusTip => HasError ? Error! : StatusDetail;
    public Tone Tone { get; init; }
    public string? Error { get; init; }
    public bool HasError => !string.IsNullOrEmpty(Error);

    public bool Enabled { get; init; }
    public bool NeedsApproval { get; init; }
    public bool Banned { get; init; }
    public bool CanToggle => HasCode && !Banned;
    /// <summary>A game mod has nothing to say here, and one waiting for approval has a button instead.</summary>
    public bool ShowStatus => Banned || (HasCode && !NeedsApproval);
    public string CodeHash { get; init; } = "";

    /// <summary>Builds the list: every installed mod, with its state worked out from settings and the live game.</summary>
    public static List<ModItem> Build(Game? game, List<string> problems)
    {
        string modsRoot = game?.ModsRoot ?? Pawns.Install.ModInstaller.DefaultModsRoot;
        var packages = PawnsPackage.ScanInstalled(modsRoot, problems);
        LoaderSettings? settings = null;
        LoaderStatus? status = null;
        bool loaderOn = false, live = false;
        string? gameVersion = game?.Version;
        if (game != null)
        {
            settings = LoaderSettings.Load(game.Injector.LoaderDir);
            loaderOn = game.Injector.IsHooked && game.Injector.HasLoaderFiles;
            status = game.ReadStatus();
            live = game.IsLive(status);
        }

        var bans = Shell.Bans;
        var items = new List<ModItem>();
        foreach (var p in packages.OrderBy(p => p.HasCode ? 0 : 1).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            string hash = p.HasCode ? p.CodeHash() : "";
            bool disabled = settings?.IsDisabled(p.Id) ?? false;
            bool approved = !p.HasCode || (settings?.IsApproved(p.Id, hash) ?? false);
            (string State, string? Error) liveState = default;
            bool hasLive = live && status!.Mods.TryGetValue(p.Id, out liveState);

            string text, detail;
            Tone tone;
            string? error = null;
            bool banned = bans.TryGetValue(p.Id, out string? reason);
            if (banned)
            {
                (text, detail, tone) = ("Banned", Shell.BanText(p.Name, reason!, p.HasCode), Tone.Bad);
                if (hasLive && liveState.State == "loaded") (text, detail) = ("Banned, stops on restart", detail + " It is still running in the open game.");
            }
            else if (!p.HasCode)
            {
                (text, detail, tone) = ("Game mod", "Loaded by the game itself. Pick it for a Sandbox world to use it.", Tone.Neutral);
            }
            else if (disabled)
            {
                (text, detail, tone) = hasLive && liveState.State == "loaded"
                    ? ("Off on restart", "Still running in the open game. It stops the next time the game starts.", Tone.Neutral)
                    : ("Off", "Switched off. Its code won't run.", Tone.Neutral);
            }
            else if (!approved)
            {
                (text, detail, tone) = ("Needs your OK", "This mod has code you haven't allowed yet, so it won't run.", Tone.Warn);
            }
            else if (!loaderOn)
            {
                (text, detail, tone) = ("Loader off", "Pawns Mod Loader is switched off, so code won't run. Its game content still works.", Tone.Warn);
            }
            else if (hasLive)
            {
                switch (liveState.State)
                {
                    case "loaded": (text, detail, tone) = ("Running", "Running in the open game.", Tone.Good); break;
                    case "safe-mode": (text, detail, tone) = ("Left out", "The start before this one crashed, so code mods were left out. They run again the next time the game starts.", Tone.Warn); break;
                    case "failed": (text, detail, tone) = ("Failed", "", Tone.Bad); error = liveState.Error; break;
                    default: (text, detail, tone) = ("Restart to run", "Runs the next time the game starts.", Tone.Neutral); break;
                }
            }
            else
            {
                (text, detail, tone) = ("Ready", "Runs when the game starts.", Tone.Good);
            }
            if (p.HasCode && !disabled && !banned && error == null && GameVersion.Differs(p.GameVersion, gameVersion))
            {
                text = $"{text}, made for {p.GameVersion}";
                detail += $" It was made for Rocket Foundry {p.GameVersion} and you have {gameVersion}, so it may not work right.";
                if (tone == Tone.Good) tone = Tone.Warn;
            }

            items.Add(new ModItem
            {
                Package = p,
                Icon = LoadIcon(p.IconPath),
                Initials = MakeInitials(p.Name),
                PlaceholderBrush = Placeholder(p.Id),
                Status = text,
                StatusDetail = detail,
                Tone = tone,
                Error = error,
                Enabled = !disabled,
                NeedsApproval = p.HasCode && !approved && !disabled && !banned,
                Banned = banned,
                CodeHash = hash,
            });
        }
        return items;
    }

    public static ImageSource? LoadIcon(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file open (the mod may be uninstalled)
            image.DecodePixelWidth = 128;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public static string MakeInitials(string name)
    {
        var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        string s = words.Length switch
        {
            0 => "?",
            1 => words[0].Length > 1 ? words[0][..2] : words[0],
            _ => $"{words[0][0]}{words[1][0]}",
        };
        return s.ToUpperInvariant();
    }

    public static Brush Placeholder(string seed)
    {
        // A stable muted colour per mod, so placeholders are easy to tell apart.
        uint h = 2166136261;
        foreach (char c in seed) h = (h ^ c) * 16777619;
        double hue = h % 360;
        var c1 = FromHsl(hue, 0.45, 0.32);
        var c2 = FromHsl((hue + 40) % 360, 0.5, 0.22);
        var brush = new LinearGradientBrush(c1, c2, 45);
        brush.Freeze();
        return brush;
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
