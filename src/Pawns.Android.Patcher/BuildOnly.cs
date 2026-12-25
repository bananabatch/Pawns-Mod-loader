// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Threading;
using Pawns.Android.Builder;
using Pawns.Android.Patcher.Services;

namespace Pawns.Android.Patcher;

/// <summary>
/// Makes the app without the window, to try out a finished release:
///   PawnsAndroidPatcher.exe --build official.apk --cache folder --key file | more
/// With - in place of the APK it is downloaded, like for players. It writes to that folder and that key file and nowhere else.
/// The exit code is 0 when there is an app. A program with a window has no console, so the pipe is needed to see anything.
/// </summary>
static class BuildOnly
{
    public static bool Wanted(string[] args) => Array.IndexOf(args, "--build") >= 0;

    public static int Run(string[] args)
    {
        // Nobody is there to press a button, so whatever goes wrong has to end here.
        try
        {
            if (After("--build") is not { } apk || After("--cache") is not { } cache || After("--key") is not { } key)
            {
                Console.WriteLine("--build <official APK, or - to download it> --cache <folder> --key <key file, made if it isn't there>");
                return 2;
            }
            var options = new BuildOptions
            {
                Cache = Path.GetFullPath(cache),
                KeyFile = Path.GetFullPath(key),
                Payload = Folders.Real().Payload,
                OfficialApk = apk == "-" ? null : Path.GetFullPath(apk),
            };
            BuildResult made = Parts.Builder().Build(options, new Steps(), CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine($"{(made.AlreadyThere ? "Nothing has changed since" : "Made")} {made.Apk}");
            Console.WriteLine($"Rocket Foundry {made.GameVersion} ({made.Commit}), loader {made.LoaderVersion}, patcher {App.Version}, package {made.Package}, beside {made.OfficialPackage}");
            return 0;
        }
        catch (PatcherException e)
        {
            Console.WriteLine($"FAILED: {e.Message}\n{e.WhatToDo}\n{e.InnerException}");
            return 1;
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED: " + e);
            return 1;
        }

        string? After(string name) => Array.IndexOf(args, name) is >= 0 and int at && at + 1 < args.Length ? args[at + 1] : null;
    }

    /// <summary>A line for each step. The megabytes in between would only fill the screen.</summary>
    sealed class Steps : IProgress<BuildStep>
    {
        string last = "";

        public void Report(BuildStep step)
        {
            if (step.Title == last) return;
            last = step.Title;
            Console.WriteLine($"{step.Fraction,4:0%} {last}");
        }
    }
}
