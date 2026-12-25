// AstroSlotExt v2.0.0 (part of AstroCore) - Win64 UE4SS C++ Script Extender for Astroneer
// Cross-compiled on Linux with clang++ (x86_64-pc-windows-msvc) + xwin + lld-link against UE4SS.dll PE exports.
// Zero dependency on private UEPseudo headers; all raw memory primitives are SEH-guarded.
// Features:
//  - Unlimited-length native C++ snapshot/blob store (6+ layers deep, multi-MB, zero Lua line/buffer caps)
//  - IEEE CRC32 checksum verification + crash-safe atomic Win32 disk persistence (FlushFileBuffers + MoveFileExW + .bak recovery)
//  - Double-precision UE4 left-handed 3D planetary position & rotation transforms
//  - 64-bit monotonic QPC millisecond clock & smooth native easing curves
//  - SEH-guarded memory & UE4 TArray inspection primitives
// Automatically binds AstroSlotExt_* into EVERY UE4SS Lua mod so any mod can call them or use require("AstroCore").

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include <Mod/CppUserModBase.hpp>
#include <LuaMadeSimple/LuaMadeSimple.hpp>

namespace
{
    constexpr const char* EXT_VERSION = "2.0.0";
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
    }
} // namespace

class AstroSlotExtMod : public RC::CppUserModBase
{
  public:
    AstroSlotExtMod() : CppUserModBase()
    {
        ModName = STR("AstroSlotExt");
        ModVersion = STR("2.0.0");
        ModDescription = STR("Win64 C++ UE4SS Script Extender for Astroneer: unlimited-length CRC32 atomic storage, 3D planetary math, 64-bit QPC clock, easing curves, SEH memory primitives.");
        ModAuthors = STR("slimeking29");
        ModIntendedSDKVersion = STR("4.0.0");

        register_on_lua_start(&OnLuaStartSelf);
        register_on_lua_start(&OnLuaStartAny);
    }

    ~AstroSlotExtMod() override = default;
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
