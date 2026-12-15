// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;

namespace Pawns.Manager.Services;

/// <summary>The modding guide (docs/MODDING.md) and the starter project (templates/StarterMod), both built into the manager.</summary>
public static class ModdingKit
{
    const string GuideResource = "guide.md";
    const string StarterPrefix = "starter/";
    const string StarterFolder = "MyMod";
    const string PlaceholderGameDir = @"C:\Games\RocketFoundry";

    static Assembly Own => typeof(ModdingKit).Assembly;

    public static string Guide
    {
        get
        {
            using var reader = new StreamReader(Open(GuideResource), Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }

    public static void SaveGuide(string path) => File.WriteAllText(path, Guide);

    /// <summary>Writes the starter project as a zip. With a game folder, the project is set up to build against it.</summary>
    public static void SaveStarter(string path, string? gameDir)
    {
        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (string resource in Own.GetManifestResourceNames().Where(n => n.StartsWith(StarterPrefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = resource[StarterPrefix.Length..].Replace('\\', '/');
            using var entry = zip.CreateEntry(StarterFolder + "/" + name).Open();
            using var source = Open(resource);
            if (name == "GameDir.props" && gameDir != null)
            {
                string text = new StreamReader(source, Encoding.UTF8).ReadToEnd();
                entry.Write(Encoding.UTF8.GetBytes(text.Replace(PlaceholderGameDir, SecurityElement.Escape(gameDir.TrimEnd('\\', '/')))));
            }
            else if (name.EndsWith("/pawns.json", StringComparison.Ordinal) && gameDir != null && Pawns.Shared.GameVersion.Read(gameDir) is { } version)
            {
                string text = new StreamReader(source, Encoding.UTF8).ReadToEnd();
                entry.Write(Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(text, "(\"gameVersion\": \")[^\"]*", "${1}" + version)));
            }
            else
            {
                source.CopyTo(entry);
            }
        }
        // The guide goes along, so that an AI assistant working in the project can read it.
        using var guide = zip.CreateEntry(StarterFolder + "/GUIDE.md").Open();
        guide.Write(Encoding.UTF8.GetBytes(Guide));
    }

    static Stream Open(string resource) =>
        Own.GetManifestResourceStream(resource) ?? throw new FileNotFoundException($"{resource} is missing from the manager");
}
