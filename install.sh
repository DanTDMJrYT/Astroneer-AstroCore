#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MODS_DIR="${1:-/home/slimeking29/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods}"

if [[ ! -d "$MODS_DIR" ]]; then
    echo "ERROR: UE4SS Mods directory not found at: $MODS_DIR" >&2
    echo "Usage: $0 [/path/to/ASTRONEER/Astro/Binaries/Win64/ue4ss/Mods]" >&2
    exit 1
fi

echo "Installing AstroCore + AstroSlotExt into: $MODS_DIR"

mkdir -p "$MODS_DIR/AstroCore/dlls" "$MODS_DIR/AstroCore/Scripts" "$MODS_DIR/shared/AstroCore"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/dlls/main.dll" "$MODS_DIR/AstroCore/dlls/main.dll"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/Scripts/main.lua" "$MODS_DIR/AstroCore/Scripts/main.lua"
cp -f "$ROOT_DIR/staging/UE4SS/AstroCore/enabled.txt" "$MODS_DIR/AstroCore/enabled.txt"
cp -f "$ROOT_DIR/staging/UE4SS/shared/AstroCore/AstroCore.lua" "$MODS_DIR/shared/AstroCore/AstroCore.lua"

echo "Installed files:"
ls -lh \
    "$MODS_DIR/AstroCore/dlls/main.dll" \
    "$MODS_DIR/AstroCore/Scripts/main.lua" \
    "$MODS_DIR/AstroCore/enabled.txt" \
    "$MODS_DIR/shared/AstroCore/AstroCore.lua"
echo "Done! Launch Astroneer and run 'astrocore_selftest' in the UE4SS console to verify."
