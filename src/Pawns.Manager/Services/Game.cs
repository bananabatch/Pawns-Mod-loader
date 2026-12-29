// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Pawns.Install;
using Pawns.Shared;

namespace Pawns.Manager.Services;

/// <summary>Finds the game, and starts, stops and talks to it. How to do that on each system is in Game.Windows.cs and Game.Linux.cs.</summary>
public sealed partial class Game
{
    public string GameDir { get; }
    public Injector Injector { get; }
    public string ExePath => Path.Combine(GameDir, ExeName);
    public string ModsRoot => ModInstaller.DefaultModsRoot;

    public Game(string gameDir)
    {
        Injector = new Injector(gameDir);
        GameDir = Injector.GameDir;
    }

    /// <summary>A folder that holds the game's program and its data folder, or null.</summary>
    public static string? Validate(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
        try
        {
            var injector = new Injector(dir);
            return File.Exists(Path.Combine(injector.GameDir, ExeName)) ? injector.GameDir : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The installed game's version, such as 0.8.17, or null if it can't be read.</summary>
    public string? Version => GameVersion.Read(GameDir);

    public bool IsRunning => ProcessIds().Count > 0;

    /// <summary>Ends the game straight away. Anything unsaved in the game is lost.</summary>
    public int Kill()
    {
        int killed = KillProcesses();
        // Killed while it was starting: not a crash, so the next start shouldn't go into safe mode.
        if (killed > 0) ForgetCrash();
        return killed;
    }

    /// <summary>The last start never reached the main menu, so the next one will be in safe mode.</summary>
    public bool CrashedWhileStarting => File.Exists(LoaderFiles.Starting(Injector.LoaderDir)) && !IsRunning
        && LoaderFiles.ReadJson(LoaderFiles.Starting(Injector.LoaderDir))["failed"] is System.Text.Json.Nodes.JsonValue n && n.TryGetValue(out int before) && before > 0;   // once can be anything: the loader only leaves mods out after two

    /// <summary>The id of the mod that was loading when it crashed, if one was.</summary>
    public string? CrashedIn => LoaderFiles.ReadJson(LoaderFiles.Starting(Injector.LoaderDir))["mod"]?.GetValue<string>();

    public void ForgetCrash()
    {
        try { File.Delete(LoaderFiles.Starting(Injector.LoaderDir)); } catch { }
    }

    /// <summary>What the running loader last wrote about itself, or null if it has not run.</summary>
    public LoaderStatus? ReadStatus()
    {
        var json = LoaderFiles.ReadJson(LoaderFiles.Status(Injector.LoaderDir));
        if (json.Count == 0) return null;
        var status = new LoaderStatus
        {
            ProcessId = json["processId"] is JsonValue p && p.TryGetValue<int>(out var pid) ? pid : 0,
            GameReady = json["gameReady"] is JsonValue r && r.TryGetValue<bool>(out var ready) && ready,
            LoaderVersion = json["loaderVersion"]?.GetValue<string>() ?? "",
            SafeMode = json["safeMode"] is JsonValue s && s.TryGetValue<bool>(out var safe) && safe,
            SafeModeMod = json["safeModeMod"]?.GetValue<string>(),
        };
        if (json["mods"] is JsonArray mods)
        {
            foreach (var node in mods.OfType<JsonObject>())
            {
                string? id = node["id"]?.GetValue<string>();
                if (id == null) continue;
                status.Mods[id] = (node["state"]?.GetValue<string>() ?? "", node["error"]?.GetValue<string>());
            }
        }
        return status;
    }

    /// <summary>True when the loader inside the running game wrote the status (so its mod states are live).</summary>
    public bool IsLive(LoaderStatus? status) => status != null && status.ProcessId != 0 && ProcessIds().Contains(status.ProcessId);

    /// <summary>Asks the loader in the running game to do something (see Pawns.Loader.Commands).</summary>
    public void SendCommand(string command)
    {
        string dir = LoaderFiles.Commands(Injector.LoaderDir);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, command + ".cmd"), DateTime.UtcNow.ToString("o"));
    }

    /// <summary>Waits until the loader in the running game says the game is ready.</summary>
    public async Task<bool> WaitForReady(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            var status = ReadStatus();
            if (status is { GameReady: true } && IsLive(status)) return true;
            await Task.Delay(500);
        }
        return false;
    }
}

public sealed class LoaderStatus
{
    public int ProcessId { get; init; }
    public bool GameReady { get; init; }
    public string LoaderVersion { get; init; } = "";
    /// <summary>That start left code mods out, because the one before it crashed.</summary>
    public bool SafeMode { get; init; }
    /// <summary>The id of the mod that was loading when it crashed, if one was.</summary>
    public string? SafeModeMod { get; init; }
    public Dictionary<string, (string State, string? Error)> Mods { get; } = new(StringComparer.Ordinal);
}
