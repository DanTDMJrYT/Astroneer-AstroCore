# AstroCore v2.2.0 + AstroSlotExt v3.2.0

**The open-source Modding SDK, native Win64 C++ Script Extender, and Save-Load Accelerator for Astroneer (UE 4.27.2 / UE4SS).**

Built to make creating groundbreaking Astroneer mods fast, safe, and effortless — while 100% backwards-compatible with every v1.x mod:

- **`AstroSlotExt v3.2.0`** (`Mods/AstroCore/dlls/main.dll`) — Standalone Win64 C++ UE4SS Script Extender DLL that automatically binds **62 `AstroSlotExt_*` native functions** into **every** UE4SS Lua mod:
  - **Masked AOB Signature Scanner (New in v3.0.0):** SEH-guarded `AstroSlotExt_aob_scan` / `aob_scan_all` / `get_module_info` / `read_bytes` scans any loaded PE module's executable sections in milliseconds so mods survive game updates without hardcoded offsets.
  - **Win32 Filesystem & Spatial Vector Toolkit (New in v3.0.0):** Native directory listing (`list_dir`), log append (`append_file`), file deletion (`delete_file`), 64-bit microsecond QPC clock (`now_us`), and double-precision 3D vector math (`dist3d`, `vec_normalize`, `angle_between`).
  - **Direct Shipping-Safe `IConsoleManager` CVar Bridge:** Read & write any UE 4.27 / Astroneer CVar directly in memory (`AstroSlotExt_cvar_*`), bypassing Shipping `ExecuteConsoleCommand` & `ECVF_Cheat` limits with verified live readback.
  - **Win32 Save-Load Accelerator Engine:** Low-priority background OS page-cache pre-warming (`FILE_FLAG_SEQUENTIAL_SCAN`), loading-phase OS priority & 1ms timer boost (`ABOVE_NORMAL_PRIORITY_CLASS` + `timeBeginPeriod(1)`), atomic `.bak`-safe startup `Engine.ini`/`Game.ini` tuning, save scanner, and RAM telemetry.
  - **Native Printer Blueprint Row Rebuilder:** SEH-guarded `AstroSlotExt_rebuild_printer_rows` calls `UPrinterComponent::BuildBlueprintRows()` (`vtable+0x518`) so runtime blueprint swaps rebuild `BlueprintRows` cleanly and respect every Research Catalog unlock.
  - **Unlimited-Length Native Persistent Store (`AstroSlotExt_store_*`):** Streams arbitrarily large multi-megabyte trees (6+ layers deep, hundreds of nested items) in C++ heap with **IEEE CRC32 integrity verification**, **crash-safe atomic Win32 disk flushes**, **rolling `.bak` auto-recovery**, and `.last_deployed.bak` safety copies.
  - **Double-Precision 3D Planetary Math, 64-Bit QPC Clocks, Easing Curves & SEH Memory Primitives.**
