# Nexus Mods Listing — AstroCore + AstroSlotExt

## Mod Title
**AstroCore + AstroSlotExt (Script Extender & Modding Library)**

## Short Summary (Nexus Tagline)
> Open-source Astroneer Modding SDK (AstroCore v2.2) + Win64 C++ Script Extender (AstroSlotExt v3.2): AOB scanner, Shipping CVar bridge, built-in Save-Load Accelerator, Event Bus, Schema Configs, Recipe/Research/Planet/Power/Inventory APIs, and unlimited CRC32 atomic storage.

---

## Full Nexus Description (Copy & Paste)

### What Is AstroCore + AstroSlotExt?

**AstroCore** is a free, open-source modding framework and native Win64 C++ **Script Extender** for **Astroneer (UE 4.27.2 / UE4SS)**, distilled from the engine reverse-engineering behind **Backpack Progression**.

- **For Players:** You don't need to configure anything — if a mod requires **AstroCore** (such as *Backpack Progression v6.0+*), simply extract one zip into your `ue4ss/Mods/` folder and play!
- **For Modders:** Stop spending weeks fighting Astroneer's binary-tree `FSlot.SlottedItems` arrays, curved-planet 3D rotation math, fragile flat-file saves, or generator activation quirks. Add `local AstroCore = require("AstroCore")` to any UE4SS Lua mod and get battle-tested C++ + Lua primitives out of the box.

---

### What's Inside

#### 1. `AstroSlotExt v3.2.0` — Native Win64 C++ Script Extender (`dlls/main.dll`)
Automatically injects **62 native `AstroSlotExt_*` functions** into **every** UE4SS Lua mod at startup (zero manual hooks or `mods.txt` edits):
- **Masked AOB Signature Scanner & Module Introspection (New in v3.0.0):** SEH-guarded IDA-style byte pattern scanning (`AstroSlotExt_aob_scan`, `aob_scan_all`, `get_module_info`, `read_bytes`) so advanced mods survive game updates cleanly.
- **Win32 Filesystem, Microsecond Clock & Vector Math (New in v3.0.0):** Native directory listing (`list_dir`), log append (`append_file`), file delete (`delete_file`), 64-bit microsecond QPC clock (`now_us`), and double-precision 3D vector math (`dist3d`, `vec_normalize`, `angle_between`).
- **Direct Shipping-Safe `IConsoleManager` CVar Bridge:** Read & write any UE 4.27 / Astroneer CVar directly in memory (`AstroSlotExt_cvar_*`), bypassing Shipping `ExecuteConsoleCommand` & `ECVF_Cheat` limits with verified live readback.
- **Win32 Save-Load Accelerator Engine:** Low-priority background OS page-cache save pre-warming (`FILE_FLAG_SEQUENTIAL_SCAN`), loading-phase OS priority & 1ms timer boost, atomic `.bak`-safe `Engine.ini`/`Game.ini` startup tuning, and RAM/CPU telemetry.
- **Native Printer Blueprint Row Rebuilder:** Calls `UPrinterComponent::BuildBlueprintRows()` (`vtable+0x518`) under SEH so modded/mobile printers rebuild `BlueprintRows` cleanly and honor every Research Catalog unlock.
- **Unlimited-Length Native Persistent Store (`AstroSlotExt_store_*`):** Stream arbitrarily large multi-megabyte data (6+ layers deep, hundreds of nested items) in C++ heap with **IEEE CRC32 integrity verification**, **crash-safe atomic Win32 disk writes** (`FlushFileBuffers` + `MoveFileExW`), automatic **`.bak` corruption recovery**, and `.last_deployed.bak` safety backups.
- **Double-Precision 3D Planetary Math, 64-Bit QPC Clocks, Easing Curves & SEH Memory Primitives.**

