# AstroCore v1.1.0 + AstroSlotExt v2.0.0 API Reference

Load the Lua library in any UE4SS mod with:
```lua
local AstroCore = require("AstroCore")
```
All **35 `AstroSlotExt_*`** native C++ functions are automatically registered into every UE4SS Lua state when `Mods/AstroCore/dlls/main.dll` is loaded.

---

## Part 1 — `AstroCore` Lua Library (`v1.1.0`)

### 1. Metadata, Native Bridge & Crash-Safe File Helpers
| Function | Returns | Description |
|---|---|---|
| `AstroCore.VERSION` | `string` | Library semantic version (`"1.1.0"`). |
| `AstroCore.DEFAULT_MAX_DEPTH` | `number` | Default recursive tree depth (`6` -> 7 levels `0..6`). |
| `AstroCore.log(msg)` | `nil` | Prints `[AstroCore] <msg>` to the UE4SS log. |
| `AstroCore.hasNativeExt()` | `boolean` | `true` if `AstroSlotExt` DLL is active in this Lua state. |
| `AstroCore.hasNativeStore()` | `boolean` | `true` if `AstroSlotExt` v2.0.0 native unlimited-length store is available. |
| `AstroCore.getNativeVersion()` | `string \| nil` | Native DLL version string (`"2.0.0"`), or `nil` in fallback mode. |
| `AstroCore.nowMs()` | `number` | Monotonic milliseconds since DLL init (64-bit QPC, fallback `os.clock()*1000`). |
| `AstroCore.crc32(str)` | `string \| nil` | 8-char uppercase IEEE CRC32 hex digest (via `AstroSlotExt_crc32`). |
| `AstroCore.mkdir(dirPath)` | `boolean` | Recursively creates directory path via Win32 `CreateDirectoryW`. |
| `AstroCore.atomicWriteFile(path, content)` | `boolean` | Crash-safe atomic write (`FlushFileBuffers` + `.bak` + `MoveFileExW`, Lua fallback). |
| `AstroCore.readFile(path)` | `string \| nil` | Reads UTF-8 file (auto-falls back to `.bak` if primary is missing/empty). |

### 2. UObject, World, Player, Save & HUD Helpers
| Function | Returns | Description |
|---|---|---|
| `AstroCore.unwrap(v)` | `UObject \| nil` | Safely unwraps raw UE4SS `UObject` or `RemoteUnrealParam` (`:get()`) and verifies `:IsValid()`. |
| `AstroCore.sanitizeSaveKey(s)` | `string \| nil` | Strips delimiters (`\r\n=|`) and trims whitespace; rejects empty/`TrivialObject:`. |
| `AstroCore.sanitizeFileName(s)` | `string \| nil` | Like `sanitizeSaveKey`, also strips Windows invalid filename chars `<>:"/\|?*`. |
| `AstroCore.getLocalController()` | `UObject \| nil` | Co-op-safe lookup for local `AstroPlayerController` (`IsLocalController() == true`). |
| `AstroCore.getPlayerPawn()` | `UObject \| nil` | Local player's pawn (`K2_GetPawn()` fallback `DesignAstro_C`). |
| `AstroCore.getWorld()` | `UObject \| nil` | Active `UWorld` from local pawn or controller. |
| `AstroCore.isGameplayWorld()` | `boolean` | `true` when local player pawn exists and is valid. |
| `AstroCore.getPlayerBackpack()` | `UObject \| nil` | Local player's `BackpackRail_C`. |
| `AstroCore.getActiveSaveKey()` | `string \| nil` | Sanitized identifier for the currently loaded save. |
| `AstroCore.isCreativeMode()` | `boolean` | `true` if Creative Mode is active in the current save. |
| `AstroCore.showToast(text [, sound [, color]])` | `boolean` | Displays an Astroneer HUD notification widget/toast (`color = {R,G,B,A}`). |

