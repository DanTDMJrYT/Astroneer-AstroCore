# AstroCore v2.2.0 + AstroSlotExt v3.2.0 API Reference

Load the SDK in any UE4SS mod with:
```lua
local AstroCore = require("AstroCore")
```
All **62 `AstroSlotExt_*`** native C++ functions are automatically registered into every UE4SS Lua state when `Mods/AstroCore/dlls/main.dll` is loaded.

---

### Installed from a `.pak` (New in v2.2.0)

`require("AstroCore")` works the same for a manual install and for the `.pak` that a mod loader unpacks. In the second case AstroSlotExt registers the library in `package.preload` of every Lua mod, because UE4SS only searches its main `Mods/shared` folder. A copy in `Mods/shared/AstroCore/` is still found first.

## Part 1 — `AstroCore` Lua Modding SDK (`v2.2.0`)

### 1. Metadata, Native Bridge & Crash-Safe File Helpers
| Function | Returns | Description |
|---|---|---|
| `AstroCore.VERSION` | `string` | Library semantic version (`"2.2.0"`). |
| `AstroCore.DEFAULT_MAX_DEPTH` | `number` | Default recursive tree depth (`6` -> 7 levels `0..6`). |
| `AstroCore.log(msg)` | `nil` | Prints `[AstroCore] <msg>` to the UE4SS log. |
| `AstroCore.compareSemver(a, b)` / `requireVersion(min)` | `int` / `bool` | Semantic version comparison and minimum-version guard. |
| `AstroCore.hasNativeExt()` | `boolean` | `true` if `AstroSlotExt` DLL is active in this Lua state. |
| `AstroCore.hasNativeStore()` | `boolean` | `true` if `AstroSlotExt` native unlimited-length store is available. |
| `AstroCore.hasNativeCVar()` | `boolean` | `true` if direct Shipping-safe `IConsoleManager` CVar bridge is active. |
| `AstroCore.getNativeVersion()` | `string \| nil` | Native DLL version string (`"3.2.0"`), or `nil` in fallback mode. |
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

### 7. Native CVar Bridge, Printer Extension & Save-Load Accelerator (New in v1.2.0)
| Function | Returns | Description |
|---|---|---|
| `AstroCore.cvarExists(name)` | `boolean` | Checks whether a UE 4.27 / Astroneer CVar exists in `IConsoleManager`. |
| `AstroCore.cvarGetInt(name)` / `cvarGetFloat(name)` | `number \| nil` | Reads live CVar value directly from `IConsoleManager`. |
| `AstroCore.cvarSet(name, value)` | `boolean` | Sets any UE 4.27 / Astroneer CVar directly in Shipping builds (`ECVF_SetByConsole`). |
| `AstroCore.rebuildPrinterBlueprints(printer [, clearCat])` | `ok, before, after` | Rebuilds `UPrinterComponent::BlueprintRows` via `vtable+0x518` so runtime blueprint lists respect Research Catalog unlocks. |
| `AstroCore.setSlotTierRange(fslot, minTier, count)` | `ok, oldMin, oldCnt` | SEH-guarded helper to change the tier range (1 = Small .. 5 = XXL) of a slot with a **single** subslot. It does not add subslots. |
| `AstroCore.fastLoad.init([opts])` | `boolean` | Initializes built-in Save-Load Accelerator (auto-run by `AstroCore/Scripts/main.lua`). |
| `AstroCore.fastLoad.enable()` / `disable()` / `toggle()` | `boolean` | Enables/disables FastLoad turbo mode (for A/B benchmarking). |
| `AstroCore.fastLoad.prewarmSaves([maxMB])` | `boolean` | Starts low-priority Win32 sequential page-cache warm of `.savegame` files. |
| `AstroCore.fastLoad.tuneStartupIni(enable)` | `boolean` | Applies or reverts atomic `.bak`-safe startup `Engine.ini`/`Game.ini` optimizations. |
| `AstroCore.fastLoad.getStatus()` / `printStatus()` | `table` | Returns/logs verified live CVar values, pre-warm stats, and recent load timings. |

### Slot Sizes & XXL Slot (New in v2.1.0)

| Member | Returns | Description |
|---|---|---|
| `AstroCore.SLOT_TIERS` | `table` | `Small = 1, Medium = 2, Large = 3, XL = 4, XXL = 5`. |
| `AstroCore.XXL_SLOT_CLASS` | `string` | Class path of the XXL slot. |
| `AstroCore.hasXXLSlot()` | `boolean` | `true` if the XXL slot asset is installed and loads. |
| `AstroCore.getSlotInfo(actor, slotName)` | `table \| nil` | `{ name, tier, subslots, expected, complete }`. `complete = false` means the game missed some subslots and items will not fit. |

