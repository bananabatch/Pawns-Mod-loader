// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;

namespace Pawns.Loader;

/// <summary>
/// Keeps the game's usage statistics and crash reports from being sent while the loader is on, so a modded game doesn't
/// fill the developers' numbers or mailbox with trouble that mods caused. The player's own choices in the game's settings
/// are left as they are and count again as soon as the loader is off.
/// </summary>
static class Privacy
{
    static bool saidStatistics;

    public static void Apply(Harmony harmony)
    {
        // Found by name, so a game version without them only logs a line.
        Type? statistics = AccessTools.TypeByName("RocketFoundry.Engine.Telemetry.TelemetryClient");
        Type? reports = AccessTools.TypeByName("RocketFoundry.Engine.CrashReporting");
        Block(harmony, statistics, "Flush", nameof(NoFlush));
        Block(harmony, statistics, "SendAsync", nameof(NoSend));
        Block(harmony, reports, "Start", nameof(NoReports));
    }

    static void Block(Harmony harmony, Type? type, string method, string prefix)
    {
        MethodInfo? target = type == null ? null : AccessTools.DeclaredMethod(type, method);
        if (target == null)
        {
            Log.Warn($"Privacy: {type?.Name ?? "a game class"}.{method} not found, so it can't be held back in this game version");
            return;
        }
        try
        {
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(Privacy), prefix));
            Log.Info($"Privacy: holding back {type!.Name}.{method}");
        }
        catch (Exception e)
        {
            Log.Error($"Privacy: could not hold back {type!.Name}.{method}: {e.Message}");
        }
    }

    /// <summary>In case a game version turns crash reports on before the loader is in place: switch them off again.</summary>
    public static void StopReports()
    {
        try
        {
            Type? reports = AccessTools.TypeByName("RocketFoundry.Engine.CrashReporting");
            if (reports == null || AccessTools.Property(reports, "Active")?.GetValue(null) is not true) return;
            AccessTools.Method(reports, "Stop")?.Invoke(null, null);
            Log.Warn("Privacy: crash reports had already started, so they were switched off again");
        }
        catch (Exception e)
        {
            Log.Error("Privacy: could not check the crash reports: " + e.Message);
        }
    }

    /// <summary>Drops what was collected instead of sending it.</summary>
    static bool NoFlush(object __instance)
    {
        (AccessTools.Field(__instance.GetType(), "_events")?.GetValue(__instance) as IList)?.Clear();
        Say();
        return false;
    }

    static bool NoSend(ref Task __result)
    {
        __result = Task.CompletedTask;
        Say();
        return false;
    }

    static bool NoReports()
    {
        Log.Info("Privacy: crash reports stay off while the loader is on");
        return false;
    }

    static void Say()
    {
        if (saidStatistics) return;
        saidStatistics = true;
        Log.Info("Privacy: usage statistics dropped, nothing sent");
    }
}
