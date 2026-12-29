# AstroCore 3

Write Astroneer mods in C# and get a single `.pak`. **No UE4SS, no Lua, no DLL.**

AstroCore turns your C# into real Blueprint code and puts it into your `.pak`. Your players install that one file with a mod
loader. They do not need AstroCore.

```csharp
using AstroCore;

var mod = new Mod("HelloPlanet", "Hello Planet", "1.0.0", "YourName") { Sync = "client" };

mod.Component("HelloPlanet", tick: s =>
{
    V player = s.Player;
    s.If(player.IsValid & s.IsMe(player), () =>
        s.If(s.Pressed(player, "K"), () =>
        {
            V character = s.Character(player);
            s.Notify(character, (V)"You are on " + s.PlanetName(character));
        }));
});

Console.WriteLine(mod.Build("release"));   // release/000-HelloPlanet-1.0.0_P.pak
```

## For players

- A mod made with AstroCore 3 is one `.pak`. Add it to your mod loader and apply.
- **Use a mod loader** (AstroModLoader Classic or astro_modloader). Copying the file into the game's folder by hand is not
  enough for mods with their own code: the loader is what adds that code to the player.
- If a mod asks for the XXL slot of AstroCore, add `000-AstroCore-3.1.0_P.pak` as well. It does not need UE4SS either.

## For modders

You need:

- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- [repak](https://github.com/trumank/repak), in your PATH or as `REPAK=/path/to/repak`
- Astroneer. If it is not in Steam's usual place, set `GAME_PAK` to its `pakchunk0-WindowsNoEditor.pak`

Start with a copy of `examples/AstroCoreCheck`:

```bash
dotnet run --project examples/AstroCoreCheck -- release
```

- **Mistakes show up while building.** Every call is checked against the 11,506 functions of the game. A wrong name, type or
  number of values stops the build and says what is wrong.
- **Test without the game.** `Simulator` runs the finished code of your mod. See `sdk_tests/Tests.cs`.
- **Settings menu for free.** `mod.Settings(...)` puts the settings of your mod into one window, opened in the game with `\`. It is
  shared by all mods made with AstroCore 3.1, and every mod carries its own copy, so your players install nothing extra.
- **All functions are in [API.md](API.md).**

After a game update, run `tools/ApiDump/dump_api.py` with the game open to refresh the list of functions (Linux only; the
addresses in it have to be found again for each version of the game).

## What is gone since version 2

These cannot be done from a `.pak`, so they are not in version 3:

| Version 2 | Instead |
|---|---|
| Reading and writing any file, `config.ini` | `mod.Store(...)` keeps values in a file of the game |
| Faster save loading | nothing |
| Own console commands | a key |
| DLL functions: memory, signatures, hooks | the functions of the game |
| Changing or listening to existing functions of the game | check every tick, or change the game's file in your `.pak` |
| Sharing functions between mods | nothing yet |
| Finished platform storage (6 levels deep) | `ItemsOn` lists the items; storing them has to be written per mod |

Mods written in Lua for version 2 have to be rewritten. Version 2.2.0 is kept in `legacy_ue4ss/`.

## Building AstroCore

`./build.sh` runs the tests and writes everything to `release/`.

License: MIT