#### 2. `AstroCore v2.2.0` — Complete Lua Modding SDK & Save-Load Accelerator (`require("AstroCore")`)
Lives in `ue4ss/Mods/shared/AstroCore/AstroCore.lua` with graceful pure-Lua fallbacks and 100% backwards compatibility with v1.x mods:
- **Mod Registry & Inter-Mod APIs (`AstroCore.mods`):** Register mods with semver checks and expose clean APIs for other mods to integrate with.
- **Shared Lifecycle & Custom Event Bus (`AstroCore.events`):** Shared `save_loaded`, `save_changed`, `lobby_entered`, `player_spawned`, `backpack_opened`, `item_printed`, `fastload_complete`, plus custom error-isolated mod events.
- **Schema-Driven Configs & Per-Save Stores (`AstroCore.config`, `AstroCore.saveData`):** Auto-generated commented `config.ini` with validation/clamping + per-save persistent KV stores backed by atomic `.bak` Win32 writes.
- **Item Catalog, Universal Printer Recipe Injection & Research API (`AstroCore.items`, `recipes`, `research`):** 60+ canonical Astroneer item names, inject recipes into Backpack/Small/Medium/Large printers globally, query/grant Research Bytes, and unlock Research Catalog items.
- **World, Planet, Inventory & Power Grid APIs (`AstroCore.world`, `inventory`, `power`):** Spatial `findNearest`/`findInRadius`, `getCurrentPlanet()`, recursive inventory `scan`/`hasItems`/`consumeItems`/`giveItem`, and `PowerComponent` inspection/mutation.
- **Unified Live-Rebindable Keybinds, Console Commands & DevTools (`AstroCore.keys`, `commands`):** Built-in `astrocore_help`, `astrocore_mods`, `astrocore_planet`, `astrocore_inspect`, `astrocore_give`, `astrocore_bytes`, `astrocore_fastload`, `astrocore_cvar`, and `astrocore_selftest`.
- **XXL Slot (New in v2.1.0):** `AstroCoreXXLSlot`, a ready-made slot twice the size of XL (tier 5) for cooked blueprints, plus `AstroCore.SLOT_TIERS`, `XXL_SLOT_CLASS`, `hasXXLSlot()` and `getSlotInfo()`.
- **Built-In Automatic Save-Load Accelerator (`AstroCore.fastLoad`):** Runs automatically with zero profiler overhead — switches Terrain2 voxel generation to a dedicated multi-core ThreadPool, enables realtime audio decompression, parallel GC, unthrottled loading-phase streaming budgets, and OS save pre-warming, then restores your exact gameplay pacing once loaded.
- **True Binary-Tree `FSlot.SlottedItems` Subslot Occupancy:** Restores items into their exact `FSlot.SlottedItems[subIdx]` index + `EmplacementData` + `PreviousEmplacementData`, preventing Large-over-Medium overlap bugs and automatically freeing subslots when the player picks an item up.
- **3-Source Zero-Loss Recursive Capture (Up to 6+ Layers Deep):** Merges direct `FSlot.SlottedItems`, `GetSlotItems`/`GetSlotPrimaryItem`, and `GetAttachedActors`/`AActor.Children` + `EmplacementData.Slot` so platforms, silos, canisters, batteries, packaged items, Solar Panels, Large/XL Wind Turbines, Worklights, vehicles, and modded items are captured losslessly.
- **Depth-Batched Chunked Restoration:** Sequentially animates top-level items, then spawns nested layers 2–6+ in container-settled depth batches and frame-friendly chunks (no freezes, no Lua timeouts, plus a `+1.5s` post-deploy watchdog that auto-recovers any late-detaching Solar Panels or generators).
- **Quality-of-Life Engine Helpers:** Planetary-up spawn transforms, smooth pop-in animations, seated-player teardown guard, cable-breaking clean destroy, co-op-safe local player/controller lookup, Creative Mode & save-key detection, and native Astroneer HUD toast notifications.

---

