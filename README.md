# Pawns Mod Loader

A code-mod loader for Rocket Foundry that works alongside the game's built-in mod system. Code mods and the game's
own mods live side by side, and one package can carry both.

**Work in progress: there is no release to download yet.**

## For players

1. Unzip Pawns Mod Loader anywhere (next to the game is easiest; it finds the game by itself).
2. Run `PawnsModLoader.exe` and choose **Install it into the game** on the Home page. The game's original file is backed up first.
3. Drop `.spacemod` files on the window, or use **Add mod file**. Mods with code ask for your OK before they run.

The manager window:

- **Home**: what state the loader and your mods are in, with links to what you might want next.
- **Mods**: every installed mod, code mods and game mods, with their state (running, needs your OK, off, failed).
- **Mod Marketplace**: free code mods and game mods (opens once a marketplace list is published).
- **Modding guide**: how to write mods, readable in the window, with the guide and a ready-to-build starter project to
  save.
- **Settings**: colour schemes, un-inject (the game goes back to normal, the loader stays so you can switch it
  back on), and a full uninstall.
- **Mod creator**, **Kill game** and **Launch game** buttons, bottom right. The bottom of the sidebar shows whether the
  loader is on and the game is running.

If a game update switches the loader off, the manager notices and offers to switch it back on.

Code mods can do anything the game can do on your computer. Only allow code from people you trust.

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

## Layout

- `src/Pawns.Loader`: runs inside the game. Boots from a module initializer added to `RocketFoundry.Content.dll`,
  loads into the game's own load context, applies Harmony patches and loads code mods.
- `src/Pawns.Manager`: the manager window (WPF).
- `src/Pawns.Installer`: command-line installer, handy for scripting and development.
- `src/Shared`, `src/Shared.Install`: package format, settings, and the injector shared by both.
- `docs/MODDING.md`: the modding guide. It is built into the manager, so edit it here only.
- `templates/StarterMod`: the project the manager saves for modders. It has to build outside this repository.
- `examples/HelloPawns`: example code mod.
- `dev/`: helpers for working on the loader. `TestPilot` clicks through the game from a script, for testing in the
  background.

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
