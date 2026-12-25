--[[
AstroCore v1.1.0 — Shared Lua Modding Library for Astroneer (UE 4.27.2 / UE4SS)
Pairs with AstroSlotExt v2.0.0 (Mods/AstroCore/dlls/main.dll) for native C++
acceleration + unlimited-length CRC32 crash-safe persistence, with automatic
pure-Lua fallbacks if the DLL is absent.

Usage from ANY UE4SS Lua mod:
    local AstroCore = require("AstroCore")

Author: slimeking29
License: MIT
--]]

local AstroCore = {
    VERSION = "1.1.0",
    MIN_NATIVE_VERSION = "2.0.0",
    DEFAULT_MAX_DEPTH = 6,
}

local activeSaveKey        = nil
local deployGeneration     = 0
local deployedSlotEntries  = {}
local slotCleanTimerActive = false
local activePopActors      = {}
local clientRestartHooked  = false
local POP_STEPS_FALLBACK   = { 0.15, 0.38, 0.65, 0.90, 1.08, 1.02, 1.0 }
local POP_TICK_FALLBACK_MS = 40

local function log(msg)
    print(string.format("[AstroCore] %s\n", tostring(msg)))
end

AstroCore.log = log

--------------------------------------------------------------------------------
-- 1. Native Extension Bridge (AstroSlotExt v2.0.0)
--------------------------------------------------------------------------------

function AstroCore.hasNativeExt()
    return type(AstroSlotExt_version) == "function"
end

function AstroCore.hasNativeStore()
    return type(AstroSlotExt_store_begin) == "function"
        and type(AstroSlotExt_store_append) == "function"
        and type(AstroSlotExt_store_commit) == "function"
        and type(AstroSlotExt_store_load) == "function"
        and type(AstroSlotExt_store_get_line) == "function"
end

function AstroCore.getNativeVersion()
    if AstroCore.hasNativeExt() then
        local ok, v = pcall(AstroSlotExt_version)
        if ok and type(v) == "string" then return v end
    end
    return nil
end

function AstroCore.nowMs()
    if type(AstroSlotExt_now_ms) == "function" then
        local ok, v = pcall(AstroSlotExt_now_ms)
        if ok and type(v) == "number" then return v end
    end
    return os.clock() * 1000.0
end

function AstroCore.crc32(str)
    if type(AstroSlotExt_crc32) == "function" then
        local ok, hex = pcall(AstroSlotExt_crc32, tostring(str or ""))
        if ok and type(hex) == "string" then return hex end
    end
    return nil
end

function AstroCore.mkdir(dirPath)
    if type(AstroSlotExt_mkdir) == "function" then
        local ok, res = pcall(AstroSlotExt_mkdir, tostring(dirPath))
        if ok then return res == true end
    end
    return false
end

function AstroCore.atomicWriteFile(filePath, content)
    if type(AstroSlotExt_atomic_write_file) == "function" then
        local ok, res = pcall(AstroSlotExt_atomic_write_file, tostring(filePath), tostring(content or ""))
        if ok and res == true then return true end
    end
    local f = io.open(filePath, "wb")
    if not f then return false end
    f:write(tostring(content or ""))
    f:close()
    return true
end

function AstroCore.readFile(filePath)
    if type(AstroSlotExt_read_file) == "function" then
        local ok, data = pcall(AstroSlotExt_read_file, tostring(filePath))
        if ok and type(data) == "string" then return data end
    end
    local f = io.open(filePath, "rb")
    if not f then return nil end
    local data = f:read("*a")
    f:close()
    return data
end

--------------------------------------------------------------------------------
-- 2. UObject, World, Player, Save & HUD Helpers
--------------------------------------------------------------------------------

function AstroCore.unwrap(v)
    if v == nil then return nil end
    if type(v) == "userdata" then
        local okV, valid = pcall(function() return v:IsValid() end)
        if okV then return valid and v or nil end
        local okG, inner = pcall(function() return v:get() end)
        if okG and inner ~= nil then
            local okV2, valid2 = pcall(function() return inner:IsValid() end)
            if okV2 and valid2 then return inner end
        end
    end
    return nil
end

function AstroCore.sanitizeSaveKey(s)
    if type(s) ~= "string" then return nil end
    s = s:gsub("[\r\n=|]", "_"):gsub("^%s+", ""):gsub("%s+$", "")
    if #s == 0 or s:match("^TrivialObject:") then return nil end
    return s
end

function AstroCore.sanitizeFileName(s)
    local clean = AstroCore.sanitizeSaveKey(s)
    if not clean then return nil end
    clean = clean:gsub("[<>:\"/\\?%*]", "_")
    if #clean == 0 then return nil end
    return clean
end

local function extractFString(val)
    if val == nil then return nil end
    if type(val) == "userdata" then
        local okStr, s = pcall(function() return val:ToString() end)
        if okStr and type(s) == "string" then
            return AstroCore.sanitizeSaveKey(s)
        end
    end
    return AstroCore.sanitizeSaveKey(tostring(val))
end

function AstroCore.getLocalController()
    local all = FindAllOf("AstroPlayerController")
    if all then
        for _, pc in ipairs(all) do
            if pc and pc:IsValid() then
                local okLoc, isLoc = pcall(function() return pc:IsLocalController() end)
                if okLoc and isLoc == true then return pc end
            end
        end
    end
    local pc = FindFirstOf("AstroPlayerController")
    if pc and pc:IsValid() then return pc end
    return nil
end

function AstroCore.getPlayerPawn()
    local pc = AstroCore.getLocalController()
    if pc then
        local ok, pawn = pcall(function() return pc:K2_GetPawn() end)
        if ok and pawn and pawn:IsValid() then return pawn end
    end
    local ch = FindFirstOf("DesignAstro_C")
    if ch and ch:IsValid() then return ch end
    return nil
end

function AstroCore.getWorld()
    local pawn = AstroCore.getPlayerPawn()
    if pawn and pawn:IsValid() then
        local ok, w = pcall(function() return pawn:GetWorld() end)
        if ok and w and w:IsValid() then return w end
    end
    local pc = AstroCore.getLocalController()
    if pc and pc:IsValid() then
        local ok, w = pcall(function() return pc:GetWorld() end)
        if ok and w and w:IsValid() then return w end
    end
    return nil
end

function AstroCore.isGameplayWorld()
    local pawn = AstroCore.getPlayerPawn()
    return pawn ~= nil and pawn:IsValid()
end

function AstroCore.getPlayerBackpack()
    local pawn = AstroCore.getPlayerPawn()
    if pawn and pawn:IsValid() then
        local ok1, bp = pcall(function() return pawn.Backpack end)
        if ok1 and bp and bp:IsValid() then return bp end
        local ok2, bp2 = pcall(function() return pawn:GetBackpack() end)
        if ok2 and bp2 and bp2:IsValid() then return bp2 end
    end
    local bp = FindFirstOf("BackpackRail_C")
    if bp and bp:IsValid() then return bp end
    return nil
end

function AstroCore.getActiveSaveKey()
    local gi = FindFirstOf("AstroGameInstance")
    if gi and gi:IsValid() then
        local okFn, name = pcall(function() return gi:GetActiveSaveFileDescriptiveName() end)
        if okFn then
            local clean = extractFString(name)
            if clean and clean ~= "None" then
                activeSaveKey = clean
                return clean
            end
        end
        local okProp, prop = pcall(function() return gi.ActiveSaveFileDescriptiveName end)
        if okProp then
            local clean = extractFString(prop)
            if clean and clean ~= "None" then
                activeSaveKey = clean
                return clean
            end
        end
    end
    local gs = FindFirstOf("AstroGameState")
    if gs and gs:IsValid() then
        local okProp, prop = pcall(function() return gs.ActiveSaveName end)
        if okProp then
            local clean = extractFString(prop)
            if clean and clean ~= "None" then
                activeSaveKey = clean
                return clean
            end
        end
    end
    return activeSaveKey
end

function AstroCore.isCreativeMode()
    local gs = FindFirstOf("AstroGameState")
    if gs and gs:IsValid() then
        local ok1, v1 = pcall(function() return gs:IsCreativeModeActive() end)
        if ok1 and v1 == true then return true end
        local ok2, v2 = pcall(function() return gs.bCreativeModeActive end)
        if ok2 and v2 == true then return true end
    end
    local gi = FindFirstOf("AstroGameInstance")
    if gi and gi:IsValid() then
        local ok3, v3 = pcall(function() return gi:IsCreativeModeActive() end)
        if ok3 and v3 == true then return true end
    end
    return false
end

function AstroCore.showToast(text, soundEvent, badgeColor)
    local pawn = AstroCore.getPlayerPawn()
    local notifStatics = StaticFindObject("/Script/Astro.Default__AstroNotificationStatics")
    if not notifStatics or not notifStatics:IsValid() then return false end

    local badge = nil
    local okDb, db = pcall(function() return notifStatics:GetAstroNotificationDatabase() end)
    if okDb and db and db:IsValid() then
        local okB, b = pcall(function() return db.NotificationAstroBackpackFull.ResourceObjectBadge end)
        if okB and b and b:IsValid() then
            badge = b
        else
            local okB2, b2 = pcall(function() return db.NotificationPlayerHacked.ResourceObjectBadge end)
            if okB2 and b2 and b2:IsValid() then badge = b2 end
        end
    end

    if pawn and pawn:IsValid() then
        local okEnq = pcall(function()
            notifStatics:EnqueueNotificationWidget(pawn, {
                UseCustomBadgeColor = true,
                CustomBadgeColor = badgeColor or { R = 0.05, G = 0.65, B = 1.0, A = 1.0 },
                ResourceObjectBadge = badge,
                SoundEvent = soundEvent or "",
                TagText = FText(tostring(text)),
            }, nil, false)
        end)
        if okEnq then return true end
    end

    local ctx = AstroCore.getLocalController() or pawn
    if ctx then
        local okT = pcall(function()
            notifStatics:PresentToastNotification(ctx, {
                ResourceObjectBadge = badge,
                ToastText = FText(tostring(text)),
            })
        end)
        return okT
    end
    return false
