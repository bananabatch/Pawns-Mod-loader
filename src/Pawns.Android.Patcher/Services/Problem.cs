// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Net.Http;
using Pawns.Android.Builder;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher.Services;

/// <summary>Something that went wrong, in words for the player.</summary>
/// <param name="What">What happened.</param>
/// <param name="ToDo">What to do about it.</param>
/// <param name="Details">Everything a helper needs, for "Copy details".</param>
sealed record Problem(string What, string ToDo, string Details)
{
    /// <param name="doing">What was going on, to go after "while", such as "making the app".</param>
    public static Problem From(Exception e, string doing)
    {
        (string what, string toDo) = e switch
        {
            PatcherException p => (p.Message, p.WhatToDo),
            PhoneException p => (p.Message, p.WhatToDo),
            Keys.InvalidKeyException k => (k.Message, k.WhatToDo),
            // Only a time limit gets here. Pressing Cancel isn't a problem, so it never becomes one.
            OperationCanceledException or TimeoutException =>
                ($"There was no answer for too long while {doing}.", "Check your internet connection and the phone, then try again."),
            HttpRequestException =>
                ("The internet connection didn't work: " + e.Message, "Check that you are online, then try again."),
            IOException or UnauthorizedAccessException =>
                ($"A file could not be read or written while {doing}: {e.Message}", "Check that the disk isn't full and that no other program is using the file, then try again."),
            _ =>
                ($"Something unexpected went wrong while {doing}.", "Try it once more. If it happens again, copy the details and post them where you got this program."),
        };
        string details = Log.Clean($"""
            Pawns Mod Loader for Android, patcher {App.Version}
            {Environment.OSVersion.VersionString}, {DateTime.Now:yyyy-MM-dd HH:mm}
            While {doing}

            {what}
            {toDo}

            {e}
            """);
        Log.Write($"Problem while {doing}: {what} {toDo}{Environment.NewLine}{e}");
        return new Problem(what, toDo, details);
    }
}
