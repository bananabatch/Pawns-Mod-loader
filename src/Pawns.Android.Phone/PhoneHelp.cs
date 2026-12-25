// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;
using System.Linq;

namespace Pawns.Android.Phone;

/// <summary>What to tell the player when a phone can't be used the way it is.</summary>
public static class PhoneHelp
{
    /// <summary>What is wrong with this phone, or null when it is ready.</summary>
    public static PhoneException? Problem(Phone phone) => phone.State switch
    {
        PhoneState.Ready => null,
        PhoneState.NotAllowed => new("The phone has not allowed this computer yet.",
            "Unlock the phone. It asks \"Allow USB debugging?\", so tap Allow. If nothing shows up, pull the cable out and plug it in again."),
        PhoneState.Offline => new("The phone is connected but does not answer.",
            "Unlock the phone, then pull the cable out and plug it in again. Over Wi-Fi, switch Wireless debugging off and on. If that doesn't help, restart the phone."),
        PhoneState.TooOld => new($"This phone has Android {phone.AndroidVersion}, which is too old for the game.",
            "The game needs Android 10 or newer. Look in the phone's settings for a system update, or use another phone."),
        PhoneState.Not64Bit => new("This phone is a 32-bit one. Code mods need a 64-bit phone.", "Use another phone. This can't be changed with a setting."),
        _ => new("This phone can't be used.", "Use another phone."),
    };

    /// <summary>The one phone to work with. Throws what to tell the player when there is none, more than one, or one that isn't ready.</summary>
    public static Phone TheOne(IReadOnlyList<Phone> phones)
    {
        if (phones.Count == 0)
            throw new PhoneException("No phone found.",
                "Connect the phone with a USB cable that can carry data, and switch on USB debugging in the phone's developer options. The developer options appear after tapping the build number in \"About phone\" seven times.");
        List<Phone> ready = phones.Where(p => p.State == PhoneState.Ready).ToList();
        if (ready.Count == 1) return ready[0];
        if (ready.Count > 1)
            throw new PhoneException($"There are {ready.Count} phones connected: {string.Join(", ", ready.Select(p => p.Model))}.", "Pick the one to use, or disconnect the others.");
        throw Problem(phones[0])!;
    }
}