end

--------------------------------------------------------------------------------
-- 3. Class Loading, Components & Slot Inspection
--------------------------------------------------------------------------------

function AstroCore.extractClassPath(actor)
    if not actor or not actor:IsValid() then return nil, nil end
    local okC, cls = pcall(function() return actor:GetClass() end)
    if not okC or not cls or not cls:IsValid() then return nil, nil end
    local okF, full = pcall(function() return cls:GetFullName() end)
    local okN, shortName = pcall(function() return cls:GetFName():ToString() end)
    local path = nil
    if okF and type(full) == "string" then
        path = full:match("^%S+%s+(.+)$") or full
    end
    local clsName = (okN and type(shortName) == "string" and shortName ~= "") and shortName or nil
    return path, clsName
end

function AstroCore.extractObjectClassPath(obj)
    obj = AstroCore.unwrap(obj)
    if not obj then return nil end
    local okF, full = pcall(function() return obj:GetFullName() end)
    if okF and type(full) == "string" and full ~= "" then
        return full:match("^%S+%s+(.+)$") or full
    end
    return nil
end

function AstroCore.loadClassByPath(clsPath)
    if type(clsPath) ~= "string" or clsPath == "" then return nil end
    local cls = StaticFindObject(clsPath)
    if cls and cls:IsValid() then return cls end
    local okLoad, loaded = pcall(function() return LoadAsset(clsPath) end)
    if okLoad and loaded and loaded:IsValid() then return loaded end
    return nil
end

function AstroCore.getSlotsStatics(fallbackComp)
    local cdo = StaticFindObject("/Script/Astro.Default__SlotsComponent")
    if cdo and cdo:IsValid() then return cdo end
    return fallbackComp
end

function AstroCore.getSlotStaticsLib()
    local cdo = StaticFindObject("/Script/Astro.Default__SlotStatics")
    if cdo and cdo:IsValid() then return cdo end
    return nil
end

function AstroCore.getStorageChassisStatics()
    local cdo = StaticFindObject("/Script/Astro.Default__StorageChassisComponent")
    if cdo and cdo:IsValid() then return cdo end
    return nil
end

function AstroCore.getSlotsComponent(actor)
    if not actor or not actor:IsValid() then return nil end
    local ok1, sc = pcall(function() return actor.SlotsComponent end)
    if ok1 and AstroCore.unwrap(sc) then return AstroCore.unwrap(sc) end
    local ok2, s = pcall(function() return actor.Slots end)
    if ok2 and AstroCore.unwrap(s) then return AstroCore.unwrap(s) end
    return nil
end

function AstroCore.getPowerComponent(actor)
    if not actor or not actor:IsValid() then return nil end
    for _, propName in ipairs({ "Power", "PowerComponent_9", "PowerComponent" }) do
        local ok, p = pcall(function() return actor[propName] end)
        if ok then
            local obj = AstroCore.unwrap(p)
            if obj then return obj end
        end
    end
    return nil
end

function AstroCore.getStorageChassis(actor)
    if not actor or not actor:IsValid() then return nil end
    local cdo = AstroCore.getStorageChassisStatics()
    if cdo then
        local ok, ch = pcall(function() return cdo:GetActorStorageChassisComponent(actor) end)
        local obj = ok and AstroCore.unwrap(ch) or nil
        if obj then return obj end
    end
    local ok2, ch2 = pcall(function() return actor.StorageChassis end)
    if ok2 then
        local obj = AstroCore.unwrap(ch2)
        if obj then return obj end
    end
    return nil
end

