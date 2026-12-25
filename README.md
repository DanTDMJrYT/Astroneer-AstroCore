# AstroCore v1.1.0 + AstroSlotExt v2.0.0

**Open-source native Win64 C++ Script Extender + shared Lua modding library for Astroneer (UE 4.27.2 / UE4SS).**

Built from the engine research behind **BackpackProgression**, this package gives Astroneer modders a true script extender and high-level modding foundation:

- **`AstroSlotExt v2.0.0`** (`Mods/AstroCore/dlls/main.dll`) — Standalone Win64 C++ UE4SS Script Extender DLL that automatically binds **35 `AstroSlotExt_*` native functions** into **every** UE4SS Lua mod:
  - **Unlimited-Length Native Persistent Store (`AstroSlotExt_store_*`):** Streams arbitrarily large multi-megabyte trees (6+ layers deep, hundreds of nested items) in C++ heap with **IEEE CRC32 integrity verification**, **crash-safe atomic Win32 disk flushes** (`FlushFileBuffers` + `MoveFileExW`), **rolling `.bak` auto-recovery**, and `.last_deployed.bak` safety copies — eliminates Lua line/buffer limits and 0-byte save truncation forever.
  - **Double-Precision 3D Planetary Math:** Exact UE4 left-handed Z-up `world_to_local`, `local_to_world`, `world_rot_to_rel`, and `rel_rot_to_world` accurate to `0.00000 uu` at 65,000+ uu spherical planet coordinates.
  - **64-Bit QPC Clock & Smooth Easing Curves:** Monotonic `double`-precision millisecond clock + native `anim_pop_scale`, `ease_out_cubic`, and `ease_in_out_cubic`.
  - **SEH-Guarded Memory & `TArray` Primitives:** Structured Exception Handling (`__try`/`__except`) returns `nil`/`false` on invalid pointers instead of crashing the game.
- **`AstroCore v1.1.0`** (`Mods/shared/AstroCore/AstroCore.lua`) — High-level shared Lua module (`require("AstroCore")`) with graceful pure-Lua fallback:
  - **3-Source Zero-Loss Slot Capture:** Merges direct `FSlot.SlottedItems` + `GetSlotItems`/`GetSlotPrimaryItem` + `GetAttachedActors`/`AActor.Children` + `EmplacementData.Slot` so Solar Panels, Wind Turbines, Worklights, and deeply nested modded items are never missed.
  - **True Binary-Tree Subslot Occupancy + Save/Reload Survival:** Populates `FSlot.SlottedItems[subIdx]`, syncs `EmplacementData` + `PreviousEmplacementData` + `CurrentSlot`, verifies physical attachment (auto-retrying `weld=true` when needed), and automatically frees slots on pickup.
  - **True 6-Layer-Deep Depth-Batched Chunked Restoration:** Animates Depth-1 top-level attachments sequentially, then spawns Depth 2–6+ layer-by-layer (`120 ms` container-init settle between layers, `12`-item frame chunks) so 500+ nested items across 6 layers restore cleanly with zero freezes, zero Lua timeouts, and zero dropped items.
  - **Generator Activation, Seated-Player Safety Guard, Cable-Breaking Teardown, Co-Op Local Controller, HUD Toasts & `astrocore_selftest`.**

---

## Player Installation (1 Step)

1. Ensure **UE4SS** (`v3.x` / `v4.x` Experimental) is installed in:
   `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`
2. Extract **`AstroCore-v1.1.0.zip`** directly into:
   `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/Mods/`

Your `ue4ss/Mods/` folder should look like this:
```text
ue4ss/Mods/
├── AstroCore/
│   ├── dlls/main.dll
│   ├── Scripts/main.lua
│   └── enabled.txt
└── shared/
    └── AstroCore/
        └── AstroCore.lua
```

No `mods.txt` edits are required — `enabled.txt` activates `AstroCore` automatically.

### Verifying Installation In-Game
Open the UE4SS console (`~` or `F10`) and run:
```text
astrocore_selftest
```
You should see a HUD toast and console output reporting **11 PASSED, 0 FAILED** (including the 6-layer CRC32 atomic disk round-trip test!).

---

## Quick Start for Modders

In **any** UE4SS Lua mod (`Scripts/main.lua`):

```lua
local ok, AstroCore = pcall(require, "AstroCore")
if not ok then
    print("[MyMod] ERROR: Requires AstroCore v1.1.0+ installed in ue4ss/Mods/\n")
    return
end

-- Capture any platform, vehicle, shuttle, or silo tree up to 6 layers deep
local nodes, actorsBottomUp = AstroCore.captureTree(targetActor, { maxDepth = 6 })
local valid, err = AstroCore.validateTree(nodes)
if not valid then return end

-- Crash-safe CRC32 atomic save (unlimited length, rolling .bak recovery)
local okSave, crc, bytes = AstroCore.saveTreeToFile(savePath, nodes, "my_key")
if okSave and not AstroCore.isPlayerSeatedOnTree(AstroCore.getPlayerPawn(), actorsBottomUp) then
    AstroCore.destroyTreeCleanly(actorsBottomUp)
end

-- Later, load & restore all 6 layers cleanly in front of the player
local restoredNodes = AstroCore.loadTreeFromFile(savePath, "my_key")
local spawn = AstroCore.getPlanetarySpawnTransform(AstroCore.getPlayerPawn(), 400, 80)
AstroCore.restoreTree(AstroCore.getWorld(), restoredNodes, spawn.loc, spawn.rot, {
    upVec = spawn.up,
    onComplete = function(rootActor, count, attachedOk, totalAttach)
        AstroCore.showToast(string.format("Restored %d/%d items!", attachedOk, totalAttach))
    end,
})
```

See **[API.md](API.md)** for the complete function reference, **[examples/pocket_vehicle_example.lua](examples/pocket_vehicle_example.lua)** for a working example mod, and **[PUBLISHING.md](PUBLISHING.md)** for a step-by-step release & dependency guide.

---

## Building from Source (Linux -> Win64 Cross-Compile)

```bash
./build.sh      # Compiles AstroSlotExt v2.0.0 main.dll, runs static audit, packages release/AstroCore-v1.1.0.zip
./install.sh    # Installs directly into your local Steam Astroneer ue4ss/Mods/ directory
```

## License
MIT License — free to use or depend on in any Astroneer mod.