### 3. Class Loading, Components & Slot Inspection
| Function | Returns | Description |
|---|---|---|
| `AstroCore.extractClassPath(actor)` | `path, shortName` | Full Unreal class path and short class name. |
| `AstroCore.extractObjectClassPath(obj)` | `string \| nil` | Full Unreal path from a `UClass`/`UObject` property value. |
| `AstroCore.loadClassByPath(clsPath)` | `UClass \| nil` | Finds or `LoadAsset`s a class by Unreal path (vanilla + modded). |
| `AstroCore.getSlotsStatics([fallback])` | `UObject \| nil` | `/Script/Astro.Default__SlotsComponent` CDO. |
| `AstroCore.getSlotStaticsLib()` | `UObject \| nil` | `/Script/Astro.Default__SlotStatics` CDO. |
| `AstroCore.getStorageChassisStatics()` | `UObject \| nil` | `/Script/Astro.Default__StorageChassisComponent` CDO. |
| `AstroCore.getSlotsComponent(actor)` | `UObject \| nil` | Actor's `SlotsComponent` (or `.Slots`). |
| `AstroCore.getPowerComponent(actor)` | `UObject \| nil` | Actor's `Power` / `PowerComponent_9` / `PowerComponent`. |
| `AstroCore.getStorageChassis(actor)` | `UObject \| nil` | Actor's `StorageChassisComponent`. |
| `AstroCore.getAllItemsOnSlot(slotsApi, slotRef)` | `UObject[]` | Deduplicated merge of `GetSlotItems` + `GetSlotPrimaryItem`. |
| `AstroCore.getItemSlotTier(actor)` | `number` | Returns item tier `1..5`. |
| `AstroCore.isExcludedVisualClass(clsPath)` | `boolean` | Filters visual widgets/FX/engine lights while preserving real `Worklight`/`Floodlight` items. |
| `AstroCore.isPowerGeneratorPath(clsPath)` | `boolean` | `true` for wind, solar, RTG, and generator blueprints. |
| `AstroCore.isLargeWindOrXL(clsPath)` | `boolean` | `true` for Large / XL Wind Turbines. |

### 4. Planetary Spawning & Smooth Pop-In Animations
| Function | Returns | Description |
|---|---|---|
| `AstroCore.getPlanetarySpawnTransform(pawn [, fwd [, up]])` | `{ loc, rot, up } \| nil` | Gravity-aligned spawn position in front of `pawn` (defaults `350`, `60` uu). |
| `AstroCore.animatePop(actor [, opts])` | `nil` | Smooth overshoot pop-in scale animation (`opts = { durationMs=280, tickMs=16 }`). |
| `AstroCore.finishPop(actor)` | `nil` | Snaps an animating actor to final scale immediately (call before attaching children). |

### 5. True Binary-Tree Subslot Occupancy & Generator Activation
| Function | Returns | Description |
|---|---|---|
| `AstroCore.wipeSlottedItems(actor)` | `wipedSlots, wipedEntries` | Clears all entries in every `FSlot.SlottedItems` array on `actor`. |
| `AstroCore.activateGenerator(actor [, slotRef])` | `boolean` | Syncs `CurrentSlot`, `bIsSlotted`, `OnRep_EmplacementData()`, enables tick, activates `ActorWindPowerGenerator`/`ActorSolarPowerGenerator`, and enables `PowerComponent`. |
| `AstroCore.emplaceAtSubslot(parent, slotName, child [, opts])` | `ok, subslotIdx` | Emplaces `child` at an exact binary-tree subslot, verifies physical attachment (auto-retrying `weld=true` if needed for save/reload survival), syncs `SlottedItems` + `EmplacementData` + `PreviousEmplacementData`, and registers auto-free on pickup. |