function AstroCore.getAllItemsOnSlot(slotsApi, slotRef)
    local result = {}
    if not slotsApi or not slotsApi:IsValid() or slotRef == nil then return result end
    local seen = {}
    local function addItem(raw)
        local obj = AstroCore.unwrap(raw)
        if obj then
            local addr = obj:GetAddress()
            if not seen[addr] then
                seen[addr] = true
                table.insert(result, obj)
            end
        end
    end
    local okList, list = pcall(function() return slotsApi:GetSlotItems(slotRef) end)
    if okList and type(list) == "table" then
        for _, elem in ipairs(list) do addItem(elem) end
    elseif okList and type(list) == "userdata" then
        pcall(function() list:ForEach(function(_, elem) addItem(elem) end) end)
    end
    -- Always merge GetSlotPrimaryItem (not just when #result == 0) in case GetSlotItems omits it
    local okPrim, prim = pcall(function() return slotsApi:GetSlotPrimaryItem(slotRef) end)
    if okPrim then addItem(prim) end
    return result
end

function AstroCore.getItemSlotTier(actor)
    if actor and actor:IsValid() then
        local okIC, icRaw = pcall(function() return actor.ItemComponent end)
        local ic = okIC and AstroCore.unwrap(icRaw) or nil
        if ic then
            local okT, t = pcall(function() return ic.SlotTier end)
            if okT and type(t) == "number" and t >= 1 and t <= 5 then
                return t
            end
        end
    end
    local low = string.lower(tostring(AstroCore.extractClassPath(actor) or ""))
    if string.find(low, "t4", 1, true) or string.find(low, "_xl", 1, true) or string.find(low, "extralarge", 1, true) then return 4 end
    if string.find(low, "t3", 1, true) or string.find(low, "large", 1, true) then return 3 end
    if string.find(low, "t2", 1, true) or string.find(low, "medium", 1, true) or string.find(low, "rtg", 1, true) then return 2 end
    return 1
end

-- Careful: do NOT exclude "light" (would drop real Worklight/Floodlight items!) — only engine light components/actors.
function AstroCore.isExcludedVisualClass(clsPath)
    local low = string.lower(tostring(clsPath or ""))
    for _, skip in ipairs({
        "powerbar", "ringed_", "tooltip", "indicator", "decal",
        "cable", "plug", "fx_", "particle", "preview",
        "pointlight", "spotlight", "rectlight", "skylight", "directionallight",
    }) do
        if string.find(low, skip, 1, true) ~= nil then
            return true
        end
    end
    return false
end

function AstroCore.isPowerGeneratorPath(clsPath)
    local low = string.lower(tostring(clsPath or ""))
    return string.find(low, "wind_", 1, true) ~= nil
        or string.find(low, "solar_", 1, true) ~= nil
        or string.find(low, "rtg_", 1, true) ~= nil
        or string.find(low, "generator_", 1, true) ~= nil
end

function AstroCore.isLargeWindOrXL(clsPath)
    local low = string.lower(tostring(clsPath or ""))
    return string.find(low, "wind_large", 1, true) ~= nil
        or string.find(low, "wind_xl", 1, true) ~= nil
        or string.find(low, "largewind", 1, true) ~= nil
        or string.find(low, "xlwind", 1, true) ~= nil
end

--------------------------------------------------------------------------------
-- 4. Planetary Spawning & Smooth Pop-In Animations
--------------------------------------------------------------------------------

function AstroCore.getPlanetarySpawnTransform(pawn, forwardDist, upOffset)
    forwardDist = forwardDist or 350.0
    upOffset = upOffset or 60.0
    if not pawn or not pawn:IsValid() then return nil end
    local okL, pLoc = pcall(function() return pawn:K2_GetActorLocation() end)
    local okF, fwd = pcall(function() return pawn:GetActorForwardVector() end)
    local okU, upVec = pcall(function() return pawn:GetActorUpVector() end)
    local okR, rot = pcall(function() return pawn:K2_GetActorRotation() end)
    if not okL or not pLoc or not okF or not fwd then return nil end

    local ux = (okU and upVec and type(upVec.X) == "number") and upVec.X or 0.0
    local uy = (okU and upVec and type(upVec.Y) == "number") and upVec.Y or 0.0
    local uz = (okU and upVec and type(upVec.Z) == "number") and upVec.Z or 1.0

    return {
        loc = {
            X = pLoc.X + fwd.X * forwardDist + ux * upOffset,
            Y = pLoc.Y + fwd.Y * forwardDist + uy * upOffset,
            Z = pLoc.Z + fwd.Z * forwardDist + uz * upOffset,
        },
        rot = {
            Pitch = (okR and rot and type(rot.Pitch) == "number") and rot.Pitch or 0.0,
            Yaw   = (okR and rot and type(rot.Yaw) == "number")   and rot.Yaw   or 0.0,
            Roll  = (okR and rot and type(rot.Roll) == "number")  and rot.Roll  or 0.0,
        },
        up = { X = ux, Y = uy, Z = uz },
    }
end

function AstroCore.finishPop(actor)
    if not actor or not actor:IsValid() then return end
    local okA, addr = pcall(function() return actor:GetAddress() end)
    if okA and addr and activePopActors[addr] then
        local entry = activePopActors[addr]
        activePopActors[addr] = nil
        pcall(function() actor:SetActorScale3D(entry.targetScale) end)
    end
end

function AstroCore.animatePop(actor, opts)
    if not actor or not actor:IsValid() then return end
    opts = opts or {}
    local durationMs = opts.durationMs or 280.0
    local tickMs = opts.tickMs or 16
    local okA, addr = pcall(function() return actor:GetAddress() end)
    local okS, origRaw = pcall(function() return actor:GetActorScale3D() end)
    local ox = (okS and origRaw and type(origRaw.X) == "number" and origRaw.X >= 0.9) and origRaw.X or 1.0
    local oy = (okS and origRaw and type(origRaw.Y) == "number" and origRaw.Y >= 0.9) and origRaw.Y or 1.0
    local oz = (okS and origRaw and type(origRaw.Z) == "number" and origRaw.Z >= 0.9) and origRaw.Z or 1.0
    local targetScale = { X = ox, Y = oy, Z = oz }
    local token = {}
    if okA and addr then
        activePopActors[addr] = { token = token, targetScale = targetScale }
    end

    if AstroCore.hasNativeExt() and type(AstroSlotExt_anim_pop_scale) == "function" and type(AstroSlotExt_now_ms) == "function" then
        local startMs = AstroSlotExt_now_ms()
        pcall(function()
            local f = AstroSlotExt_anim_pop_scale(0.0)
            actor:SetActorScale3D({ X = ox * f, Y = oy * f, Z = oz * f })
        end)
        local stepFn
        stepFn = function()
            if not (actor and actor:IsValid()) then
                if okA and addr and activePopActors[addr] and activePopActors[addr].token == token then
                    activePopActors[addr] = nil
                end
                return
            end
            if okA and addr and (not activePopActors[addr] or activePopActors[addr].token ~= token) then
                return
            end
            local t = (AstroSlotExt_now_ms() - startMs) / durationMs
            if t >= 1.0 then
                if okA and addr and activePopActors[addr] and activePopActors[addr].token == token then
                    activePopActors[addr] = nil
                end
                pcall(function() actor:SetActorScale3D(targetScale) end)
                return
            end
            local f = AstroSlotExt_anim_pop_scale(t)
            pcall(function() actor:SetActorScale3D({ X = ox * f, Y = oy * f, Z = oz * f }) end)
            ExecuteWithDelay(tickMs, function() ExecuteInGameThread(stepFn) end)
        end
        ExecuteWithDelay(tickMs, function() ExecuteInGameThread(stepFn) end)
        return
    end

    pcall(function()
        local f = POP_STEPS_FALLBACK[1]
        actor:SetActorScale3D({ X = ox * f, Y = oy * f, Z = oz * f })
    end)
    for i = 2, #POP_STEPS_FALLBACK do
        local f = POP_STEPS_FALLBACK[i]
        ExecuteWithDelay((i - 1) * POP_TICK_FALLBACK_MS, function()
            ExecuteInGameThread(function()
                if okA and addr and (not activePopActors[addr] or activePopActors[addr].token ~= token) then return end
                if actor and actor:IsValid() then
                    pcall(function()
                        if i == #POP_STEPS_FALLBACK then
                            if okA and addr then activePopActors[addr] = nil end
                            actor:SetActorScale3D(targetScale)
                        else
                            actor:SetActorScale3D({ X = ox * f, Y = oy * f, Z = oz * f })
                        end
                    end)
                end
            end)
        end)
    end
end

--------------------------------------------------------------------------------
-- 5. True Binary-Tree Subslot Occupancy, Generator Activation & Auto-Free
--------------------------------------------------------------------------------

local function scheduleSlotCleanSweep()
    if slotCleanTimerActive or #deployedSlotEntries == 0 then return end
    slotCleanTimerActive = true
    ExecuteWithDelay(300, function()
        ExecuteInGameThread(function()
            slotCleanTimerActive = false
            local remaining = {}
            for _, entry in ipairs(deployedSlotEntries) do
                local stillAttached = false
                if entry.child and entry.child:IsValid() and entry.parent and entry.parent:IsValid() then
                    local okP, curP = pcall(function() return AstroCore.unwrap(entry.child:GetAttachParentActor()) end)
                    if okP and curP and curP:GetAddress() == entry.parent:GetAddress() then
                        stillAttached = true
                    end
                end
                if stillAttached then
                    table.insert(remaining, entry)
                elseif entry.pSlots and entry.pSlots:IsValid() then
                    pcall(function()
                        entry.pSlots.Slots:ForEach(function(_, elem)
                            local fs = elem:get()
                            if fs and fs.Name:ToString() == entry.slotName then
                                local arr = fs.SlottedItems
                                local arrNum = arr:GetArrayNum()
                                if entry.subIdx >= 0 and entry.subIdx < arrNum then
                                    arr[entry.subIdx + 1] = nil
                                end
                            end
                        end)
                    end)
                end
            end
            deployedSlotEntries = remaining
            if #deployedSlotEntries > 0 then
                scheduleSlotCleanSweep()
            end
        end)
    end)
end

local function ensureClientRestartCleanup()
    if clientRestartHooked then return end
    clientRestartHooked = true
    pcall(function()
        RegisterHook("/Script/Engine.PlayerController:ClientRestart", function()
            activeSaveKey = nil
            deployGeneration = deployGeneration + 1
            deployedSlotEntries = {}
            slotCleanTimerActive = false
            activePopActors = {}
        end)
    end)
end

function AstroCore.wipeSlottedItems(actor)
    if not actor or not actor:IsValid() then return 0, 0 end
    local slotsComp = AstroCore.getSlotsComponent(actor)
    local wipedSlots, wipedEntries = 0, 0
    if slotsComp and slotsComp:IsValid() then
        pcall(function()
            slotsComp.Slots:ForEach(function(_, elem)
                local fs = elem:get()
                if fs then
                    local arr = fs.SlottedItems
                    local arrNum = arr:GetArrayNum()
                    wipedSlots = wipedSlots + 1
                    for k = 1, arrNum do
                        local okE, ev = pcall(function() return AstroCore.unwrap(arr[k]) end)
                        if okE and ev then
                            pcall(function() arr[k] = nil end)
                            wipedEntries = wipedEntries + 1
                        end
                    end
                end
            end)
        end)
    end
    return wipedSlots, wipedEntries
end

-- Properly activate Wind/Solar/RTG/Generator actors after slotting.
-- Note: OnPlacedInSlot on APhysicalItem is a MulticastDelegateProperty (NOT a callable UFunction),
-- and calling OnRep_EmplacementData() here can eject items whose EmplacementData wasn't replicated yet!
function AstroCore.activateGenerator(actor, slotRef)
    if not actor or not actor:IsValid() then return false end
    if slotRef ~= nil then
        pcall(function() actor.CurrentSlot = slotRef end)
    end
    pcall(function() actor.bIsSlotted = true end)
    pcall(function() actor:SetActorTickEnabled(true) end)

    local compActivated = false
    for _, compName in ipairs({ "ActorWindPowerGenerator", "ActorSolarPowerGenerator" }) do
        local okC, rawC = pcall(function() return actor[compName] end)
        local comp = okC and AstroCore.unwrap(rawC) or nil
        if comp then
            pcall(function() comp:Activate(false) end)
            pcall(function() comp:SetComponentTickEnabled(true) end)
            compActivated = true
        end
    end
    local pwr = AstroCore.getPowerComponent(actor)
    if pwr then
        pcall(function() pwr:SetEnabled(true) end)
        pcall(function() pwr.Enabled = true end)
    end
    return compActivated or (pwr ~= nil)
end

-- Emplace childActor into parentActor's slotName at an exact binary-tree subslot index,
-- ensuring BOTH physical attachment (for Astroneer's own .savegame persistence!) AND
-- FSlot.SlottedItems[subIdx] + EmplacementData + PreviousEmplacementData + CurrentSlot sync,
-- plus automatic slot release when the player picks up the item.
-- opts: { subslotIndex = number|nil, fallbackIndex = number|nil, weldFallback = bool }
function AstroCore.emplaceAtSubslot(parentActor, slotName, childActor, opts)
    ensureClientRestartCleanup()
    opts = opts or {}
    local pSlots = AstroCore.getSlotsComponent(parentActor)
    local slotsApi = AstroCore.getSlotsStatics(pSlots)
    local slotLib = AstroCore.getSlotStaticsLib()
    if not (pSlots and slotsApi and slotsApi:IsValid() and childActor and childActor:IsValid()) then
        return false, -1
    end

    local okRef, slotRef = pcall(function() return pSlots:MakeReference(FName(slotName)) end)
    if not okRef or slotRef == nil then return false, -1 end

    local function queryPostSub()
        if not slotLib then return -1 end
        local okPS, ps = pcall(function() return slotLib:FindSubslotOfItem(slotRef, childActor) end)
        return (okPS and type(ps) == "number") and ps or -1
    end

    local function isPhysicallyAttached()
        local okP, curP = pcall(function() return AstroCore.unwrap(childActor:GetAttachParentActor()) end)
        if not (okP and curP) then return false end
        local okA1, a1 = pcall(function() return curP:GetAddress() end)
        local okA2, a2 = pcall(function() return parentActor:GetAddress() end)
        return okA1 and okA2 and a1 == a2
    end

    local function writeSlottedItemsAndEmplacement(subIdx)
        if subIdx == nil then return false end
        local wroteSI = false
        local childAddr = 0
        pcall(function() childAddr = childActor:GetAddress() end)
        pcall(function()
            pSlots.Slots:ForEach(function(_, elem)
                local fs = elem:get()
                if fs and fs.Name:ToString() == slotName then
                    local arr = fs.SlottedItems
                    local arrNum = arr:GetArrayNum()
                    if childAddr ~= 0 then
                        for k = 0, arrNum - 1 do
                            if k ~= subIdx then
                                local okE, ev = pcall(function() return AstroCore.unwrap(arr[k + 1]) end)
                                if okE and ev then
                                    local okEA, ea = pcall(function() return ev:GetAddress() end)
                                    if okEA and ea == childAddr then
                                        pcall(function() arr[k + 1] = nil end)
                                    end
                                end
                            end
                        end
                    end
                    if subIdx >= 0 and subIdx < arrNum then
                        arr[subIdx + 1] = childActor
                        wroteSI = true
                    end
                end
            end)
        end)
        if wroteSI then
            pcall(function() childActor.CurrentSlot = slotRef end)
            pcall(function() childActor.EmplacementData = { Slot = slotRef, SubslotIndex = subIdx } end)
            pcall(function() childActor.PreviousEmplacementData = { Slot = slotRef, SubslotIndex = subIdx } end)
            pcall(function() childActor.bIsSlotted = true end)
            pcall(function() childActor:OnRep_EmplacementData() end)
        end
        return wroteSI
    end

    local itemTier = AstroCore.getItemSlotTier(childActor)
    local chosenSub = nil
    if type(opts.subslotIndex) == "number" and opts.subslotIndex >= 0 then
        chosenSub = opts.subslotIndex
    elseif slotLib then
        local okFA, faRes = pcall(function() return slotLib:FindFirstAvailableSubslot(slotRef, itemTier, false) end)
        if okFA and type(faRes) == "number" and faRes >= 0 then
            chosenSub = faRes
        end
    end
    if chosenSub == nil and type(opts.fallbackIndex) == "number" and opts.fallbackIndex >= 0 then
        chosenSub = opts.fallbackIndex
    end

    -- Disable free physics before slotting so nothing slides/falls off while settling
    pcall(function()
        local rc = AstroCore.unwrap(childActor.RootComponent)
        if rc then pcall(function() rc:SetSimulatePhysics(false) end) end
    end)

    -- Pre-position at exact subslot transform if available
    if chosenSub ~= nil and slotLib then
        local okT, xform = pcall(function() return slotLib:GetSubslotTransform(slotRef, chosenSub) end)
        if okT and xform ~= nil then
            local okLoc, loc = pcall(function() return xform.Translation end)
            if okLoc and loc ~= nil and type(loc.X) == "number" then
                pcall(function() childActor:K2_SetActorLocation(loc, false, {}, true) end)
            end
        end
    end

    -- Attempt standard emplacement first
    pcall(function() slotsApi:EmplaceSlotItem(slotRef, childActor, true, false) end)
    local postSub = queryPostSub()
    local method = (postSub >= 0) and "NATIVE" or "NONE"

    -- If not registered at the exact subslot, write directly into FSlot.SlottedItems + EmplacementData
    local registeredSlotClean = false
    if (postSub < 0 or (chosenSub ~= nil and postSub ~= chosenSub)) and chosenSub ~= nil then
        if writeSlottedItemsAndEmplacement(chosenSub) then
            postSub = queryPostSub()
            registeredSlotClean = true
            method = "SI"
        end
    elseif chosenSub ~= nil and postSub == chosenSub then
        -- Native emplacement succeeded at the exact subslot: sync slot fields without re-firing OnRep_EmplacementData
        pcall(function() childActor.CurrentSlot = slotRef end)
        pcall(function() childActor.bIsSlotted = true end)
        local okED, edSub = pcall(function() return childActor.EmplacementData.SubslotIndex end)
        if not okED or edSub ~= chosenSub then
            pcall(function() childActor.EmplacementData = { Slot = slotRef, SubslotIndex = chosenSub } end)
            pcall(function() childActor.PreviousEmplacementData = { Slot = slotRef, SubslotIndex = chosenSub } end)
        end
    end

    -- CRITICAL FOR SAVE/RELOAD SURVIVAL (Solar Panels, Wind Turbines, multi-item slots):
    -- If EmplaceSlotItem(weld=false) failed to physically attach childActor to parentActor,
    -- retry with weld=true and re-sync SlottedItems + EmplacementData so Astroneer saves it cleanly!
    if not isPhysicallyAttached() then
        pcall(function() slotsApi:EmplaceSlotItem(slotRef, childActor, true, true) end)
        if chosenSub ~= nil then
            if writeSlottedItemsAndEmplacement(chosenSub) then
                registeredSlotClean = true
            end
        end
        postSub = queryPostSub()
        method = method .. "+WELD"
    end

    if registeredSlotClean and chosenSub ~= nil then
        table.insert(deployedSlotEntries, {
            pSlots = pSlots,
            parent = parentActor,
            child = childActor,
            slotName = slotName,
            subIdx = chosenSub,
        })
        scheduleSlotCleanSweep()
    end

    return (postSub >= 0 or isPhysicallyAttached()), postSub, method
end

--------------------------------------------------------------------------------
-- 6. Recursive Metadata, Transform & 6-Layer Container Tree Serialization
--------------------------------------------------------------------------------

function AstroCore.serializeMeta(meta)
    if not meta then return "" end
    local parts, keys = {}, {}
    for k in pairs(meta) do table.insert(keys, k) end
    table.sort(keys)
    for _, k in ipairs(keys) do
        local v = tostring(meta[k]):gsub("[|;=]", "_")
        table.insert(parts, k .. "=" .. v)
    end
    return table.concat(parts, ";")
end

function AstroCore.parseMeta(metaStr)
    local meta = {}
    if metaStr and metaStr ~= "" then
        for kv in metaStr:gmatch("[^;]+") do
            local mk, mv = kv:match("^([^=]+)=(.*)$")
            if mk and mv then meta[mk] = mv end
        end
    end
    return meta
end

function AstroCore.captureMetadata(actor)
    local meta = {}
    if not actor or not actor:IsValid() then return meta end

    local okIC, icRaw = pcall(function() return actor.ItemComponent end)
    local ic = okIC and AstroCore.unwrap(icRaw) or nil
    if ic then
        local okAmt, amt = pcall(function() return ic:GetAmount() end)
        if okAmt and type(amt) == "number" and amt >= 0 then
            meta.amt = string.format("%.4f", amt)
        end
        local okSub, sub = pcall(function() return ic.StoredSubItemType end)
        if okSub then
            local subPath = AstroCore.extractObjectClassPath(sub)
            if subPath and subPath ~= "" and subPath ~= "None" then meta.sub = subPath end
        end
        local okIt, it = pcall(function() return ic.ItemType end)
        if okIt then
            local itPath = AstroCore.extractObjectClassPath(it)
            if itPath and itPath ~= "" and itPath ~= "None" then meta.it = itPath end
        end
    end

    local okSC, scRaw = pcall(function() return actor.StorageCanister end)
    local sc = okSC and AstroCore.unwrap(scRaw) or nil
    if sc then
        local okDisp, disp = pcall(function() return sc:GetIsDispensing() end)
        if okDisp and type(disp) == "boolean" then
            meta.disp = disp and "1" or "0"
        end
    end

    local pwr = AstroCore.getPowerComponent(actor)
    if pwr then
        local okChg, chg = pcall(function() return pwr:GetCurrentCharge() end)
        if okChg and type(chg) == "number" and chg >= 0 then
            meta.chg = string.format("%.4f", chg)
        end
        local okEn, en = pcall(function() return pwr.Enabled end)
        if okEn and type(en) == "boolean" then
            meta.en = en and "1" or "0"
        end
    end

    return meta
end

function AstroCore.applyMetadata(actor, meta, deferCanisterDispense)
    if not actor or not actor:IsValid() or not meta then return end

    local okIC, icRaw = pcall(function() return actor.ItemComponent end)
    local ic = okIC and AstroCore.unwrap(icRaw) or nil
    if ic and (meta.sub or meta.amt) then
        local amt = tonumber(meta.amt)
        if meta.sub and meta.it then
            local itCls = AstroCore.loadClassByPath(meta.it)
            local subCls = AstroCore.loadClassByPath(meta.sub)
            local safeAmt = (amt and amt >= 0) and amt or 0
            if itCls and subCls then
                local okForce = pcall(function()
                    ic:ForceChangePrimaryItemTypeAndStoredSubItemTypeWithAmount(itCls, subCls, safeAmt, false)
                end)
                if not okForce then
                    pcall(function() ic.ItemType = itCls end)
                    pcall(function() ic.StoredSubItemType = subCls end)
                    if amt ~= nil and amt >= 0 then pcall(function() ic:SetAmount(amt, false) end) end
                end
            elseif amt ~= nil and amt >= 0 then
                pcall(function() ic:SetAmount(amt, false) end)
            end
        elseif amt ~= nil and amt >= 0 then
            local okCur, curAmt = pcall(function() return ic:GetAmount() end)
            if not okCur or type(curAmt) ~= "number" or math.abs(curAmt - amt) > 0.5 then
                pcall(function() ic:SetAmount(amt, false) end)
            end
        end
    end

    if meta.disp ~= nil then
        local okSC, scRaw = pcall(function() return actor.StorageCanister end)
        local sc = okSC and AstroCore.unwrap(scRaw) or nil
        if sc then
            local isDisp = (not deferCanisterDispense) and (meta.disp == "1")
            pcall(function() sc:AuthoritySetIsDispensing(isDisp) end)
        end
    end

    local pwr = AstroCore.getPowerComponent(actor)
    if pwr then
        if meta.chg then
            local chg = tonumber(meta.chg)
            if chg and chg >= 0 then pcall(function() pwr:SetCurrentCharge(chg) end) end
        end
        if meta.en ~= nil then
            local en = (meta.en == "1")
            pcall(function() pwr:SetEnabled(en) end)
            pcall(function() pwr.Enabled = en end)
        end
    end
end

local function recordChildRelativeTransform(parentActor, childActor, meta)
    if not parentActor or not childActor or not meta then return end
    local okPL, pl = pcall(function() return parentActor:K2_GetActorLocation() end)
    local okPR, pr = pcall(function() return parentActor:K2_GetActorRotation() end)
    local okCL, cl = pcall(function() return childActor:K2_GetActorLocation() end)
    if okPL and pl and okPR and pr and okCL and cl and type(AstroSlotExt_world_to_local) == "function" then
        local okL, lx, ly, lz = pcall(function()
            return AstroSlotExt_world_to_local(pl.X, pl.Y, pl.Z, pr.Pitch, pr.Yaw, pr.Roll, cl.X, cl.Y, cl.Z)
        end)
        if okL and type(lx) == "number" and type(ly) == "number" and type(lz) == "number" then
            meta.lx = string.format("%.2f", lx)
            meta.ly = string.format("%.2f", ly)
            meta.lz = string.format("%.2f", lz)
        end
    end
    local okCR, cr = pcall(function() return childActor:K2_GetActorRotation() end)
    if okPR and pr and okCR and cr and type(AstroSlotExt_world_rot_to_rel) == "function" then
        local okR, rp, ry, rl = pcall(function()
            return AstroSlotExt_world_rot_to_rel(pr.Pitch, pr.Yaw, pr.Roll, cr.Pitch, cr.Yaw, cr.Roll)
        end)
        if okR and type(rp) == "number" and type(ry) == "number" and type(rl) == "number" then
            meta.lp  = string.format("%.2f", rp)
            meta.lyw = string.format("%.2f", ry)
            meta.lr  = string.format("%.2f", rl)
        end
    end
end

function AstroCore.applySavedLocalTransform(parentActor, childActor, meta)
    if not (parentActor and parentActor:IsValid() and childActor and childActor:IsValid() and meta) then return false end
    local okPL, pl = pcall(function() return parentActor:K2_GetActorLocation() end)
    local okPR, pr = pcall(function() return parentActor:K2_GetActorRotation() end)
    if not (okPL and pl and okPR and pr) then return false end

    local snapped = false
    local lx, ly, lz = tonumber(meta.lx), tonumber(meta.ly), tonumber(meta.lz)
    if lx and ly and lz and type(AstroSlotExt_local_to_world) == "function" then
        local okW, wx, wy, wz = pcall(function()
            return AstroSlotExt_local_to_world(pl.X, pl.Y, pl.Z, pr.Pitch, pr.Yaw, pr.Roll, lx, ly, lz)
        end)
        if okW and type(wx) == "number" and type(wy) == "number" and type(wz) == "number" then
            local dx, dy, dz = wx - pl.X, wy - pl.Y, wz - pl.Z
            if math.sqrt(dx * dx + dy * dy + dz * dz) <= 2000.0 then
                pcall(function() childActor:K2_SetActorLocation({ X = wx, Y = wy, Z = wz }, false, {}, true) end)
                snapped = true
            end
        end
    end

    local lp, lyw, lr = tonumber(meta.lp), tonumber(meta.lyw), tonumber(meta.lr)
    if lp and lyw and lr and type(AstroSlotExt_rel_rot_to_world) == "function" then
        local okR, cp, cy, cr = pcall(function()
            return AstroSlotExt_rel_rot_to_world(pr.Pitch, pr.Yaw, pr.Roll, lp, lyw, lr)
        end)
        if okR and type(cp) == "number" and type(cy) == "number" and type(cr) == "number" then
            pcall(function() childActor:K2_SetActorRotation({ Pitch = cp, Yaw = cy, Roll = cr }, true) end)
        end
    end
    return snapped
end

-- Recursively capture ANY platform, vehicle, shuttle, or silo tree up to maxDepth (default 6 -> 7 total levels 0..6).
-- Merges ALL 3 engine sources on every slot:
--   1) Direct FSlot.SlottedItems[1..arrNum] (authoritative binary-tree occupancy with exact subslot index!)
--   2) SlotsComponent:GetSlotItems + GetSlotPrimaryItem
--   3) GetAttachedActors + AActor.Children fallback (catches Solar Panels, Large/XL Wind Turbines, modded items)
-- Returns: nodes (array), actorsBottomUp (array safe to destroy in order)
function AstroCore.captureTree(rootActor, opts)
    opts = opts or {}
    local maxDepth = opts.maxDepth or AstroCore.DEFAULT_MAX_DEPTH
    local nodes, actorsBottomUp, seen = {}, {}, {}
    local nextId = 0

    local function walk(actor, parentId, slotName, depth)
        if not actor or not actor:IsValid() or depth > maxDepth then return end
        local okA, addr = pcall(function() return actor:GetAddress() end)
        if okA and addr then
            if seen[addr] then return end
            seen[addr] = true
        end

        local clsPath = AstroCore.extractClassPath(actor)
        if not clsPath or clsPath == "" then return end

        nextId = nextId + 1
        local myId = tostring(nextId)
        local cleanSlot = tostring(slotName or ""):gsub("[|;=]", "_")
        table.insert(nodes, {
            id = myId,
            parentId = parentId,
            slotName = cleanSlot,
            path = clsPath,
            meta = AstroCore.captureMetadata(actor),
        })

        local slotsComp = AstroCore.getSlotsComponent(actor)
        local slotsApi = AstroCore.getSlotsStatics(slotsComp)
        local slotLib = AstroCore.getSlotStaticsLib()
        local slotNames = {}

        if slotsComp and slotsApi and slotsApi:IsValid() then
            local okArr, arr = pcall(function() return slotsComp.Slots end)
            if okArr and arr ~= nil then
                pcall(function()
                    arr:ForEach(function(_, elem)
                        local fslot = elem:get()
                        if fslot ~= nil then
                            local okN, fn = pcall(function() return fslot.Name:ToString() end)
                            if okN and fn and fn ~= "" and fn ~= "None" then
                                table.insert(slotNames, fn)
                                local okR, slotRef = pcall(function() return slotsComp:MakeReference(FName(fn)) end)
                                if okR and slotRef ~= nil then
                                    local ordered = {}
                                    local slotSeen = {}

                                    -- Source 1: Authoritative direct FSlot.SlottedItems array (exact subIdx = k - 1)
                                    pcall(function()
                                        local siArr = fslot.SlottedItems
                                        local siNum = siArr:GetArrayNum()
                                        for k = 1, siNum do
                                            local okE, rawE = pcall(function() return siArr[k] end)
                                            local child = okE and AstroCore.unwrap(rawE) or nil
                                            if child then
                                                local okCA, ca = pcall(function() return child:GetAddress() end)
                                                if okCA and ca and not slotSeen[ca] then
                                                    slotSeen[ca] = true
                                                    table.insert(ordered, { child = child, subIdx = k - 1 })
                                                end
                                            end
                                        end
                                    end)

                                    -- Source 2: GetSlotItems + GetSlotPrimaryItem (catches any item not yet in SlottedItems)
                                    local apiChildren = AstroCore.getAllItemsOnSlot(slotsApi, slotRef)
                                    for idx, child in ipairs(apiChildren) do
                                        local okCA, ca = pcall(function() return child:GetAddress() end)
                                        if okCA and ca and not slotSeen[ca] then
                                            slotSeen[ca] = true
                                            local subIdx = idx - 1
                                            if slotLib then
                                                local okSub, s = pcall(function() return slotLib:FindSubslotOfItem(slotRef, child) end)
                                                if okSub and type(s) == "number" and s >= 0 then subIdx = s end
                                            end
                                            table.insert(ordered, { child = child, subIdx = subIdx })
                                        end
                                    end

                                    table.sort(ordered, function(a, b) return a.subIdx < b.subIdx end)
                                    for _, entry in ipairs(ordered) do
                                        local beforeCount = #nodes
                                        walk(entry.child, myId, fn, depth + 1)
                                        if #nodes > beforeCount and nodes[beforeCount + 1].meta then
                                            local cm = nodes[beforeCount + 1].meta
                                            cm.sidx = tostring(entry.subIdx)
                                            recordChildRelativeTransform(actor, entry.child, cm)
                                        end
                                    end
                                end
                            end
                        end
                    end)
                end)
            end
        end

        -- Source 3: Fallback — merge GetAttachedActors (both out-table & return value) AND AActor.Children
        local attachedList = {}
        local attachedSeen = {}
        local function addAttached(raw)
            local obj = AstroCore.unwrap(raw)
            if obj then
                local okA2, a2 = pcall(function() return obj:GetAddress() end)
                if okA2 and a2 and (not seen[a2]) and (not attachedSeen[a2]) then
                    attachedSeen[a2] = true
                    table.insert(attachedList, obj)
                end
            end
        end

        local outTbl = {}
        local okAA, resAA = pcall(function()
            return actor:GetAttachedActors(outTbl, true)
        end)
        if type(outTbl) == "table" then
            for _, item in ipairs(outTbl) do addAttached(item) end
        end
        if okAA and type(resAA) == "table" then
            for _, item in ipairs(resAA) do addAttached(item) end
        elseif okAA and type(resAA) == "userdata" then
            pcall(function() resAA:ForEach(function(_, elem) addAttached(elem) end) end)
        end

        pcall(function()
            local chArr = actor.Children
            if chArr ~= nil then
                chArr:ForEach(function(_, elem) addAttached(elem) end)
            end
        end)

        for _, child in ipairs(attachedList) do
            local cPath = AstroCore.extractClassPath(child)
            local okIC, icRaw = pcall(function() return child.ItemComponent end)
            if cPath and cPath ~= "" and (not AstroCore.isExcludedVisualClass(cPath)) and okIC and AstroCore.unwrap(icRaw) ~= nil then
                local matchedSlot = nil
                local matchedSub = nil
                -- Check EmplacementData.Slot first (authoritative on saved/loaded items!)
                pcall(function()
                    local edName = child.EmplacementData.Slot.SlotName:ToString()
                    if edName and edName ~= "" and edName ~= "None" then
                        matchedSlot = edName
                    end
                    local edSub = child.EmplacementData.SubslotIndex
                    if type(edSub) == "number" and edSub >= 0 then
                        matchedSub = edSub
                    end
                end)
                if not matchedSlot and slotsComp and slotLib then
                    for _, fn in ipairs(slotNames) do
                        local okR, slotRef = pcall(function() return slotsComp:MakeReference(FName(fn)) end)
                        if okR and slotRef ~= nil then
                            local okSub, sub = pcall(function() return slotLib:FindSubslotOfItem(slotRef, child) end)
                            if okSub and type(sub) == "number" and sub >= 0 then
                                matchedSlot = fn
                                matchedSub = sub
                                break
                            end
                        end
                    end
                end
                if not matchedSlot then
                    local okSock, sock = pcall(function() return child.RootComponent:GetAttachSocketName():ToString() end)
                    if okSock and sock and sock ~= "" and sock ~= "None" then
                        matchedSlot = sock
                    elseif #slotNames > 0 then
                        matchedSlot = slotNames[1]
                    else
                        matchedSlot = "attached"
                    end
                end
                local beforeCnt = #nodes
                walk(child, myId, matchedSlot, depth + 1)
                if #nodes > beforeCnt and nodes[beforeCnt + 1].meta then
                    local fm = nodes[beforeCnt + 1].meta
                    if matchedSub ~= nil then
                        fm.sidx = tostring(matchedSub)
                    end
                    recordChildRelativeTransform(actor, child, fm)
                end
            end
        end

        table.insert(actorsBottomUp, actor)
    end

    walk(rootActor, "0", "root", 0)
    return nodes, actorsBottomUp
