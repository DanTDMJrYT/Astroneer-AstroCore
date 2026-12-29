# AstroSlotExt v3.2.0 — Standalone Win64 C++ UE4SS Script Extender for Astroneer

**Lightweight, open-source native Win64 C++ Script Extender DLL for Astroneer (UE 4.27.2 / UE4SS).**

Automatically injects **62 native `AstroSlotExt_*` functions** into **every** UE4SS Lua mod at startup — zero `mods.txt` edits, zero external runtime dependencies beyond standard Windows CRT + UE4SS.

> **Note:** If you already installed the full **`AstroCore v2.0.0+`** bundle, `AstroSlotExt v3.2.0` is already included inside it. Download this standalone package if you only need the native C++ Script Extender (or are distributing it as a separate Nexus requirement).

---

## Features (62 Native C++ Bindings)

- **Masked AOB Signature Scanner & Module Introspection (New in v3.0.0):**
  - `AstroSlotExt_aob_scan`, `aob_scan_all`, `get_module_info`, `read_bytes`
- **Win32 Filesystem, Microsecond Clock & Spatial Vector Math (New in v3.0.0):**
  - `AstroSlotExt_list_dir`, `append_file`, `delete_file`, `now_us`, `dist3d`, `vec_normalize`, `angle_between`

- **Direct Shipping-Safe `IConsoleManager` CVar Bridge (New in v2.1.0):**
  - `AstroSlotExt_cvar_available`, `cvar_exists`, `cvar_get_int`, `cvar_get_float`, `cvar_set`
  - Reads & writes any UE 4.27 / Astroneer CVar directly in memory, bypassing Shipping `ExecuteConsoleCommand` & `ECVF_Cheat` limits with live readback.
- **Win32 Save-Load Accelerator Primitives (New in v2.1.0):**
  - `AstroSlotExt_set_load_boost`, `prewarm_saves`, `prewarm_status`, `get_save_dir`, `get_config_dir`, `get_cpu_count`, `get_memory_mb`, `scan_saves`, `patch_ini_block`
- **Native Printer Blueprint Row Rebuilder & Slot Tier Mutator (New in v2.1.0):**
  - `AstroSlotExt_rebuild_printer_rows` (invokes `UPrinterComponent::BuildBlueprintRows()` at `vtable+0x518` under SEH), `AstroSlotExt_set_slot_tier_range`

- **Unlimited-Length Native Persistent Store (`AstroSlotExt_store_*`):**
  - `AstroSlotExt_store_begin`, `store_append`, `store_commit`, `store_load`, `store_line_count`, `store_get_line`, `store_clear`, `store_delete`
  - Streams arbitrarily large multi-megabyte data (6+ layers deep, thousands of lines) in native C++ heap with **IEEE CRC32 integrity verification** (`ASEX2|<CRC32>|<BYTES>|<LINES>`), **crash-safe atomic Win32 disk flushes** (`FlushFileBuffers` + `MoveFileExW`), automatic **`.bak` corruption recovery**, and `.last_deployed.bak` safety backups.
- **Crash-Safe Atomic Win32 File Helpers:**
  - `AstroSlotExt_crc32`, `AstroSlotExt_atomic_write_file`, `AstroSlotExt_read_file`, `AstroSlotExt_file_exists`, `AstroSlotExt_mkdir`
- **Double-Precision 3D Planetary Transform Math (`0.00000 uu` accuracy at 65,000+ uu coords):**
  - `AstroSlotExt_world_to_local`, `AstroSlotExt_local_to_world`, `AstroSlotExt_world_rot_to_rel`, `AstroSlotExt_rel_rot_to_world`
- **64-Bit QPC Clock & Smooth Native Easing Curves:**
  - `AstroSlotExt_version`, `AstroSlotExt_now_ms`, `AstroSlotExt_module_base`, `AstroSlotExt_anim_pop_scale`, `AstroSlotExt_ease_out_cubic`, `AstroSlotExt_ease_in_out_cubic`
- **SEH-Guarded (`__try`/`__except`) Memory & `TArray` Primitives:**
  - `AstroSlotExt_read_u8/i32/f32/ptr`, `AstroSlotExt_write_u8/i32/f32/ptr`, `AstroSlotExt_read_tarray`, `AstroSlotExt_hexdump`, `AstroSlotExt_scan_tarrays`, `AstroSlotExt_write_subslot_at`

---

## Installation

### Option A: Mod loader (easiest)

Add **`000-AstroSlotExt-3.2.0_P.pak`** to **AstroModLoader Classic** and enable it. If you already use the AstroCore `.pak`, you don't need this one. The Rust `astro_modloader` does not unpack UE4SS mods, so use Option B there.

### Option B: Manual

1. Make sure **UE4SS** (`v3.x` / `v4.x` Experimental) is installed in `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`.
2. Extract **`AstroSlotExt-v3.2.0.zip`** directly into:
   - **Windows:** `<SteamLibrary>\steamapps\common\ASTRONEER\Astro\Binaries\Win64\ue4ss\Mods\`
   - **Linux / Steam Deck (Proton):** `~/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods/`

Your `ue4ss/Mods/` folder will contain:
```text
ue4ss/Mods/
└── AstroSlotExt/
    ├── dlls/main.dll
    ├── enabled.txt
    ├── README.md
    └── API.md
```

No `mods.txt` edits are needed — `enabled.txt` activates `AstroSlotExt` automatically.

---

## Quick Usage in Any UE4SS Lua Mod

```lua
if type(AstroSlotExt_version) == "function" then
    print("[MyMod] AstroSlotExt v" .. AstroSlotExt_version() .. " active!\n")
    AstroSlotExt_store_begin("my_save")
    AstroSlotExt_store_append("my_save", "line1=hello")
    local ok, crc, bytes, lines = AstroSlotExt_store_commit("my_save", savePath)
end
```

See **`API.md`** for all 62 function signatures.

## License
MIT License — free to use or depend on in any Astroneer mod.
