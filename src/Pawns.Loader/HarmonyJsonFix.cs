// SPDX-License-Identifier: MPL-2.0
using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Pawns.Loader;

/// <summary>
/// Rocket Foundry ships with reflection-based System.Text.Json switched off (runtimeconfig.json:
/// System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault = false). Harmony records every patch with
/// JsonSerializer using the default options, so without this every patch fails with
/// "Reflection-based serialization has been disabled".
///
/// The switch is read once, when JsonSerializer is first used, so it is turned back on at the very start of boot.
/// This only adds a capability back: the game's own JSON code uses source-generated contracts and does not depend
/// on reflection being off.
/// </summary>
static class HarmonyJsonFix
{
    const string Switch = "System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault";

    public static void Apply()
    {
        AppContext.SetSwitch(Switch, true);
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            Log.Info("Reflection JSON enabled for Harmony");
        }
        else
        {
            Log.Error("Reflection JSON could not be enabled (System.Text.Json was used before the loader booted); Harmony patches will fail");
        }

        // Belt and braces for Harmony's own deserialize path, which passes its options explicitly.
        var field = typeof(HarmonyLib.Harmony).Assembly.GetType("HarmonyLib.PatchInfoSerialization")
            ?.GetField("serializerOptions", BindingFlags.NonPublic | BindingFlags.Static);
        if (field?.GetValue(null) is JsonSerializerOptions { TypeInfoResolver: null, IsReadOnly: false } options)
            options.TypeInfoResolver = new DefaultJsonTypeInfoResolver();
    }
}