end

function AstroCore.validateTree(nodes)
    if type(nodes) ~= "table" or #nodes == 0 then
        return false, "empty tree"
    end
    local validIds = {}
    for i, n in ipairs(nodes) do
        if not n.id or not n.path or n.path == "" then
            return false, "missing class path on node #" .. tostring(i)
        end
        if i > 1 then
            if not n.parentId or not validIds[tostring(n.parentId)] then
                return false, "orphan node " .. tostring(n.id) .. " (missing parent " .. tostring(n.parentId) .. ")"
            end
            if not n.slotName or n.slotName == "" then
                return false, "missing slotName on node " .. tostring(n.id)
            end
        end
        validIds[tostring(n.id)] = true
    end
    return true, nil
end

function AstroCore.serializeNodeLine(n)
    return string.format("%s|%s|%s|%s|%s",
        tostring(n.id), tostring(n.parentId), tostring(n.slotName), tostring(n.path), AstroCore.serializeMeta(n.meta))
end

function AstroCore.parseNodeLine(line)
    if type(line) ~= "string" or line == "" then return nil end
    line = line:gsub("\r$", "")
    local nodeId, parentId, slotName, rest = line:match("^(.-)|(.-)|(.-)|(.+)$")
    if nodeId and parentId and slotName and rest and rest ~= "" then
        local clsPath, metaStr = rest:match("^([^|]+)|(.*)$")
        if not clsPath then clsPath, metaStr = rest, "" end
        return {
            id = nodeId,
            parentId = parentId,
            slotName = slotName,
            path = clsPath,
            meta = AstroCore.parseMeta(metaStr),
        }
    end
    return nil
