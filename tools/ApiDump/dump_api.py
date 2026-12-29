#!/usr/bin/env python3
"""Writes sdk/data/api.json.gz: every class, struct, enum and Blueprint-callable function of the running game.

Run it again after a game update, with Astroneer open and a save loaded:   python3 dump_api.py <output.json.gz>
Linux only. It reads the game's memory (/proc/<pid>/mem) and never writes to it. The three addresses below belong to
Astroneer 1.45.1.0 and have to be found again for other versions."""
import gzip, json, re, struct, subprocess, sys

GAME_VERSION, NAME_POOL, OBJECT_ARRAY = "1.45.1.0", 0x14660e1c0, 0x14664a9f0
PID = int(subprocess.run(["pgrep", "-f", r"Astro-Win64-Shipping\.exe"], capture_output=True, text=True).stdout.split()[0])
MEM = open(f"/proc/{PID}/mem", "rb", buffering=0)


def read(a, n):
    try:
        MEM.seek(a); b = MEM.read(n); return b if len(b) == n else None
    except (OSError, ValueError, OverflowError):
        return None
def num(f, a):
    b = read(a, struct.calcsize(f)); return struct.unpack(f, b)[0] if b else 0
def ptr(a): return num("<Q", a)
def i32(a): return num("<i", a)
blocks = {}
def fname(a):
    i, n = num("<I", a), num("<I", a + 4)
    b, o = i >> 16, (i & 0xffff) * 2
    if b not in blocks: blocks[b] = ptr(NAME_POOL + 0x10 + 8 * b)
    h = num("<H", blocks[b] + o)
    s = (read(blocks[b] + o + 2, (h >> 6) * (2 if h & 1 else 1)) or b"").decode("utf-16le" if h & 1 else "latin1", "replace")
    return s + (f"_{n - 1}" if n else "")
def name(o): return fname(o + 0x18)
def package(o):
    while ptr(o + 0x20): o = ptr(o + 0x20)
    return name(o)
def objects():
    chunks, n = ptr(OBJECT_ARRAY), i32(OBJECT_ARRAY + 0x14)
    for k in range(0, n, 65536):
        d = read(ptr(chunks + 8 * (k // 65536)), 0x18 * min(65536, n - k))
        for i in range(0, len(d or b""), 0x18):
            o, = struct.unpack_from("<Q", d, i)
            if o: yield o

SIMPLE = {"BoolProperty": "bool", "IntProperty": "int", "FloatProperty": "float", "NameProperty": "name", "StrProperty": "str", "TextProperty": "text"}
def kind(p):
    c = fname(ptr(p + 8))
    if c in SIMPLE: return SIMPLE[c]
    inner = ptr(p + 0x78)
    if c == "ObjectProperty": return "obj:" + name(inner)
    if c == "ClassProperty": return "class:" + (name(ptr(p + 0x80)) if ptr(p + 0x80) else "Object")
    if c == "StructProperty": return "struct:" + name(inner)
    if c == "ByteProperty": return "enum:" + name(inner) if inner else "byte"
    if c == "EnumProperty": return "enum:" + name(ptr(p + 0x80))
    if c == "ArrayProperty": return "array:" + kind(inner)
    return "?" + c.replace("Property", "")
def fields(s):
    f = ptr(s + 0x50)
    while f:
        yield fname(f + 0x28), kind(f), ptr(f + 0x40)
        f = ptr(f + 0x20)

types, enums, kinds = {}, {}, {}
SKIP = re.compile("PlayFab|/Script/(Python|Json|Http|Analytics)")
for o in objects():
    c = ptr(o + 0x10)
    if c not in kinds: kinds[c] = name(c)
    k = kinds[c]
    if k not in ("Function", "Class", "ScriptStruct", "Enum"): continue
    p = package(o)
    if not p.startswith("/Script/") or SKIP.search(p): continue
    if k == "Enum":
        a, n = ptr(o + 0x40), i32(o + 0x48)
        enums[name(o)] = {fname(a + 16 * i).split("::")[-1]: num("<q", a + 16 * i + 8) for i in range(min(n, 512))}
    elif k == "Function":
        flags = i32(o + 0xb0) & 0xffffffff
        owner = ptr(o + 0x20)
        if name(o).endswith("__DelegateSignature"): continue
        types.setdefault((p, name(owner)), {}).setdefault("functions", {})[name(o)] = [flags, [
            [n, t, "return" if f & 0x400 else "out" if f & 0x100 and not f & 0x8000000 else "in"] for n, t, f in fields(o) if f & 0x80]]
    else:
        d = types.setdefault((p, name(o)), {})
        d.update(kind="class" if k == "Class" else "struct", super=name(ptr(o + 0x40)) if ptr(o + 0x40) else None, size=i32(o + 0x58),
                 fields={n: t for n, t, _ in fields(o)})
order = ["/Script/Astro", "/Script/Engine", "/Script/CoreUObject"]
out = {}
for (p, n), d in sorted(types.items(), key=lambda x: (order.index(x[0][0]) if x[0][0] in order else 9, x[0])):
    if "kind" in d: out.setdefault(n, {"package": p, **d})  # same short name twice: the game's own wins
with gzip.open(sys.argv[1], "wt", compresslevel=9) as f:
    json.dump({"game": GAME_VERSION, "types": out, "enums": enums}, f, separators=(",", ":"), sort_keys=True)
print(len(out), "types,", len(enums), "enums,", sum(len(t.get("functions", {})) for t in out.values()), "functions")