**Adding an XXL slot to your mod:** set a slot component's `ChildSlotClass` to `/Game/AstroCore/Slots/AstroCoreXXLSlot` in your cooked blueprint. It takes one XXL item, two XL items, or anything smaller. Its two XL halves sit 192 units above and below its centre (local Y), so 48 units at the usual backpack scale of 0.25. Either list AstroCore's `.pak` as a requirement or include the two `AstroCoreXXLSlot` files, unchanged and at the same path, in your own `.pak`. It has its own socket model (`SM_AstroCoreXXLSocket`) in the style of the vanilla ones. If you pack the slot into your own `.pak`, include both assets.

**How the game sizes a slot:** it walks the components *attached* below the slot's root, counts those with `Subslot` in their name, and takes `log2(count + 1)` as the number of levels. An XXL slot therefore needs exactly 31 entries (1 + 2 + 4 + 8 + 16). The `MakeSubslot` calls in the construction script do not affect this. Slots are built when the actor spawns, so an existing slot cannot be enlarged from Lua.

### 8. Modding SDK Frameworks (New in v2.0.0)
| Namespace / Function | Returns | Description |
|---|---|---|
| `AstroCore.mods.register(id, meta)` / `get(id)` / `getApi(id)` / `isLoaded(id)` / `list()` | `ok, rec` / `table` | Registers mods with semver checks and exposes inter-mod APIs. |
| `AstroCore.events.on(ev, fn [, tag])` / `once` / `off` / `emit(ev, ...)` | `unsubFn` / `int` | Shared lifecycle (`save_loaded`, `save_changed`, `lobby_entered`, `player_spawned`, `backpack_opened`, `item_printed`, `fastload_complete`) & custom error-isolated events. |
| `AstroCore.createConfig(modId, path, schema)` | `ConfigObj` | Auto-generated commented `config.ini` with schema validation (`bool`, `int`, `number`, `string`, `enum`, `min`, `max`), `.get()`, `.set()`, `.load()`, `.save()`, `.reset()`. |
| `AstroCore.createSaveStore(modId, path)` | `SaveStoreObj` | Per-save persistent KV store auto-scoped by `getActiveSaveKey()` with atomic `.bak` writes (`.get()`, `.set()`, `.delete()`, `.getAll()`, `.clearSave()`). |
| `AstroCore.items.resolve(nameOrPath)` / `registerAlias(name, path)` / `listAliases()` | `string` / `table` | Resolves 60+ canonical Astroneer item names (or custom modded aliases) to full Unreal class paths. |
| `AstroCore.recipes.addToPrinter(tierOrActor, item)` / `removeFromPrinter` / `getBlueprints` | `bool` / `table` | Injects printable blueprints into `"backpack"`, `"small"`, `"medium"`, or `"large"` printers globally (current + newly spawned) via `rebuildPrinterBlueprints`. |
| `AstroCore.research.getBytes()` / `getBytesPerMinute()` / `addBytes(delta)` / `isUnlocked` / `unlockItem` | `num` / `bool` | Reads/grants Research Bytes and queries/unlocks Research Catalog blueprints. |
| `AstroCore.world.findNearest` / `findInRadius` / `getCurrentPlanet()` / `spawnActor` / `spawnItemInFront` | `actor` / `table` | Spatial actor search, active planet/altitude/gravity detection, and gravity-aligned spawning. |
| `AstroCore.inventory.scan` / `hasItems` / `consumeItems` / `findFreeSlot` / `giveItem` | `table` / `bool` | Recursive container/backpack scanning, one-line crafting checks/consumption, and smart item giving. |
| `AstroCore.power.getInfo(actor)` / `setOutput(actor, rate)` / `setCharge(actor, val)` | `table` / `bool` | Inspects & mutates `PowerComponent` output, charge, and powered state. |
| `AstroCore.keys.register(id, key, mods, cb [, desc])` / `rebind` / `setEnabled` / `list` | `bool` / `table` | Live-rebindable Game-Thread keybind registry. |
| `AstroCore.commands.register(name, desc, handler)` / `list()` | `bool` / `table` | Unified console command registry automatically displayed in `astrocore_help`. |
| `AstroCore.aobScan` / `aobScanAll` / `getModuleInfo` / `readBytesHex` / `listDir` / `appendFile` / `deleteFile` / `nowUs` / `dist3d` / `vecNormalize` / `angleBetween` | varies | High-level Lua wrappers around `AstroSlotExt v3.2.0` native primitives. |

### 9. Diagnostics & DevTools
| Function | Returns | Description |
|---|---|---|
| `AstroCore.runSelfTest()` | `passed, failed` | Runs all 14 self-tests (native DLL, AOB scanner, CVar bridge, Mod Registry, Event Bus, Semver, 64-bit clocks, 3D pos/rot/vector math, easing, SEH guards, 6-layer CRC32 store). Bound to `astrocore_selftest`. |

