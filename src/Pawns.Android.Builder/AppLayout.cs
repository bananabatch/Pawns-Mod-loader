// SPDX-License-Identifier: MPL-2.0
namespace Pawns.Android.Builder;

/// <summary>Where things are inside the game's app. The engine looks for them in exactly these places.</summary>
static class AppLayout
{
    public const string Manifest = "AndroidManifest.xml", Resources = "resources.arsc";
    public const string Libraries = "lib/arm64-v8a/";
    /// <summary>All of the game's code as one library. The engine takes it when it is there, and otherwise starts .NET with the DLLs.</summary>
    public const string CompiledGame = Libraries + "libRocketFoundry.so";
    /// <summary>Microsoft's .NET for phones.</summary>
    public const string Mono = "libmonosgen-2.0.so";
    public const string Dlls = "assets/.godot/mono/publish/arm64/";
    /// <summary>Where a 64-bit phone's files are in Microsoft's package.</summary>
    public const string PackDlls = "runtimes/android-arm64/lib/net9.0/", PackNative = "runtimes/android-arm64/native/";

    /// <summary>What we add to the game's DLLs, from the patcher's own folder.</summary>
    public static readonly string[] OurDlls = ["Pawns.Loader.dll", "Pawns.Android.dll", "0Harmony.dll", "Mono.Cecil.dll"];
    /// <summary>The parts of the app's icon, as resources and as our pictures (with .png behind them).</summary>
    public static readonly string[] IconParts = ["icon", "icon_background", "icon_foreground", "icon_monochrome"];
}
