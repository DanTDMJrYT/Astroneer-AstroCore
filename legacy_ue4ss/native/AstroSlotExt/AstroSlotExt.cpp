// AstroSlotExt v3.2.0 (part of AstroCore v2.2.0) - Win64 UE4SS C++ Script Extender for Astroneer
// Cross-compiled on Linux with clang++ (x86_64-pc-windows-msvc) + xwin + lld-link against UE4SS.dll PE exports.
// Zero dependency on private UEPseudo headers; all raw memory primitives are SEH-guarded.
// Features:
//  - Masked AOB byte-pattern scanner (SEH-guarded across any loaded PE module's executable sections)
//  - Direct Shipping-safe UE4.27 IConsoleManager CVar read/write bridge (bypasses ExecuteConsoleCommand & ECVF_Cheat)
//  - Win32 Save-Load Accelerator: low-priority background OS page-cache pre-warming, loading-phase scheduler & 1ms timer boost, atomic INI tuning, save scanner & RAM telemetry
//  - Win32 filesystem toolkit: directory listing, atomic writes, append log, file delete, recursive mkdir
//  - Native UPrinterComponent::BuildBlueprintRows engine hook & FSlot tier range mutator
//  - Unlimited-length native C++ snapshot/blob store (6+ layers deep, multi-MB, zero Lua line/buffer caps)
//  - IEEE CRC32 checksum verification + crash-safe atomic Win32 disk persistence (FlushFileBuffers + MoveFileExW + .bak recovery)
//  - Double-precision UE4 left-handed 3D planetary position, rotation & vector math
//  - 64-bit monotonic QPC millisecond & microsecond clocks + smooth native easing curves
//  - SEH-guarded memory, byte-read & UE4 TArray inspection primitives
// Automatically binds 62 AstroSlotExt_* functions into EVERY UE4SS Lua mod so any mod can call them or use require("AstroCore").

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <memory>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include <Mod/CppUserModBase.hpp>
#include <LuaMadeSimple/LuaMadeSimple.hpp>

namespace
{
    constexpr const char* EXT_VERSION = "3.2.0";
    constexpr double PI  = 3.14159265358979323846;
    constexpr double D2R = PI / 180.0;
    constexpr double R2D = 180.0 / PI;

    struct Vec3d { double x, y, z; };

    // Exact UE4 left-handed Z-up FRotator(Pitch, Yaw, Roll) basis vectors (degrees).
    // Rotation matrix M = [fwd, right, up] satisfies v_world = M * v_local.
    static void BuildUE4Basis(double pitchDeg, double yawDeg, double rollDeg,
                              Vec3d& fwd, Vec3d& right, Vec3d& up) noexcept
    {
        const double p = pitchDeg * D2R;
        const double y = yawDeg * D2R;
        const double r = rollDeg * D2R;
        const double CP = std::cos(p), SP = std::sin(p);
        const double CY = std::cos(y), SY = std::sin(y);
        const double CR = std::cos(r), SR = std::sin(r);

        fwd   = { CP * CY,                   CP * SY,                  SP };
        right = { SR * SP * CY - CR * SY,    SR * SP * SY + CR * CY,  -SR * CP };
        up    = { -(CR * SP * CY + SR * SY), CY * SR - CR * SP * SY,   CR * CP };
    }

    // Extract UE4 FRotator(Pitch, Yaw, Roll) in degrees from orthonormal basis [fwd, right, up].
    static void ExtractUE4Rotator(const Vec3d& fwd, const Vec3d& right, const Vec3d& up,
                                  double& pitchDeg, double& yawDeg, double& rollDeg) noexcept
    {
        const double sinP = std::clamp(fwd.z, -1.0, 1.0);
        const double p = std::asin(sinP);
        const double cp = std::cos(p);
        double y = 0.0;
        double r = 0.0;
        if (std::fabs(cp) > 1e-6)
        {
            y = std::atan2(fwd.y, fwd.x);
            r = std::atan2(-right.z, up.z);
        }
        else
        {
            y = std::atan2(-right.x, right.y);
            r = 0.0;
        }
        pitchDeg = p * R2D;
        yawDeg   = y * R2D;
        rollDeg  = r * R2D;
    }

    static double Dot(const Vec3d& a, const Vec3d& b) noexcept
    {
        return a.x * b.x + a.y * b.y + a.z * b.z;
    }

    static double GetNowUs() noexcept
    {
        static LARGE_INTEGER freq = []() {
            LARGE_INTEGER f{};
            QueryPerformanceFrequency(&f);
            return f;
        }();
        static LARGE_INTEGER start = []() {
            LARGE_INTEGER s{};
            QueryPerformanceCounter(&s);
            return s;
        }();
        LARGE_INTEGER now{};
        QueryPerformanceCounter(&now);
        if (freq.QuadPart == 0) return 0.0;
        return (static_cast<double>(now.QuadPart - start.QuadPart) * 1000000.0) / static_cast<double>(freq.QuadPart);
    }

