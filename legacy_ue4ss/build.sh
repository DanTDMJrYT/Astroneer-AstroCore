#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VERSION="2.2.0"
EXT_VERSION="3.2.0"
RELEASE_DIR="$ROOT_DIR/release"
ZIP_PATH="$RELEASE_DIR/AstroCore-v${VERSION}.zip"
EXT_ZIP_PATH="$RELEASE_DIR/AstroSlotExt-v${EXT_VERSION}.zip"

echo "=== [1/4] Building AstroSlotExt Win64 C++ DLL ==="
bash "$ROOT_DIR/native/AstroSlotExt/build_ext.sh"

echo ""
echo "=== [2/4] Running Static Audit (Lua + C++ Binding Parity + PE Exports) ==="
python3 - "$ROOT_DIR" <<'PYEOF'
import os
import re
import struct
import sys

root = sys.argv[1]
lua_files = [
    os.path.join(root, "staging/UE4SS/shared/AstroCore/AstroCore.lua"),
    os.path.join(root, "staging/UE4SS/AstroCore/Scripts/main.lua"),
    os.path.join(root, "examples/pocket_vehicle_example.lua"),
    os.path.join(root, "examples/starter_mod_v2_example.lua"),
]
cpp_file = os.path.join(root, "native/AstroSlotExt/AstroSlotExt.cpp")
dll_file = os.path.join(root, "staging/UE4SS/AstroCore/dlls/main.dll")

# 1. Extract exported AstroSlotExt_* names from C++ and check LuaMadeSimple popping bugs
with open(cpp_file, "r", encoding="utf-8") as f:
    cpp_src = f.read()

cpp_exports = set(re.findall(r'register_function\s*\(\s*"(AstroSlotExt_[A-Za-z0-9_]+)"', cpp_src))
assert len(cpp_exports) >= 20, f"Expected >=20 C++ exports, got {len(cpp_exports)}"

# Detect invalid get_number/get_float/get_integer(N) where N > 1 (LuaMadeSimple pops arg 1!)
bad_pops = re.findall(r'get_(?:number|float|integer|string|bool)\s*\(\s*([2-9]|\d{2,})\s*\)', cpp_src)
assert not bad_pops, f"LuaMadeSimple popping bug detected in C++: indices {bad_pops}"
print(f"[AUDIT] C++ AstroSlotExt exports: {len(cpp_exports)}, popping bugs: 0")

# 2. Check each Lua file for block balance, forward-referenced local functions, and AstroSlotExt_* parity
def strip_lua_comments_and_strings(src: str) -> str:
    # Remove long comments --[[ ... ]] and single-line comments -- ...
    src = re.sub(r'--\[\[.*?\]\]', '', src, flags=re.DOTALL)
    out = []
    for line in src.splitlines():
        in_sq = in_dq = False
        esc = False
        buf = []
        i = 0
        while i < len(line):
            ch = line[i]
            if esc:
                esc = False
                i += 1
                continue
            if (in_sq or in_dq) and ch == '\\':
                esc = True
                i += 1
                continue
            if not in_dq and ch == "'":
                in_sq = not in_sq
                buf.append(' ')
                i += 1
                continue
            if not in_sq and ch == '"':
                in_dq = not in_dq
                buf.append(' ')
                i += 1
                continue
            if not in_sq and not in_dq and line[i:i+2] == '--':
                break
            buf.append(' ' if (in_sq or in_dq) else ch)
            i += 1
        out.append(''.join(buf))
    return '\n'.join(out)

for lf in lua_files:
    with open(lf, "r", encoding="utf-8") as f:
        raw = f.read()
    clean = strip_lua_comments_and_strings(raw)

    # Block balance: function, if..then, for..do, while..do, repeat..until vs end
    opens = len(re.findall(r'\b(?:function|then|do)\b', clean))
    # Subtract 'elseif ... then' (elseif doesn't open a new 'end')
    elseifs = len(re.findall(r'\belseif\b', clean))
    opens -= elseifs
    ends = len(re.findall(r'\bend\b', clean))
    assert opens == ends, f"Block mismatch in {lf}: opens={opens}, ends={ends}"

    # Check forward-referenced local functions (local function foo called before defined, without prior local foo)
    lines = clean.splitlines()
    declared_locals = {}
    local_funcs = {}
    for idx, line in enumerate(lines, 1):
        m_fn = re.search(r'\blocal\s+function\s+([A-Za-z_][A-Za-z0-9_]*)', line)
        if m_fn:
            name = m_fn.group(1)
            local_funcs[name] = idx
            declared_locals.setdefault(name, idx)
        else:
            m_var = re.search(r'\blocal\s+([A-Za-z_][A-Za-z0-9_]*(?:\s*,\s*[A-Za-z_][A-Za-z0-9_]*)*)', line)
            if m_var:
                for vn in m_var.group(1).split(','):
                    vn = vn.strip()
                    if vn:
                        declared_locals.setdefault(vn, idx)

    fwd_refs = []
    for name, def_line in local_funcs.items():
        first_decl = declared_locals.get(name, def_line)
        pat = re.compile(r'(?<![.:])\b' + re.escape(name) + r'\s*\(')
        for idx in range(1, first_decl):
            if pat.search(lines[idx - 1]):
                fwd_refs.append((name, idx, def_line))
    assert not fwd_refs, f"Forward-referenced local functions in {lf}: {fwd_refs}"

    # Check all AstroSlotExt_* references exist in C++ exports
    lua_refs = set(re.findall(r'\b(AstroSlotExt_[A-Za-z0-9_]+)\b', clean))
    missing = lua_refs - cpp_exports
    assert not missing, f"Undefined AstroSlotExt_* references in {lf}: {missing}"

    print(f"[AUDIT] {os.path.relpath(lf, root)}: opens={opens}, ends={ends}, local_fns={len(local_funcs)}, fwd=0, native_refs={len(lua_refs)}")

