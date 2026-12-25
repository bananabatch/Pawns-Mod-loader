// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pawns.Shared;

/// <summary>
/// Files the manager and the in-game loader use to talk to each other. All live in the game's
/// data_RocketFoundry_*/PawnsModLoader/ folder:
///   settings.json   written by the manager: which code mods are approved (by code hash) or switched off,
///                   which mods the marketplace banned, theme
///   status.json     written by the loader each launch: which code mods loaded or failed, and why
///   starting.json   there only while the game starts; left behind by a crash (see StartGuard in the loader)
///   commands/*.cmd  dropped by the manager, picked up by the running game (e.g. open-mod-creator)
/// </summary>
public static class LoaderFiles
{
    public const string FolderName = "PawnsModLoader";

    public static string Settings(string loaderDir) => Path.Combine(loaderDir, "settings.json");
    public static string Status(string loaderDir) => Path.Combine(loaderDir, "status.json");
    public static string Starting(string loaderDir) => Path.Combine(loaderDir, "starting.json");
    public static string Commands(string loaderDir) => Path.Combine(loaderDir, "commands");

    /// <summary>The game's user:// folder, worked out without Godot.</summary>
    public static string GameUserData()
    {
        const string app = "Rocket Foundry";
        static string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        if (OperatingSystem.IsWindows())
            return Path.Combine(Special(Environment.SpecialFolder.ApplicationData), "Godot", "app_userdata", app);
        if (OperatingSystem.IsAndroid()) return AndroidApp.GameUserData();
        if (OperatingSystem.IsMacOS())
            return Path.Combine(Special(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Godot", "app_userdata", app);
        // A Flatpak gets a data folder of its own; the game, outside it, uses the normal one.
        string own = Environment.GetEnvironmentVariable(File.Exists("/.flatpak-info") ? "HOST_XDG_DATA_HOME" : "XDG_DATA_HOME") ?? "";
        return Path.Combine(own.Length > 0 ? own : Path.Combine(Special(Environment.SpecialFolder.UserProfile), ".local", "share"), "godot", "app_userdata", app);
    }

    public static JsonObject ReadJson(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject(); }
        catch { return new JsonObject(); }
    }

    public static void WriteJson(string path, JsonObject json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>settings.json, read by the loader and written by the manager.</summary>
public sealed class LoaderSettings
{
    readonly JsonObject json;
    LoaderSettings(JsonObject json) => this.json = json;

    public static LoaderSettings Load(string loaderDir) => new(LoaderFiles.ReadJson(LoaderFiles.Settings(loaderDir)));
    public void Save(string loaderDir) => LoaderFiles.WriteJson(LoaderFiles.Settings(loaderDir), json);

    JsonObject Approved => json["approved"] as JsonObject ?? (JsonObject)(json["approved"] = new JsonObject());
    JsonArray Disabled => json["disabled"] as JsonArray ?? (JsonArray)(json["disabled"] = new JsonArray());

    public bool IsApproved(string modId, string codeHash) =>
        Approved[modId] is JsonValue v && v.TryGetValue<string>(out var h) && h == codeHash;

    public void Approve(string modId, string codeHash) => Approved[modId] = codeHash;

    /// <summary>For a mod that was removed: if it comes back, its code has to be allowed again.</summary>
    public void Forget(string modId)
    {
        Approved.Remove(modId);
        SetDisabled(modId, false);
    }

    public bool IsDisabled(string modId) => Disabled.Any(n => n?.GetValue<string>() == modId);

    public void SetDisabled(string modId, bool disabled)
    {
        var list = Disabled;
        foreach (var n in list.Where(n => n?.GetValue<string>() == modId).ToList()) list.Remove(n);
        if (disabled) list.Add(modId);
    }

    /// <summary>Mods the marketplace banned, by id, with the reason. The manager keeps this up to date.</summary>
    public IReadOnlyDictionary<string, string> Bans
    {
        get
        {
            var bans = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (json["banned"] is JsonObject listed)
                foreach (var (id, reason) in listed) bans[id] = reason is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
            return bans;
        }
        set => json["banned"] = new JsonObject(value.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => KeyValuePair.Create(b.Key, (JsonNode?)b.Value)));
    }

    /// <summary>Which banned mods the player was already told about. Only used on a phone; the manager keeps its own list.</summary>
    public IEnumerable<string> ToldBans
    {
        get => json["toldBans"] is JsonArray told ? told.OfType<JsonValue>().Select(n => n.TryGetValue<string>(out var s) ? s : "").ToList() : new List<string>();
        set => json["toldBans"] = new JsonArray(value.Select(id => (JsonNode?)id).ToArray());
    }

    public string Theme
    {
        get => json["theme"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "graphite";
        set => json["theme"] = value;
    }

    public IEnumerable<string> DisabledIds => Disabled.Select(n => n?.GetValue<string>() ?? "").Where(s => s.Length > 0);
}
