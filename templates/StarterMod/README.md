# My Mod

A Rocket Foundry mod made with the Pawns Mod Loader starter project.

1. Install Pawns Mod Loader into the game, and the .NET 9 SDK on your computer.
2. Check that `GameDir.props` points at your game folder.
3. Run `dotnet build -c Release` in this folder.
4. Drop `bin\MyMod.spacemod` on the Pawns Mod Loader window, allow its code, and start the game.

"My Mod is running" shows in the main menu's top right corner.

Before you share it, give it your own id, name and author in `package/mod.json`, and rename the example part or
delete `package/parts`. The modding guide covers the rest: it is in `GUIDE.md`, and under **Modding guide** in Pawns
Mod Loader.

AI coding tools find their instructions in `AGENTS.md`.

The starter files are free to use under the MIT License (Copyright (c) 2026 Pawn). Your own mod is yours: pick any license
you like for it.
