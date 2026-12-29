--[[
AstroCore v2.0.0 — Starter Mod Example (examples/starter_mod_v2_example.lua)
Shows how to build a complete, crash-safe Astroneer mod in ~75 lines using:
  - Mod Registry & Semver dependency check (AstroCore.mods)
  - Schema-driven auto-generated config.ini (AstroCore.config)
  - Per-save persistent key-value storage (AstroCore.saveData)
  - Shared Lifecycle Event Bus (AstroCore.events)
  - Universal Printer Recipe Injection (AstroCore.recipes)
  - Live-rebindable Keybinds & Console Commands (AstroCore.keys / commands)
  - Inventory Crafting Check & Planet Detection (AstroCore.inventory / world)
--]]

local ok, AstroCore = pcall(require, "AstroCore")
if not ok then
    print("[FieldSupplyMod] ERROR: Requires AstroCore v2.0.0+ installed in ue4ss/Mods/\n")
    return
end

local MOD_ID = "FieldSupplyMod"
local regOk, regErr = AstroCore.mods.register(MOD_ID, {
    version      = "1.0.0",
    author       = "YourName",
    description  = "Example Astroneer mod powered by AstroCore v2.0.0",
    minAstroCore = "2.0.0",
})
if not regOk then
    AstroCore.log("Failed to register " .. MOD_ID .. ": " .. tostring(regErr))
    return
end

-- 1. Declarative config.ini (auto-generated, clamped, atomic .bak writes!)
local cfg = AstroCore.createConfig(MOD_ID, "ue4ss/Mods/" .. MOD_ID .. "/config.ini", {
    supply_key = { type = "string", default = "F4",   order = 1, comment = "Keybind to request an emergency Tether + Oxygen Filter drop" },
    byte_cost  = { type = "int",    default = 250,    order = 2, min = 0, max = 5000, comment = "Research Bytes spent per emergency drop" },
    add_rtg_bp = { type = "bool",   default = true,   order = 3, comment = "Inject QT-RTG recipe into Small Printers" },
})

-- 2. Per-save persistent state (automatically scoped by active save name!)
local store = AstroCore.createSaveStore(MOD_ID, "ue4ss/Mods/" .. MOD_ID .. "/save_state.txt")

-- 3. Shared lifecycle event: runs once when save & player are truly ready
AstroCore.on("save_loaded", function(saveKey, _, isCreative)
    local drops = store:get("drops_used", 0)
    local planet = AstroCore.world.getCurrentPlanet()
    local pName = planet and planet.name or "Unknown"
    AstroCore.log(string.format("[%s] Save '%s' loaded on %s (creative=%s, dropsUsed=%d)",
        MOD_ID, tostring(saveKey), pName, tostring(isCreative), drops))

    if cfg:get("add_rtg_bp") then
        -- Injects QT-RTG into all current & future Small Printers cleanly!
        AstroCore.recipes.addToPrinter("small", "QT-RTG")
    end
end)

-- 4. Live-rebindable keybind
local function requestSupplyDrop()
    if not AstroCore.isGameplayWorld() then return end
    local cost = cfg:get("byte_cost")
    local bytes = AstroCore.research.getBytes() or 0
    if bytes < cost then
        AstroCore.showToast(string.format("Need %d Bytes for Supply Drop (have %d)", cost, bytes), "play_sym_failed")
        return
    end
    if cost > 0 then AstroCore.research.addBytes(-cost) end
    AstroCore.inventory.giveItem("Tether")
    AstroCore.inventory.giveItem("Beacon")
    local count = store:get("drops_used", 0) + 1
    store:set("drops_used", count)
    AstroCore.showToast(string.format("Supply Drop #%d delivered! (-%d Bytes)", count, cost))
end

AstroCore.keys.register("fieldsupply_drop", cfg:get("supply_key"), {}, requestSupplyDrop, "Request emergency supply drop")

-- 5. Console command (automatically listed in `astrocore_help`!)
AstroCore.commands.register("fieldsupply_rebind", "Rebind emergency supply drop key (<KEY>)", function(params)
    local newKey = params[1] and string.upper(tostring(params[1])) or ""
    if newKey == "" then return end
    if AstroCore.keys.rebind("fieldsupply_drop", newKey, {}) then
        cfg:set("supply_key", newKey)
        AstroCore.showToast("Supply Drop rebound to " .. newKey)
    end
end)
