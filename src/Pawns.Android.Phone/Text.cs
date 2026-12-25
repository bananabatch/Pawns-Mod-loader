// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pawns.Android.Phone;

/// <summary>Small helpers for text that goes to the phone, comes from it, or is shown to the player.</summary>
static partial class Text
{
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+\z")] private static partial Regex PackageName();

    /// <summary>Package names end up in commands and paths on the phone, so nothing but a real one may pass.</summary>
    public static string Package(string name) =>
        PackageName().IsMatch(name) ? name : throw new ArgumentException("This is not an Android package name.", nameof(name));

    /// <summary>One word for the phone's shell, whatever is in it. Between single quotes only the single quote itself is special.</summary>
    public static string Quote(string word) =>
        word.Contains('\0') ? throw new ArgumentException("A path can't hold that character.", nameof(word)) : "'" + word.Replace("'", @"'\''") + "'";

    public static IEnumerable<string> Lines(string text) => text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0);

    public static string Size(long bytes) => bytes < 1_000_000_000
        ? Math.Max(1, bytes / 1_000_000).ToString(CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

    public static string Clock(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    // Five groups or more, so a time like 23:05:59 stays readable. Six groups of two is a network card's address.
    [GeneratedRegex(@"(?<![\w:.])(?:(?:[0-9A-Fa-f]{1,4}:){4,7}[0-9A-Fa-f]{1,4}|(?:[0-9A-Fa-f]{1,4}:){1,6}(?::[0-9A-Fa-f]{1,4}){1,6})(?:%\w+)?(?![\w:])")]
    private static partial Regex LongAddress();
    // .NET writes versions as Version=9.0.0.0, which looks like an address but is useful in a report.
    [GeneratedRegex(@"(?<![\w.])(?<!Version=)(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?::\d+)?(?![\w.]*\w)")]
    private static partial Regex ShortAddress();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")] private static partial Regex Mail();

    /// <summary>Takes the phone's serial numbers and any network or mail address out of a text.</summary>
    public static string WithoutPrivate(string text, IEnumerable<string> serials)
    {
        // The long ones first: a Wi-Fi name holds the serial number.
        foreach (string serial in serials.Where(s => s.Length > 3).Distinct().OrderByDescending(s => s.Length))
            text = text.Replace(serial, "<phone>", StringComparison.OrdinalIgnoreCase);
        text = LongAddress().Replace(text, "<address>");
        text = ShortAddress().Replace(text, "<address>");
        return Mail().Replace(text, "<address>");
    }
}
