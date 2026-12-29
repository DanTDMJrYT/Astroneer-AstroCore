# Changelog

## 3.1.0

- New: a settings menu. `mod.Settings(...)` with switches, numbers and choices. All mods share one window, opened with `\`. Every mod carries its own copy, and the values are saved for the player.
- New: `mod.ChatWindow` and `s.Window`: a window with text, buttons and an input line.
- New: `s.Defaults` reads and changes the standard values of a Blueprint of the game, such as the price of an item type.
- New: `s.SameList`, `s.Append` and `s.SetAt` for lists, and `s.Reread` for files that another program writes.
- New in the simulator: `Result` and `Objects`.
- Fixed: `mod.AddRecipe(Printer.Backpack, ...)` used a list name that the mod loader does not know, so the recipe was missing in the backpack printer.
- Mods made with 3.0.0 keep working and do not have to be changed.

## 3.0.0

- **AstroCore no longer needs UE4SS**, and neither do mods made with it. It is now a C# toolkit that builds a single `.pak`.
- New: calls are checked against all functions of the game while building.
- New: `mod.Copy` makes a mod's own version of an item of the game.
- New: `Shape` and `mod.Model` for 3D models made in code, in the game's own colours.
- New: a simulator to test mods without the game.
- `000-AstroCore-3.0.0_P.pak` only contains the XXL slot. Its path is the same, so mods that use it keep working.
- Removed: everything that needs a DLL or Lua. The README has the list. Lua mods for version 2 have to be rewritten.

## 2.2.0 and older

The UE4SS versions, kept in `legacy_ue4ss/`.
