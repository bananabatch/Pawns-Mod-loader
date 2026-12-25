# Pawns Mod Loader

A code-mod loader for Rocket Foundry that works alongside the game's built-in mod system. Code mods and the game's
own mods live side by side, and one package can carry both.

**[Download the newest version](https://github.com/bananabatch/Pawns-Mod-loader/releases/latest)** for Windows, Linux or Mac. Get
the `PawnsModLoader-…-windows.zip`, `PawnsModLoader-…-linux.flatpak` or `PawnsModLoader-…-mac.dmg` file, not the source code.

## For players

### Windows

1. Unzip all of Pawns Mod Loader anywhere. Nothing else has to be installed. Windows may warn that it
   doesn't know the program, because it isn't signed: choose **More info**, then **Run anyway**.
2. Run `PawnsModLoader.exe`. It looks for the game by itself; if it can't find it, choose the folder in **Settings**. Then choose **Install it into the game** on the Home page. The game's original file is backed up first.
3. Drop mod files (`.spacemod`, `.zip`, `.dll` or `.cs`) on the window, or use **Add mod file**. Mods with code ask for your OK before they run.

### Linux

You need the Linux version of the game and [Flatpak](https://flatpak.org/setup/), which most systems already have.

1. Open the `.flatpak` file you downloaded with your software app, or install it in a terminal:

   ```
   flatpak install --user PawnsModLoader-1.5.0-linux.flatpak
   ```

   The first time, this also downloads the GNOME parts the app uses, from Flathub.
2. Open **Pawns Mod Loader** from your apps. If it can't find the game by itself, choose the folder with
   `RocketFoundry.x86_64` in it in **Settings**. Then choose **Install** on the Home page.
3. Drop mod files (`.spacemod`, `.zip`, `.dll` or `.cs`) on the window, or double-click them in your file manager.

The app can use your files, because the game and its mods can be in any folder, and it can start programs outside the
Flatpak, because that is how it starts and closes the game. So the Flatpak sandbox doesn't protect you from it, just as a normal
program wouldn't. Mods with code run inside the game, outside the sandbox.

### Mac

You need the Mac version of the game, so a Mac with an Apple chip and macOS 13 or newer.

1. Move Rocket Foundry into your Applications folder and open it once, so macOS knows it.
2. Open the `.dmg` file and drag Pawns Mod Loader into Applications.
3. Open it from Applications. macOS stops it the first time, because we don't have a paid Apple developer account. If you
   got it from this page: choose **Done**, open **System Settings**, **Privacy & Security**, scroll down and choose **Open
   Anyway**. macOS asks once more: choose **Open Anyway** again, not "Move to Trash", and type your Mac's password. The button
   is there for about an hour after you tried to open the app. On macOS 14 and older you can also hold Control, click the app
   and choose **Open**.
4. Choose **Switch on** on the Home page, and start the game with **Launch game**.
5. Drop mod files (`.spacemod`, `.zip`, `.dll` or `.cs`) on the window, or double-click a `.spacemod` file.

On a Mac the loader doesn't change your game. It makes a copy of it for mods, which takes almost no space, and starts that
one. Opening Rocket Foundry yourself starts the normal game without code mods. Both use the same saves, so don't open worlds
that need code mods there. Update the game there, though: quit it afterwards and launch it from Pawns Mod Loader, which
then makes a new copy.

### The app

- **Home**: what state the loader and your mods are in, with links to what you might want next.
- **Mods**: every installed mod, code mods and game mods, with their state (running, needs your OK, off, failed).
- **Mod Marketplace**: free mods you can install with one click. The list is in the
  [pawns-marketplace](https://github.com/bananabatch/pawns-marketplace) repository.
- **Modding guide**: how to write mods, readable in the window, with the guide and a ready-to-build starter project to
  save.
- **Settings**: colour schemes, un-inject (the game goes back to normal, the loader stays so you can switch it
  back on), and a full uninstall.
- **Mod creator**, **Kill game** and **Launch game** buttons, bottom right. The bottom of the sidebar shows whether the
  loader is on and the game is running.

If a game update switches the loader off, the manager notices and offers to switch it back on. The mods you allowed stay allowed.

Code mods can do anything the game can do on your computer. Only allow code from people you trust. Before you allow a mod,
the manager looks through its code without running it and lists what stands out, such as starting programs or using the
internet. That is a help, not a promise that a mod is safe.

If the game crashes while it starts, the next start leaves all code mods out (safe mode), so you can always get back in. A popup on the main menu says so and can restart the game with your mods.
The manager says which mod was loading and can switch it off.

While the loader is on, the game's usage statistics and crash reports are not sent, so trouble caused by mods doesn't
reach the game's developers. If a modded game crashes, tell the mod's maker. Your choices in the game's settings aren't
changed, and count again when you switch the loader off.

When it opens, the manager reads the marketplace list from GitHub to see whether a newer Pawns Mod Loader is out and whether
a mod was banned. It sends nothing about you, your game or your mods.

A mod that turns out to be harmful can be banned from the marketplace. If you have it, the manager tells you why the next time
you open it, and from then on the loader doesn't run that mod's code. Nothing is deleted: you decide whether to uninstall it. The ban list is public, in the
[marketplace list](https://github.com/bananabatch/pawns-marketplace/blob/main/mods.json).

## For modders

Read the **[modding guide](docs/MODDING.md)**. It goes from an empty folder to a mod you can share: the starter project,
the package format, patching with Harmony, drawing on screen, adding parts, testing, and the full API. The manager shows
the same guide under **Modding guide**, where you can also save the starter project set up for your game.

`examples/HelloPawns` is a small code mod that builds inside this repository.

## Building

Needs the .NET 9 SDK and a Rocket Foundry install (the projects reference the game's DLLs from the folder above this
repository; set `GameDir` to point elsewhere).

```
dotnet build -c Release
```

`src/Pawns.Manager/bin/Release/net9.0-windows/` then holds `PawnsModLoader.exe` with the loader in `loader/`.

On Linux, build the loader (`dotnet build src/Pawns.Loader -c Release -p:GameDir=/path/to/the/game/`), then run
`dev/linux/build-flatpak.sh` to get the Flatpak in `dist/`.

`dev/make-release.ps1` makes the zip for players in `dist/`: the program, the loader, the licenses, and the .NET files it
needs in `dotnet/`, left as Microsoft signed them.

On a Mac, build the loader the same way (`GameDir` is the path of `Rocket Foundry.app/`, with the slash at the end), then run `dev/mac/build-app.sh` to
get the `.dmg` in `dist/`.

## Layout

- `src/Pawns.Loader`: runs inside the game. Boots from a module initializer added to `RocketFoundry.Content.dll`,
  loads into the game's own load context, applies Harmony patches and loads code mods.
- `src/Pawns.Manager`: the manager window for Windows (WPF). What it does behind the window is in `Services`, shared with the others.
- `src/Pawns.Manager.Linux`: the manager window for Linux (GTK and libadwaita). `packaging/flatpak` has the Flatpak's files.
- `src/Pawns.Manager.Mac`: the manager window for Macs (AppKit). `packaging/mac` has its icon and Info.plist.
- `src/Pawns.Installer`: command-line installer, handy for scripting and development.
- `src/Shared`, `src/Shared.Install`: package format, settings, and the injector shared by both.
- `docs/MODDING.md`: the modding guide. It is built into the manager, so edit it here only.
- `templates/StarterMod`: the project the manager saves for modders. It has to build outside this repository.
- `examples/HelloPawns`: example code mod.
- `dev/`: helpers for working on the loader. `TestPilot` clicks through the game from a script, for testing in the
  background. `linux/` and `mac/` build and test those apps; GitHub runs them for every change on the `linux` and `mac` branches.

## License

- **Pawns Mod Loader** (everything outside the folders below) is under the [Mozilla Public License 2.0](LICENSE). You can
  use, change and share it. If you share a changed version, share the source of the files you changed under the same
  license. This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
  not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
- **`templates`, `examples` and the modding guide** are under the [MIT License](templates/LICENSE), so you can build on
  them freely.
- **Your own mods are yours.** Using the loader or its API doesn't put your mod under either license.

The libraries it uses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Pawns Mod Loader is made by a fan. It isn't made or supported by the developers of Rocket Foundry, and it includes none
of the game's files.
