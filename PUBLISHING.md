# Step-by-Step Publishing Guide: AstroCore + BackpackProgression v6.0.0

This guide walks you through publishing **`AstroCore + AstroSlotExt`** first as a standalone open-source library/script-extender, and then releasing **`BackpackProgression v6.0.0`** cleanly listing **`AstroCore`** as its required dependency.

---

## Part 1 — Publish `AstroCore + AstroSlotExt` (`v1.1.0` / `v2.0.0`)

### Step 1: Build & Verify the Release Archive
```bash
cd ~/astroneer_core_library
./build.sh
./install.sh
```
Confirm the output prints `[AUDIT] ALL CHECKS PASSED!` and creates:
- `~/astroneer_core_library/release/AstroCore-v1.1.0.zip`

### Step 2: Run the Live In-Game Verification
1. Launch Astroneer and load any save.
2. Open the UE4SS console (`~` or `F10`) and type:
   ```text
   astrocore_selftest
   ```
3. Confirm the console & HUD toast report **11 PASSED, 0 FAILED** (including `AstroSlotExt native DLL loaded (v2.0.0)` and `Native CRC32 atomic 6-layer store round-trip`).
4. Take 1 screenshot of the `astrocore_selftest` HUD toast/console output for the mod page!

### Step 3: Publish Source Code on GitHub (Recommended for Modders)
1. Create a public GitHub repo named **`Astroneer-AstroCore`** (MIT License).
2. Push the contents of `~/astroneer_core_library/` (excluding `native/AstroSlotExt/build/` and `release/`):
   ```bash
   cd ~/astroneer_core_library
   git init
   printf "native/AstroSlotExt/build/\nrelease/\nstaging/UE4SS/AstroCore/dlls/main.lib\n" > .gitignore
   git add .
   git commit -m "Release AstroCore v1.1.0 + AstroSlotExt v2.0.0"
   git branch -M main
   git remote add origin https://github.com/<your-username>/Astroneer-AstroCore.git
   git push -u origin main
   ```
3. Create a GitHub Release tagged **`v1.1.0`**, paste the overview from `README.md`, and attach `release/AstroCore-v1.1.0.zip`.

### Step 4: Publish on Nexus Mods (Astroneer)
1. Go to **Nexus Mods -> Astroneer -> Upload a mod**.
2. **Mod Name:** `AstroCore + AstroSlotExt (Script Extender & Modding Library)`
3. **Category:** `Modders Resource` (or `Utilities / Libraries`).
4. **Summary (short tagline):**
   > Open-source Win64 C++ Script Extender (AstroSlotExt v2.0) + shared Lua library (AstroCore v1.1) for Astroneer: unlimited-length CRC32 atomic save storage (6+ layers deep), true binary-tree slot occupancy, double-precision 3D planetary math, and generator/container APIs.
5. **Description:** Copy from `README.md` (include the 1-step install tree, `astrocore_selftest` check, and link to `API.md` on GitHub).
6. **Requirements tab -> Off-site requirements:**
   - Add **UE4SS (v3.x / v4.x Experimental)** (`https://github.com/UE4SS-RE/RE-UE4SS/releases`).
7. **Files tab -> Main Files:**
   - Upload `release/AstroCore-v1.1.0.zip`
   - Version: `1.1.0`
   - File description: `Extract directly into ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods/. Includes AstroCore v1.1.0 (shared Lua) + AstroSlotExt v2.0.0 (Win64 C++ DLL).`
8. **Permissions:** Set to Open / MIT so other Astroneer modders can freely depend on `AstroCore`.
9. **Publish** the page and copy its Nexus Mod URL/ID — you will link it in Part 2!

---

## Part 2 — Publish `BackpackProgression v6.0.0` (Depending on `AstroCore`)

### Step 1: Build & Verify `BackpackProgression v6.0.0`
```bash
cd ~/astroneer_backpack_progression_mod
./install_all.sh
```
This automatically:
- Builds `staging/000-BackpackProgression-6.0.0_P.pak`
- Packages `release/BackpackProgression-v6.0.0.zip` (containing `Paks/000-BackpackProgression-6.0.0_P.pak` and `ue4ss/Mods/BackpackProgression/Scripts/main.lua` + `enabled.txt` — **no duplicate C++ DLL!**)
- Installs the `.pak` and Lua script into your local Astroneer install and removes any legacy `Mods/BackpackProgression/dlls/` folder.

### Step 2: Live In-Game Regression Test (Save-to-Save Loss Check!)
1. Launch Astroneer and load your main save.
2. Run `bp_selftest` in the UE4SS console and confirm `AstroCore=11/11` and `NativeStore=true`.
3. Place a **Medium Solar Panel**, **Large Wind Turbine**, **Large Storage Silo**, and nested **Medium Storage Silos / Canisters / Worklight** (up to 6 layers deep!) on an XL Platform.
4. Press **`F9`** to store -> verify `Mods/BackpackProgression/snapshots/<SAVE>.asex` is created with CRC32 logged in `UE4SS.log`.
5. **Quit Astroneer completely**, relaunch, load the save, press **`F9`** to deploy -> confirm **100% of items (including the Medium Solar Panel and deep nested layers)** restore in their exact slots & rotations, then **save & reload Astroneer again** to confirm zero loss between saves!

### Step 3: Update the `BackpackProgression` Nexus Mods Page
1. Open your existing **Backpack Progression** mod page on Nexus Mods -> **Manage**.
2. **Requirements tab -> Nexus Requirements:**
   - Add your newly published **`AstroCore + AstroSlotExt`** mod and mark it as **Required** (`v1.1.0+`).
   - Keep **UE4SS** and **AstroModLoader Classic** under Off-site Requirements.
3. **Files tab -> Upload New Main File:**
   - Upload `release/BackpackProgression-v6.0.0.zip`
   - Version: `6.0.0`
   - Move `v5.6.1` to **Old Files** (do not delete it so players who haven't installed `AstroCore` yet aren't left stranded).
4. **Changelog tab:** Paste the `v6.0.0` entry from `CHANGELOG.md`.
5. **Description & Sticky Upgrade Note:** Add a short top banner for upgrading players:
   > **Upgrading from v5.x to v6.0.0:**
   > 1. Install **AstroCore + AstroSlotExt v1.1.0+** into `ue4ss/Mods/`.
   > 2. Delete the old `ue4ss/Mods/BackpackProgression/dlls/` folder (AstroCore now provides the upgraded v2.0.0 C++ script extender!).
   > 3. Replace `000-BackpackProgression-5.x_P.pak` and `ue4ss/Mods/BackpackProgression/Scripts/main.lua` with `v6.0.0`.
   > 4. **Your saves, tiers, and stored platforms migrate automatically** from `platform_snapshots.txt` into the new CRC32-verified `snapshots/<save>.asex` format!

---

## Quick Template for Future Mods You Build on `AstroCore`
Any new mod you build (Pocket Rover, Base Blueprints, Auto-Sorter, etc.) only needs:
```lua
local ok, AstroCore = pcall(require, "AstroCore")
if not ok then
    print("[MyNewMod] ERROR: Install AstroCore v1.1.0+ into ue4ss/Mods/\n")
    return
end
```
And on Nexus Mods, simply add **`AstroCore + AstroSlotExt`** under **Requirements** — zero C++ compilation needed for your next mods!