# 3. Verify Win64 PE DLL exports (start_mod, uninstall_mod) and imports
with open(dll_file, "rb") as f:
    data = f.read()

assert data[:2] == b"MZ", "main.dll is not a valid PE file"
pe_off = struct.unpack_from("<I", data, 0x3C)[0]
assert data[pe_off:pe_off+4] == b"PE\x00\x00", "Missing PE signature"
machine = struct.unpack_from("<H", data, pe_off + 4)[0]
assert machine == 0x8664, f"Expected AMD64 (0x8664), got {hex(machine)}"
num_sections = struct.unpack_from("<H", data, pe_off + 6)[0]
opt_hdr_size = struct.unpack_from("<H", data, pe_off + 20)[0]
opt_off = pe_off + 24
sec_off = opt_off + opt_hdr_size

sections = []
for i in range(num_sections):
    s = sec_off + i * 40
    vsize, vaddr, rsize, rptr = struct.unpack_from("<IIII", data, s + 8)
    sections.append((vaddr, max(vsize, rsize), rptr))

def rva_to_off(rva):
    for vaddr, size, rptr in sections:
        if vaddr <= rva < vaddr + size:
            return rptr + (rva - vaddr)
    return None

def read_cstr(off):
    end = data.index(b"\x00", off)
    return data[off:end].decode("ascii", errors="replace")

exp_rva = struct.unpack_from("<I", data, opt_off + 112)[0]
exp_off = rva_to_off(exp_rva)
num_names = struct.unpack_from("<I", data, exp_off + 24)[0]
names_rva = struct.unpack_from("<I", data, exp_off + 32)[0]
names_off = rva_to_off(names_rva)
exports = [read_cstr(rva_to_off(struct.unpack_from("<I", data, names_off + 4*i)[0])) for i in range(num_names)]
assert "start_mod" in exports and "uninstall_mod" in exports, f"Missing UE4SS exports: {exports}"

imp_rva = struct.unpack_from("<I", data, opt_off + 120)[0]
imp_off = rva_to_off(imp_rva)
imports = []
while True:
    name_rva = struct.unpack_from("<I", data, imp_off + 12)[0]
    if name_rva == 0:
        break
    imports.append(read_cstr(rva_to_off(name_rva)))
    imp_off += 20

print(f"[AUDIT] main.dll ({len(data):,} bytes, x86_64): exports={exports}, imports={imports}")
print("[AUDIT] ALL CHECKS PASSED!")
PYEOF

echo ""
mkdir -p "$RELEASE_DIR"
echo "=== [Paks] Building the mod loader .pak files ==="
bash "$ROOT_DIR/build_pak.sh" "$VERSION" "$EXT_VERSION"
cp "$ROOT_DIR/staging/pak/000-AstroCore-${VERSION}_P.pak" "$ROOT_DIR/staging/pak/000-AstroSlotExt-${EXT_VERSION}_P.pak" "$ROOT_DIR/release/"

echo ""
echo "=== [3/4] Packaging $ZIP_PATH & $EXT_ZIP_PATH ==="
rm -f "$ZIP_PATH" "$EXT_ZIP_PATH"

STAGE_TMP="$(mktemp -d)"
trap 'rm -rf "$STAGE_TMP"' EXIT

# 1) Full AstroCore + AstroSlotExt bundle
cp -r "$ROOT_DIR/staging/UE4SS/AstroCore" "$STAGE_TMP/AstroCore"
rm -f "$STAGE_TMP/AstroCore/dlls/main.lib" "$STAGE_TMP/AstroCore/dlls/main.exp"
cp -r "$ROOT_DIR/staging/UE4SS/shared" "$STAGE_TMP/shared"
cp "$ROOT_DIR/README.md" "$ROOT_DIR/API.md" "$STAGE_TMP/AstroCore/"
mkdir -p "$STAGE_TMP/AstroCore/examples" "$STAGE_TMP/AstroCore/Paks"
cp "$ROOT_DIR/staging/pak/000-AstroCore-${VERSION}_P.pak" "$STAGE_TMP/AstroCore/Paks/"
cp "$ROOT_DIR/examples/pocket_vehicle_example.lua" "$ROOT_DIR/examples/starter_mod_v2_example.lua" "$STAGE_TMP/AstroCore/examples/"

(cd "$STAGE_TMP" && zip -r -9 "$ZIP_PATH" AstroCore shared >/dev/null)

# 2) Standalone AstroSlotExt C++ Script Extender package
mkdir -p "$STAGE_TMP/AstroSlotExt/dlls"
cp "$ROOT_DIR/staging/UE4SS/AstroCore/dlls/main.dll" "$STAGE_TMP/AstroSlotExt/dlls/main.dll"
touch "$STAGE_TMP/AstroSlotExt/enabled.txt"
cp "$ROOT_DIR/README_AstroSlotExt.md" "$STAGE_TMP/AstroSlotExt/README.md"
cp "$ROOT_DIR/API.md" "$STAGE_TMP/AstroSlotExt/API.md"

(cd "$STAGE_TMP" && zip -r -9 "$EXT_ZIP_PATH" AstroSlotExt >/dev/null)

echo ""
echo "=== [4/4] Verifying Release Archives ==="
unzip -t "$ZIP_PATH"
unzip -t "$EXT_ZIP_PATH"
ls -lh "$ZIP_PATH" "$EXT_ZIP_PATH"
echo "Done! Built $ZIP_PATH and $EXT_ZIP_PATH"
