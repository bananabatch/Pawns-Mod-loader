// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using Pawns.Shared;

namespace Pawns.Loader;

/// <summary>
/// Safe mode. While the game starts, a file says so (starting.json, with the mod being loaded at that moment). It goes away
/// once the main menu has been up for a few seconds, or when the game is closed normally. If it is still there at the next
/// start, the last start crashed: that start leaves every code mod out, so a broken mod can't lock anyone out of the game.
/// A phone also ends games that did nothing wrong, for example when the player swipes them away or the memory is needed.
/// So there it takes two starts in a row that didn't finish, unless a mod was loading at that moment.
/// </summary>
static class StartGuard
{
    /// <summary>True when this start leaves code mods out because the last one crashed.</summary>
    public static bool SafeMode { get; private set; }

    /// <summary>The id of the mod that was loading when the last start crashed, if one was.</summary>
    public static string? Blamed { get; private set; }

    static readonly int Limit = OperatingSystem.IsAndroid() ? 2 : 1;
    /// <summary>How many starts in a row didn't finish before this one.</summary>
    static int unfinished;

    static string file = "";
    static bool watching;

    public static void Begin(string loaderDir)
    {
        file = LoaderFiles.Starting(loaderDir);
        if (File.Exists(file))
        {
            JsonObject left = LoaderFiles.ReadJson(file);
            if (StillRunning(left["processId"] is JsonValue v && v.TryGetValue<int>(out int id) ? id : 0))
            {
                Log.Info("Another copy of the game is starting right now; its start file is left alone");
                return;
            }
            unfinished = 1 + (left["unfinished"] is JsonValue n && n.TryGetValue<int>(out int before) ? before : 0);
            string? loading = left["mod"]?.GetValue<string>();
            string what = (Limit == 1 ? "The last start crashed" : $"The last start didn't finish ({unfinished} in a row)") + (loading == null ? "" : $" while {loading} was loading");
            // When a mod was loading, that mod is most likely the reason. It doesn't get a second try, because after two failed
            // starts the game also switches the phone to OpenGL, and it would stay there when the mod is long gone.
            if (unfinished < Limit && loading == null)
            {
                Log.Warn(what + ". Code mods still run; if it happens again, they are left out once.");
            }
            else
            {
                SafeMode = true;
                Blamed = loading;
                Log.Warn(what + ". Safe mode: code mods are left out this time.");
            }
        }
        watching = true;
        Loading(null);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Finished();
    }

    /// <summary>Notes which mod's code is about to run, or null for none.</summary>
    public static void Loading(string? modId)
    {
        if (!watching) return;
        try { LoaderFiles.WriteJson(file, new JsonObject { ["processId"] = Environment.ProcessId, ["mod"] = modId, ["unfinished"] = unfinished }); }
        catch (Exception e) { Log.Warn("Could not write starting.json: " + e.Message); }
    }

    /// <summary>The game made it: the next start is a normal one.</summary>
    public static void Finished()
    {
        if (!watching) return;
        watching = false;
        try { File.Delete(file); } catch { }
    }

    static bool StillRunning(int processId)
    {
        if (processId == 0 || processId == Environment.ProcessId) return false;
        try
        {
            using var other = Process.GetProcessById(processId);
            using var own = Process.GetCurrentProcess();
            return other.ProcessName == own.ProcessName;
        }
        catch
        {
            return false;
        }
    }
}
