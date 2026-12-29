#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MODS_DIR="${1:-/home/slimeking29/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods}"

if [[ ! -d "$MODS_DIR" ]]; then
    echo "ERROR: UE4SS Mods directory not found at: $MODS_DIR" >&2
    echo "Usage: $0 [/path/to/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods]" >&2
    exit 1
fi

if pgrep -f 'Astro-Win64-Shipping\.exe' >/dev/null; then
    if [[ "${2:-}" != "--wait" ]]; then
        echo "ERROR: Astroneer is running. Close it first, or pass --wait as the second argument." >&2
        exit 1
    fi
    echo "Waiting for Astroneer to close..."
    while pgrep -f 'Astro-Win64-Shipping\.exe' >/dev/null; do sleep 3; done
    sleep 5
fi

BACKUP="$HOME/astroneer_backups/$(date +%Y-%m-%d_%H-%M-%S)_AstroCore"
mkdir -p "$BACKUP"
for d in AstroCore shared/AstroCore; do [[ -d "$MODS_DIR/$d" ]] && mkdir -p "$BACKUP/$(dirname "$d")" && cp -a "$MODS_DIR/$d" "$BACKUP/$d"; done
echo "Backup of the previous version: $BACKUP"

echo "Installing AstroCore + AstroSlotExt into: $MODS_DIR"

mkdir -p "$MODS_DIR/AstroCore/dlls" "$MODS_DIR/AstroCore/Scripts" "$MODS_DIR/shared/AstroCore"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/dlls/main.dll" "$MODS_DIR/AstroCore/dlls/main.dll"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/Scripts/main.lua" "$MODS_DIR/AstroCore/Scripts/main.lua"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/enabled.txt" "$MODS_DIR/AstroCore/enabled.txt"
cp -f "$ROOT_DIR/staging/UE4SS/shared/AstroCore/AstroCore.lua" "$MODS_DIR/shared/AstroCore/AstroCore.lua"

# XXL slot asset (only for the default Steam/Proton location)
PAKS_DIR="${PAKS_DIR:-$HOME/.steam/debian-installation/steamapps/compatdata/361420/pfx/drive_c/users/steamuser/AppData/Local/Astro/Saved/Paks}"
if [[ -d "$PAKS_DIR" ]]; then
    find "$PAKS_DIR" -maxdepth 1 -name '000-AstroCore-*_P.pak' -exec mv -t "$BACKUP" {} +
    cp "$ROOT_DIR"/staging/pak/000-AstroCore-*_P.pak "$PAKS_DIR/"
    ls -lh "$PAKS_DIR"/000-AstroCore-*_P.pak
fi

VERSION="$(sed -n 's/^VERSION="\(.*\)"/\1/p' "$ROOT_DIR/build.sh")"
# The mod loader rebuilds the Paks folder from its own store, so the new version has to be there and be the selected one
MODS_STORE="${MODS_STORE:-$HOME/.local/share/Astro/Saved/Mods}"
if [ -f "$MODS_STORE/modconfig.json" ]; then
    cp "$MODS_STORE/modconfig.json" "$BACKUP/modconfig.json"
    cp "$ROOT_DIR/staging/pak/000-AstroCore-${VERSION}_P.pak" "$MODS_STORE/"
    python3 - "$MODS_STORE/modconfig.json" AstroCore "$VERSION" <<'PY'
import json, os, sys
path, mod, version = sys.argv[1:]
config = json.load(open(path))
entry = config["current"]["mods"].setdefault(mod, {"priority": 0})
entry.update(force_latest=True, enabled=True, version=version)
with open(path + ".tmp", "w") as f: json.dump(config, f, separators=(",", ":"))
os.replace(path + ".tmp", path)
PY
    echo "Mod loader: selected AstroCore $VERSION."
    if pgrep -f 'astro_modloader' >/dev/null; then echo "The mod loader is open: close it, open it again, check the version and apply."; fi
fi

echo "Installed files:"
ls -lh \
    "$MODS_DIR/AstroCore/dlls/main.dll" \
    "$MODS_DIR/AstroCore/Scripts/main.lua" \
    "$MODS_DIR/AstroCore/enabled.txt" \
    "$MODS_DIR/shared/AstroCore/AstroCore.lua"
echo "Done! Launch Astroneer and run 'astrocore_selftest' in the UE4SS console to verify."