    static bool GetModuleBoundsByName(const std::string& modName, uint64_t& baseOut, uint64_t& sizeOut) noexcept
    {
        baseOut = 0;
        sizeOut = 0;
        HMODULE mod = nullptr;
        if (modName.empty())
        {
            mod = GetModuleHandleW(nullptr);
        }
        else
        {
            const std::wstring wmod(modName.begin(), modName.end());
            mod = GetModuleHandleW(wmod.c_str());
        }
        if (!mod) return false;
        __try
        {
            const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(mod);
            if (dos->e_magic != IMAGE_DOS_SIGNATURE) return false;
            const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(
                reinterpret_cast<const uint8_t*>(mod) + dos->e_lfanew);
            if (nt->Signature != IMAGE_NT_SIGNATURE) return false;
            baseOut = reinterpret_cast<uint64_t>(mod);
            sizeOut = static_cast<uint64_t>(nt->OptionalHeader.SizeOfImage);
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    // Parse IDA-style masked byte pattern (e.g. "48 8B 05 ?? ?? ?? ?? 48 85 C0")
    static bool ParseAobPattern(const std::string& pat, std::vector<uint8_t>& bytes, std::vector<uint8_t>& mask)
    {
        bytes.clear();
        mask.clear();
        size_t i = 0;
        const size_t n = pat.size();
        auto hexVal = [](char c) -> int {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return 10 + (c - 'a');
            if (c >= 'A' && c <= 'F') return 10 + (c - 'A');
            return -1;
        };
        while (i < n)
        {
            while (i < n && (pat[i] == ' ' || pat[i] == '\t' || pat[i] == ',')) ++i;
            if (i >= n) break;
            if (pat[i] == '?')
            {
                bytes.push_back(0);
                mask.push_back(0);
                ++i;
                if (i < n && pat[i] == '?') ++i;
            }
            else
            {
                if (i + 1 >= n) return false;
                const int hi = hexVal(pat[i]);
                const int lo = hexVal(pat[i + 1]);
                if (hi < 0 || lo < 0) return false;
                bytes.push_back(static_cast<uint8_t>((hi << 4) | lo));
                mask.push_back(1);
                i += 2;
            }
        }
        return !bytes.empty() && bytes.size() <= 256;
    }

    // SEH-guarded AOB scanner across executable sections of a loaded PE module
    static void ScanModuleAobSEH(const std::string& modName,
                                 const std::vector<uint8_t>& bytes,
                                 const std::vector<uint8_t>& mask,
                                 size_t maxHits,
                                 std::vector<uint64_t>& hitsOut) noexcept
    {
        hitsOut.clear();
        if (bytes.empty() || maxHits == 0) return;
        uint64_t modBase = 0, modSize = 0;
        if (!GetModuleBoundsByName(modName, modBase, modSize) || modBase == 0) return;

        // Find first non-wildcard byte for fast anchor skip
        size_t anchor = 0;
        while (anchor < mask.size() && mask[anchor] == 0) ++anchor;
        const size_t patLen = bytes.size();

        __try
        {
            const auto* basePtr = reinterpret_cast<const uint8_t*>(static_cast<uintptr_t>(modBase));
            const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(basePtr);
            const auto* nt  = reinterpret_cast<const IMAGE_NT_HEADERS*>(basePtr + dos->e_lfanew);
            const auto* sec = IMAGE_FIRST_SECTION(nt);
            const WORD numSec = nt->FileHeader.NumberOfSections;

            for (WORD s = 0; s < numSec && hitsOut.size() < maxHits; ++s)
            {
                const DWORD ch = sec[s].Characteristics;
                if ((ch & IMAGE_SCN_MEM_EXECUTE) == 0 && (ch & IMAGE_SCN_CNT_CODE) == 0) continue;
                const size_t secSize = std::min<size_t>(sec[s].Misc.VirtualSize, modSize - sec[s].VirtualAddress);
                if (secSize < patLen) continue;
                const uint8_t* start = basePtr + sec[s].VirtualAddress;
                const size_t limit = secSize - patLen;

                for (size_t off = 0; off <= limit; ++off)
                {
                    if (anchor < patLen && start[off + anchor] != bytes[anchor]) continue;
                    bool match = true;
                    for (size_t k = 0; k < patLen; ++k)
                    {
                        if (mask[k] && start[off + k] != bytes[k]) { match = false; break; }
                    }
                    if (match)
                    {
                        hitsOut.push_back(modBase + sec[s].VirtualAddress + off);
                        if (hitsOut.size() >= maxHits) break;
                    }
                }
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            // Keep any verified hits collected before fault
        }
    }

    static bool SafeReadBytesHex(uint64_t addr, size_t count, std::string& hexOut) noexcept
    {
        hexOut.clear();
        if (addr < 0x10000ULL || count == 0 || count > 512) return false;
        uint8_t buf[512]{};
        __try
        {
            const auto* p = reinterpret_cast<const volatile uint8_t*>(static_cast<uintptr_t>(addr));
            for (size_t i = 0; i < count; ++i) buf[i] = p[i];
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
        static const char HEX[] = "0123456789ABCDEF";
        hexOut.reserve(count * 3);
        for (size_t i = 0; i < count; ++i)
        {
            if (i > 0) hexOut.push_back(' ');
            hexOut.push_back(HEX[(buf[i] >> 4) & 0xF]);
            hexOut.push_back(HEX[buf[i] & 0xF]);
        }
        return true;
    }

    // High-resolution monotonic clock in milliseconds since DLL init (64-bit double).
    static double GetNowMs() noexcept
    {
        static LARGE_INTEGER freq = []() {
            LARGE_INTEGER f{};
            QueryPerformanceFrequency(&f);
            return f;
        }();
        static LARGE_INTEGER start = []() {
            LARGE_INTEGER s{};
            QueryPerformanceCounter(&s);
            return s;
        }();
        LARGE_INTEGER now{};
        QueryPerformanceCounter(&now);
        if (freq.QuadPart == 0) return 0.0;
        return (static_cast<double>(now.QuadPart - start.QuadPart) * 1000.0) / static_cast<double>(freq.QuadPart);
    }

    // SEH-guarded memory primitives: return false on access violation instead of crashing.
    template <typename T>
    static bool SafeRead(uint64_t addr, T& out) noexcept
    {
        if (addr < 0x10000ULL) return false;
        __try
        {
            out = *reinterpret_cast<const volatile T*>(static_cast<uintptr_t>(addr));
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    template <typename T>
    static bool SafeWrite(uint64_t addr, T val) noexcept
    {
        if (addr < 0x10000ULL) return false;
        __try
        {
            *reinterpret_cast<volatile T*>(static_cast<uintptr_t>(addr)) = val;
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    static void GetMainModuleBounds(uint64_t& baseOut, uint64_t& endOut) noexcept
    {
        static uint64_t cachedBase = 0;
        static uint64_t cachedEnd  = 0;
        static bool init = false;
        if (!init)
        {
            init = true;
            HMODULE mod = GetModuleHandleW(nullptr);
            if (mod)
            {
                const auto base = reinterpret_cast<uint64_t>(mod);
                const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(mod);
                if (dos->e_magic == IMAGE_DOS_SIGNATURE)
                {
                    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(
                        reinterpret_cast<const uint8_t*>(mod) + dos->e_lfanew);
                    if (nt->Signature == IMAGE_NT_SIGNATURE)
                    {
                        cachedBase = base;
                        cachedEnd  = base + static_cast<uint64_t>(nt->OptionalHeader.SizeOfImage);
                    }
                }
            }
        }
        baseOut = cachedBase;
        endOut  = cachedEnd;
    }

    // SEH-guarded FSlot tier range mutator: FSlot+0x14 is SlotTier (minimum accepted tier, 1..5; 5 = XXL)
    // and FSlot+0x1c is SlotTierCount (number of accepted tiers: [SlotTier, SlotTier + SlotTierCount)).
    // Setting (1, 4) on BackpackRail's ResourceSlot_C Printer Slot lets it accept T1-T4 holograms &
    // printed packages while preserving ResourceSlot_C's HitSphere, preview, and info tooltip!
    static bool SafeSetSlotTierRange(uint64_t fslotAddr, int32_t minTier, int32_t tierCount,
                                     int32_t& oldMin, int32_t& oldCount) noexcept
    {
        oldMin = -1;
        oldCount = -1;
        if (fslotAddr < 0x10000ULL) return false;
        if (minTier < 1 || minTier > 5 || tierCount < 1 || minTier + tierCount > 6) return false;
        if (!SafeRead<int32_t>(fslotAddr + 0x14ULL, oldMin)) return false;
        if (!SafeRead<int32_t>(fslotAddr + 0x1cULL, oldCount)) return false;
        if (oldMin < 1 || oldMin > 5 || oldCount < 1 || oldCount > 5) return false;
        if (!SafeWrite<int32_t>(fslotAddr + 0x14ULL, minTier)) return false;
        if (!SafeWrite<int32_t>(fslotAddr + 0x1cULL, tierCount)) return false;
        return true;
    }

    // Native engine extension: UPrinterComponent::SetBlueprints() omits rebuilding the internal
    // C++ BlueprintRows cache ([this+0x3a8]), which is only built once during BeginPlay via vtable+0x518.
    // This SEH-guarded helper validates vtable bounds inside Astro-Win64-Shipping.exe, optionally clears
    // DefaultBlueprintPrinterCatagory ([this+0x120]) so all recipes land in one flat row, and calls
    // UPrinterComponent::BuildBlueprintRows() (vtable+0x518) cleanly on the Game Thread.
    static bool SafeRebuildPrinterRows(uint64_t printerAddr, bool clearCategory,
                                       int32_t& rowsBefore, int32_t& rowsAfter) noexcept
    {
        rowsBefore = -1;
        rowsAfter  = -1;
        if (printerAddr < 0x10000ULL) return false;

        uint64_t exeBase = 0, exeEnd = 0;
        GetMainModuleBounds(exeBase, exeEnd);
        if (exeBase == 0 || exeEnd <= exeBase) return false;

        uint64_t vtable = 0, fnSetBp = 0, fnBuildRows = 0;
        if (!SafeRead<uint64_t>(printerAddr, vtable)) return false;
        if (vtable < exeBase || vtable >= exeEnd) return false;
        if (!SafeRead<uint64_t>(vtable + 0x490ULL, fnSetBp)) return false;
        if (!SafeRead<uint64_t>(vtable + 0x518ULL, fnBuildRows)) return false;
        if (fnSetBp < exeBase || fnSetBp >= exeEnd) return false;
        if (fnBuildRows < exeBase || fnBuildRows >= exeEnd) return false;

        SafeRead<int32_t>(printerAddr + 0x3b0ULL, rowsBefore);
        if (clearCategory)
        {
            SafeWrite<uint64_t>(printerAddr + 0x120ULL, 0ULL);
        }

        bool callOk = false;
        __try
        {
            using BuildRowsFn = void(__fastcall*)(void*);
            reinterpret_cast<BuildRowsFn>(static_cast<uintptr_t>(fnBuildRows))(
                reinterpret_cast<void*>(static_cast<uintptr_t>(printerAddr)));
            callOk = true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            callOk = false;
        }

        if (callOk)
        {
            SafeRead<int32_t>(printerAddr + 0x3b0ULL, rowsAfter);
        }
        return callOk;
    }

    static float EvalPopScale(float t) noexcept
    {
        if (t <= 0.0f) return 0.12f;
        if (t >= 1.0f) return 1.0f;
        constexpr float c1 = 1.70158f;
        constexpr float c3 = c1 + 1.0f;
        const float u = t - 1.0f;
        const float eased = 1.0f + c3 * u * u * u + c1 * u * u;
        const float s = 0.12f + (1.0f - 0.12f) * eased;
        return (s < 0.05f) ? 0.05f : s;
    }

    static float EvalEaseOutCubic(float t) noexcept
    {
        if (t <= 0.0f) return 0.0f;
        if (t >= 1.0f) return 1.0f;
        const float u = 1.0f - t;
        return 1.0f - u * u * u;
    }

    static float EvalEaseInOutCubic(float t) noexcept
    {
        if (t <= 0.0f) return 0.0f;
        if (t >= 1.0f) return 1.0f;
        if (t < 0.5f) return 4.0f * t * t * t;
        const float u = -2.0f * t + 2.0f;
        return 1.0f - (u * u * u) * 0.5f;
    }

    // Pop N numeric args safely from index 1 (LuaMadeSimple::get_number(1) calls lua_remove(L, 1)).
    static bool PopNumbers(const RC::LuaMadeSimple::Lua& l, double* out, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            if (!l.is_number(1)) return false;
            out[i] = l.get_number(1);
        }
        return true;
    }

    // Pop a Lua string argument safely from index 1 into an owned std::string.
    static bool PopString(const RC::LuaMadeSimple::Lua& l, std::string& out)
    {
        if (!l.is_string(1)) return false;
        const std::string_view sv = l.get_string(1);
        out.assign(sv.data(), sv.size());
        return true;
    }

    // =========================================================================
    // Native Unlimited-Length Persistent Store (CRC32 + Atomic Win32 Disk I/O)
    // =========================================================================

    static uint32_t ComputeCRC32(const uint8_t* data, size_t len) noexcept
    {
        static uint32_t table[256];
        static bool init = []() {
            for (uint32_t i = 0; i < 256; ++i)
            {
                uint32_t c = i;
                for (int j = 0; j < 8; ++j)
                {
                    c = (c & 1U) ? (0xEDB88320U ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return true;
        }();
        (void)init;

        uint32_t crc = 0xFFFFFFFFU;
        for (size_t i = 0; i < len; ++i)
        {
            crc = table[(crc ^ data[i]) & 0xFFU] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFU;
    }

    static std::string FormatCRC32Hex(uint32_t crc)
    {
        char buf[16]{};
        std::snprintf(buf, sizeof(buf), "%08X", crc);
        return std::string(buf);
    }

    static std::wstring Utf8ToWide(const std::string& utf8);
    static bool ReadAllBytesW(const std::wstring& path, std::string& out);
    static bool WriteAllBytesAtomicW(const std::wstring& path, const std::string& data);

    static std::wstring Utf8ToWideRaw(const std::string& utf8)
    {
        if (utf8.empty()) return {};
        int needed = MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
        if (needed <= 0) return {};
        std::wstring w(static_cast<size_t>(needed), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), w.data(), needed);
        return w;
    }

    static std::string WideToUtf8(const std::wstring& w)
    {
        if (w.empty()) return {};
        int needed = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
        if (needed <= 0) return {};
        std::string s(static_cast<size_t>(needed), '\0');
        WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), s.data(), needed, nullptr, nullptr);
        return s;
    }

    static std::string NormalizeSlashesUtf8(std::string p)
    {
        for (char& c : p) { if (c == '\\') c = '/'; }
        while (p.size() > 3 && p.back() == '/') p.pop_back();
        return p;
    }

    static std::string GetLocalAppDataUtf8()
    {
        wchar_t buf[32768];
        DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", buf, 32768);
        if (len == 0 || len >= 32768) return {};
        return NormalizeSlashesUtf8(WideToUtf8(std::wstring(buf, len)));
    }

    // =========================================================================
    // Direct UE4.27 IConsoleManager CVar Bridge (SEH-Guarded, Shipping-Safe)
    // Verified on Astro-Win64-Shipping.exe:
    //   IConsoleManager::Singleton = exeBase + 0x65A96C0
    //   FConsoleManager::FindConsoleObject(Name, bTrack) = vtable + 0xB8
    //   IConsoleObject::AsVariable()                     = vtable + 0x28
    //   IConsoleVariable::Set(const TCHAR*, SetByFlags)  = vtable + 0x80
    //   IConsoleVariable::GetInt()                       = vtable + 0x90
    //   IConsoleVariable::GetFloat()                     = vtable + 0x98
    // =========================================================================
    static constexpr uint64_t RVA_CONSOLE_MGR_SINGLETON = 0x65A96C0ULL;
    static constexpr uint32_t ECVF_SET_BY_CONSOLE       = 0x0A000000U;

    static void* LookupConsoleVariableSEH(const wchar_t* wname) noexcept
    {
        if (!wname || !*wname) return nullptr;
        uint64_t exeBase = 0, exeEnd = 0;
        GetMainModuleBounds(exeBase, exeEnd);
        if (exeBase == 0 || exeEnd <= exeBase) return nullptr;

        uint64_t mgr = 0, mgrVt = 0, fnFindObj = 0;
        if (!SafeRead<uint64_t>(exeBase + RVA_CONSOLE_MGR_SINGLETON, mgr) || mgr < 0x10000ULL) return nullptr;
        if (!SafeRead<uint64_t>(mgr, mgrVt) || mgrVt < exeBase || mgrVt >= exeEnd) return nullptr;
        if (!SafeRead<uint64_t>(mgrVt + 0xB8ULL, fnFindObj) || fnFindObj < exeBase || fnFindObj >= exeEnd) return nullptr;

        void* cvar = nullptr;
        __try
        {
            using FindObjFn = void* (__fastcall*)(void*, const wchar_t*, bool);
            void* obj = reinterpret_cast<FindObjFn>(static_cast<uintptr_t>(fnFindObj))(
                reinterpret_cast<void*>(static_cast<uintptr_t>(mgr)), wname, false);
            if (obj)
            {
                const uint64_t objVt = *reinterpret_cast<const uint64_t*>(obj);
                if (objVt >= exeBase && objVt < exeEnd)
                {
                    const uint64_t fnAsVar = *reinterpret_cast<const uint64_t*>(static_cast<uintptr_t>(objVt + 0x28ULL));
                    if (fnAsVar >= exeBase && fnAsVar < exeEnd)
                    {
                        using AsVarFn = void* (__fastcall*)(void*);
                        cvar = reinterpret_cast<AsVarFn>(static_cast<uintptr_t>(fnAsVar))(obj);
                    }
                }
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            cvar = nullptr;
        }
        return cvar;
    }

    static bool SafeGetCVarInt(const std::string& name, int32_t& outVal) noexcept
    {
        const std::wstring wname = Utf8ToWideRaw(name);
        void* cvar = LookupConsoleVariableSEH(wname.c_str());
        if (!cvar) return false;
        uint64_t exeBase = 0, exeEnd = 0;
        GetMainModuleBounds(exeBase, exeEnd);
        uint64_t vt = 0, fnGetInt = 0;
        if (!SafeRead<uint64_t>(reinterpret_cast<uint64_t>(cvar), vt) || vt < exeBase || vt >= exeEnd) return false;
        if (!SafeRead<uint64_t>(vt + 0x90ULL, fnGetInt) || fnGetInt < exeBase || fnGetInt >= exeEnd) return false;
        __try
        {
            using GetIntFn = int32_t(__fastcall*)(void*);
            outVal = reinterpret_cast<GetIntFn>(static_cast<uintptr_t>(fnGetInt))(cvar);
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    static bool SafeGetCVarFloat(const std::string& name, float& outVal) noexcept
    {
        const std::wstring wname = Utf8ToWideRaw(name);
        void* cvar = LookupConsoleVariableSEH(wname.c_str());
        if (!cvar) return false;
        uint64_t exeBase = 0, exeEnd = 0;
        GetMainModuleBounds(exeBase, exeEnd);
        uint64_t vt = 0, fnGetFloat = 0;
        if (!SafeRead<uint64_t>(reinterpret_cast<uint64_t>(cvar), vt) || vt < exeBase || vt >= exeEnd) return false;
        if (!SafeRead<uint64_t>(vt + 0x98ULL, fnGetFloat) || fnGetFloat < exeBase || fnGetFloat >= exeEnd) return false;
        __try
        {
            using GetFloatFn = float(__fastcall*)(void*);
            outVal = reinterpret_cast<GetFloatFn>(static_cast<uintptr_t>(fnGetFloat))(cvar);
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    static bool SafeSetCVar(const std::string& name, const std::string& valStr) noexcept
    {
        const std::wstring wname = Utf8ToWideRaw(name);
        const std::wstring wval  = Utf8ToWideRaw(valStr);
        void* cvar = LookupConsoleVariableSEH(wname.c_str());
        if (!cvar) return false;
        uint64_t exeBase = 0, exeEnd = 0;
        GetMainModuleBounds(exeBase, exeEnd);
        uint64_t vt = 0, fnSet = 0;
        if (!SafeRead<uint64_t>(reinterpret_cast<uint64_t>(cvar), vt) || vt < exeBase || vt >= exeEnd) return false;
        if (!SafeRead<uint64_t>(vt + 0x80ULL, fnSet) || fnSet < exeBase || fnSet >= exeEnd) return false;
        __try
        {
            using SetFn = void(__fastcall*)(void*, const wchar_t*, uint32_t);
            reinterpret_cast<SetFn>(static_cast<uintptr_t>(fnSet))(cvar, wval.c_str(), ECVF_SET_BY_CONSOLE);
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return false;
        }
    }

    // =========================================================================
    // Win32 FastLoad OS Engine (Priority/Timer Boost, Page-Cache Pre-Warm, INI)
    // =========================================================================
    using TimePeriodFn = UINT(WINAPI*)(UINT);
    struct ProcessMemoryCountersLite
    {
        DWORD  cb;
        DWORD  PageFaultCount;
        SIZE_T PeakWorkingSetSize;
        SIZE_T WorkingSetSize;
        SIZE_T QuotaPeakPagedPoolUsage;
        SIZE_T QuotaPagedPoolUsage;
        SIZE_T QuotaPeakNonPagedPoolUsage;
        SIZE_T QuotaNonPagedPoolUsage;
        SIZE_T PagefileUsage;
        SIZE_T PeakPagefileUsage;
    };
    using GetProcMemInfoFn = BOOL(WINAPI*)(HANDLE, ProcessMemoryCountersLite*, DWORD);

    static TimePeriodFn     g_timeBeginPeriod = nullptr;
    static TimePeriodFn     g_timeEndPeriod   = nullptr;
    static GetProcMemInfoFn g_getProcMemInfo  = nullptr;
    static std::once_flag   g_osApiInitFlag;

    static void InitOsApis() noexcept
    {
        std::call_once(g_osApiInitFlag, []() {
            HMODULE hWinmm = LoadLibraryA("winmm.dll");
            if (hWinmm)
            {
                g_timeBeginPeriod = reinterpret_cast<TimePeriodFn>(GetProcAddress(hWinmm, "timeBeginPeriod"));
                g_timeEndPeriod   = reinterpret_cast<TimePeriodFn>(GetProcAddress(hWinmm, "timeEndPeriod"));
            }
            HMODULE hKernel32 = GetModuleHandleA("kernel32.dll");
            if (hKernel32)
            {
                g_getProcMemInfo = reinterpret_cast<GetProcMemInfoFn>(GetProcAddress(hKernel32, "K32GetProcessMemoryInfo"));
            }
            if (!g_getProcMemInfo)
            {
                HMODULE hPsapi = LoadLibraryA("psapi.dll");
                if (hPsapi)
                {
                    g_getProcMemInfo = reinterpret_cast<GetProcMemInfoFn>(GetProcAddress(hPsapi, "GetProcessMemoryInfo"));
                }
            }
        });
    }

    static std::mutex g_boostMutex;
    static bool  g_boostActive        = false;
    static DWORD g_savedPriorityClass = NORMAL_PRIORITY_CLASS;
    static bool  g_timerBoosted       = false;

    static bool SetLoadBoost(bool enable) noexcept
    {
        InitOsApis();
        std::lock_guard<std::mutex> lock(g_boostMutex);
        HANDLE proc = GetCurrentProcess();
        if (enable)
        {
            if (g_boostActive) return true;
            DWORD cur = GetPriorityClass(proc);
            g_savedPriorityClass = (cur != 0) ? cur : NORMAL_PRIORITY_CLASS;
            if (g_savedPriorityClass == NORMAL_PRIORITY_CLASS || g_savedPriorityClass == BELOW_NORMAL_PRIORITY_CLASS)
            {
                SetPriorityClass(proc, ABOVE_NORMAL_PRIORITY_CLASS);
            }
            if (g_timeBeginPeriod && g_timeBeginPeriod(1) == 0)
            {
                g_timerBoosted = true;
            }
            g_boostActive = true;
            return true;
        }
        else
        {
            if (!g_boostActive) return false;
            SetPriorityClass(proc, g_savedPriorityClass);
            if (g_timerBoosted && g_timeEndPeriod)
            {
                g_timeEndPeriod(1);
                g_timerBoosted = false;
            }
            g_boostActive = false;
            return true;
        }
    }

    static std::mutex        g_prewarmMutex;
    static std::atomic<bool> g_prewarmRunning{false};
    static int               g_prewarmFiles     = 0;
    static uint64_t          g_prewarmBytes     = 0;
    static double            g_prewarmElapsedMs = 0.0;
    static volatile uint64_t g_prewarmSink      = 0;

    struct SaveFileRec
    {
        std::string saveName;
        std::string fileName;
        std::wstring fullPath;
        uint64_t sizeBytes = 0;
        uint64_t writeTime = 0;
    };

    static std::vector<SaveFileRec> ScanSaveDirectory(const std::string& dirUtf8)
    {
        std::vector<SaveFileRec> res;
        if (dirUtf8.empty()) return res;
        std::wstring wdir = Utf8ToWide(dirUtf8);
        while (!wdir.empty() && wdir.back() == L'\\') wdir.pop_back();
        const std::wstring pattern = wdir + L"\\*.savegame";

        WIN32_FIND_DATAW fd{};
        HANDLE hFind = FindFirstFileW(pattern.c_str(), &fd);
        if (hFind == INVALID_HANDLE_VALUE) return res;

        do
        {
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) continue;
            std::wstring fn(fd.cFileName);
            std::string fnUtf8 = WideToUtf8(fn);
            std::string base = fnUtf8;
            size_t dollar = base.find('$');
            if (dollar != std::string::npos) base = base.substr(0, dollar);
            if (base.size() > 9 && base.substr(base.size() - 9) == ".savegame")
                base = base.substr(0, base.size() - 9);

            SaveFileRec rec;
            rec.saveName = base;
            rec.fileName = fnUtf8;
            rec.fullPath = wdir + L"\\" + fn;
            rec.sizeBytes = (static_cast<uint64_t>(fd.nFileSizeHigh) << 32) | fd.nFileSizeLow;
            rec.writeTime = (static_cast<uint64_t>(fd.ftLastWriteTime.dwHighDateTime) << 32) | fd.ftLastWriteTime.dwLowDateTime;
            res.push_back(std::move(rec));
        } while (FindNextFileW(hFind, &fd));
        FindClose(hFind);

        std::sort(res.begin(), res.end(), [](const SaveFileRec& a, const SaveFileRec& b) {
            return a.writeTime > b.writeTime;
        });
        return res;
    }

    struct PrewarmJob { std::string saveDir; uint64_t maxBytes; };

    static DWORD WINAPI PrewarmThreadProc(LPVOID param)
    {
        std::unique_ptr<PrewarmJob> job(reinterpret_cast<PrewarmJob*>(param));
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_LOWEST);
        const double t0 = GetNowMs();
        auto files = ScanSaveDirectory(job->saveDir);

        std::vector<uint8_t> buf(2U * 1024U * 1024U);
        int warmedFiles = 0;
        uint64_t warmedBytes = 0;
        uint64_t accum = 0;

        for (const auto& f : files)
        {
            if (job->maxBytes > 0 && warmedBytes >= job->maxBytes) break;
            HANDLE h = CreateFileW(f.fullPath.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
            if (h == INVALID_HANDLE_VALUE) continue;
            bool readAny = false;
            while (true)
            {
                DWORD got = 0;
                if (!ReadFile(h, buf.data(), static_cast<DWORD>(buf.size()), &got, nullptr) || got == 0) break;
                readAny = true;
                warmedBytes += got;
                for (DWORD i = 0; i < got; i += 4096) accum += buf[i];
                if (job->maxBytes > 0 && warmedBytes >= job->maxBytes) break;
            }
            CloseHandle(h);
            if (readAny) warmedFiles++;
        }
        g_prewarmSink = accum;
        const double elapsed = GetNowMs() - t0;
        {
            std::lock_guard<std::mutex> lock(g_prewarmMutex);
            g_prewarmFiles = warmedFiles;
            g_prewarmBytes = warmedBytes;
            g_prewarmElapsedMs = elapsed;
        }
        g_prewarmRunning.store(false, std::memory_order_release);
        return 0;
    }

    static bool StartSavePrewarm(uint64_t maxMB)
    {
        bool expected = false;
        if (!g_prewarmRunning.compare_exchange_strong(expected, true, std::memory_order_acq_rel)) return false;
        std::string dir = GetLocalAppDataUtf8();
        if (dir.empty()) { g_prewarmRunning.store(false, std::memory_order_release); return false; }
        dir += "/Astro/Saved/SaveGames";
        auto* job = new PrewarmJob{ std::move(dir), maxMB * 1024ULL * 1024ULL };
        HANDLE th = CreateThread(nullptr, 0, PrewarmThreadProc, job, 0, nullptr);
        if (!th)
        {
            delete job;
            g_prewarmRunning.store(false, std::memory_order_release);
            return false;
        }
        CloseHandle(th);
        return true;
    }

    static bool PatchIniBlockAtomic(const std::string& pathUtf8,
                                    const std::string& beginMarker,
                                    const std::string& endMarker,
                                    const std::string& body,
                                    bool enable)
    {
        const std::wstring wpath = Utf8ToWide(pathUtf8);
        if (wpath.empty()) return false;
        std::string cur;
        ReadAllBytesW(wpath, cur);

        size_t pStart = cur.find(beginMarker);
        if (pStart != std::string::npos)
        {
            size_t pEnd = cur.find(endMarker, pStart);
            if (pEnd != std::string::npos)
            {
                pEnd += endMarker.size();
                while (pEnd < cur.size() && (cur[pEnd] == '\r' || cur[pEnd] == '\n')) pEnd++;
                cur.erase(pStart, pEnd - pStart);
            }
        }
        if (enable && !body.empty())
        {
            if (!cur.empty() && cur.back() != '\n') cur += "\r\n";
            cur += "\r\n" + beginMarker + "\r\n" + body + "\r\n" + endMarker + "\r\n";
        }
        return WriteAllBytesAtomicW(wpath, cur);
    }

    static std::wstring Utf8ToWide(const std::string& utf8)
    {
        if (utf8.empty()) return {};
        int needed = MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
        if (needed <= 0) return {};
        std::wstring w(static_cast<size_t>(needed), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), w.data(), needed);
        for (wchar_t& ch : w)
        {
            if (ch == L'/') ch = L'\\';
        }
        return w;
    }

    static bool CreateDirectoriesRecursiveW(const std::wstring& dirPath)
    {
        if (dirPath.empty()) return false;
        DWORD attr = GetFileAttributesW(dirPath.c_str());
        if (attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY))
        {
            return true;
        }
        std::wstring cur;
        cur.reserve(dirPath.size());
        size_t i = 0;
        // Skip drive prefix (e.g. "C:\") or UNC prefix ("\\")
        if (dirPath.size() >= 3 && dirPath[1] == L':' && dirPath[2] == L'\\')
        {
            cur = dirPath.substr(0, 3);
            i = 3;
        }
        else if (dirPath.size() >= 2 && dirPath[0] == L'\\' && dirPath[1] == L'\\')
        {
            cur = L"\\\\";
            i = 2;
        }
        while (i < dirPath.size())
        {
            size_t sep = dirPath.find(L'\\', i);
            if (sep == std::wstring::npos) sep = dirPath.size();
            if (sep > i)
            {
                if (!cur.empty() && cur.back() != L'\\') cur.push_back(L'\\');
                cur.append(dirPath, i, sep - i);
                DWORD a = GetFileAttributesW(cur.c_str());
                if (a == INVALID_FILE_ATTRIBUTES)
                {
                    if (!CreateDirectoryW(cur.c_str(), nullptr))
                    {
                        DWORD err = GetLastError();
                        if (err != ERROR_ALREADY_EXISTS) return false;
                    }
                }
            }
            i = sep + 1;
        }
        return true;
    }

    static void EnsureParentDirsW(const std::wstring& filePath)
    {
        size_t pos = filePath.find_last_of(L'\\');
        if (pos != std::wstring::npos && pos > 0)
        {
            CreateDirectoriesRecursiveW(filePath.substr(0, pos));
        }
    }

    static bool ReadAllBytesW(const std::wstring& path, std::string& out)
    {
        out.clear();
        HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                               nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (h == INVALID_HANDLE_VALUE) return false;

        LARGE_INTEGER sz{};
        if (!GetFileSizeEx(h, &sz) || sz.QuadPart < 0 || sz.QuadPart > 256LL * 1024LL * 1024LL)
        {
            CloseHandle(h);
            return false;
        }
        const size_t total = static_cast<size_t>(sz.QuadPart);
        out.resize(total);
        size_t offset = 0;
        while (offset < total)
        {
            const DWORD chunk = static_cast<DWORD>(std::min<size_t>(total - offset, 1U << 20));
            DWORD got = 0;
            if (!ReadFile(h, out.data() + offset, chunk, &got, nullptr) || got == 0)
            {
                CloseHandle(h);
                out.clear();
                return false;
            }
            offset += got;
        }
        CloseHandle(h);
        return true;
    }

    static bool WriteAllBytesAtomicW(const std::wstring& path, const std::string& bytes)
    {
        EnsureParentDirsW(path);
        const std::wstring tmpPath = path + L".tmp";
        const std::wstring bakPath = path + L".bak";

        HANDLE h = CreateFileW(tmpPath.c_str(), GENERIC_WRITE, 0,
                               nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (h == INVALID_HANDLE_VALUE) return false;

        size_t offset = 0;
        const size_t total = bytes.size();
        while (offset < total)
        {
            const DWORD chunk = static_cast<DWORD>(std::min<size_t>(total - offset, 1U << 20));
            DWORD written = 0;
            if (!WriteFile(h, bytes.data() + offset, chunk, &written, nullptr) || written != chunk)
            {
                CloseHandle(h);
                DeleteFileW(tmpPath.c_str());
                return false;
            }
            offset += written;
        }
        FlushFileBuffers(h);
        CloseHandle(h);

        // Preserve rolling backup of previous non-empty file before atomic swap
        WIN32_FILE_ATTRIBUTE_DATA fad{};
        if (GetFileAttributesExW(path.c_str(), GetFileExInfoStandard, &fad) &&
            (fad.nFileSizeHigh > 0 || fad.nFileSizeLow > 0))
        {
            CopyFileW(path.c_str(), bakPath.c_str(), FALSE);
        }

        if (!MoveFileExW(tmpPath.c_str(), path.c_str(),
                         MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
        {
            DeleteFileW(tmpPath.c_str());
            return false;
        }
        return true;
    }

    struct StoreEntry
    {
        std::vector<std::string> lines;
        size_t totalBytes = 0;
    };

    static std::mutex g_storeMutex;
    static std::unordered_map<std::string, StoreEntry> g_store;

    static void SplitLinesInto(const std::string& payload, std::vector<std::string>& outLines)
    {
        outLines.clear();
        size_t pos = 0;
        const size_t n = payload.size();
        while (pos < n)
        {
            size_t nl = payload.find('\n', pos);
            if (nl == std::string::npos) nl = n;
            size_t end = nl;
            if (end > pos && payload[end - 1] == '\r') --end;
            if (end > pos)
            {
                outLines.emplace_back(payload.data() + pos, end - pos);
            }
            pos = (nl < n) ? (nl + 1) : n;
        }
    }

    // Parse & verify ASEX2 checksummed snapshot (or legacy headerless text file).
    static bool ParseVerifiedBlob(const std::string& fileData, std::vector<std::string>& outLines, size_t& outPayloadBytes)
    {
        outLines.clear();
        outPayloadBytes = 0;
        if (fileData.empty()) return false;

        if (fileData.size() >= 6 && std::memcmp(fileData.data(), "ASEX2|", 6) == 0)
        {
            size_t nl = fileData.find('\n');
            if (nl == std::string::npos) return false;
            std::string header = fileData.substr(0, nl);
            if (!header.empty() && header.back() == '\r') header.pop_back();

            // ASEX2|<hex_crc32>|<byte_len>|<line_count>
            unsigned int expectedCrc = 0;
            unsigned long long expectedLen = 0;
            unsigned long long expectedLines = 0;
            if (sscanf_s(header.c_str(), "ASEX2|%X|%llu|%llu", &expectedCrc, &expectedLen, &expectedLines) < 2)
            {
                return false;
            }
            const size_t payloadOff = nl + 1;
            const size_t payloadLen = fileData.size() - payloadOff;
            if (static_cast<unsigned long long>(payloadLen) != expectedLen)
            {
                return false;
            }
            const uint32_t actualCrc = ComputeCRC32(
                reinterpret_cast<const uint8_t*>(fileData.data() + payloadOff), payloadLen);
            if (actualCrc != static_cast<uint32_t>(expectedCrc))
            {
                return false;
            }
            std::string payload(fileData.data() + payloadOff, payloadLen);
            SplitLinesInto(payload, outLines);
            if (expectedLines > 0 && outLines.size() != static_cast<size_t>(expectedLines))
            {
                return false;
            }
            outPayloadBytes = payloadLen;
            return true;
        }

        // Legacy plain-text format fallback (no header)
        SplitLinesInto(fileData, outLines);
        outPayloadBytes = fileData.size();
        return !outLines.empty();
    }

    static void RegisterLuaBindings(RC::LuaMadeSimple::Lua& lua)
    {
        // Meta & high-resolution clock
        lua.register_function("AstroSlotExt_version", [](const RC::LuaMadeSimple::Lua& l) -> int {
            l.set_string(EXT_VERSION);
            return 1;
        });

        lua.register_function("AstroSlotExt_now_ms", [](const RC::LuaMadeSimple::Lua& l) -> int {
            l.set_number(GetNowMs());
            return 1;
        });

        lua.register_function("AstroSlotExt_module_base", [](const RC::LuaMadeSimple::Lua& l) -> int {
            HMODULE mod = GetModuleHandleW(nullptr);
            l.set_integer(static_cast<int64_t>(reinterpret_cast<uintptr_t>(mod)));
            return 1;
        });

        // Smooth easing curves
        lua.register_function("AstroSlotExt_anim_pop_scale", [](const RC::LuaMadeSimple::Lua& l) -> int {
            const float t = l.is_number(1) ? l.get_float(1) : 1.0f;
            l.set_float(EvalPopScale(t));
            return 1;
        });

        lua.register_function("AstroSlotExt_ease_out_cubic", [](const RC::LuaMadeSimple::Lua& l) -> int {
            const float t = l.is_number(1) ? l.get_float(1) : 1.0f;
            l.set_float(EvalEaseOutCubic(t));
            return 1;
        });

        lua.register_function("AstroSlotExt_ease_in_out_cubic", [](const RC::LuaMadeSimple::Lua& l) -> int {
            const float t = l.is_number(1) ? l.get_float(1) : 1.0f;
            l.set_float(EvalEaseInOutCubic(t));
            return 1;
        });

        // SEH-guarded memory reads
        lua.register_function("AstroSlotExt_read_u8", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            uint8_t v = 0;
            if (!SafeRead<uint8_t>(static_cast<uint64_t>(l.get_integer(1)), v)) return 0;
            l.set_integer(static_cast<int64_t>(v));
            return 1;
        });

        lua.register_function("AstroSlotExt_read_i32", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            int32_t v = 0;
            if (!SafeRead<int32_t>(static_cast<uint64_t>(l.get_integer(1)), v)) return 0;
            l.set_integer(static_cast<int64_t>(v));
            return 1;
        });

        lua.register_function("AstroSlotExt_read_f32", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            float v = 0.0f;
            if (!SafeRead<float>(static_cast<uint64_t>(l.get_integer(1)), v)) return 0;
            l.set_float(v);
            return 1;
        });

        lua.register_function("AstroSlotExt_read_ptr", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            uint64_t v = 0;
            if (!SafeRead<uint64_t>(static_cast<uint64_t>(l.get_integer(1)), v)) return 0;
            l.set_integer(static_cast<int64_t>(v));
            return 1;
        });

        // SEH-guarded memory writes
        lua.register_function("AstroSlotExt_write_u8", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2)) { l.set_bool(false); return 1; }
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            const uint8_t val = static_cast<uint8_t>(l.get_integer(1));
            l.set_bool(SafeWrite<uint8_t>(addr, val));
            return 1;
        });

        lua.register_function("AstroSlotExt_write_i32", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2)) { l.set_bool(false); return 1; }
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            const int32_t val = static_cast<int32_t>(l.get_integer(1));
            l.set_bool(SafeWrite<int32_t>(addr, val));
            return 1;
        });

        lua.register_function("AstroSlotExt_write_f32", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_number(2)) { l.set_bool(false); return 1; }
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            const float val = l.get_float(1);
            l.set_bool(SafeWrite<float>(addr, val));
            return 1;
        });

        lua.register_function("AstroSlotExt_write_ptr", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2)) { l.set_bool(false); return 1; }
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            const uint64_t val = static_cast<uint64_t>(l.get_integer(1));
            l.set_bool(SafeWrite<uint64_t>(addr, val));
            return 1;
        });

        // UE4 TArray & struct inspection helpers
        lua.register_function("AstroSlotExt_read_tarray", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            uint64_t data = 0;
            int32_t num = 0;
            int32_t max = 0;
            if (!SafeRead<uint64_t>(addr, data) ||
                !SafeRead<int32_t>(addr + 8, num) ||
                !SafeRead<int32_t>(addr + 12, max))
            {
                return 0;
            }
            l.set_integer(static_cast<int64_t>(data));
            l.set_integer(static_cast<int64_t>(num));
            l.set_integer(static_cast<int64_t>(max));
            return 3;
        });

        lua.register_function("AstroSlotExt_hexdump", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2)) return 0;
            const uint64_t addr = static_cast<uint64_t>(l.get_integer(1));
            int64_t count = l.get_integer(1);
            if (count <= 0) count = 16;
            if (count > 256) count = 256;
            std::string out;
            out.reserve(static_cast<size_t>(count) * 3);
            char buf[4]{};
            for (int64_t i = 0; i < count; ++i)
            {
                uint8_t b = 0;
                if (!SafeRead<uint8_t>(addr + static_cast<uint64_t>(i), b))
                {
                    out += "?? ";
                }
                else
                {
                    std::snprintf(buf, sizeof(buf), "%02X ", b);
                    out += buf;
                }
            }
            l.set_string(out);
            return 1;
        });

        lua.register_function("AstroSlotExt_scan_tarrays", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1)) return 0;
            const uint64_t base = static_cast<uint64_t>(l.get_integer(1));
            int64_t maxBytes = l.is_integer(1) ? l.get_integer(1) : 0x400;
            if (maxBytes > 0x1000) maxBytes = 0x1000;
            std::string out;
            char buf[64]{};
            for (int64_t off = 0; off + 16 <= maxBytes; off += 8)
            {
                uint64_t data = 0;
                int32_t num = 0;
                int32_t max = 0;
                if (!SafeRead<uint64_t>(base + static_cast<uint64_t>(off), data) ||
                    !SafeRead<int32_t>(base + static_cast<uint64_t>(off) + 8, num) ||
                    !SafeRead<int32_t>(base + static_cast<uint64_t>(off) + 12, max))
                {
                    continue;
                }
                if (data >= 0x100000ULL && data < 0x00007FFFFFFFFFFFULL &&
                    (data & 7ULL) == 0 &&
                    num > 0 && num <= 128 && max >= num && max <= 512)
                {
                    uint64_t probe = 0;
                    if (SafeRead<uint64_t>(data, probe))
                    {
                        std::snprintf(buf, sizeof(buf), "0x%llX:%d/%d@0x%llX ",
                                      static_cast<unsigned long long>(off),
                                      num, max,
                                      static_cast<unsigned long long>(data));
                        out += buf;
                        if (out.size() > 700) break;
                    }
                }
            }
            l.set_string(out);
            return 1;
        });

        lua.register_function("AstroSlotExt_write_subslot_at", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2) || !l.is_integer(3)) { l.set_bool(false); return 1; }
            const uint64_t base = static_cast<uint64_t>(l.get_integer(1));
            const uint64_t off  = static_cast<uint64_t>(l.get_integer(1));
            const int32_t sub   = static_cast<int32_t>(l.get_integer(1));
            l.set_bool(SafeWrite<int32_t>(base + off, sub));
            return 1;
        });

        lua.register_function("AstroSlotExt_set_slot_tier_range", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1) || !l.is_integer(2) || !l.is_integer(3))
            {
                l.set_bool(false);
                l.set_integer(-1);
                l.set_integer(-1);
                return 3;
            }
            const uint64_t addr   = static_cast<uint64_t>(l.get_integer(1));
            const int32_t minTier = static_cast<int32_t>(l.get_integer(1));
            const int32_t count   = static_cast<int32_t>(l.get_integer(1));
            int32_t oldMin = -1, oldCount = -1;
            const bool ok = SafeSetSlotTierRange(addr, minTier, count, oldMin, oldCount);
            l.set_bool(ok);
            l.set_integer(static_cast<int64_t>(oldMin));
            l.set_integer(static_cast<int64_t>(oldCount));
            return 3;
        });

        lua.register_function("AstroSlotExt_rebuild_printer_rows", [](const RC::LuaMadeSimple::Lua& l) -> int {
            if (!l.is_integer(1))
            {
                l.set_bool(false);
                l.set_integer(-1);
                l.set_integer(-1);
                return 3;
            }
            const uint64_t printerAddr = static_cast<uint64_t>(l.get_integer(1));
            bool clearCategory = true;
            if (l.is_bool(1))
            {
                clearCategory = l.get_bool(1);
            }
            int32_t rowsBefore = -1, rowsAfter = -1;
            const bool ok = SafeRebuildPrinterRows(printerAddr, clearCategory, rowsBefore, rowsAfter);
            l.set_bool(ok);
            l.set_integer(static_cast<int64_t>(rowsBefore));
            l.set_integer(static_cast<int64_t>(rowsAfter));
            return 3;
        });

        // Double-precision UE4 3D planetary position & rotation transforms
        lua.register_function("AstroSlotExt_world_to_local", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[9]{};
            if (!PopNumbers(l, a, 9)) return 0;
            Vec3d fwd{}, right{}, up{};
            BuildUE4Basis(a[3], a[4], a[5], fwd, right, up);
            const Vec3d d{ a[6] - a[0], a[7] - a[1], a[8] - a[2] };
            l.set_number(Dot(d, fwd));
            l.set_number(Dot(d, right));
            l.set_number(Dot(d, up));
            return 3;
        });

        lua.register_function("AstroSlotExt_local_to_world", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[9]{};
            if (!PopNumbers(l, a, 9)) return 0;
            Vec3d fwd{}, right{}, up{};
            BuildUE4Basis(a[3], a[4], a[5], fwd, right, up);
            l.set_number(a[0] + fwd.x * a[6] + right.x * a[7] + up.x * a[8]);
            l.set_number(a[1] + fwd.y * a[6] + right.y * a[7] + up.y * a[8]);
            l.set_number(a[2] + fwd.z * a[6] + right.z * a[7] + up.z * a[8]);
            return 3;
        });

        lua.register_function("AstroSlotExt_world_rot_to_rel", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[6]{};
            if (!PopNumbers(l, a, 6)) return 0;
            Vec3d pf{}, pr{}, pu{}, cf{}, cr{}, cu{};
            BuildUE4Basis(a[0], a[1], a[2], pf, pr, pu);
            BuildUE4Basis(a[3], a[4], a[5], cf, cr, cu);
            const Vec3d rf{ Dot(pf, cf), Dot(pr, cf), Dot(pu, cf) };
            const Vec3d rr{ Dot(pf, cr), Dot(pr, cr), Dot(pu, cr) };
            const Vec3d ru{ Dot(pf, cu), Dot(pr, cu), Dot(pu, cu) };
            double rp = 0.0, ry = 0.0, rl = 0.0;
            ExtractUE4Rotator(rf, rr, ru, rp, ry, rl);
            l.set_number(rp);
            l.set_number(ry);
            l.set_number(rl);
            return 3;
        });

        lua.register_function("AstroSlotExt_rel_rot_to_world", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[6]{};
            if (!PopNumbers(l, a, 6)) return 0;
            Vec3d pf{}, pr{}, pu{}, rf{}, rr{}, ru{};
            BuildUE4Basis(a[0], a[1], a[2], pf, pr, pu);
            BuildUE4Basis(a[3], a[4], a[5], rf, rr, ru);
            auto mulCol = [&](const Vec3d& v) -> Vec3d {
                return {
                    pf.x * v.x + pr.x * v.y + pu.x * v.z,
                    pf.y * v.x + pr.y * v.y + pu.y * v.z,
                    pf.z * v.x + pr.z * v.y + pu.z * v.z,
                };
            };
            const Vec3d cf = mulCol(rf);
            const Vec3d cr = mulCol(rr);
            const Vec3d cu = mulCol(ru);
            double cp = 0.0, cy = 0.0, cl = 0.0;
            ExtractUE4Rotator(cf, cr, cu, cp, cy, cl);
            l.set_number(cp);
            l.set_number(cy);
            l.set_number(cl);
            return 3;
        });

        // =====================================================================
        // v2.0.0 Unlimited-Length Persistent Store & Atomic Win32 File Primitives
        // =====================================================================

        lua.register_function("AstroSlotExt_crc32", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string data;
            if (!PopString(l, data)) return 0;
            const uint32_t crc = ComputeCRC32(reinterpret_cast<const uint8_t*>(data.data()), data.size());
            l.set_string(FormatCRC32Hex(crc));
            return 1;
        });

        lua.register_function("AstroSlotExt_mkdir", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path;
            if (!PopString(l, path)) { l.set_bool(false); return 1; }
            l.set_bool(CreateDirectoriesRecursiveW(Utf8ToWide(path)));
            return 1;
        });

        lua.register_function("AstroSlotExt_file_exists", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path;
            if (!PopString(l, path)) { l.set_bool(false); l.set_integer(0); return 2; }
            WIN32_FILE_ATTRIBUTE_DATA fad{};
            if (GetFileAttributesExW(Utf8ToWide(path).c_str(), GetFileExInfoStandard, &fad) &&
                !(fad.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY))
            {
                const int64_t sz = (static_cast<int64_t>(fad.nFileSizeHigh) << 32) | static_cast<int64_t>(fad.nFileSizeLow);
                l.set_bool(true);
                l.set_integer(sz);
                return 2;
            }
            l.set_bool(false);
            l.set_integer(0);
            return 2;
        });

        lua.register_function("AstroSlotExt_atomic_write_file", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path, content;
            if (!PopString(l, path) || !PopString(l, content)) { l.set_bool(false); return 1; }
            l.set_bool(WriteAllBytesAtomicW(Utf8ToWide(path), content));
            return 1;
        });

        lua.register_function("AstroSlotExt_read_file", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path;
            if (!PopString(l, path)) return 0;
            const std::wstring wpath = Utf8ToWide(path);
            std::string bytes;
            if (!ReadAllBytesW(wpath, bytes) || bytes.empty())
            {
                if (!ReadAllBytesW(wpath + L".bak", bytes) || bytes.empty())
                {
                    return 0;
                }
            }
            l.set_string(bytes.data(), bytes.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_store_begin", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key;
            if (!PopString(l, key)) { l.set_bool(false); return 1; }
            std::lock_guard<std::mutex> lock(g_storeMutex);
            auto& entry = g_store[key];
            entry.lines.clear();
            entry.totalBytes = 0;
            l.set_bool(true);
            return 1;
        });

        lua.register_function("AstroSlotExt_store_append", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key, line;
            if (!PopString(l, key) || !PopString(l, line)) { l.set_bool(false); return 1; }
            // Strip trailing CR/LF so line framing stays 100% deterministic
            while (!line.empty() && (line.back() == '\n' || line.back() == '\r')) line.pop_back();
            std::lock_guard<std::mutex> lock(g_storeMutex);
            auto& entry = g_store[key];
            entry.totalBytes += line.size() + 1;
            entry.lines.push_back(std::move(line));
            l.set_bool(true);
            return 1;
        });

        lua.register_function("AstroSlotExt_store_commit", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key, path;
            if (!PopString(l, key) || !PopString(l, path))
            {
                l.set_bool(false);
                l.set_string("");
                l.set_integer(0);
                l.set_integer(0);
                return 4;
            }
            std::string payload;
            size_t lineCount = 0;
            {
                std::lock_guard<std::mutex> lock(g_storeMutex);
                auto it = g_store.find(key);
                if (it == g_store.end())
                {
                    l.set_bool(false);
                    l.set_string("");
                    l.set_integer(0);
                    l.set_integer(0);
                    return 4;
                }
                lineCount = it->second.lines.size();
                payload.reserve(it->second.totalBytes + 16);
                for (const auto& ln : it->second.lines)
                {
                    payload.append(ln);
                    payload.push_back('\n');
                }
            }
            const uint32_t crc = ComputeCRC32(reinterpret_cast<const uint8_t*>(payload.data()), payload.size());
            const std::string crcHex = FormatCRC32Hex(crc);
            char hdr[96]{};
            std::snprintf(hdr, sizeof(hdr), "ASEX2|%s|%llu|%llu\n",
                          crcHex.c_str(),
                          static_cast<unsigned long long>(payload.size()),
                          static_cast<unsigned long long>(lineCount));
            std::string full;
            full.reserve(std::strlen(hdr) + payload.size());
            full.append(hdr);
            full.append(payload);

            const bool ok = WriteAllBytesAtomicW(Utf8ToWide(path), full);
            l.set_bool(ok);
            l.set_string(crcHex);
            l.set_integer(static_cast<int64_t>(payload.size()));
            l.set_integer(static_cast<int64_t>(lineCount));
            return 4;
        });

        lua.register_function("AstroSlotExt_store_load", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key, path;
            if (!PopString(l, key) || !PopString(l, path))
            {
                l.set_bool(false);
                l.set_integer(0);
                l.set_integer(0);
                l.set_bool(false);
                return 4;
            }
            const std::wstring wpath = Utf8ToWide(path);
            std::vector<std::string> parsedLines;
            size_t payloadBytes = 0;
            bool recovered = false;

            std::string raw;
            bool ok = ReadAllBytesW(wpath, raw) && ParseVerifiedBlob(raw, parsedLines, payloadBytes);
            if (!ok)
            {
                if (ReadAllBytesW(wpath + L".bak", raw) && ParseVerifiedBlob(raw, parsedLines, payloadBytes))
                {
                    ok = true;
                    recovered = true;
                }
            }

            if (!ok)
            {
                l.set_bool(false);
                l.set_integer(0);
                l.set_integer(0);
                l.set_bool(false);
                return 4;
            }

            const size_t lineCount = parsedLines.size();
            {
                std::lock_guard<std::mutex> lock(g_storeMutex);
                auto& entry = g_store[key];
                entry.lines = std::move(parsedLines);
                entry.totalBytes = payloadBytes;
            }
            l.set_bool(true);
            l.set_integer(static_cast<int64_t>(lineCount));
            l.set_integer(static_cast<int64_t>(payloadBytes));
            l.set_bool(recovered);
            return 4;
        });

        lua.register_function("AstroSlotExt_store_line_count", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key;
            if (!PopString(l, key)) { l.set_integer(0); return 1; }
            std::lock_guard<std::mutex> lock(g_storeMutex);
            auto it = g_store.find(key);
            l.set_integer(it == g_store.end() ? 0 : static_cast<int64_t>(it->second.lines.size()));
            return 1;
        });

        lua.register_function("AstroSlotExt_store_get_line", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key;
            if (!PopString(l, key) || !l.is_integer(1)) return 0;
            const int64_t idx1 = l.get_integer(1);
            if (idx1 < 1) return 0;
            std::string lineCopy;
            {
                std::lock_guard<std::mutex> lock(g_storeMutex);
                auto it = g_store.find(key);
                if (it == g_store.end() || static_cast<size_t>(idx1) > it->second.lines.size()) return 0;
                lineCopy = it->second.lines[static_cast<size_t>(idx1 - 1)];
            }
            l.set_string(lineCopy.data(), lineCopy.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_store_clear", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key;
            if (!PopString(l, key)) { l.set_bool(false); return 1; }
            std::lock_guard<std::mutex> lock(g_storeMutex);
            g_store.erase(key);
            l.set_bool(true);
            return 1;
        });

        lua.register_function("AstroSlotExt_store_delete", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string key, path;
            if (!PopString(l, key)) { l.set_bool(false); return 1; }
            const bool hasPath = PopString(l, path);
            {
                std::lock_guard<std::mutex> lock(g_storeMutex);
                g_store.erase(key);
            }
            if (hasPath && !path.empty())
            {
                const std::wstring wpath = Utf8ToWide(path);
                // Keep a single rolling .last_deployed.bak safety copy in case of crash right after deploy
                WIN32_FILE_ATTRIBUTE_DATA fad{};
                if (GetFileAttributesExW(wpath.c_str(), GetFileExInfoStandard, &fad) &&
                    (fad.nFileSizeHigh > 0 || fad.nFileSizeLow > 0))
                {
                    CopyFileW(wpath.c_str(), (wpath + L".last_deployed.bak").c_str(), FALSE);
                }
                DeleteFileW(wpath.c_str());
                DeleteFileW((wpath + L".bak").c_str());
                DeleteFileW((wpath + L".tmp").c_str());
            }
            l.set_bool(true);
            return 1;
        });

        // ---------------------------------------------------------------------
        // Direct Native UE4.27 IConsoleManager CVar Bridge & FastLoad OS Engine
        // ---------------------------------------------------------------------
        lua.register_function("AstroSlotExt_cvar_available", [](const RC::LuaMadeSimple::Lua& l) -> int {
            l.set_bool(LookupConsoleVariableSEH(L"s.AsyncLoadingTimeLimit") != nullptr);
            return 1;
        });

        lua.register_function("AstroSlotExt_cvar_exists", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string name;
            if (!PopString(l, name)) { l.set_bool(false); return 1; }
            const std::wstring w = Utf8ToWideRaw(name);
            l.set_bool(LookupConsoleVariableSEH(w.c_str()) != nullptr);
            return 1;
        });

        lua.register_function("AstroSlotExt_cvar_get_int", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string name;
            int32_t v = 0;
            if (!PopString(l, name) || !SafeGetCVarInt(name, v)) return 0;
            l.set_integer(static_cast<int64_t>(v));
            return 1;
        });

        lua.register_function("AstroSlotExt_cvar_get_float", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string name;
            float v = 0.0f;
            if (!PopString(l, name) || !SafeGetCVarFloat(name, v)) return 0;
            l.set_number(static_cast<double>(v));
            return 1;
        });

        lua.register_function("AstroSlotExt_cvar_set", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string name, val;
            if (!PopString(l, name)) { l.set_bool(false); return 1; }
            if (l.is_string(1))
            {
                const auto sv = l.get_string(1);
                val.assign(sv.data(), sv.size());
            }
            else if (l.is_number(1))
            {
                char buf[64]{};
                std::snprintf(buf, sizeof(buf), "%.6g", l.get_number(1));
                val = buf;
            }
            else if (l.is_bool(1))
            {
                val = l.get_bool(1) ? "1" : "0";
            }
            else
            {
                l.set_bool(false);
                return 1;
            }
            l.set_bool(SafeSetCVar(name, val));
            return 1;
        });

        lua.register_function("AstroSlotExt_set_load_boost", [](const RC::LuaMadeSimple::Lua& l) -> int {
            bool enable = false;
            if (l.is_bool(1)) enable = l.get_bool(1);
            else if (l.is_number(1)) enable = (l.get_number(1) != 0.0);
            l.set_bool(SetLoadBoost(enable));
            return 1;
        });

        lua.register_function("AstroSlotExt_prewarm_saves", [](const RC::LuaMadeSimple::Lua& l) -> int {
            uint64_t maxMB = 256;
            if (l.is_number(1))
            {
                const double n = l.get_number(1);
                if (n >= 0.0) maxMB = static_cast<uint64_t>(n);
            }
            l.set_bool(StartSavePrewarm(maxMB));
            return 1;
        });

        lua.register_function("AstroSlotExt_prewarm_status", [](const RC::LuaMadeSimple::Lua& l) -> int {
            const bool running = g_prewarmRunning.load(std::memory_order_acquire);
            int files = 0;
            uint64_t bytes = 0;
            double ms = 0.0;
            {
                std::lock_guard<std::mutex> lock(g_prewarmMutex);
                files = g_prewarmFiles;
                bytes = g_prewarmBytes;
                ms = g_prewarmElapsedMs;
            }
            l.set_bool(running);
            l.set_integer(static_cast<int64_t>(files));
            l.set_number(static_cast<double>(bytes));
            l.set_number(ms);
            return 4;
        });

        lua.register_function("AstroSlotExt_get_save_dir", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string p = GetLocalAppDataUtf8();
            if (!p.empty()) p += "/Astro/Saved/SaveGames";
            l.set_string(p.data(), p.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_get_config_dir", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string p = GetLocalAppDataUtf8();
            if (!p.empty()) p += "/Astro/Saved/Config/WindowsNoEditor";
            l.set_string(p.data(), p.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_get_cpu_count", [](const RC::LuaMadeSimple::Lua& l) -> int {
            SYSTEM_INFO si{};
            GetSystemInfo(&si);
            l.set_integer(static_cast<int64_t>(si.dwNumberOfProcessors > 0 ? si.dwNumberOfProcessors : 4));
            return 1;
        });

        lua.register_function("AstroSlotExt_get_memory_mb", [](const RC::LuaMadeSimple::Lua& l) -> int {
            InitOsApis();
            double wsMB = 0.0, privMB = 0.0;
            if (g_getProcMemInfo)
            {
                ProcessMemoryCountersLite pmc{};
                pmc.cb = sizeof(pmc);
                if (g_getProcMemInfo(GetCurrentProcess(), &pmc, sizeof(pmc)))
                {
                    wsMB = static_cast<double>(pmc.WorkingSetSize) / (1024.0 * 1024.0);
                    privMB = static_cast<double>(pmc.PagefileUsage) / (1024.0 * 1024.0);
                }
            }
            l.set_number(wsMB);
            l.set_number(privMB);
            return 2;
        });

        lua.register_function("AstroSlotExt_scan_saves", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string dir;
            if (!PopString(l, dir) || dir.empty())
            {
                dir = GetLocalAppDataUtf8();
                if (!dir.empty()) dir += "/Astro/Saved/SaveGames";
            }
            auto files = ScanSaveDirectory(dir);
            std::string out;
            for (const auto& f : files)
            {
                char line[512]{};
                std::snprintf(line, sizeof(line), "%s|%s|%llu\n",
                              f.saveName.c_str(), f.fileName.c_str(),
                              static_cast<unsigned long long>(f.sizeBytes));
                out += line;
            }
            l.set_string(out.data(), out.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_patch_ini_block", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path, mBegin, mEnd, body;
            if (!PopString(l, path) || !PopString(l, mBegin) || !PopString(l, mEnd) || !PopString(l, body))
            {
                l.set_bool(false);
                return 1;
            }
            bool enable = true;
            if (l.is_bool(1)) enable = l.get_bool(1);
            else if (l.is_number(1)) enable = (l.get_number(1) != 0.0);
            l.set_bool(PatchIniBlockAtomic(path, mBegin, mEnd, body, enable));
            return 1;
        });

        // ---------------------------------------------------------------------
        // v3.0.0 Modder SDK Native Primitives (AOB Scanner, Win32 FS, 3D Vec, us Clock)
        // ---------------------------------------------------------------------
        lua.register_function("AstroSlotExt_now_us", [](const RC::LuaMadeSimple::Lua& l) -> int {
            l.set_number(GetNowUs());
            return 1;
        });

        lua.register_function("AstroSlotExt_get_module_info", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string modName;
            PopString(l, modName); // optional: empty -> main game exe
            uint64_t base = 0, sz = 0;
            if (!GetModuleBoundsByName(modName, base, sz)) return 0;
            l.set_integer(static_cast<int64_t>(base));
            l.set_integer(static_cast<int64_t>(sz));
            return 2;
        });

        lua.register_function("AstroSlotExt_aob_scan", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string pat, modName;
            if (!PopString(l, pat)) return 0;
            PopString(l, modName);
            std::vector<uint8_t> bytes, mask;
            if (!ParseAobPattern(pat, bytes, mask)) return 0;
            std::vector<uint64_t> hits;
            ScanModuleAobSEH(modName, bytes, mask, 1, hits);
            if (hits.empty()) return 0;
            l.set_integer(static_cast<int64_t>(hits[0]));
            return 1;
        });

        lua.register_function("AstroSlotExt_aob_scan_all", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string pat, modName;
            if (!PopString(l, pat)) { l.set_string(""); return 1; }
            if (l.is_string(1)) PopString(l, modName);
            size_t maxHits = 32;
            if (l.is_number(1))
            {
                const double n = l.get_number(1);
                if (n >= 1.0 && n <= 256.0) maxHits = static_cast<size_t>(n);
            }
            std::vector<uint8_t> bytes, mask;
            if (!ParseAobPattern(pat, bytes, mask)) { l.set_string(""); return 1; }
            std::vector<uint64_t> hits;
            ScanModuleAobSEH(modName, bytes, mask, maxHits, hits);
            std::string out;
            for (uint64_t h : hits)
            {
                char buf[32]{};
                std::snprintf(buf, sizeof(buf), "0x%llX\n", static_cast<unsigned long long>(h));
                out += buf;
            }
            l.set_string(out.data(), out.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_read_bytes", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[2]{};
            if (!PopNumbers(l, a, 2)) return 0;
            const uint64_t addr = static_cast<uint64_t>(a[0]);
            const size_t cnt = (a[1] >= 1.0 && a[1] <= 512.0) ? static_cast<size_t>(a[1]) : 0;
            std::string hex;
            if (!SafeReadBytesHex(addr, cnt, hex)) return 0;
            l.set_string(hex.data(), hex.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_list_dir", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string dir, pattern;
            if (!PopString(l, dir) || dir.empty()) { l.set_string(""); return 1; }
            if (!PopString(l, pattern) || pattern.empty()) pattern = "*";
            std::wstring wdir = Utf8ToWide(dir);
            while (!wdir.empty() && wdir.back() == L'\\') wdir.pop_back();
            const std::wstring wpat = wdir + L"\\" + Utf8ToWideRaw(pattern);

            WIN32_FIND_DATAW fd{};
            HANDLE hFind = FindFirstFileW(wpat.c_str(), &fd);
            if (hFind == INVALID_HANDLE_VALUE) { l.set_string(""); return 1; }

            std::string out;
            do
            {
                std::wstring fn(fd.cFileName);
                if (fn == L"." || fn == L"..") continue;
                const bool isDir = (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
                const uint64_t sz = isDir ? 0ULL : ((static_cast<uint64_t>(fd.nFileSizeHigh) << 32) | fd.nFileSizeLow);
                const std::string fnUtf8 = WideToUtf8(fn);
                char tail[48]{};
                std::snprintf(tail, sizeof(tail), "|%d|%llu\n", isDir ? 1 : 0, static_cast<unsigned long long>(sz));
                out += fnUtf8;
                out += tail;
            } while (FindNextFileW(hFind, &fd));
            FindClose(hFind);
            l.set_string(out.data(), out.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_append_file", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path, text;
            if (!PopString(l, path) || !PopString(l, text)) { l.set_bool(false); return 1; }
            const std::wstring wpath = Utf8ToWide(path);
            if (wpath.empty()) { l.set_bool(false); return 1; }
            EnsureParentDirsW(wpath);
            HANDLE h = CreateFileW(wpath.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            if (h == INVALID_HANDLE_VALUE) { l.set_bool(false); return 1; }
            DWORD written = 0;
            const BOOL ok = text.empty() ? TRUE : WriteFile(h, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
            CloseHandle(h);
            l.set_bool(ok == TRUE && written == text.size());
            return 1;
        });

        lua.register_function("AstroSlotExt_delete_file", [](const RC::LuaMadeSimple::Lua& l) -> int {
            std::string path;
            if (!PopString(l, path) || path.empty()) { l.set_bool(false); return 1; }
            l.set_bool(DeleteFileW(Utf8ToWide(path).c_str()) == TRUE);
            return 1;
        });

        lua.register_function("AstroSlotExt_dist3d", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[6]{};
            if (!PopNumbers(l, a, 6)) return 0;
            const double dx = a[3] - a[0], dy = a[4] - a[1], dz = a[5] - a[2];
            l.set_number(std::sqrt(dx * dx + dy * dy + dz * dz));
            return 1;
        });

        lua.register_function("AstroSlotExt_vec_normalize", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[3]{};
            if (!PopNumbers(l, a, 3)) return 0;
            const double len = std::sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            if (len < 1e-12)
            {
                l.set_number(0.0); l.set_number(0.0); l.set_number(0.0); l.set_number(0.0);
                return 4;
            }
            l.set_number(a[0] / len);
            l.set_number(a[1] / len);
            l.set_number(a[2] / len);
            l.set_number(len);
            return 4;
        });

        lua.register_function("AstroSlotExt_angle_between", [](const RC::LuaMadeSimple::Lua& l) -> int {
            double a[6]{};
            if (!PopNumbers(l, a, 6)) return 0;
            const double l1 = std::sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            const double l2 = std::sqrt(a[3] * a[3] + a[4] * a[4] + a[5] * a[5]);
            if (l1 < 1e-12 || l2 < 1e-12) { l.set_number(0.0); return 1; }
            const double c = std::clamp((a[0] * a[3] + a[1] * a[4] + a[2] * a[5]) / (l1 * l2), -1.0, 1.0);
            l.set_number(std::acos(c) * R2D);
            return 1;
        });
    }

    // Mod loaders unpack a .pak's UE4SS files to their own folder (AstroModLoader Classic: Saved/Paks/UE4SS/AstroCore), but UE4SS
    // only searches its main Mods/shared folder for libraries. In that layout AstroCore.lua sits next to our main.lua, and this
    // returns its path (UTF-8, forward slashes). Empty in the manual layout, where require() finds Mods/shared by itself.
    static const std::string& BundledLibraryPath()
    {
        static const std::string path = [] {
            HMODULE self = nullptr;
            if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                    reinterpret_cast<LPCWSTR>(&BundledLibraryPath), &self)) return std::string();
            std::wstring file(32768, L'\0');
            const DWORD len = GetModuleFileNameW(self, file.data(), static_cast<DWORD>(file.size()));
            if (len == 0 || len >= file.size()) return std::string();
            file.resize(len);
            for (int up = 0; up < 2; ++up) // <mod>/dlls/main.dll -> <mod>
            {
                const size_t slash = file.find_last_of(L"\\/");
                if (slash == std::wstring::npos) return std::string();
                file.resize(slash);
            }
            file += L"\\Scripts\\AstroCore.lua";
            if (GetFileAttributesW(file.c_str()) == INVALID_FILE_ATTRIBUTES) return std::string();
            return NormalizeSlashesUtf8(WideToUtf8(file));
        }();
        return path;
    }

    // Makes require("AstroCore") work in every mod. Read natively, because Lua's io cannot open paths with non-ASCII user names.
    static void RegisterBundledLibrary(RC::LuaMadeSimple::Lua& lua)
    {
        const std::string& path = BundledLibraryPath();
        if (path.empty()) return;
        try
        {
            lua.execute_string(std::string_view("local path, read = [==[" + path + R"lua(]==], AstroSlotExt_read_file
package.preload["AstroCore"] = package.preload["AstroCore"] or function(...)
    local source = read(path)
    if not source then error("cannot read " .. path) end
    return assert(load(source, "@" .. path))(...)
end)lua"));
        }
        catch (...)
        {
        }
    }

    static void OnLuaStartSelf(RC::CppUserModBase*,
                               RC::LuaMadeSimple::Lua& lua,
                               RC::LuaMadeSimple::Lua& /*main_lua*/,
                               RC::LuaMadeSimple::Lua& /*async_lua*/,
                               RC::LuaMadeSimple::Lua* /*hook_lua*/)
    {
        RegisterLuaBindings(lua);
    }

    // Bind into EVERY starting UE4SS Lua mod so any mod using require("AstroCore") gets native acceleration!
    static void OnLuaStartAny(RC::CppUserModBase*,
                              RC::CStringView /*mod_name*/,
                              RC::LuaMadeSimple::Lua& lua,
                              RC::LuaMadeSimple::Lua& /*main_lua*/,
                              RC::LuaMadeSimple::Lua& /*async_lua*/,
                              RC::LuaMadeSimple::Lua* /*hook_lua*/)
    {
        RegisterLuaBindings(lua);
        RegisterBundledLibrary(lua);
    }
} // namespace

class AstroSlotExtMod : public RC::CppUserModBase
{
  public:
    AstroSlotExtMod() : CppUserModBase()
    {
        ModName = STR("AstroSlotExt");
        ModVersion = STR("3.2.0");
        ModDescription = STR("Win64 C++ UE4SS Script Extender for Astroneer: AOB scanner, Shipping-safe IConsoleManager CVar bridge, Win32 Save-Load Accelerator, filesystem toolkit, unlimited CRC32 atomic storage, 3D planetary math, QPC clocks, SEH memory primitives.");
        ModAuthors = STR("slimeking29");
        ModIntendedSDKVersion = STR("4.0.0");

        register_on_lua_start(&OnLuaStartSelf);
        register_on_lua_start(&OnLuaStartAny);
    }

    ~AstroSlotExtMod() override
    {
        SetLoadBoost(false);
    }
};

#define ASTRO_SLOT_EXT_API __declspec(dllexport)

extern "C"
{
    ASTRO_SLOT_EXT_API RC::CppUserModBase* start_mod()
    {
        return new AstroSlotExtMod();
    }

    ASTRO_SLOT_EXT_API void uninstall_mod(RC::CppUserModBase* mod)
    {
        delete mod;
    }
}
