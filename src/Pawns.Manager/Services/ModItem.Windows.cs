// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pawns.Manager.Services;

public sealed partial class ModItem
{
    ImageSource? icon;
    bool looked;

    public ImageSource? Icon
    {
        get
        {
            if (!looked) icon = LoadIcon(Package.IconPath);
            looked = true;
            return icon;
        }
    }
    public bool HasIcon => Icon != null;
    public Brush PlaceholderBrush => Placeholder(Id);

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
