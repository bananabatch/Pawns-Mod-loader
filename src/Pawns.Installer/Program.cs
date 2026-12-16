// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using Pawns.Install;

namespace Pawns.Installer;

/// <summary>Command-line installer. The manager app does the same through its Settings page.</summary>
static class Program
{
    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] is "install-mod" or "uninstall-mod" or "approve")
            return ModCommand(args);
        if (args.Length < 2 || args[0] is not ("install" or "disable" or "uninstall" or "status"))
        {
            Console.WriteLine("Pawns Mod Loader installer");
            Console.WriteLine("  PawnsInstaller install   <game folder> [loader files folder]   hook on, copy loader files");
            Console.WriteLine("  PawnsInstaller disable   <game folder>                         hook off, keep loader files");
            Console.WriteLine("  PawnsInstaller uninstall <game folder>                         hook off, delete loader files");
            Console.WriteLine("  PawnsInstaller status    <game folder>");
            Console.WriteLine("  PawnsInstaller install-mod <mod file> [mods folder]               install a .spacemod, .zip or .dll");
            Console.WriteLine("  PawnsInstaller uninstall-mod <mod id> [mods folder]                remove a mod and all its versions");
            Console.WriteLine("  PawnsInstaller approve   <game folder> <mod id> [mods folder]      allow a code mod's current code to run");
            return 2;
        }
        try
        {
            var injector = new Injector(args[1]) { Report = Console.WriteLine };
            switch (args[0])
            {
                case "install":
                    injector.Inject(args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "loader"));
                    Console.WriteLine("Pawns Mod Loader installed.");
                    break;
                case "disable":
                    injector.Eject();
                    Console.WriteLine("Pawns Mod Loader switched off. Install again to switch it back on.");
                    break;
                case "uninstall":
                    injector.Remove();
                    Console.WriteLine("Pawns Mod Loader uninstalled. Your mods and saves were not touched.");
                    break;
                default:
                    Console.WriteLine($"Game data folder: {injector.DataDir}");
                    Console.WriteLine($"Hook on:          {injector.IsHooked}");
                    Console.WriteLine($"Loader files:     {injector.HasLoaderFiles}");
                    Console.WriteLine($"Game running:     {Injector.IsGameRunning()}");
                    break;
            }
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Failed: " + e.Message);
            return 1;
        }
    }

    static int ModCommand(string[] args)
    {
        try
        {
            if (args[0] == "install-mod")
            {
                string modsRoot = args.Length > 2 ? args[2] : ModInstaller.DefaultModsRoot;
                var package = ModInstaller.InstallFiles(ModFile.Read(args[1], modsRoot, null), modsRoot);
                Console.WriteLine($"Installed {package.Id} {package.Version} into {modsRoot}");
                if (package.HasCode) Console.WriteLine("It contains code: approve it in Pawns Mod Loader before it will run.");
                return 0;
            }
            if (args[0] == "uninstall-mod")
            {
                string modsRoot = args.Length > 2 ? args[2] : ModInstaller.DefaultModsRoot;
                ModInstaller.Uninstall(modsRoot, args[1]);
                Console.WriteLine($"Removed {args[1]}");
                return 0;
            }
            // approve <game folder> <mod id> [mods folder]
            if (args.Length < 3) { Console.Error.WriteLine("approve needs <game folder> <mod id>"); return 2; }
            var injector = new Injector(args[1]);
            string root = args.Length > 3 ? args[3] : ModInstaller.DefaultModsRoot;
            var found = Pawns.Shared.PawnsPackage.ScanInstalled(root).Find(p => p.Id == args[2] && p.HasCode)
                ?? throw new InvalidOperationException($"No installed code mod with id \"{args[2]}\"");
            var settings = Pawns.Shared.LoaderSettings.Load(injector.LoaderDir);
            settings.Approve(found.Id, found.CodeHash());
            settings.Save(injector.LoaderDir);
            Console.WriteLine($"Approved {found.Id} {found.Version}. It runs the next time the game starts.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Failed: " + e.Message);
            return 1;
        }
    }
}
