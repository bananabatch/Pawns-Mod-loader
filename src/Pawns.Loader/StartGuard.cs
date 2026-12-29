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
/// start, the last start didn't make it. Once can be anything: somebody closed the game while it was loading, or the power went.
/// After two in a row the next start leaves every code mod out, so a broken mod can't lock anyone out of the game.
/// </summary>
static class StartGuard
{
    /// <summary>True when this start leaves code mods out because the last two didn't make it.</summary>
    public static bool SafeMode { get; private set; }

    /// <summary>The id of the mod that was loading when the last start crashed, if one was.</summary>
    public static string? Blamed { get; private set; }

    static string file = "";
    static bool watching;
    static int failed;          // starts in a row that never got to the main menu

    const int Enough = 2;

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
            failed = Math.Max(0, left["failed"] is JsonValue n && n.TryGetValue<int>(out int before) ? before : 0) + 1;
            Blamed = left["mod"]?.GetValue<string>();
            SafeMode = failed >= Enough;
            string how = (failed == 1 ? "The last start" : $"The last {failed} starts") + " didn't get to the main menu" + (Blamed == null ? "" : $", {Blamed} was loading");
            if (SafeMode) Log.Warn(how + ". Safe mode: code mods are left out this time.");
            else Log.Warn(how + ". Trying again with every mod; if it happens once more, the next start is without them.");
        }
        watching = true;
        Loading(null);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Finished();
    }

    /// <summary>Notes which mod's code is about to run, or null for none.</summary>
    public static void Loading(string? modId)
    {
        if (!watching) return;
        try { LoaderFiles.WriteJson(file, new JsonObject { ["processId"] = Environment.ProcessId, ["mod"] = modId, ["failed"] = failed }); }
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
