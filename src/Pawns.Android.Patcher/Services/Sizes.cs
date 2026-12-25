// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;

namespace Pawns.Android.Patcher.Services;

/// <summary>Sizes in words, rounded the way people say them.</summary>
static class Sizes
{
    public static string Text(long bytes) => bytes switch
    {
        < 1_000_000 => $"{Math.Max(1, bytes / 1000)} KB",
        < 1_000_000_000 => $"{bytes / 1_000_000} MB",
        < 10_000_000_000 => $"{bytes / 1_000_000_000.0:0.0} GB",
        _ => $"{bytes / 1_000_000_000} GB",
    };

    public static long Folder(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        long sum = 0;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })) sum += file.Length;
        return sum;
    }
}