### 6. Recursive 6-Layer Tree Capture, Unlimited-Length Persistence & Depth-Batched Restore
| Function | Returns | Description |
|---|---|---|
| `AstroCore.captureMetadata(actor)` / `applyMetadata(actor, meta [, deferDisp])` | `table` / `nil` | Captures/restores resource amount, `ItemType`, `StoredSubItemType` (packaged items/canisters), dispensing state, battery charge, and power enabled state. |
| `AstroCore.serializeMeta(meta)` / `parseMeta(str)` | `string` / `table` | Deterministic `k=v;k2=v2` metadata codec. |
| `AstroCore.applySavedLocalTransform(parent, child, meta)` | `boolean` | Restores saved 3D parent-relative position & rotation via `AstroSlotExt`. |
| `AstroCore.captureTree(rootActor [, opts])` | `nodes, actorsBottomUp` | 3-source capture (`FSlot.SlottedItems` direct + `GetSlotItems`/`Primary` + `GetAttachedActors`/`AActor.Children` + `EmplacementData`) up to `opts.maxDepth` (default `6`). |
| `AstroCore.validateTree(nodes)` | `ok, errMsg` | Pre-storage audit verifying every node has a class path, slot name, and valid parent before teardown. |
| `AstroCore.serializeNodeLine(n)` / `parseNodeLine(line)` | `string` / `node \| nil` | Single-node line codec used by streaming native storage. |
| `AstroCore.serializeTree(nodes)` / `deserializeTree(text)` | `string` / `nodes` | Multi-line string codec. |
| `AstroCore.saveTreeToFile(filePath, nodes [, storeKey])` | `ok, crcHex, bytes, lines` | Streams tree into `AstroSlotExt v2.0.0` unlimited-length CRC32 atomic store (with `.bak` & pure-Lua fallback). |
| `AstroCore.loadTreeFromFile(filePath [, storeKey])` | `nodes, recoveredBak, bytes` | Loads & verifies CRC32 from disk (auto-recovers `.bak` on corruption; accepts legacy headerless files). |
| `AstroCore.deleteTreeFile(filePath [, storeKey])` | `boolean` | Deletes snapshot cleanly after preserving a `.last_deployed.bak` safety copy. |
| `AstroCore.isPlayerSeatedOnTree(pawn, actors)` | `boolean` | Returns `true` if `pawn` is seated/attached anywhere in `actors`. |
| `AstroCore.destroyTreeCleanly(actorsBottomUp)` | `nil` | Breaks all `BuildingConnection` cables, releases from slots, and destroys bottom-up. |
| `AstroCore.restoreTree(world, nodes, loc, rot [, opts])` | `rootActor \| nil` | Depth-batched (`layerDelayMs=120`), frame-chunked (`chunkSize=12`, `chunkDelayMs=16`) 6+ layer restorer with Depth-1 sequential pop-in (`stepDelayMs=550`) and final attachment/transform/generator verification. `onComplete(rootActor, restoredCount, attachedOk, totalAttach)`. |

### 7. Diagnostics
| Function | Returns | Description |
|---|---|---|
| `AstroCore.runSelfTest()` | `passed, failed` | Runs all 11 self-tests (native DLL, 64-bit clock, 3D pos/rot round-trips, easing, SEH null guard, 6-layer 120-node CRC32 atomic disk round-trip, visual filter, save-key sanitization). Bound to console command `astrocore_selftest`. |

---

## Part 2 — `AstroSlotExt v2.0.0` Native C++ Bindings (`dlls/main.dll`)

Automatically registered into every UE4SS Lua mod:

### Unlimited-Length Persistent Store & Atomic File Primitives (New in v2.0.0)
| Function | Signature | Description |
|---|---|---|
| `AstroSlotExt_store_begin(key)` | `string -> bool` | Clears/initializes an unlimited-length native C++ line buffer for `key`. |
| `AstroSlotExt_store_append(key, line)` | `string, string -> bool` | Appends a line of arbitrary length to `key` in native C++ heap. |
| `AstroSlotExt_store_commit(key, filePath)` | `string, string -> ok, crcHex, bytes, lines` | Writes `ASEX2|<CRC32>|<BYTES>|<LINES>\n` + payload atomically (`FlushFileBuffers` + `.bak` + `MoveFileExW`). |
| `AstroSlotExt_store_load(key, filePath)` | `string, string -> ok, lines, bytes, recoveredBak` | Loads & verifies CRC32 + byte length into native memory (auto-recovers `.bak`, supports legacy headerless files). |
| `AstroSlotExt_store_line_count(key)` | `string -> int` | Number of lines loaded in `key`. |
| `AstroSlotExt_store_get_line(key, idx1)` | `string, int -> string \| nil` | Returns 1-based line `idx1` cleanly to Lua. |
| `AstroSlotExt_store_clear(key)` | `string -> bool` | Frees in-memory buffer for `key`. |
| `AstroSlotExt_store_delete(key, [filePath])` | `string [, string] -> bool` | Clears `key`, copies existing file to `.last_deployed.bak`, and removes primary/`.bak`/`.tmp`. |
| `AstroSlotExt_crc32(str)` | `string -> string` | Fast native IEEE 802.3 CRC32 hex digest. |
| `AstroSlotExt_atomic_write_file(path, content)` | `string, string -> bool` | Crash-safe atomic Win32 write with rolling `.bak`. |
| `AstroSlotExt_read_file(path)` | `string -> string \| nil` | UTF-8 Win32 file read with `.bak` fallback. |
| `AstroSlotExt_file_exists(path)` | `string -> exists, sizeBytes` | Checks file existence and 64-bit byte size. |
| `AstroSlotExt_mkdir(dirPath)` | `string -> bool` | Recursively creates directory path. |

### Math, Clock, Easing & SEH Memory Primitives (v1.0.0+)
| Function | Signature | Description |
|---|---|---|
| `AstroSlotExt_version()` | `-> string` | Returns `"2.0.0"`. |
| `AstroSlotExt_now_ms()` | `-> number` | 64-bit QPC milliseconds since DLL init. |
| `AstroSlotExt_module_base()` | `-> integer` | Game executable base address. |
| `AstroSlotExt_anim_pop_scale(t)` | `number -> number` | Overshoot ease-out-back scale curve (`0.12` -> `~1.08` -> `1.0`). |
| `AstroSlotExt_ease_out_cubic(t)` | `number -> number` | Cubic ease-out curve. |
| `AstroSlotExt_ease_in_out_cubic(t)` | `number -> number` | Cubic ease-in-out curve. |
| `AstroSlotExt_world_to_local(px,py,pz, pp,pyw,pr, cx,cy,cz)` | `9 numbers -> lx, ly, lz` | Double-precision UE4 world-to-parent-local point transform. |
| `AstroSlotExt_local_to_world(px,py,pz, pp,pyw,pr, lx,ly,lz)` | `9 numbers -> wx, wy, wz` | Double-precision UE4 parent-local-to-world point transform. |
| `AstroSlotExt_world_rot_to_rel(pp,pyw,pr, cp,cyw,cr)` | `6 numbers -> rp, ry, rl` | Child UE4 `FRotator` relative to parent `FRotator`. |
| `AstroSlotExt_rel_rot_to_world(pp,pyw,pr, rp,ry,rl)` | `6 numbers -> cp, cy, cl` | Composes parent + relative UE4 `FRotator` into world `FRotator`. |
| `AstroSlotExt_read_u8/i32/f32/ptr(addr)` | `int -> val \| nil` | SEH-guarded memory reads. |
| `AstroSlotExt_write_u8/i32/f32/ptr(addr, val)` | `int, val -> bool` | SEH-guarded memory writes. |
| `AstroSlotExt_read_tarray(addr)` | `int -> dataPtr, num, max \| nil` | SEH-guarded `TArray` header read. |
| `AstroSlotExt_hexdump(addr, count)` | `int, int -> string \| nil` | SEH-guarded hex dump (`1..256` bytes). |
| `AstroSlotExt_scan_tarrays(base [, maxBytes])` | `int [, int] -> string \| nil` | Scans an object for valid `TArray` headers. |
| `AstroSlotExt_write_subslot_at(base, off, sub)` | `int, int, int -> bool` | SEH-guarded `int32_t` write at `base + off`. |