### Requirements
- **UE4SS** (v3.x / v4.x Experimental) installed in `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`

---

### Installation

#### Option A: Mod loader (easiest)

1. Add **`000-AstroCore-2.2.0_P.pak`** to **AstroModLoader Classic** and enable it. If UE4SS is missing, the loader offers to install it.
2. Upgrading from a manual install? Delete the old `ue4ss/Mods/AstroCore/` and `ue4ss/Mods/shared/AstroCore/` folders first, or other mods keep using the old library.

The `.pak` contains everything: the library, AstroSlotExt and the XXL slot. It needs a loader that unpacks UE4SS mods. The Rust `astro_modloader` (often used on Linux) does not, so use Option B there.

#### Option B: Manual

1. Download **`AstroCore-v2.2.0.zip`** from the **Files** tab.
2. Extract it directly into your Astroneer UE4SS Mods directory:
   - **Windows:** `<SteamLibrary>\steamapps\common\ASTRONEER\Astro\Binaries\Win64\ue4ss\Mods\`
   - **Linux / Steam Deck (Proton):** `~/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods/`

Your folder layout should look like this:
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

**XXL slot asset (manual install only):** the scripts above do not include the XXL slot. If a mod asks for it, also copy `AstroCore/Paks/000-AstroCore-2.2.0_P.pak` to `%LOCALAPPDATA%\Astro\Saved\Paks\` (Linux / Steam Deck: the same folder inside the Proton prefix, `compatdata/361420/pfx/drive_c/users/steamuser/AppData/Local/Astro/Saved/Paks/`). In co-op, the host and every player need it.

#### Verify Your Install In-Game
Open the UE4SS console (`~` or `F10`) and run:
```text
astrocore_selftest
```
You will see a HUD notification and console summary reporting **14 PASSED, 0 FAILED** (testing the C++ DLL, AOB scanner, native `IConsoleManager` CVar bridge, Mod Registry, Event Bus, 64-bit clocks, 3D planetary & vector math, SEH null guards, and a 6-layer CRC32 atomic disk round-trip). Type `astrocore_help` for the full DevTools command list!

---

### Quick Start for Modders

In **any** UE4SS Lua mod (`Scripts/main.lua`):
```lua
local ok, AstroCore = pcall(require, "AstroCore")
if not ok then
    print("[MyMod] ERROR: Install AstroCore v1.1.0+ into ue4ss/Mods/\n")
    return
end

-- Capture any platform, vehicle, shuttle, or silo up to 6 layers deep
local nodes, actors = AstroCore.captureTree(targetActor, { maxDepth = 6 })
if AstroCore.validateTree(nodes) and not AstroCore.isPlayerSeatedOnTree(AstroCore.getPlayerPawn(), actors) then
    if AstroCore.saveTreeToFile(savePath, nodes, "my_key") then
        AstroCore.destroyTreeCleanly(actors)
    end
end

-- Restore all 6 layers cleanly in front of the player
local loaded = AstroCore.loadTreeFromFile(savePath, "my_key")
local spawn = AstroCore.getPlanetarySpawnTransform(AstroCore.getPlayerPawn(), 400, 80)
AstroCore.restoreTree(AstroCore.getWorld(), loaded, spawn.loc, spawn.rot, {
    upVec = spawn.up,
    onComplete = function(_, count)
        AstroCore.showToast("Deployed with " .. tostring(count) .. " item(s)!")
    end,
})
```
Full function documentation (`API.md`) and a working Pocket Vehicle example mod (`examples/pocket_vehicle_example.lua`) are included right inside the download!

---

### Permissions & License
Released under the **MIT License**. Modders are welcome to depend on **AstroCore + AstroSlotExt** in any Astroneer mod — simply list this page as a requirement on Nexus Mods so players always stay up to date with the latest native extension.

### Credits
- Built by **slimeking29**
- Powered by the **RE-UE4SS** team's UE4SS framework
