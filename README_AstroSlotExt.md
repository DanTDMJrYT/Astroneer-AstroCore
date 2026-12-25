# AstroSlotExt v2.0.0 — Standalone Win64 C++ UE4SS Script Extender for Astroneer

**Lightweight, open-source native Win64 C++ Script Extender DLL for Astroneer (UE 4.27.2 / UE4SS).**

Automatically injects **35 native `AstroSlotExt_*` functions** into **every** UE4SS Lua mod at startup — zero `mods.txt` edits, zero external runtime dependencies beyond standard Windows CRT + UE4SS.

> **Note:** If you already installed the full **`AstroCore v1.1.0+`** bundle, `AstroSlotExt v2.0.0` is already included inside it. Download this standalone package if you only need the native C++ Script Extender (or are distributing it as a separate Nexus requirement).

---

## Features (35 Native C++ Bindings)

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

## Installation (1 Step)

1. Make sure **UE4SS** (`v3.x` / `v4.x` Experimental) is installed in `<ASTRONEER>/Astro/Binaries/Win64/ue4ss/`.
2. Extract **`AstroSlotExt-v2.0.0.zip`** directly into:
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

See **`API.md`** for all 35 function signatures.

## License
MIT License — free to use or depend on in any Astroneer mod.
