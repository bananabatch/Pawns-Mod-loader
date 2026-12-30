// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Pawns.Shared;

namespace Pawns.Manager.Services;

/// <summary>
/// The manager's own settings, kept in %APPDATA%\PawnsModLoader\manager.json so they survive the loader being
/// removed from the game. (The loader's settings, such as approvals, live in the game folder, with a copy here as allowed.json.)
/// </summary>
public sealed class ManagerSettings
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PawnsModLoader");
    static string FilePath => Path.Combine(Folder, "manager.json");

    public string GameDir { get; set; } = "";
    public string Theme { get; set; } = "graphite";
    public double Opacity { get; set; } = 0.95;

    /// <summary>True once the user has switched the loader on here; lets us spot a game update that removed the hook.</summary>
    public bool WantLoaderOn { get; set; }

    /// <summary>The sidebar shows only its icons.</summary>
    public bool SidebarCollapsed { get; set; }

    /// <summary>Another mod list to use instead of the official marketplace. Normally empty.</summary>
    public string MarketplaceUrl { get; set; } = "";

    /// <summary>The banned mods this player has and was already told about, by id.</summary>
    public List<string> ToldBans { get; set; } = new();

    /// <summary>The keys to test builds whose password was right here, each with the salt it was made with. Normally empty.</summary>
    public List<string> TestBuildKeys { get; set; } = new();

    public static ManagerSettings Load()
    {
        var s = new ManagerSettings();
        var json = LoaderFiles.ReadJson(FilePath);
        s.GameDir = Str(json, "gameDir") ?? "";
        s.Theme = Str(json, "theme") ?? "graphite";
        s.MarketplaceUrl = Str(json, "marketplaceUrl") ?? "";
        if (json["testBuildKeys"] is JsonArray keys) s.TestBuildKeys = keys.OfType<JsonValue>().Select(k => k.TryGetValue<string>(out var key) ? key : "").Where(k => k.Length > 0).ToList();
        else if (Str(json, "testBuildKey") is { Length: > 0 } one) s.TestBuildKeys.Add(one);   // from before 1.5.5, when there was only one build
        if (json["opacity"] is JsonValue o && o.TryGetValue<double>(out var op)) s.Opacity = Math.Clamp(op, 0.6, 1.0);
        if (json["wantLoaderOn"] is JsonValue w && w.TryGetValue<bool>(out var want)) s.WantLoaderOn = want;
        if (json["sidebarCollapsed"] is JsonValue c && c.TryGetValue<bool>(out var collapsed)) s.SidebarCollapsed = collapsed;
        if (json["toldBans"] is JsonArray told) s.ToldBans = told.OfType<JsonValue>().Select(t => t.TryGetValue<string>(out var id) ? id : "").ToList();
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            LoaderFiles.WriteJson(FilePath, new JsonObject
            {
                ["gameDir"] = GameDir,
                ["theme"] = Theme,
                ["opacity"] = Opacity,
                ["wantLoaderOn"] = WantLoaderOn,
                ["marketplaceUrl"] = MarketplaceUrl,
                ["sidebarCollapsed"] = SidebarCollapsed,
                ["testBuildKeys"] = new JsonArray(TestBuildKeys.Select(key => (JsonNode?)key).ToArray()),
                ["toldBans"] = new JsonArray(ToldBans.Select(id => (JsonNode?)id).ToArray()),
            });
        }
        catch
        {
            // Settings are a convenience; never fail an action because they could not be saved.
        }
    }

    public static void DeleteAll()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); } catch { }
    }

    static string? Str(JsonObject json, string key) =>
        json[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