end

function AstroCore.serializeTree(nodes)
    local lines = {}
    for _, n in ipairs(nodes or {}) do
        table.insert(lines, AstroCore.serializeNodeLine(n))
    end
    return table.concat(lines, "\n")
end

function AstroCore.deserializeTree(text)
    local nodes = {}
    if type(text) ~= "string" then return nodes end
    for line in text:gmatch("[^\r\n]+") do
        local n = AstroCore.parseNodeLine(line)
        if n then table.insert(nodes, n) end
    end
    return nodes
end

-- Unlimited-length crash-safe CRC32 disk persistence (backed by AstroSlotExt v2.0.0 with Lua fallback).
function AstroCore.saveTreeToFile(filePath, nodes, storeKey)
    storeKey = storeKey or tostring(filePath)
    if AstroCore.hasNativeStore() then
        AstroSlotExt_store_begin(storeKey)
        for _, n in ipairs(nodes or {}) do
            AstroSlotExt_store_append(storeKey, AstroCore.serializeNodeLine(n))
        end
        local ok, crcHex, totalBytes, lineCount = AstroSlotExt_store_commit(storeKey, tostring(filePath))
        if type(AstroSlotExt_store_clear) == "function" then
            pcall(AstroSlotExt_store_clear, storeKey)
        end
        return ok == true, crcHex, totalBytes, lineCount
    end
    local text = AstroCore.serializeTree(nodes) .. "\n"
    local ok = AstroCore.atomicWriteFile(filePath, text)
    return ok, nil, #text, #(nodes or {})