- **`AstroCore v2.2.0`** (`Mods/shared/AstroCore/AstroCore.lua`) — Complete Modding SDK (`require("AstroCore")`) with graceful pure-Lua fallbacks:
  - **Mod Registry & Inter-Mod APIs (`AstroCore.mods`):** Register mods with semver checks and expose APIs so mods can integrate with each other.
  - **Shared Lifecycle & Custom Event Bus (`AstroCore.events`):** Shared `save_loaded`, `save_changed`, `lobby_entered`, `player_spawned`, `backpack_opened`, `item_printed`, `fastload_complete`, plus custom error-isolated mod events.
  - **Schema-Driven Configs & Per-Save Stores (`AstroCore.config`, `AstroCore.saveData`):** Auto-generated commented `config.ini` with type/range validation + per-save persistent KV stores backed by atomic `.bak` Win32 writes.
  - **Item Catalog, Universal Printer Recipe Injection & Research API (`AstroCore.items`, `recipes`, `research`):** 60+ canonical Astroneer item aliases, inject blueprints into Backpack/Small/Medium/Large printers globally, query/grant Research Bytes, and unlock Research Catalog items.
  - **World, Planet, Inventory & Power Grid APIs (`AstroCore.world`, `inventory`, `power`):** Spatial `findNearest`/`findInRadius`, `getCurrentPlanet()`, recursive inventory `scan`/`hasItems`/`consumeItems`/`giveItem`, and `PowerComponent` inspection/mutation.
  - **Unified Live-Rebindable Keybinds, Console Commands & DevTools (`AstroCore.keys`, `commands`):** `astrocore_help`, `astrocore_mods`, `astrocore_planet`, `astrocore_inspect`, `astrocore_give`, `astrocore_bytes`, `astrocore_fastload`, `astrocore_cvar`, and `astrocore_selftest`.
  - **XXL Slot (New in v2.1.0):** `AstroCoreXXLSlot`, a ready-made slot twice the size of XL (tier 5) for cooked blueprints, plus `AstroCore.SLOT_TIERS`, `XXL_SLOT_CLASS`, `hasXXLSlot()` and `getSlotInfo()`.
  - **Built-In Automatic Save-Load Accelerator (`AstroCore.fastLoad`).**
  - **3-Source Zero-Loss Slot Capture:** Merges direct `FSlot.SlottedItems` + `GetSlotItems`/`GetSlotPrimaryItem` + `GetAttachedActors`/`AActor.Children` + `EmplacementData.Slot` so Solar Panels, Wind Turbines, Worklights, and deeply nested modded items are never missed.
  - **True Binary-Tree Subslot Occupancy + Save/Reload Survival:** Populates `FSlot.SlottedItems[subIdx]`, syncs `EmplacementData` + `PreviousEmplacementData` + `CurrentSlot`, verifies physical attachment (auto-retrying `weld=true` when needed), and automatically frees slots on pickup.
  - **True 6-Layer-Deep Depth-Batched Chunked Restoration:** Animates Depth-1 top-level attachments sequentially, then spawns Depth 2–6+ layer-by-layer (`120 ms` container-init settle between layers, `12`-item frame chunks) so 500+ nested items across 6 layers restore cleanly with zero freezes, zero Lua timeouts, and zero dropped items.
  - **Generator Activation, Seated-Player Safety Guard, Cable-Breaking Teardown, Co-Op Local Controller, HUD Toasts & `astrocore_selftest`.**

---

## Player Installation

### Option A: Mod loader (easiest)

1. Add **`000-AstroCore-2.2.0_P.pak`** to **AstroModLoader Classic** and enable it. If UE4SS is missing, the loader offers to install it.
2. Upgrading from a manual install? Delete the old `ue4ss/Mods/AstroCore/` and `ue4ss/Mods/shared/AstroCore/` folders first, or other mods keep using the old library.

The `.pak` contains everything: the library, AstroSlotExt and the XXL slot. It needs a loader that unpacks UE4SS mods. The Rust `astro_modloader` (often used on Linux) does not, so use Option B there.

### Option B: Manual

1. Ensure **UE4SS** (`v3.x` / `v4.x` Experimental) is installed in:
   `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`
2. Extract **`AstroCore-v2.2.0.zip`** directly into:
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

**XXL slot asset (manual install only):** the scripts above do not include the XXL slot. If a mod asks for it, also copy `AstroCore/Paks/000-AstroCore-2.2.0_P.pak` to `%LOCALAPPDATA%\Astro\Saved\Paks\` (Linux / Steam Deck: the same folder inside the Proton prefix, `compatdata/361420/pfx/drive_c/users/steamuser/AppData/Local/Astro/Saved/Paks/`). In co-op, the host and every player need it.

No `mods.txt` edits are required — `enabled.txt` activates `AstroCore` automatically.

### Verifying Installation In-Game
Open the UE4SS console (`~` or `F10`) and run:
```text
astrocore_selftest
```
You should see a HUD toast and console output reporting **14 PASSED, 0 FAILED** (including the native AOB scanner, `IConsoleManager` CVar bridge, Mod Registry, Event Bus, and 6-layer CRC32 atomic disk round-trip test!).
DevTools console commands included: `astrocore_help`, `astrocore_mods`, `astrocore_planet`, `astrocore_inspect`, `astrocore_give`, `astrocore_bytes`, `astrocore_fastload`, `astrocore_fastload_toggle`, `astrocore_fastload_ini <on|off>`, `astrocore_cvar <name> [value]`, and `astrocore_selftest`.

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

See **[API.md](API.md)** for the complete function reference, **[examples/starter_mod_v2_example.lua](examples/starter_mod_v2_example.lua)** and **[examples/pocket_vehicle_example.lua](examples/pocket_vehicle_example.lua)** for complete working example mods, and **[PUBLISHING.md](PUBLISHING.md)** for a release & dependency guide.

---

## Building from Source (Linux -> Win64 Cross-Compile)

```bash
./build.sh      # Compiles AstroSlotExt v3.2.0 main.dll, runs static audit, packages release/AstroCore-v2.2.0.zip
./install.sh    # Installs directly into your local Steam Astroneer ue4ss/Mods/ directory
```

## License
MIT License — free to use or depend on in any Astroneer mod.
