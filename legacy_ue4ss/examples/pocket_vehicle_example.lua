--[[
Example Mod: Pocket Vehicle (built with AstroCore + AstroSlotExt)
Press F8 while standing next to any Rover, Tractor, Buggy, or Hoverboard to store it
(along with every RTG, silo, canister, seat, drill, and battery mounted on it).
Press F8 again anywhere on any planet to redeploy it intact!

Drop into: ue4ss/Mods/PocketVehicle/Scripts/main.lua (with an empty enabled.txt)
Requires:  AstroCore v1.0.0 installed in ue4ss/Mods/
--]]

local AstroCore = require("AstroCore")

local storedVehicleText = nil
local isBusy = false

local function findNearestVehicle(pawn, maxDist)
    local okPL, pLoc = pcall(function() return pawn:K2_GetActorLocation() end)
    if not okPL or not pLoc then return nil end

    local best, bestDist = nil, maxDist or 600.0
    local all = FindAllOf("VehicleBase")
    if not all then return nil end

    for _, veh in ipairs(all) do
        if veh and veh:IsValid() then
            local okL, vLoc = pcall(function() return veh:K2_GetActorLocation() end)
            if okL and vLoc then
                local dx, dy, dz = vLoc.X - pLoc.X, vLoc.Y - pLoc.Y, vLoc.Z - pLoc.Z
                local dist = math.sqrt(dx * dx + dy * dy + dz * dz)
                if dist < bestDist then
                    best, bestDist = veh, dist
                end
            end
        end
    end
    return best
end

local function onTogglePocketVehicle()
    if isBusy or not AstroCore.isGameplayWorld() then return end
    local pawn = AstroCore.getPlayerPawn()
    if not pawn then return end

    if not storedVehicleText then
        local veh = findNearestVehicle(pawn, 650.0)
        if not veh then
            AstroCore.showToast("No vehicle nearby to store!", "play_sym_failed")
            return
        end

        local nodes, actorsBottomUp = AstroCore.captureTree(veh)
        if AstroCore.isPlayerSeatedOnTree(pawn, actorsBottomUp) then
            AstroCore.showToast("Exit the vehicle before storing it!", "play_sym_failed")
            return
        end

        storedVehicleText = AstroCore.serializeTree(nodes)
        AstroCore.destroyTreeCleanly(actorsBottomUp)
        AstroCore.showToast(string.format("Stored vehicle (+%d mounted items)!", math.max(0, #nodes - 1)))
    else
        local spawn = AstroCore.getPlanetarySpawnTransform(pawn, 420.0, 90.0)
        local world = AstroCore.getWorld()
        if not (spawn and world) then return end

        local nodes = AstroCore.deserializeTree(storedVehicleText)
        if #nodes == 0 then
            storedVehicleText = nil
            return
        end

        isBusy = true
        storedVehicleText = nil
        local root = AstroCore.restoreTree(world, nodes, spawn.loc, spawn.rot, {
            upVec = spawn.up,
            onComplete = function(_, count)
                isBusy = false
                AstroCore.showToast(string.format("Deployed vehicle (+%d items)!", count))
            end,
            onCancel = function()
                isBusy = false
            end,
        })
        if not root then
            isBusy = false
            AstroCore.showToast("Failed to spawn vehicle!", "play_sym_failed")
        end
    end
end

RegisterKeyBind(Key.F8, function()
    ExecuteInGameThread(onTogglePocketVehicle)
end)

AstroCore.log("PocketVehicle example ready! Press F8 near any vehicle to store/deploy.")
