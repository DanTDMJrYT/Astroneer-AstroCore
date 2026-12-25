--[[
AstroCore Loader Mod (UE4SS/Mods/AstroCore/Scripts/main.lua)
Loads alongside dlls/main.dll (AstroSlotExt v2.0.0) and exposes console command `astrocore_selftest`.
Other mods simply write: local AstroCore = require("AstroCore")
--]]

local AstroCore = require("AstroCore")

RegisterConsoleCommandHandler("astrocore_selftest", function(_, _, Ar)
    ExecuteInGameThread(function()
        AstroCore.runSelfTest()
    end)
    if Ar and Ar.Log then
        pcall(function() Ar:Log("[AstroCore] Running v" .. AstroCore.VERSION .. " SelfTest...") end)
    end
    return true
end)

if AstroCore.hasNativeExt() then
    AstroCore.log(string.format("Loaded AstroCore v%s (AstroSlotExt v%s active; nativeStore=%s). Use `require('AstroCore')` in any Lua mod!",
        AstroCore.VERSION, tostring(AstroCore.getNativeVersion()), tostring(AstroCore.hasNativeStore())))
else
    AstroCore.log(string.format("Loaded AstroCore v%s (pure-Lua fallback; AstroSlotExt dlls/main.dll not found).", AstroCore.VERSION))
end
