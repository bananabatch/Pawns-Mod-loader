// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.Loader;
using System.Text;

namespace Pawns.Android;

/// <summary>
/// Called by the hook the builder adds to RocketFoundry.Content.dll. Starts the loader, which is inside the app like the game
/// itself. Nothing in here may stop the game: a loader that can't start is written to the phone's log and left out.
/// </summary>
public static class Boot
{
    public static void Start()
    {
        try
        {
            Assembly loader = TestCopy() ?? Assembly.Load("Pawns.Loader");
            loader.GetType("Pawns.Loader.Entry", throwOnError: true)!.GetMethod("Boot")!.Invoke(null, null);
        }
        catch (Exception e)
        {
            Console.WriteLine("Pawns Mod Loader could not start: " + e);
        }
    }

    /// <summary>
    /// Test builds only: a newer loader in the PawnsModLoader/test folder, so trying a change doesn't mean installing the
    /// whole app again. A normal build never runs code from there, because other apps may be able to write to it.
    /// </summary>
    static Assembly? TestCopy()
    {
        Assembly? content = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RocketFoundry.Content");
        if (content?.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == "PawnsTestBuild") != true) return null;
        string package = Encoding.UTF8.GetString(File.ReadAllBytes("/proc/self/cmdline")).Split('\0', ':')[0];
        string folder = $"/storage/emulated/0/Android/media/{package}/PawnsModLoader/test/";
        var context = AssemblyLoadContext.GetLoadContext(typeof(Boot).Assembly)!;
        if (File.Exists(folder + "0Harmony.dll")) context.LoadFromAssemblyPath(folder + "0Harmony.dll");
        return File.Exists(folder + "Pawns.Loader.dll") ? context.LoadFromAssemblyPath(folder + "Pawns.Loader.dll") : null;
    }
}
