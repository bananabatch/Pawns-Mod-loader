# Code mods on an Android phone

This is a first test version. So far it has only run on one phone, with Android 16. Expect things that don't work yet, and
keep a copy of worlds you care about.

- [What it is](#what-it-is)
- [What you need](#what-you-need)
- [Step by step](#step-by-step)
- [Adding mods](#adding-mods)
- [Updating](#updating)
- [Your worlds](#your-worlds)
- [Removing it](#removing-it)
- [Problems and answers](#problems-and-answers)
- [What is different from the PC](#what-is-different-from-the-pc)
- [For mod makers](#for-mod-makers)

## What it is

The Rocket Foundry you get for Android can't run code mods. The patcher, a small Windows program, makes a second copy that
can. It takes the official Android game and parts of the official PC game, adds Pawns Mod Loader, and puts the result on
your phone as an app of its own, called **Modded RF (Pawns)**. Its icon is an orange chess pawn on a dark tile. The normal
game stays on your phone as it is, with its own worlds.

There is no finished app to download, because the whole game is in it and that isn't ours to share. That is why your
own PC puts it together. Please keep the finished app to yourself too.

This is a fan project. It isn't made or supported by the developers of Rocket Foundry, so please don't send them problems
with the modded app. The modded app doesn't send them usage statistics or crash reports either.

## What you need

- A 64-bit phone with Android 10 or newer. Nearly every phone of the last years is a 64-bit one. The patcher tells you if
  yours isn't.
- A Windows PC. The PC version of the game doesn't have to be on it.
- About 2 GB of free space on the PC, and about 2 GB on the phone.
- A USB cable that can carry data, or Wi-Fi with both on the same network (Android 11 or newer).
- Internet for the PC. The patcher says how much it will download before it starts.

## Step by step

### Open the patcher

1. Download `PawnsAndroidPatcher-…-windows.zip` from the
   [releases page](https://github.com/bananabatch/Pawns-Mod-loader/releases) and unzip the whole folder anywhere.
2. Open `PawnsAndroidPatcher.exe`. Leave the other files next to it. Windows may warn that it doesn't know the program,
   because it isn't signed: choose **More info**, then **Run anyway**.

### Make the app

Choose **Make the app**. The first time takes a few minutes, most of it for the download. The downloads stay on your
PC, so the next time goes quicker.

### Put it on your phone

The patcher uses adb for this, Google's own small tool for Android phones. It asks before it downloads it from Google.
Windows may ask whether adb.exe may use the network. It only needs that to find a phone over Wi-Fi, on private networks.

To connect the phone with a cable:

1. On the phone, open **Settings**, then **About phone**, and tap **Build number** seven times. That unlocks a page called
   **Developer options**. Samsung keeps the build number under **Software information**, and Xiaomi calls it **OS version**.
2. Go back to **Settings**, open **Developer options** (often under **System**) and switch on **USB debugging**. On Samsung
   phones it can be greyed out, see [Problems and answers](#problems-and-answers).
3. Connect the phone to the PC, unlock it, and tap **Allow** when it asks about USB debugging.

The phone then shows up in the patcher. Choose **Install**, and leave the phone connected and unlocked until the
patcher says it is done. It starts the app once to see whether it works.

Over Wi-Fi it works without a cable: choose **Over Wi-Fi** in the patcher and follow what it says there. If the phone is
paired but doesn't show up, choose **type in its address** there. The address is on the phone's **Wireless debugging** page.

You can also choose **Save the app file instead**, copy the file to the phone yourself and open it there. Android may
warn you then, or make you wait before it installs, and the patcher can't make backups or copy worlds that way. On Samsung
phones, **Auto Blocker** has to be off for it.

You can switch **USB debugging** or **Wireless debugging** off again afterwards. You only need it for installing, updating
and copying worlds with the patcher.

## Adding mods

1. Get a mod file onto your phone. It ends in `.spacemod`. You can download the free mods of the marketplace with the phone's
   browser, from [its folder of mods](https://github.com/bananabatch/pawns-marketplace/tree/main/mods).
2. Open **Modded RF (Pawns)** and tap **CODE MODS** on the main menu.
3. Tap **ADD A MOD** and pick the file. A `.zip` or `.dll` works too, if there is a mod in it.
4. If the mod has code, the game shows what it found in it and asks whether to allow it.
5. Tap **RESTART GAME**. Code mods start together with the game.

On the same screen you can switch mods off, remove them, and see why one didn't start. Mods without code are under
**MODS**, as in the normal game.

A code mod can do anything the game can do on your phone, like changing your worlds and using the internet. Only allow
code from people you trust. What the game finds in the code is a help, not a promise that a mod is safe.

## Updating

**When a new version of the game is out**, the main menu shows **UPDATE AVAILABLE**. The normal game's download doesn't
update the modded app. Do this instead:

1. Open the patcher on your PC. It says that a new version is out. Choose **Make the new version**.
2. Connect the phone and choose **Back up and update**. Your worlds are copied to the PC first, then the new app goes over
   the old one. Mods and worlds stay.

A mod may need an update from its maker before it works with the new version. Until you update, you can go on playing
the old one.

**When a new patcher is out**, download it, unzip it and use it instead of the old one. It finds your key and your
downloads by itself.

**Keep your key.** The first time, the patcher makes a key and signs the app with it. Android only accepts an update
that is signed with the same key. Choose **Save a copy of my key** on the patcher's last page and keep the copy
somewhere else, above all before you get a new PC or reinstall Windows. On a new PC, before you make the app, choose
**Use the key you saved there** on the patcher's first page. Don't give the key to anyone:
with it, somebody else could make an app that your phone takes for an update of yours.

## Your worlds

The modded app has its own worlds and doesn't touch those of the normal game.

- **Taking worlds along:** save and close both games on the phone, then choose **Copy my worlds** on the patcher's last page.
  It copies your worlds and craft from the normal game into the modded one, only in that direction, and skips what is there
  already.
- **Going back:** the patcher doesn't copy worlds back. A world you played with mods may not work right in the normal game,
  because the code of the mods doesn't run there.
- **Backups:** every update makes one first, and **Back up my worlds** on the patcher's last page makes one at any time. They
  are on your PC in **Documents**, in the folder `Modded Rocket Foundry backups`. Your worlds, craft and settings are in
  them, but not the mods you added. If nothing has changed since the newest one, that one is used again.
- **How long backups stay:** the patcher keeps the last three it made before an update, and older ones with a world that
  the newer ones don't have. It never deletes one with "(kept)" in its name, like those you make with the button, or one
  that you gave another name.
- **Getting worlds back:** start the modded app once, close it, and copy what is in the backup to the folder below.
- **The file `world_mods.tar` in a backup** holds the game's own copies of the mods your worlds were played with. Your worlds
  open without it as long as the same mods are installed; if one is gone, unpack it with Windows 11 or 7-Zip to a short folder
  like `C:\Mods` and copy the folder in it to the phone too. Any other `.tar` holds files of yours with very long or
  unusual names, so always unpack that one before you copy.
- **Before you share a backup:** if you use the Community, the key to your uploads is in it too, in the file
  `community_identity.json` and in files that start with `community_identity.recovery`. Don't give these files to anyone.
  Whoever has them can change or delete your uploads.
- **Where everything is on the phone:** `Android/media/io.github.bananabatch.pawnsmodloader.game`. You can see it with a file
  manager, or on the PC when the phone is connected and set to transfer files.

## Removing it

1. **Back up first.** When you remove the app, its worlds and mods can go with it. Choose **Back up my worlds** on the
   patcher's last page. Mods aren't in a backup, so you would have to add them again.
2. Remove **Modded RF (Pawns)** on the phone like any other app. The normal game stays. The phone may ask whether to keep
   the app's data. Keep it only if you want to install the app again from the same PC.
3. Switch **USB debugging** and **Wireless debugging** off in the phone's **Developer options**, if you don't need them for
   anything else. **Revoke USB debugging authorizations** there makes the phone forget your PC.
4. On the PC, delete the patcher's folder. Its downloads and its log are in `%LOCALAPPDATA%\PawnsAndroidPatcher`, which you can
   delete too. If Windows says that adb.exe is still in use, restart the PC first: Google's tool stays open in the background
   until then. Your key is in `%APPDATA%\PawnsModLoaderKey`. Delete that only if the app is gone from all your phones.

You can paste these folder names into the address bar of File Explorer.

## Problems and answers

**The phone doesn't show up in the patcher.**
Unlock it and look whether it is asking something. Unplug it and plug it in again. Try another cable, because some can only
charge, and another USB port. If nothing helps, try it over Wi-Fi. There, switch **Wireless debugging** off and on again, or
type in the address from that page. If Windows asked about adb.exe, it has to be allowed on private networks for Wi-Fi.

**USB debugging is greyed out on my Samsung phone, or the phone refuses the app file.**
Then **Auto Blocker** is on. It is in **Settings**, under **Security and privacy**, and on some newer phones it is on from
the start. It has to be off while you install. Whether to do that is up to you, and you can switch it on again afterwards.

**The phone refuses the app.**
Check that it has enough free space. On Xiaomi, Redmi and POCO phones, switch on **Install via USB** in **Developer
options** as well.

**The patcher says the app on my phone was signed with another key.**
It was made on another PC, or the key on this one got lost. If you have a copy of the old key, choose **use the saved
key**. If not, the old app has to go before the new one fits: let the patcher back up its worlds, then remove the app
yourself. If the phone asks whether to keep the app's data, don't keep it. As long as the data is there, Android goes on
asking for the old key.

If the app is gone already but its data was kept, open **Settings** on the phone, go to **Apps**, choose **Modded RF (Pawns)**
and uninstall it once more. If it isn't in that list, connect the phone with a cable, press the Windows key and R on the
PC, paste this and press Enter:

`"%LOCALAPPDATA%\PawnsAndroidPatcher\tools\platform-tools\adb.exe" -d uninstall io.github.bananabatch.pawnsmodloader.game`

This deletes what was kept for good, with all worlds in it, so make the backup first. Then choose **Check again**.

**The patcher says the phone version and the PC version are not the same build right now.**
It needs both from the same build, and the game's site is probably being updated. Try again later.

**The patcher says this version of the game needs a newer patcher.**
Something in the game has changed that this patcher doesn't know yet. Look for a newer one on the
[releases page](https://github.com/bananabatch/Pawns-Mod-loader/releases). Until there is one, keep playing the modded app
you have.

**The game says "YOUR MODS ARE OFF".**
It didn't finish starting before, so it left the code mods out this time. You can restart with your mods from there. If it
happens again, open **CODE MODS** and switch off the mod you added last.

**A mod didn't start.**
Open **CODE MODS** and tap **SHOW WHAT WENT WRONG** on it. **COPY** puts the text on the clipboard, so you can send it
to the mod's maker.

**A mod is on, but I can't use it.**
It may be made for a mouse and a keyboard. Tell its maker.

**The game is slow, or the phone gets hot.**
Switch off your biggest mods first. If it is slow without any mods too, please report that.

**The game looks worse than before.**
After two starts that didn't finish, the game switches to a simpler way of drawing and stays there. If it ran fine before,
open the game's settings, set **Graphics API** to **OpenGL ES** and then back to **Automatic**, and restart the game.

**I want to report a problem.**
Tell us on [GitHub](https://github.com/bananabatch/Pawns-Mod-loader/issues) which phone you have, which mods were on,
and what you did. **Save a report** on the patcher's last page makes a zip with the logs of the loader, the game and
the patcher. It can have the names of your mods and worlds in it, so look through it before you post it in public.

## What is different from the PC

- **It is a first test version.** Some things will be rough.
- **There is no manager window.** The **CODE MODS** screen in the game does its work. You pick mod files yourself, because
  there is no marketplace page on the phone yet. Mods that were banned from the marketplace don't run here either.
- **Some mods need phone support from their maker.** A mod made for a PC may ask for a right click, have text that is too
  small to read, or have buttons that are too small to hit.
- **Bigger mods can be slow.** A phone has less memory and a weaker graphics chip than most PCs, and mods with many effects
  feel that first. Even without mods the game may run slower than the normal app, because the version that can run mods
  works differently inside. How much slower is not known yet.
- **Mods that bring their own Windows files don't work**, or only in part.
- **The app doesn't update by itself.** See [Updating](#updating).

## For mod makers

The same `.spacemod` works on a PC and on a phone. Nothing has to be built twice, but a phone needs a few things done
differently. This comes on top of the [modding guide](MODDING.md). The names below are from Rocket Foundry 0.8.20.

**Ask where you are.** `AppTheme.IsMobile` is true on a phone. It is in `RocketFoundry.UiComponents`, like the other
`AppTheme` and `UiSafeArea` helpers below. Ask when you need it, not once in `OnLoad`.

**There is no right click, no hovering, no mouse wheel and no keyboard.**

- A finger only taps, drags and holds. Whatever needs a right click on a part needs a second way in, such as holding the part
  or a button. On the map, the game treats holding a finger like a right click.
- Nobody sees a tooltip. If a button is off, write the reason next to it.
- One tap arrives twice: as a real touch (`InputEventScreenTouch`) and as a left click that Godot makes from it.
  `PointerInput.IsEmulatedMouse(e)` tells you which is which. Act on one of them, or the tap also hits what is behind your
  button.
- Write "tap" and "hold" in texts, or words that fit both.

**Sizes in plain pixels come out tiny.**

- Put sizes through `AppTheme.S(...)` and text sizes through `AppTheme.FontSize(...)`.
- Make everything that can be tapped at least 48 units high. `AppTheme.TouchMin(new Vector2(0, 48))` does that on a phone.
- A phone held upright is narrow. Let text wrap, and don't give windows a fixed width.
- `PawnsUi.Overlay` covers the whole screen, also under the camera hole. `UiSafeArea.InsetsPx()` says how much room to leave on
  each side.
- The game's own `HudActionMenu` and `DeckTapCard` turn into sheets at the bottom of the screen by themselves. Menus made from
  those need the least work.

**Folders are different.**

- Use what the loader gives you: `context.ModDirectory` for pictures and data, `context.CodeDirectory` for what is in `.pawns`.
  Never put a path together from drive letters or `AppData`.
- On a phone, code runs from a protected copy, and `CodeDirectory` is that copy. Other apps may be able to change
  `ModDirectory`, so never load code from there.
- `OS.GetUserDataDir()` works for settings, but on a phone it is a private folder of the app. Players can't see it, and backups
  don't include it.
- Spell file names with the same capital letters as the files have.

**No Windows-only code.** No `DllImport` of Windows libraries, no registry, no starting of programs, and no native
libraries of your own. If your mod has something like that for PCs, ask `OperatingSystem.IsWindows()` first and carry
on without it.

**Patches work as on a PC**, with these in mind:

- Patch in `OnLoad`. On a phone, a small game method can already be built into the methods that call it by the time the main
  menu is up, and then a patch on it does nothing.
- `OnLoad` runs on the main thread there, and the game waits for it. Keep it short, and leave Godot alone in it as on a PC.
- Don't pack your own `0Harmony.dll`. The normal one doesn't work on Android, and the loader brings one that does.

**Mind the speed.** Full-screen shaders, shaders that read the screen back (`hint_screen_texture`) and pictures larger
than about 1024 pixels cost the most. Give phones a simpler version, or leave the effect out.

**Trying it out.** Started with `--simulate-mobile`, the PC game shows its phone layout. That is good for sizes and
menus, but it doesn't make real touches, so try the mod on a phone before you say it works there. The log is
`PawnsModLoader/loader.log` in the modded app's folder on the phone. Tell players in your mod's description whether
you tried it on a phone.

**Making the patcher yourself.** `dev/make-android-release.ps1` in the source code builds everything and makes the
zip. It needs the .NET 9 SDK and the PC version of the game.