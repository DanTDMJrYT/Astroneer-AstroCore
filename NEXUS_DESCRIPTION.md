# Nexus Mods Listing — AstroCore + AstroSlotExt

## Mod Title
**AstroCore + AstroSlotExt (Script Extender & Modding Library)**

## Short Summary (Nexus Tagline)
> Open-source Win64 C++ Script Extender (AstroSlotExt v2.0) + shared Lua modding library (AstroCore v1.1) for Astroneer: unlimited-length CRC32 atomic save storage (6+ layers deep), true binary-tree slot occupancy, double-precision 3D planetary math, and container/generator APIs.

---

## Full Nexus Description (Copy & Paste)

### What Is AstroCore + AstroSlotExt?

**AstroCore** is a free, open-source modding framework and native Win64 C++ **Script Extender** for **Astroneer (UE 4.27.2 / UE4SS)**, distilled from the engine reverse-engineering behind **Backpack Progression**.

- **For Players:** You don't need to configure anything — if a mod requires **AstroCore** (such as *Backpack Progression v6.0+*), simply extract one zip into your `ue4ss/Mods/` folder and play!
- **For Modders:** Stop spending weeks fighting Astroneer's binary-tree `FSlot.SlottedItems` arrays, curved-planet 3D rotation math, fragile flat-file saves, or generator activation quirks. Add `local AstroCore = require("AstroCore")` to any UE4SS Lua mod and get battle-tested C++ + Lua primitives out of the box.

---

### What's Inside

#### 1. `AstroSlotExt v2.0.0` — Native Win64 C++ Script Extender (`dlls/main.dll`)
Automatically injects **35 native `AstroSlotExt_*` functions** into **every** UE4SS Lua mod at startup (zero manual hooks or `mods.txt` edits):
- **Unlimited-Length Native Persistent Store (`AstroSlotExt_store_*`):** Stream arbitrarily large multi-megabyte data (6+ layers deep, hundreds of nested items) in C++ heap with **IEEE CRC32 integrity verification**, **crash-safe atomic Win32 disk writes** (`FlushFileBuffers` + `MoveFileExW`), automatic **`.bak` corruption recovery**, and `.last_deployed.bak` safety backups — eliminates Lua string/buffer limits and 0-byte save truncation.
- **Double-Precision 3D Planetary Math:** Exact UE4 left-handed Z-up `world_to_local`, `local_to_world`, `world_rot_to_rel`, and `rel_rot_to_world` accurate to **0.00000 uu** even at 65,000+ uu spherical planet coordinates (north pole, equator, southern hemisphere, and underground caves).
- **64-Bit Monotonic QPC Clock & Easing Curves:** Drift-free `double`-precision millisecond timer (`now_ms`) + smooth native `anim_pop_scale`, `ease_out_cubic`, and `ease_in_out_cubic`.
- **SEH-Guarded Memory & `TArray` Primitives:** Structured Exception Handling (`__try`/`__except`) returns `nil`/`false` on invalid pointers instead of crashing the game.

#### 2. `AstroCore v1.1.0` — Shared Lua Modding Library (`require("AstroCore")`)
Lives in `ue4ss/Mods/shared/AstroCore/AstroCore.lua` with graceful pure-Lua fallbacks if the DLL is ever absent:
- **True Binary-Tree `FSlot.SlottedItems` Subslot Occupancy:** Restores items into their exact `FSlot.SlottedItems[subIdx]` index + `EmplacementData` + `PreviousEmplacementData`, preventing Large-over-Medium overlap bugs and automatically freeing subslots when the player picks an item up.
- **3-Source Zero-Loss Recursive Capture (Up to 6+ Layers Deep):** Merges direct `FSlot.SlottedItems`, `GetSlotItems`/`GetSlotPrimaryItem`, and `GetAttachedActors`/`AActor.Children` + `EmplacementData.Slot` so platforms, silos, canisters, batteries, packaged items, Solar Panels, Large/XL Wind Turbines, Worklights, vehicles, and modded items are captured losslessly.
- **Depth-Batched Chunked Restoration:** Sequentially animates top-level items, then spawns nested layers 2–6+ in container-settled depth batches and frame-friendly chunks (no freezes, no Lua timeouts, plus a `+1.5s` post-deploy watchdog that auto-recovers any late-detaching Solar Panels or generators).
- **Quality-of-Life Engine Helpers:** Planetary-up spawn transforms, smooth pop-in animations, seated-player teardown guard, cable-breaking clean destroy, co-op-safe local player/controller lookup, Creative Mode & save-key detection, and native Astroneer HUD toast notifications.

---

### Requirements
- **UE4SS** (v3.x / v4.x Experimental) installed in `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`

---

### Installation (1 Step)

1. Download **`AstroCore-v1.1.0.zip`** from the **Files** tab.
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

#### Verify Your Install In-Game
Open the UE4SS console (`~` or `F10`) and run:
```text
astrocore_selftest
```
You will see a HUD notification and console summary reporting **11 PASSED, 0 FAILED** (testing the C++ DLL, 64-bit QPC clock, 3D planetary math, SEH null guards, and a 6-layer CRC32 atomic disk round-trip).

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
