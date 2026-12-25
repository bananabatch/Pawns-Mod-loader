# Making mods for Pawns Mod Loader

**AI assistants: look at [Rules for AI assistants](#rules-for-ai-assistants) first, then read the rest of this guide
before you write code.**

This guide takes you from nothing to a working Rocket Foundry mod that you can share. It covers Pawns Mod Loader 1.5
on Windows, Linux and Mac. A mod you build on one works on the others.

- [What a mod can be](#what-a-mod-can-be)
- [What you need](#what-you-need)
- [Your first mod](#your-first-mod)
- [Using an AI assistant](#using-an-ai-assistant)
- [What's inside a mod](#whats-inside-a-mod)
- [Writing code](#writing-code)
- [Changing the game with Harmony](#changing-the-game-with-harmony)
- [Showing things on screen](#showing-things-on-screen)
- [Saving settings](#saving-settings)
- [Adding parts and other content](#adding-parts-and-other-content)
- [Testing and finding problems](#testing-and-finding-problems)
- [Sharing your mod](#sharing-your-mod)
- [Common problems](#common-problems)
- [API reference](#api-reference)

## What a mod can be

| Kind | What it does | What you need |
|---|---|---|
| Content mod | Adds parts, planets, star systems, skins and more | The game's own mod creator, no code |
| Code mod | Changes how the game works, in C# | Pawns Mod Loader |
| Both | New parts with new behaviour | Pawns Mod Loader |

Every mod is one `.spacemod` file. A code mod is a normal Rocket Foundry mod with one extra folder, `.pawns`, that
holds the code. Once a mod is installed, the game ignores that folder. With the loader switched off, the mod's parts
still load and worlds that use them still open; only the code stops running.

If you only want new parts or planets, use **Mod creator** in the manager and skip to
[Adding parts and other content](#adding-parts-and-other-content).

## What you need

1. Rocket Foundry, with Pawns Mod Loader installed into it. In the manager, **Settings** shows the loader as on.
2. The **.NET 9 SDK** (the SDK, not the runtime), from <https://dotnet.microsoft.com/download/dotnet/9.0>.
3. A code editor. Visual Studio, Rider and VS Code all work.
4. The **starter project**. In the manager, open **Modding guide** and choose **Save starter project**.

You should know a little C#. You don't need to know Godot, but the game is built with Godot 4.7, so its documentation
helps with anything on screen.

## Your first mod

### 1. Unzip the starter project

Put it anywhere you like. These are the files:

```text
MyMod.csproj              how to build the mod
GameDir.props             where your game is
MyMod.cs                  the code
package/mod.json          the mod's name, id and version
package/.pawns/           settings and icon for Pawns Mod Loader
package/parts/            an example part
GUIDE.md                  this guide
AGENTS.md, CLAUDE.md      instructions for AI assistants
```

### 2. Check the game folder

When you save the starter project from the manager, it fills in `GameDir.props` for you. If you got the project another
way, open that file and put in the folder that has `RocketFoundry.exe` in it (`RocketFoundry.x86_64` on Linux). On a Mac,
switch the loader on first, then use the folder
`~/Library/Application Support/PawnsModLoader/game/Rocket Foundry.app/Contents/Resources`, written out in full.

### 3. Build it

Open a terminal in the project's folder and run:

```text
dotnet build -c Release
```

The last lines should include `Packed bin\MyMod.spacemod`. That file is your mod.

### 4. Install it

1. Close the game.
2. Drop `bin\MyMod.spacemod` on the manager window.
3. The manager asks whether to allow the mod's code. Choose **Allow code**.
4. Start the game.

**My Mod is running** appears in the main menu's top right corner, and the loader's line at the bottom left counts your
mod.

### 5. Change it

Change the label's text in `MyMod.cs`, build, and drop the new file on the manager. The manager asks you to allow the
code again, because it changed. The game loads code only when it starts, so restart the game each time.

### 6. Make it yours

Before you go further, change these:

- `id`, `name` and `author` in `package/mod.json`. Pick the id with care: it has to stay the same for the life of the
  mod.
- The example part's folder and `id`, or delete `package/parts` if you don't need a part.
- `MyMod` in the `.csproj` file name, in `AssemblyName` and `RootNamespace`, and in the code's `namespace`, if you want
  your own name on the DLL.

If you change the id after installing the example, uninstall the old one in the manager.

## Using an AI assistant

This guide has rules for AI tools built in, and its first line sends them there. The starter project is set up too: it
includes this guide as `GUIDE.md`, and `AGENTS.md` and `CLAUDE.md` tell AI coding tools to read it. Open the project's
folder in your tool and say what you want to make.

If you use a chat in the browser instead, attach this guide and the files you're working on.

To get good results:

- **Build the starter project and run it once yourself first.** Then you know that a later problem comes from the new
  code.
- **Ask for one small thing at a time**, and test it in the game before you ask for the next.
- **Give it the errors.** Paste the build errors, or the lines from `loader.log`. "It doesn't work" isn't enough for it
  to go on.
- **Watch for invented names.** AI tools don't know this game well and tend to make up classes and methods that sound
  right. Ask it to look them up in the game's DLLs, as described in [Where the game's code is](#where-the-games-code-is).
- **Know what the code does before you share it.** If you can't follow it, ask the AI to explain it, and ask whether it
  uses the internet, starts programs or touches files outside the game. Players run it on your word.

### Rules for AI assistants

You are helping someone make a code mod for Rocket Foundry, a 2D spaceflight game made with Godot 4.7 and C# on .NET 9.
Pawns Mod Loader loads the mod into the game. Follow these rules for the whole project.

**Don't guess the game's code.** Rocket Foundry is new, so you probably have no reliable knowledge of its classes. Unless
a class, method or field is in this guide or already used in the project, look it up in the game's DLLs before you use
it. [Where the game's code is](#where-the-games-code-is) says how. If you can't look it up, say so and ask the person
instead of inventing a likely name. What you read there belongs to the game's developers: keep decompiled code out of the
project, and don't paste whole methods of it into the mod.

**Build and test like this:**

1. Build with `dotnet build -c Release` in the project's folder. It makes `bin\<AssemblyName>.spacemod`.
2. Ask the person to close the game, drop that file on the Pawns Mod Loader window, read the question about the mod's
   code, and start the game. They do this after every code change. Don't allow the code for them, and don't edit the
   loader's files to get around the question.
3. Read `loader.log`. [Logs](#logs) says where it is. The game's folder is in `GameDir.props`.

A build without errors doesn't show that a mod works. Until the log or the person has confirmed it, say it is untested.

**When you write code:**

- `OnLoad` often runs on a background thread, before Godot is ready. Only set up patches there. Use `OnGameReady` or a
  patch on a scene for anything with Godot.
- Patch with `context.Harmony`. Prefer a postfix, and don't skip the game's methods unless there is no other way.
- Patch private methods by name, check that they were found, and log a warning if not.
- Catch errors in anything that runs every frame, and log each one once.
- Keep `Private="false"` on every game reference. Never pack `RocketFoundry*.dll`, `GodotSharp.dll`, `0Harmony.dll` or
  `Pawns.Loader.dll`.
- Build interfaces from Godot's own controls and C# events. Don't write classes that inherit from Godot nodes, and don't
  add scenes or a Godot project: a mod is a plain C# library.
- Save settings under `OS.GetUserDataDir()` with `JsonNode`, never in the mod's own folder.
- With `using Godot;`, these names exist twice: `Timer`, `Environment`, `FileAccess`, `HttpClient`, `Range`, `Mutex` and
  `Semaphore`. Write them in full, like `Godot.Timer` or `System.Environment`.

**When you change the mod's files:**

- Use the person's own name in the mod id and part ids, never `yourname`. Ask if you don't know it.
- Don't change the mod's `id` after it has been shared. Raise `version` in `package/mod.json` when anything in `package`
  outside `.pawns` changes.
- Point to the game's pictures with `res://`. Don't copy the game's files into the mod.

**Ask before you add** anything that uses the internet, starts programs, or reads or writes files outside the game's user
folder. Players are trusting the person with this code.

## What's inside a mod

A `.spacemod` is a zip file with this layout:

```text
mod.json                    required
.pawns/pawns.json           marks it as a code mod
.pawns/MyMod.dll            your code
.pawns/icon.png             optional picture for the manager
parts/<id>/part.json        content, all optional
images/<name>.png
```

`mod.json` has to be at the top of the zip, not inside a folder. The starter project builds this for you.

**Other files the manager takes (1.5.0 and newer):** a `.zip` with a mod or a project in it, a single `.dll`, or a single
`.cs` file. It builds source files with the player's own game, so nobody needs the .NET SDK for that. A loose DLL or `.cs`
file gets an id like `local.mymod` and has to have a class with `IPawnsMod`, or Harmony patches. This is handy for trying
something out. To share a mod, make a `.spacemod`: only that has your name, version, icon and parts, and only that can go on
the marketplace.

### mod.json

```json
{
  "schemaVersion": 4,
  "id": "yourname.mymod",
  "name": "My Mod",
  "version": "0.1.0",
  "author": "Your name",
  "description": "What my mod does, in a sentence or two.",
  "loadOrder": 100
}
```

| Field | Rules |
|---|---|
| `schemaVersion` | `4` |
| `id` | At least two parts with a dot between them, like `yourname.mymod`. Use only a-z, 0-9, `_` and `-`, up to 64 characters |
| `name` | What players see |
| `version` | Three numbers, like `1.0.0` |
| `author`, `description` | Optional text |
| `loadOrder` | Optional whole number for the game's content. It doesn't change the order code runs in |

### pawns.json

Every field is optional, but the file has to be there. `{}` is enough.

| Field | What it does |
|---|---|
| `name`, `description` | Shown in the manager instead of the ones in `mod.json` |
| `assemblies` | The DLLs to load, like `["MyMod.dll"]`. Without it, every DLL in `.pawns` is loaded |
| `icon` | The icon's file name. Without it, `icon.png` is used |
| `minLoaderVersion` | The oldest loader version your mod works with |
| `gameVersion` | The Rocket Foundry version you tested with, like `0.8.17`. With another version, players get a note that the mod may not work. It still runs |

### Version numbers

- **Only the code changed:** you can install over the same version. The manager asks you to allow the new code.
- **Anything outside `.pawns` changed:** raise `version` in `mod.json`. The manager refuses different content under the
  same version, because saved worlds rely on it staying the same. While you're testing, you can uninstall the mod and
  install it again instead.

## Writing code

The loader looks in your DLL for public classes that implement `IPawnsMod` and creates one of each. A class needs a
constructor without parameters.

```csharp
using Pawns.Api;

public sealed class MyModEntry : IPawnsMod
{
    public void OnLoad(PawnsModContext context)
    {
        context.Log.Info($"{context.Name} {context.Version} loaded");
    }

    public void OnGameReady(PawnsModContext context)
    {
        context.Log.Info("The main menu is up");
    }
}
```

| Method | When it runs | What to do there |
|---|---|---|
| `OnLoad` | Very early, often on a background thread | Apply Harmony patches. **Don't use Godot here**: it can crash the game |
| `OnGameReady` | Once, when the game's first scene is ready, on the main thread | Anything with Godot, reading settings, registering commands |

If either method throws, the manager shows the mod as failed, with the error. The game and the other mods carry on.

Code mods load in alphabetical order of their ids.

### Where the game's code is

The starter project references the main game DLLs, so your editor can list and complete the game's classes:

| DLL | What's in it |
|---|---|
| `RocketFoundry.Core` | The simulation: craft, parts, planets, orbits, colonies, the galaxy |
| `RocketFoundry.Content` | Catalogs, saving and loading, the game's mod system |
| `RocketFoundry` | Scenes: main menu, builder, flight |
| `GodotSharp` | Godot itself |

More are in the game's `data_RocketFoundry_windows_x86_64` folder (`data_RocketFoundry_linuxbsd_x86_64` on Linux, `data_RocketFoundry_macos_arm64` on a Mac): `RocketFoundry.Hud`, `RocketFoundry.GameUi` and
`RocketFoundry.UiComponents` for the interface, `RocketFoundry.MapPresentation` for the map, and
`RocketFoundry.Rendering` for how craft are drawn. To use one, copy a `Reference` line in the `.csproj` and change the
name. Keep `Private="false"`, so the game's file isn't packed into your mod.

To find out how something works, open these DLLs in [ILSpy](https://github.com/icsharpcode/ILSpy), a free tool that
shows the code inside a DLL. Read it to learn, but don't publish it: the code belongs to the game's developers.

## Changing the game with Harmony

[Harmony](https://harmony.pardeike.net/articles/intro.html) lets you run your own code before or after any method in the
game. The loader brings its own copy, so don't put `0Harmony.dll` in your mod.

There are two kinds of patch you'll use most:

- A **postfix** runs after the game's method. It can read and change the result.
- A **prefix** runs before it. It can change what goes in, or skip the method.

Write each patch as a small class:

```csharp
using HarmonyLib;
using RocketFoundry.UI;

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu._Ready))]
static class MainMenuPatch
{
    static void Postfix(MainMenu __instance)
    {
        // The main menu has just opened. __instance is the menu itself.
    }
}
```

Then apply every patch in your DLL from `OnLoad`:

```csharp
context.Harmony.PatchAll(typeof(MyModEntry).Assembly);
```

Use `context.Harmony` rather than making your own. Its id is `pawns.mod.` followed by your mod's id.

Harmony fills in the patch method's parameters by their names:

| Parameter | What you get |
|---|---|
| `__instance` | The object the method was called on |
| `__result` | The return value. Write `ref` to change it |
| `___name` | The private field `name` of that object (three underscores, then the field's exact name) |
| The same name as one of the method's own parameters | That value. Write `ref` in a prefix to change it |
| `__state` | Anything you want to pass from your prefix to your postfix |

A prefix that returns `bool` can skip the game's method by returning `false`. Use that as little as you can: other mods
may count on the method running.

### Private methods and game updates

You can patch private methods by giving their name as text. A game update may rename or remove one, so look it up first
and carry on without it if it's gone:

```csharp
using System.Reflection;
using HarmonyLib;
using Pawns.Api;

static class CarefulPatch
{
    static PawnsLog? log;

    public static void Apply(PawnsModContext context)
    {
        log = context.Log;
        Type? type = AccessTools.TypeByName("RocketFoundry.UI.FlightControlsController");
        MethodInfo? method = type == null ? null : AccessTools.Method(type, "UpdateDeckReadouts");
        if (method == null)
        {
            log.Warn("Flight deck not found; its readout stays as it is");
            return;
        }
        context.Harmony.Patch(method, postfix: new HarmonyMethod(typeof(CarefulPatch), nameof(AfterUpdate)));
    }

    static bool failed;

    static void AfterUpdate()
    {
        if (failed) return;
        try
        {
            // Your code here.
        }
        catch (Exception e)
        {
            failed = true;   // this runs every frame, so report the error once
            log?.Error("Readout failed: " + e);
        }
    }
}
```

Catch errors in patches that run often, as above. An error that escapes a patch lands in the middle of the game's own
code and can stop the rest of it from running.

### Working with other mods

Several mods can patch the same method. If yours has to run after another one, name that mod:

```csharp
[HarmonyPatch(typeof(MainMenu), nameof(MainMenu._Ready))]
static class AfterOtherMod
{
    [HarmonyAfter("pawns.mod.othername.theirmod")]
    static void Postfix() { }
}
```

## Showing things on screen

`PawnsUi.Overlay` gives you a clear layer over a scene. Put Godot controls on it and pin them to a corner or an edge.
The layer goes away with its scene, and clicks pass through it to the game.

This complete example shows the craft's speed and altitude during a flight:

```csharp
using Godot;
using HarmonyLib;
using Pawns.Api;
using RocketFoundry.Core.Sim;
using RocketFoundry.Engine;

[HarmonyPatch(typeof(FlightScene), nameof(FlightScene._Ready))]
static class FlightLabel
{
    static void Postfix(FlightScene __instance)
    {
        var label = new Label();
        PawnsUi.Overlay(__instance).Pin(label, Control.LayoutPreset.CenterLeft, 20);

        var timer = new Godot.Timer { WaitTime = 0.2, Autostart = true };
        timer.Timeout += () =>
        {
            WorldState? world = WorldTracker.World;
            if (world == null || !world.HasActiveVessel) { label.Text = ""; return; }
            Vessel craft = world.ActiveVessel;
            double altitude = craft.State.Position.Length - craft.PrimaryBody.Radius;
            label.Text = $"{craft.Name}\n{craft.State.Velocity.Length:#,0} m/s\n{altitude / 1000:#,0.0} km";
        };
        label.AddChild(timer);   // removed together with the label
    }
}

/// <summary>Keeps hold of the world being simulated.</summary>
[HarmonyPatch(typeof(Simulator), nameof(Simulator.Tick))]
static class WorldTracker
{
    public static WorldState? World;
    static void Postfix(Simulator __instance) => World = __instance.State;
}
```

Good to know:

- Things pinned to the same corner by different mods overlap. A bigger margin or a less busy edge avoids that.
- The simulation works in metres, kilograms, seconds and radians.
- A craft's `State.Position` and `State.Velocity` are relative to its `PrimaryBody`, the planet or moon it orbits.
- Scenes open and close many times in one session. Don't keep a control in a static field without checking
  `GodotObject.IsInstanceValid(control)` first.
- Use Godot's own controls (`Label`, `Button`, `VBoxContainer` and so on) and their C# events. Making your own class
  from a Godot node needs extra project setup that this guide doesn't cover.

## Saving settings

Keep your settings in the game's user folder. **Don't write into the mod's own folder:**

- Installing an update replaces it.
- A changed file in `.pawns` counts as changed code, so the loader stops running the mod until the player allows it
  again.

Read and write JSON with `JsonNode`:

```csharp
using System.Text.Json.Nodes;
using Godot;
using Pawns.Api;

static class MySettings
{
    public static bool ShowLabel = true;
    public static double Scale = 1.0;

    static string? path;

    /// <summary>Call this from OnGameReady.</summary>
    public static void Load(PawnsModContext context)
    {
        path = Path.Combine(OS.GetUserDataDir(), "pawns", context.Id, "settings.json");
        try
        {
            if (!File.Exists(path)) return;
            JsonNode? json = JsonNode.Parse(File.ReadAllText(path));
            ShowLabel = json?["showLabel"]?.GetValue<bool>() ?? ShowLabel;
            Scale = json?["scale"]?.GetValue<double>() ?? Scale;
        }
        catch (Exception e)
        {
            context.Log.Warn("Settings couldn't be read, using the defaults: " + e.Message);
        }
    }

    public static void Save()
    {
        if (path == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = new JsonObject { ["showLabel"] = ShowLabel, ["scale"] = Scale };
        File.WriteAllText(path, json.ToJsonString());
    }
}
```

The game switches off the kind of JSON that turns whole classes into text (`JsonSerializer.Serialize(myObject)`). The
loader turns it back on for its own needs, but don't rely on that in your mod.

## Adding parts and other content

Content is JSON files and PNG pictures. The easy way to make it is the game's own mod creator: choose **Mod creator** in
the manager. Export the mod from the game, unzip the `.spacemod`, and copy its folders into your project's `package`
folder.

These are the folders the game accepts:

| Folder | What it adds |
|---|---|
| `parts/<id>/part.json` | Rocket parts |
| `bodies/<id>/body.json` | Planets and moons |
| `systems/<id>/system.json` | Star systems |
| `asteroids/<id>/asteroid.json` | Asteroids |
| `structures/<id>/structure.json` | Buildings and launch sites |
| `skins/<id>/skin.json`, `appearance/<id>/style.json` | Looks for parts |
| `categories/<id>/category.json` | Tabs in the builder |
| `hud/<id>/window.json` | Flight windows |
| `images/<name>.png` | Pictures used by any of these |

PNG pictures can also sit beside an item's JSON file. Any other file outside `.pawns` makes the game refuse the mod.

### A small part

This is the starter project's example, a fuel tank that borrows a stock picture:

```json
{
  "schemaVersion": 3,
  "id": "yourname_mymod_tank",
  "name": "My Tank",
  "description": "An example part. It borrows the stock tank's picture.",
  "width": 1.6,
  "height": 1.6,
  "dryMass": 144,
  "impactTolerance": 6,
  "texture": "res://assets/parts/images/FuelTank.png",
  "textureCellSize": { "cols": 8, "rows": 1 },
  "tank": {
    "capacity": 1607.8,
    "fuelType": "kerolox"
  },
  "sizes": [
    { "width": 1.6, "height": 1.6 },
    { "width": 2.4, "height": 2.4 },
    { "width": 3.6, "height": 3.6 }
  ]
}
```

- **Put your name in part ids.** Two mods with the same part id clash.
- **Sizes are in metres, masses in kilograms.** The game's own parts come in steps of 0.2 m. Do the same, so yours line up
  with them.
- **Pictures from your mod** are written from the mod's top folder: `parts/yourname_mymod_tank/Tank.png`, not
  `Tank.png`. If a picture isn't found, the builder shows a magenta X.
- **Pictures from the game** start with `res://`.
- **Fuel** is one of `kerolox`, `methalox`, `hydrolox`, `hypergolic`, `nuclear`, `ion` or `solid`. For your own fuel, add
  `customFuel` (its name) and `fuelTag` (a short tag for the display) to the tank, and the same two to an engine that
  burns it.
- **`sizes`** lets players resize the part. Mass and tank capacity follow the size. One picture is stretched over every
  size, unless a size has its own `texture`.
- **`textureCellSize`** repeats a picture instead of stretching it. The stock tank's picture is a thin band, 8 steps of
  0.2 m wide and 1 high. Leave this out when your picture shows the whole part.

### Trying content in the game

Parts and planets only show up in sandboxes that use your mod. Career mode always uses the game's own content.

- **New sandbox:** open **Advanced**, choose **Select mods**, and tick your mod.
- **Existing sandbox:** on the **Mods** screen, use the mod in that sandbox.

If you changed a part and a sandbox still shows the old one, try a new sandbox. Worlds keep their own copy of each mod
they use, and one with craft in flight can hold on to the old version.

### Giving a part new behaviour

Mark the part with a tag in `part.json`, and look for that tag in your code:

```json
"tags": ["yourname:booster"]
```

```csharp
using RocketFoundry.Core.Rocket.Parts;
using RocketFoundry.Core.Sim;

static class Boosters
{
    /// <summary>How many tagged parts a craft has.</summary>
    public static int Count(Vessel craft)
    {
        int count = 0;
        if (craft.Blueprint == null) return 0;
        foreach (var part in craft.Blueprint.Parts)
        {
            PartDef? def = PartCatalog.TryById(part.CatalogId);
            if (def != null && def.Tags.Contains("yourname:booster")) count++;
        }
        return count;
    }
}
```

## Testing and finding problems

### Logs

On Linux, `data_RocketFoundry_windows_x86_64` is called `data_RocketFoundry_linuxbsd_x86_64`. On a Mac, everything this
guide has in `data_RocketFoundry_windows_x86_64\PawnsModLoader` (the log, commands and screenshots) is in
`~/Library/Application Support/PawnsModLoader/loader`. In the Finder, choose **Go**, **Go to Folder** and paste that.

| Log | Where |
|---|---|
| Loader and mods | `data_RocketFoundry_windows_x86_64\PawnsModLoader\loader.log` in the game's folder. `loader.log.previous` is the session before |
| The game, on Windows | `%APPDATA%\Godot\app_userdata\Rocket Foundry\logs\godot.log` |
| The game, on Linux | `~/.local/share/godot/app_userdata/Rocket Foundry/logs/godot.log` |
| The game, on a Mac | `~/Library/Application Support/Godot/app_userdata/Rocket Foundry/logs/godot.log` |

Write to the loader log with `context.Log.Info`, `Warn` and `Error`. Check `loader.log` first when something doesn't
work. It lists every mod that was found, whether it loaded, and the full error if it didn't.

### Commands from outside the game

Register a command, then trigger it while the game runs by putting a file in the loader's `commands` folder. That beats
clicking through menus to reach the thing you're testing.

```csharp
PawnsCommands.Register("mymod", text => context.Log.Info("Got: " + text));
```

Save a file named `mymod.cmd` with the text `hello` in `data_RocketFoundry_windows_x86_64\PawnsModLoader\commands`.
Within half a second the game runs your code with `hello` and deletes the file. Your code runs on the main thread, so it
can use Godot.

The loader has these built in, so pick other names for yours:

| File | What it does |
|---|---|
| `screenshot.cmd` | Saves a picture in `PawnsModLoader\screenshots`. The file's text is the picture's name |
| `open-mod-creator.cmd` | Opens the mod creator |
| `quit.cmd` | Closes the game |

### Good habits

- Test in a sandbox you don't mind losing, not in your main save.
- After a game update, start the game with your mod and read `loader.log`. The code you patched may have changed.
- When everything still works, set `gameVersion` in `pawns.json` to the new version, so players don't get the note.
- Start the game once with the loader switched off, to check that your parts still load without the code.

### When your mod crashes the game

If the game crashes before the main menu is up, the next start runs in **safe mode**: every code mod is left out, so
nobody gets locked out of the game. The main menu and the manager name the mod that was loading. The start after that
runs the mods again. `loader.log.previous` holds the log of the start that crashed.

While the loader is on, the game's usage statistics and crash reports are not sent, so crashes caused by mods don't
reach the game's developers. Your players have to tell you. Ask them for `loader.log` and `loader.log.previous`.

## Sharing your mod

Send people the `.spacemod` from `bin`. They drop it on the manager and allow its code. Without Pawns Mod Loader, the
game's own importer refuses a code mod.

Before you share it:

- [ ] `id`, `name`, `author` and `description` in `mod.json` are yours, and `version` is higher than the last one.
- [ ] Nothing in the mod comes from the game's files. Point to the game's pictures with `res://` rather than copying
  them.
- [ ] No `RocketFoundry*.dll`, `GodotSharp.dll`, `0Harmony.dll` or `Pawns.Loader.dll` in the zip.
- [ ] You tested it on a fresh install: uninstall it in the manager, install the final file, and start a new sandbox.
- [ ] The description says it needs Pawns Mod Loader, and which game version you tested.

Code mods can do anything on a player's computer, and the manager tells them so. It helps if people can read your source
code. The manager also looks through the DLL without running it, and lists what stands out: starting programs, using
the internet, deleting files, the registry, native code, or loading more code. Say so in the description if your mod uses the internet or touches files outside the game.

In multiplayer, a mod that changes the simulation can put players out of step with each other. Test it there, or say
that it's for single player.

## Common problems

| What you see | What to do |
|---|---|
| Build error: Rocket Foundry not found | Put the folder with `RocketFoundry.exe` (`RocketFoundry.x86_64` on Linux) in `GameDir.props`. For a Mac, see [Check the game folder](#2-check-the-game-folder) |
| Build error: Pawns Mod Loader is not installed in that game | Install the loader from the manager's **Settings** |
| "No .NET SDKs were found" | Install the .NET 9 **SDK**. The runtime alone can't build |
| The mod installs but nothing happens | Check `loader.log`. "Code not approved yet" means you still have to allow the code in the manager. "No class implements IPawnsMod" means the entry class is missing or isn't `public` |
| "Already installed with different content" | Raise `version` in `mod.json`, or uninstall the old one first |
| "mod.json is missing" | The zip has an extra folder around its files. `mod.json` has to be at the top |
| No code mods run and the main menu says "Your mods are off" | The start before crashed or was closed by force. Fix or switch off the mod it names, then choose "Restart with mods" |
| The game crashes while starting | `OnLoad` is probably using Godot. Move that to `OnGameReady` or into a patch |
| `MissingMethodException` or `MissingFieldException` | The mod was built for another game version. Build it again and fix what changed |
| `InvalidCastException` between two types with the same name | A copy of a game DLL is in your mod. Remove it, and keep `Private="false"` on the references |
| Build error: `Timer` is an ambiguous reference | Godot and .NET both have that name. Write `Godot.Timer` or `System.Threading.Timer`. The same goes for `Environment`, `FileAccess`, `HttpClient` and `Range` |
| A patch never runs | The method may be so small that it gets built into the ones that call it. Patch one of those instead |
| The part shows a magenta X | Write the picture's path from the mod's top folder: `parts/<id>/<name>.png` |
| The part isn't in the builder | Turn the mod on for that sandbox with **Select mods** |

## API reference

Everything is in the `Pawns.Api` namespace, in `Pawns.Loader.dll`.

### IPawnsMod

| Member | What it is |
|---|---|
| `void OnLoad(PawnsModContext context)` | Called early, before the game's first scene. Patch here |
| `void OnGameReady(PawnsModContext context)` | Called once the game's first scene is ready. Optional |

### PawnsModContext

| Member | What it is |
|---|---|
| `Id`, `Name`, `Version` | From `mod.json` (and the name from `pawns.json`, if it has one) |
| `ModDirectory` | The folder this version is installed in. Read from it, don't write to it |
| `CodeDirectory` | Its `.pawns` folder |
| `Harmony` | Your mod's own Harmony instance |
| `Log` | Your mod's log |

### PawnsLog

| Member | What it is |
|---|---|
| `Info(string)`, `Warn(string)`, `Error(string)` | Write a line to `loader.log`, with your mod's id in front |

### PawnsUi

| Member | What it is |
|---|---|
| `Control Overlay(Node owner)` | A clear, full-screen layer over a scene, shared by all mods |
| `T Pin<T>(this Control overlay, T control, Control.LayoutPreset corner, int margin = 12)` | Adds a control to the layer at a corner or edge, and returns it |

### PawnsCommands

| Member | What it is |
|---|---|
| `void Register(string name, Action<string> handler)` | Runs `handler` on the main thread when `<name>.cmd` appears in the `commands` folder |
