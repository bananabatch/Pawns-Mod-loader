// SPDX-License-Identifier: MPL-2.0
using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pawns.Install;
using Pawns.Manager.Services;

namespace Pawns.Manager.Pages;

/// <summary>One mod in the marketplace or in the hangar, as its row shows it.</summary>
public sealed class ListingView : INotifyPropertyChanged
{
    /// <param name="byline">The line under the name. Empty: the kind of mod, its maker and its version.</param>
    public ListingView(Marketplace.Listing listing, string byline = "")
    {
        Listing = listing;
        Byline = byline.Length > 0 ? byline : string.IsNullOrWhiteSpace(listing.Author) ? $"{KindLabel}, version {listing.Version}" : $"{KindLabel} by {listing.Author}, version {listing.Version}";
        Initials = ModItem.MakeInitials(listing.Name);
        PlaceholderBrush = ModItem.Placeholder(listing.Id);
    }

    public Marketplace.Listing Listing { get; }
    public string Name => Listing.Name;
    public string Description => Listing.Description;
    public string Byline { get; }
    public string KindLabel => Listing.IsCode ? "Code mod" : "Game mod";
    public string Initials { get; }
    public Brush PlaceholderBrush { get; }
    public ImageSource? Icon { get; private set; }
    public bool HasIcon => Icon != null;
    public string ActionText { get; private set; } = "Install";
    public bool CanInstall { get; private set; }   // once Offer has looked at what is installed

    public bool Downloading { get; private set; }
    public double Progress { get; private set; }
    public bool NoTotal { get; private set; }
    public string ProgressText { get; private set; } = "";

    /// <summary>What its button says when nothing is downloading.</summary>
    public void Offer(bool installed, bool newer)
    {
        (Downloading, CanInstall, ActionText) = (false, !installed || newer, !installed ? "Install" : newer ? "Update" : "Installed");
        Tell();
    }

    /// <summary>How far its download is.</summary>
    public void Show(Arrived arrived)
    {
        (Downloading, CanInstall, ActionText) = (true, false, "Downloading…");
        (Progress, NoTotal) = (arrived.Part ?? 0, arrived.Part == null && arrived.Bytes > 0);
        ProgressText = arrived.Bytes > 0 ? arrived.ToString() : "";
        Tell();
    }

    /// <summary>A picture from an address. It loads by itself, and the initials stay when it can't.</summary>
    public void Picture(string? address)
    {
        if (address == null || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || !Marketplace.IsAllowed(uri)) return;
        try { Icon = new BitmapImage(uri); } catch { }
    }

    public void Picture(byte[] bytes)
    {
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.DecodePixelHeight = 88;   // twice as large as it is shown, for screens with a high scale
            picture.StreamSource = new MemoryStream(bytes);
            picture.EndInit();
            picture.Freeze();
            Icon = picture;
            Tell();
        }
        catch { }   // not a picture
    }

    void Tell() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));   // everything
    public event PropertyChangedEventHandler? PropertyChanged;
}