end

function AstroCore.loadTreeFromFile(filePath, storeKey)
    storeKey = storeKey or tostring(filePath)
    if AstroCore.hasNativeStore() then
        local ok, lineCount, totalBytes, recovered = AstroSlotExt_store_load(storeKey, tostring(filePath))
        if ok and type(lineCount) == "number" and lineCount > 0 then
            local nodes = {}
            for i = 1, lineCount do
                local line = AstroSlotExt_store_get_line(storeKey, i)
                local n = AstroCore.parseNodeLine(line)
                if n then table.insert(nodes, n) end
            end
            if type(AstroSlotExt_store_clear) == "function" then
                pcall(AstroSlotExt_store_clear, storeKey)
            end
            return nodes, (recovered == true), totalBytes
        end
        return {}, false, 0
    end
    local raw = AstroCore.readFile(filePath)
    if not raw or raw == "" then return {}, false, 0 end
    -- Strip ASEX2 header if present in pure-Lua fallback mode
    raw = raw:gsub("^ASEX2|[^\r\n]*\r?\n", "")
    local nodes = AstroCore.deserializeTree(raw)
    return nodes, false, #raw
end

function AstroCore.deleteTreeFile(filePath, storeKey)
    storeKey = storeKey or tostring(filePath)
    if type(AstroSlotExt_store_delete) == "function" then
        local ok = pcall(AstroSlotExt_store_delete, storeKey, tostring(filePath))
        if ok then return true end
    end
    pcall(os.remove, filePath)
    return true
end

function AstroCore.isPlayerSeatedOnTree(pawn, actors)
    if not pawn or not pawn:IsValid() or not actors then return false end
    local addrs = {}
    for _, act in ipairs(actors) do
        if act and act:IsValid() then
            local okA, a = pcall(function() return act:GetAddress() end)
            if okA and a then addrs[a] = true end
        end
    end
    local cur = pawn
    for _ = 1, 8 do
        local okP, p = pcall(function() return AstroCore.unwrap(cur:GetAttachParentActor()) end)
        if not okP or not p then break end
        local okPA, pa = pcall(function() return p:GetAddress() end)
        if okPA and pa and addrs[pa] then return true end
        cur = p
    end
    return false
end

function AstroCore.destroyTreeCleanly(actorsBottomUp)
    for _, actor in ipairs(actorsBottomUp or {}) do
        if actor and actor:IsValid() then
            local pSlots = AstroCore.getSlotsComponent(actor)
            if pSlots and pSlots:IsValid() then
                pcall(function()
                    pSlots.Slots:ForEach(function(_, elem)
                        local fs = elem:get()
                        if fs then
                            local okBC, bc = pcall(function() return AstroCore.unwrap(fs.BuildingConnection) end)
                            if okBC and bc then pcall(function() bc:BreakAllConnections() end) end
                        end
                    end)
                end)
            end
            pcall(function() actor:ReleaseFromSlot(false, false, false) end)
            pcall(function() actor:K2_DestroyActor() end)
        end
    end
end

