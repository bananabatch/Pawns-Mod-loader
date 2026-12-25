// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Pawns.Android.Builder;

namespace Pawns.Android.Patcher.Demo;

/// <summary>Pretends to make the app, for looking at the window without a download. Debug builds only.</summary>
sealed class DemoBuilder : IAppBuilder
{
    public string Version { get; set; } = "0.8.20";
    public string Commit { get; set; } = "1111111aaaa";
    public long Still { get; set; } = 478_000_000;
    public Exception? LookUpFails { get; set; }
    public Exception? BuildFails { get; set; }
    /// <summary>Stays at this point of the build until it is cancelled.</summary>
    public double HoldAt { get; set; } = 2;
    /// <summary>LookUp waits for this.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;
    public int Pace { get; set; } = 60;

    public async Task<GameOffer> LookUp(CancellationToken cancel)
    {
        await Gate.WaitAsync(cancel);
        if (LookUpFails != null) throw LookUpFails;
        return new GameOffer(Version, Commit, "https://api.rocketfoundry.net/download/android", 399_000_000, "", "https://api.rocketfoundry.net/download/windows", 555_000_000);
    }

    public long StillToDownload(GameOffer offer, BuildOptions options) => options.OfficialApk != null ? Math.Max(0, Still - 399_000_000) : Still;

    public async Task<BuildResult> Build(BuildOptions options, IProgress<BuildStep> progress, CancellationToken cancel)
    {
        // The real one makes the key first too, so it is there even when the build is stopped.
        Directory.CreateDirectory(Path.GetDirectoryName(options.KeyFile)!);
        if (!File.Exists(options.KeyFile)) await File.WriteAllTextAsync(options.KeyFile, "not a real key", cancel);
        const int Steps = 100;
        for (int i = 0; i <= Steps; i++)
        {
            double done = (double)i / Steps;
            progress.Report(done < 0.6 ? new BuildStep("Downloading the official Android game", done, $"{399 * done / 0.6:0} of 399 MB")
                : done < 0.7 ? new BuildStep("Downloading Mono", done)
                : done < 0.8 ? new BuildStep("Getting the game's code ready for mods", done)
                : done < 0.95 ? new BuildStep("Putting the app together", done, $"{416 * (done - 0.8) / 0.15:0} of 416 MB")
                : new BuildStep("Checking and signing the app", done));
            if (done >= HoldAt) await Task.Delay(Timeout.Infinite, cancel);
            if (Pace > 0) await Task.Delay(Pace, cancel);
            if (BuildFails != null && done > 0.3) throw BuildFails;
        }
        Directory.CreateDirectory(options.Cache);
        string apk = Path.Combine(options.Cache, "pretend-app.apk");
        await File.WriteAllBytesAsync(apk, new byte[3_000_000], cancel);
        Still = 0;
        return new BuildResult(apk, Version, Commit, "1.6.0", options.Package, "com.example.game", AlreadyThere: false);
    }
}