---

## Part 2 — `AstroSlotExt v3.2.0` Native C++ Bindings (`dlls/main.dll`)

Automatically registered into every UE4SS Lua mod:

### AOB Scanner, Win32 Filesystem, Microsecond Clock & Vector Math (New in v3.0.0)
| Function | Signature | Description |
|---|---|---|
| `AstroSlotExt_aob_scan(pattern [, modName])` | `string [, string] -> int \| nil` | SEH-guarded IDA-style masked byte pattern scan (`"48 8B ?? 05"`) across executable PE sections. |
| `AstroSlotExt_aob_scan_all(pat [, mod [, max]])` | `string [, string, int] -> string` | Returns newline-separated hex addresses for up to 256 matches. |
| `AstroSlotExt_get_module_info([modName])` | `[string] -> base, size` | Returns base address and `SizeOfImage` for any loaded module (empty = main exe). |
| `AstroSlotExt_read_bytes(addr, count)` | `int, int -> string \| nil` | SEH-guarded hex byte reader (`1..512` bytes). |
| `AstroSlotExt_list_dir(dir [, pattern])` | `string [, string] -> string` | Win32 directory listing (`name\|isDir\|sizeBytes` per line). |
| `AstroSlotExt_append_file(path, text)` | `string, string -> bool` | UTF-8 Win32 file append with auto parent dir creation. |
| `AstroSlotExt_delete_file(path)` | `string -> bool` | UTF-8 Win32 file delete. |
| `AstroSlotExt_now_us()` | `-> number` | 64-bit QPC microsecond monotonic clock. |
| `AstroSlotExt_dist3d(x1,y1,z1, x2,y2,z2)` | `6 numbers -> number` | Double-precision 3D Euclidean distance. |
| `AstroSlotExt_vec_normalize(x, y, z)` | `3 numbers -> nx, ny, nz, len` | Double-precision 3D vector normalization + magnitude. |
| `AstroSlotExt_angle_between(x1..z2)` | `6 numbers -> degrees` | Angle in degrees between two 3D vectors. |

### Native CVar Bridge, Save-Load OS Engine & Printer Helpers (New in v2.1.0)
| Function | Signature | Description |
|---|---|---|
| `AstroSlotExt_cvar_available()` | `-> bool` | `true` if `IConsoleManager` singleton validated in game binary. |
| `AstroSlotExt_cvar_exists(name)` | `string -> bool` | Checks if CVar exists via `FindConsoleObject` -> `AsVariable()`. |
| `AstroSlotExt_cvar_get_int(name)` / `cvar_get_float(name)` | `string -> number \| nil` | Reads live CVar int/float directly via `IConsoleVariable` vtable. |
| `AstroSlotExt_cvar_set(name, value)` | `string, string\|num\|bool -> bool` | Sets CVar with `ECVF_SetByConsole` priority (bypasses Shipping console limits). |
| `AstroSlotExt_set_load_boost(enable)` | `bool -> bool` | Toggles `ABOVE_NORMAL_PRIORITY_CLASS` + 1ms timer (`timeBeginPeriod(1)`), auto-restored on disable/unload. |
| `AstroSlotExt_prewarm_saves([maxMB])` | `[number] -> bool` | Starts low-priority Win32 sequential page-cache pre-warm of `*.savegame` files. |
| `AstroSlotExt_prewarm_status()` | `-> running, files, bytes, ms` | Reports background pre-warm progress and throughput. |
| `AstroSlotExt_get_save_dir()` / `get_config_dir()` | `-> string` | Resolves Astroneer SaveGames / WindowsNoEditor Config directories. |
| `AstroSlotExt_get_cpu_count()` / `get_memory_mb()` | `-> int` / `wsMB, privMB` | Reports logical CPU count and process RAM usage. |
| `AstroSlotExt_scan_saves([dir])` | `[string] -> string` | Lists `.savegame` files sorted newest-first (`name\|file\|bytes`). |
| `AstroSlotExt_patch_ini_block(path, beg, end, body, on)` | `4 strings, bool -> bool` | Atomically inserts/updates/removes a marked INI block with `.bak` backup. |
| `AstroSlotExt_rebuild_printer_rows(addr [, clearCat])` | `int [, bool] -> ok, before, after` | Calls `UPrinterComponent::BuildBlueprintRows()` (`vtable+0x518`) under SEH. |
| `AstroSlotExt_set_slot_tier_range(addr, min, count)` | `3 ints -> ok, oldMin, oldCnt` | SEH-guarded `FSlot` tier range mutator. |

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
| `AstroSlotExt_version()` | `-> string` | Returns `"3.2.0"`. |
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