-- Restore a captured tree (up to 6+ layers deep, hundreds of items!) into the world:
--   - Depth 1 (direct children on root): sequential with smooth pop-in animation (if animateTopLevel ~= false)
--   - Depth 2..6+: depth-batched (waits layerDelayMs between layers so parent containers initialize their
--     SlotsComponent/SlottedItems before deeper children attach) + frame-chunked (chunkSize items per tick)
--     so even massive 6-layer megastructures never freeze, time out, or drop items!
-- opts: { rootDelayMs=450, stepDelayMs=550, layerDelayMs=120, chunkSize=12, chunkDelayMs=16,
--         verifyDelayMs=450, animateTopLevel=true, upVec, onComplete(rootActor, count, attachedOk, totalAttach), onCancel() }
function AstroCore.restoreTree(world, nodes, spawnLoc, spawnRot, opts)
    ensureClientRestartCleanup()
    opts = opts or {}
    world = world or AstroCore.getWorld()
    if not (world and world:IsValid() and nodes and #nodes >= 1) then return nil end

    local rootCls = AstroCore.loadClassByPath(nodes[1].path)
    if not rootCls then return nil end

    local okSp, rawRoot = pcall(function() return world:SpawnActor(rootCls, spawnLoc, spawnRot) end)
    local rootActor = okSp and AstroCore.unwrap(rawRoot) or nil
    if not rootActor then return nil end

    AstroCore.wipeSlottedItems(rootActor)
    local animateTop = (opts.animateTopLevel ~= false)
    if animateTop then AstroCore.animatePop(rootActor) end

    local metaQueue, attachQueue = {}, {}
    if nodes[1].meta then
        table.insert(metaQueue, { actor = rootActor, meta = nodes[1].meta })
        pcall(function() AstroCore.applyMetadata(rootActor, nodes[1].meta, true) end)
    end

    -- Partition children into ordered depth layers (Depth 1, Depth 2, ..., Depth N)
    local layers = {}
    local maxDepthFound = 0
    if #nodes > 1 then
        local byParent = {}
        for i = 2, #nodes do
            local n = nodes[i]
            local pid = tostring(n.parentId)
            byParent[pid] = byParent[pid] or {}
            table.insert(byParent[pid], n)
        end
        for _, list in pairs(byParent) do
            table.sort(list, function(a, b)
                if a.slotName ~= b.slotName then return tostring(a.slotName) < tostring(b.slotName) end
                return (tonumber(a.meta and a.meta.sidx) or 0) < (tonumber(b.meta and b.meta.sidx) or 0)
            end)
        end
        local q = { { id = tostring(nodes[1].id), depth = 0 } }
        local head = 1
        while head <= #q do
            local cur = q[head]; head = head + 1
            local list = byParent[cur.id]
            if list then
                local nextD = cur.depth + 1
                if nextD > maxDepthFound then maxDepthFound = nextD end
                layers[nextD] = layers[nextD] or {}
                for _, cn in ipairs(list) do
                    table.insert(layers[nextD], cn)
                    table.insert(q, { id = tostring(cn.id), depth = nextD })
                end
            end
        end
    end

    if maxDepthFound == 0 then
        if opts.onComplete then pcall(opts.onComplete, rootActor, 0, 0, 0) end
        return rootActor
    end

    local rootDelayMs   = opts.rootDelayMs   or 450
    local stepDelayMs   = opts.stepDelayMs   or 550
    local layerDelayMs  = opts.layerDelayMs  or 120
    local chunkSize     = opts.chunkSize     or 12
    local chunkDelayMs  = opts.chunkDelayMs  or 16
    local verifyDelayMs = opts.verifyDelayMs or 450
    local upVec = opts.upVec or { X = 0.0, Y = 0.0, Z = 1.0 }
    local myGen = deployGeneration
    local rootIdStr = tostring(nodes[1].id)
    local spawnedById = { [rootIdStr] = rootActor }
    local slotNextSub = {}
    local restoredCount = 0

    local function isStillValidRun()
        return myGen == deployGeneration and AstroCore.isGameplayWorld() and rootActor and rootActor:IsValid()
    end

    local function spawnNode(n, animate)
        pcall(function()
            local parentActor = spawnedById[tostring(n.parentId)]
            if not (parentActor and parentActor:IsValid()) then return end
            AstroCore.finishPop(parentActor)

            local childCls = AstroCore.loadClassByPath(n.path)
            if not childCls then return end
            local okPL, pl2 = pcall(function() return parentActor:K2_GetActorLocation() end)
            local baseL = (okPL and pl2) or spawnLoc
            local cLoc = { X = baseL.X + upVec.X * 80.0, Y = baseL.Y + upVec.Y * 80.0, Z = baseL.Z + upVec.Z * 80.0 }
            local okC, rawC = pcall(function() return world:SpawnActor(childCls, cLoc, spawnRot) end)
            local childActor = okC and AstroCore.unwrap(rawC) or nil
            if not childActor then return end

            AstroCore.wipeSlottedItems(childActor)
            spawnedById[tostring(n.id)] = childActor
            restoredCount = restoredCount + 1
            if n.meta then table.insert(metaQueue, { actor = childActor, meta = n.meta }) end

            if n.slotName ~= "" then
                local slotKey = tostring(n.parentId) .. "|" .. tostring(n.slotName)
                local nextSub = slotNextSub[slotKey] or 0
                slotNextSub[slotKey] = nextSub + 1
                local capSub = n.meta and tonumber(n.meta.sidx) or nil
                local isWind = AstroCore.isLargeWindOrXL(n.path)
                local isTopLevel = (tostring(n.parentId) == rootIdStr)
                table.insert(attachQueue, {
                    parent = parentActor, child = childActor, slotName = n.slotName,
                    capturedSub = capSub, targetSub = nextSub, isWind = isWind, meta = n.meta, path = n.path,
                    id = n.id, isTopLevel = isTopLevel,
                })
                local empOk, postSub, method = AstroCore.emplaceAtSubslot(parentActor, n.slotName, childActor, {
                    subslotIndex = capSub, fallbackIndex = nextSub, weldFallback = isWind,
                })
                local snapped = AstroCore.applySavedLocalTransform(parentActor, childActor, n.meta)
                if isTopLevel then
                    local okP, curP = pcall(function() return AstroCore.unwrap(childActor:GetAttachParentActor()) end)
                    local isAtt = okP and curP and curP:GetAddress() == parentActor:GetAddress()
                    log(string.format("  Deploy[D1 id=%s cls=%s] slot='%s' cap=%s ps=%s via=%s att=%s snap=%s empOk=%s",
                        tostring(n.id), tostring(n.path:match("%.([^%.]+)$") or n.path),
                        tostring(n.slotName), tostring(capSub), tostring(postSub),
                        tostring(method), tostring(isAtt), tostring(snapped), tostring(empOk)))
                end
            end

            if n.meta then pcall(function() AstroCore.applyMetadata(childActor, n.meta, true) end) end
            if AstroCore.isPowerGeneratorPath(n.path) then
                local pSlots = AstroCore.getSlotsComponent(parentActor)
                local sr = nil
                if pSlots and n.slotName ~= "" then
                    local okR, r = pcall(function() return pSlots:MakeReference(FName(n.slotName)) end)
                    if okR then sr = r end
                end
                AstroCore.activateGenerator(childActor, sr)
                if n.slotName ~= "" then
                    AstroCore.applySavedLocalTransform(parentActor, childActor, n.meta)
                end
            end
            if animate then AstroCore.animatePop(childActor) end
        end)
    end

    local function runFinalVerify()
        ExecuteWithDelay(verifyDelayMs, function()
            ExecuteInGameThread(function()
                if not isStillValidRun() then
                    if opts.onCancel then pcall(opts.onCancel) end
                    return
                end
                for _, entry in ipairs(metaQueue) do
                    if entry.actor and entry.actor:IsValid() then
                        pcall(function() AstroCore.applyMetadata(entry.actor, entry.meta, false) end)
                    end
                end
                local attachedOk = 0
                for _, item in ipairs(attachQueue) do
                    if item.parent and item.parent:IsValid() and item.child and item.child:IsValid() then
                        AstroCore.finishPop(item.parent)
                        AstroCore.finishPop(item.child)
                        if item.isWind or AstroCore.isPowerGeneratorPath(item.path) then
                            local pSlots = AstroCore.getSlotsComponent(item.parent)
                            local sr = nil
                            if pSlots and item.slotName ~= "" then
                                local okR, r = pcall(function() return pSlots:MakeReference(FName(item.slotName)) end)
                                if okR then sr = r end
                            end
                            AstroCore.activateGenerator(item.child, sr)
                        end
                        local okP, curP = pcall(function() return AstroCore.unwrap(item.child:GetAttachParentActor()) end)
                        local isAtt = okP and curP and curP:GetAddress() == item.parent:GetAddress()
                        if not isAtt then
                            AstroCore.emplaceAtSubslot(item.parent, item.slotName, item.child, {
                                subslotIndex = item.capturedSub, fallbackIndex = item.targetSub, weldFallback = true,
                            })
                            local okP2, curP2 = pcall(function() return AstroCore.unwrap(item.child:GetAttachParentActor()) end)
                            isAtt = okP2 and curP2 and curP2:GetAddress() == item.parent:GetAddress()
                        end
                        AstroCore.applySavedLocalTransform(item.parent, item.child, item.meta)
                        if isAtt then attachedOk = attachedOk + 1 end
                    end
                end
                if opts.onComplete then pcall(opts.onComplete, rootActor, restoredCount, attachedOk, #attachQueue) end

                -- +1.5s post-deploy watchdog for top-level items: catches any delayed physics/delegate detachment
                ExecuteWithDelay(1500, function()
                    ExecuteInGameThread(function()
                        if not isStillValidRun() then return end
                        for _, item in ipairs(attachQueue) do
                            if item.isTopLevel and item.parent and item.parent:IsValid() then
                                local valid = item.child and item.child:IsValid()
                                local isAtt, dist, hidden, scX = false, -1, false, -1
                                if valid then
                                    local okP, curP = pcall(function() return AstroCore.unwrap(item.child:GetAttachParentActor()) end)
                                    isAtt = okP and curP and curP:GetAddress() == item.parent:GetAddress()
                                    local okPL, pl = pcall(function() return item.parent:K2_GetActorLocation() end)
                                    local okCL, cl = pcall(function() return item.child:K2_GetActorLocation() end)
                                    if okPL and pl and okCL and cl then
                                        local dx, dy, dz = cl.X - pl.X, cl.Y - pl.Y, cl.Z - pl.Z
                                        dist = math.sqrt(dx * dx + dy * dy + dz * dz)
                                    end
                                    local okH, h = pcall(function() return item.child:IsHidden() end)
                                    if okH then hidden = (h == true) end
                                    local okS, s = pcall(function() return item.child:GetActorScale3D() end)
                                    if okS and s and type(s.X) == "number" then scX = s.X end
                                    if (not isAtt) or dist > 1500.0 then
                                        AstroCore.emplaceAtSubslot(item.parent, item.slotName, item.child, {
                                            subslotIndex = item.capturedSub, fallbackIndex = item.targetSub, weldFallback = true,
                                        })
                                        AstroCore.applySavedLocalTransform(item.parent, item.child, item.meta)
                                        log(string.format("  [PostAudit +1.5s RECOVERED] id=%s cls=%s wasAtt=%s dist=%.0f hidden=%s scale=%.2f",
                                            tostring(item.id), tostring(item.path:match("%.([^%.]+)$") or item.path),
                                            tostring(isAtt), dist, tostring(hidden), scX))
                                    else
                                        log(string.format("  [PostAudit +1.5s OK] id=%s cls=%s slot='%s' dist=%.0f hidden=%s scale=%.2f",
                                            tostring(item.id), tostring(item.path:match("%.([^%.]+)$") or item.path),
                                            tostring(item.slotName), dist, tostring(hidden), scX))
                                    end
                                else
                                    log(string.format("  [PostAudit +1.5s INVALID] id=%s cls=%s slot='%s' (actor destroyed!)",
                                        tostring(item.id), tostring(item.path:match("%.([^%.]+)$") or item.path), tostring(item.slotName)))
                                end
                            end
                        end
                    end)
                end)
            end)
        end)
    end

    local processLayer
    processLayer = function(depth)
        if not isStillValidRun() then
            if opts.onCancel then pcall(opts.onCancel) end
            return
        end
        if depth > maxDepthFound then
            runFinalVerify()
            return
        end
        local list = layers[depth]
        if not list or #list == 0 then
            processLayer(depth + 1)
            return
        end

        if depth == 1 and animateTop then
            local stepD1
            stepD1 = function(i)
                if not isStillValidRun() then
                    if opts.onCancel then pcall(opts.onCancel) end
                    return
                end
                if i > #list then
                    ExecuteWithDelay(layerDelayMs, function() ExecuteInGameThread(function() processLayer(depth + 1) end) end)
                    return
                end
                spawnNode(list[i], true)
                ExecuteWithDelay(stepDelayMs, function() ExecuteInGameThread(function() stepD1(i + 1) end) end)
            end
            stepD1(1)
        else
            local stepChunk
            stepChunk = function(startIdx)
                if not isStillValidRun() then
                    if opts.onCancel then pcall(opts.onCancel) end
                    return
                end
                local endIdx = math.min(#list, startIdx + chunkSize - 1)
                for i = startIdx, endIdx do
                    spawnNode(list[i], false)
                end
                if endIdx >= #list then
                    ExecuteWithDelay(layerDelayMs, function() ExecuteInGameThread(function() processLayer(depth + 1) end) end)
                else
                    ExecuteWithDelay(chunkDelayMs, function() ExecuteInGameThread(function() stepChunk(endIdx + 1) end) end)
                end
            end
            stepChunk(1)
        end
    end

    ExecuteWithDelay(rootDelayMs, function() ExecuteInGameThread(function() processLayer(1) end) end)
    return rootActor
end

--------------------------------------------------------------------------------
-- 7. Built-In Library Self-Test (v1.1.0 + AstroSlotExt v2.0.0)
--------------------------------------------------------------------------------

function AstroCore.runSelfTest()
    local passed, failed = 0, 0
    local function check(name, ok, detail)
        if ok then
            passed = passed + 1
            log(string.format("[SelfTest] PASS: %s%s", name, detail and (" (" .. tostring(detail) .. ")") or ""))
        else
            failed = failed + 1
            log(string.format("[SelfTest] FAIL: %s%s", name, detail and (" (" .. tostring(detail) .. ")") or ""))
        end
    end

    log("================ AstroCore v" .. AstroCore.VERSION .. " SelfTest ================")
    local hasExt = AstroCore.hasNativeExt()
    check("AstroSlotExt native DLL loaded", hasExt, hasExt and ("v" .. tostring(AstroCore.getNativeVersion())) or "pure-Lua fallback")
    check("AstroSlotExt v2.0 native store available", AstroCore.hasNativeStore())

    if hasExt then
        local t0 = AstroSlotExt_now_ms()
        local t1 = AstroSlotExt_now_ms()
        check("64-bit QPC clock monotonic", type(t0) == "number" and type(t1) == "number" and t1 >= t0, string.format("%.3f -> %.3f ms", t0, t1))

        local lx, ly, lz = AstroSlotExt_world_to_local(65432.5, -41234.25, 58123.75, 27.5, -133.25, 61.75, 65610.1, -41010.8, 58305.4)
        local wx, wy, wz = AstroSlotExt_local_to_world(65432.5, -41234.25, 58123.75, 27.5, -133.25, 61.75, lx, ly, lz)
        local pErr = math.sqrt((wx - 65610.1)^2 + (wy + 41010.8)^2 + (wz - 58305.4)^2)
        check("3D pos round-trip (65k coords)", pErr < 0.05, string.format("err=%.5f uu", pErr))

        local rp, ry, rl = AstroSlotExt_world_rot_to_rel(45, 30, -15, 12, -80, 25)
        local cp, cy, cl = AstroSlotExt_rel_rot_to_world(45, 30, -15, rp, ry, rl)
        local x1, y1, z1 = AstroSlotExt_local_to_world(0, 0, 0, 12, -80, 25, 100, 50, 25)
        local x2, y2, z2 = AstroSlotExt_local_to_world(0, 0, 0, cp, cy, cl, 100, 50, 25)
        local rErr = math.sqrt((x1 - x2)^2 + (y1 - y2)^2 + (z1 - z2)^2)
        check("3D rot round-trip (45 deg slope)", rErr < 0.05, string.format("err=%.5f uu", rErr))

        local s0, sMid, s1 = AstroSlotExt_anim_pop_scale(0.0), AstroSlotExt_anim_pop_scale(0.65), AstroSlotExt_anim_pop_scale(1.0)
        check("Easing curves", math.abs(s0 - 0.12) < 0.01 and sMid > 1.0 and math.abs(s1 - 1.0) < 0.001)
        check("SEH null-pointer guard", AstroSlotExt_read_u8(0) == nil and AstroSlotExt_read_ptr(0) == nil and AstroSlotExt_read_tarray(0) == nil)
    end

    -- 6-layer-deep synthetic tree (7 levels: 0..6, 120 nodes, ~24 KB payload) + CRC32 native disk store round-trip!
    local deepNodes = {
        { id = "1", parentId = "0", slotName = "root", path = "/Game/Slots/Pads/Platform_Standard_T4x1_T3x2_P4.Platform_Standard_T4x1_T3x2_P4_C", meta = {} },
    }
    local nid = 1
    local prevLayerIds = { "1" }
    for layer = 1, 6 do
        local nextIds = {}
        local count = (layer < 6) and 2 or 24
        for _, pid in ipairs(prevLayerIds) do
            if #deepNodes > 120 then break end
            for k = 1, count do
                nid = nid + 1
                local idStr = tostring(nid)
                table.insert(deepNodes, {
                    id = idStr,
                    parentId = pid,
                    slotName = "Slot_" .. tostring(layer) .. "_" .. tostring(k),
                    path = (layer == 1 and k == 1)
                        and "/Game/Components_Medium/Solar_Medium.Solar_Medium_C"
                        or "/Game/Components_Small/Resource_Compound.Resource_Compound_C",
                    meta = { sidx = tostring(k), chg = "0.0000", lx = "12.50", ly = "-34.25", lz = "8.00", lp = "1.25", lyw = "90.00", lr = "-2.50" },
                })
                if #nextIds < 2 then table.insert(nextIds, idStr) end
            end
        end
        prevLayerIds = nextIds
    end

    local vOk = AstroCore.validateTree(deepNodes)
    check("6-layer tree validation (" .. tostring(#deepNodes) .. " nodes)", vOk)

    if AstroCore.hasNativeStore() then
        local tmpDir = os.getenv("TEMP") or os.getenv("TMP") or "."
        local testFile = tmpDir .. "\\astrocore_selftest_deep.asex"
        local sOk, crcHex, sBytes, sLines = AstroCore.saveTreeToFile(testFile, deepNodes, "selftest_deep")
        local loaded, rec, lBytes = AstroCore.loadTreeFromFile(testFile, "selftest_deep")
        AstroCore.deleteTreeFile(testFile, "selftest_deep")
        local matchOk = sOk and (#loaded == #deepNodes)
            and loaded[2].path == "/Game/Components_Medium/Solar_Medium.Solar_Medium_C"
            and loaded[#loaded].id == deepNodes[#deepNodes].id
            and sBytes == lBytes
        check("Native CRC32 atomic 6-layer store round-trip", matchOk,
            string.format("nodes=%d bytes=%d crc=%s bak=%s", #loaded, tonumber(sBytes or 0), tostring(crcHex), tostring(rec)))
    else
        local txt = AstroCore.serializeTree(deepNodes)
        local dec = AstroCore.deserializeTree(txt)
        check("Tree serialize/deserialize round-trip (6 layers)", #dec == #deepNodes and dec[2].path == "/Game/Components_Medium/Solar_Medium.Solar_Medium_C")
    end

    check("Save key sanitization", AstroCore.sanitizeSaveKey("My | Save = 1") == "My _ Save _ 1")
    check("Visual widget filter (keeps Worklight & Medium Solar)",
        AstroCore.isExcludedVisualClass("/Game/Components/Power_Bars/PowerBar_Ringed_2_Source.PowerBar_Ringed_2_Source_C")
        and (not AstroCore.isExcludedVisualClass("/Game/Components_Small/Worklight_Small.Worklight_Small_C"))
        and (not AstroCore.isExcludedVisualClass("/Game/Components_Medium/Solar_Medium.Solar_Medium_C")))

    log(string.format("================ AstroCore SelfTest DONE: %d PASSED, %d FAILED ================", passed, failed))
    AstroCore.showToast(string.format("AstroCore SelfTest: %d passed, %d failed", passed, failed), failed == 0 and nil or "play_sym_failed")
    return passed, failed
end

return AstroCore
