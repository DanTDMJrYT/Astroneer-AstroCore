# Changelog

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
