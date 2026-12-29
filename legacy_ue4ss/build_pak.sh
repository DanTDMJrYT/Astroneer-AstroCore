#!/usr/bin/env bash
# Builds the mod loader packages in staging/pak: 000-AstroCore-<version>_P.pak (scripts, DLL and the XXL slot, cooked from the
# installed game) and 000-AstroSlotExt-<version>_P.pak (DLL only)
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VERSION="${1:?Usage: build_pak.sh <AstroCore version> <AstroSlotExt version>}"
EXT_VERSION="${2:?Usage: build_pak.sh <AstroCore version> <AstroSlotExt version>}"
REPAK="${REPAK:-$(command -v repak || echo /home/slimeking29/astroneer_rtg_mod/raw/tools/repak_cli-x86_64-unknown-linux-gnu/repak)}"
GAME_PAK="${GAME_PAK:-$HOME/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Content/Paks/pakchunk0-WindowsNoEditor.pak}"
[ -x "$REPAK" ] || { echo "repak not found. Install it or set REPAK=/path/to/repak." >&2; exit 1; }

VANILLA="$ROOT_DIR/raw/vanilla"
XL="Astro/Content/Slots/ChassisSlots/XLChassisSlot_Extended"
SOCKET="Astro/Content/Models/Sockets/Socket_T4"
if [ ! -f "$VANILLA/$XL.uasset" ] || [ ! -f "$VANILLA/$SOCKET.uasset" ]; then
    [ -f "$GAME_PAK" ] || { echo "Astroneer base pak not found. Set GAME_PAK=/path/to/pakchunk0-WindowsNoEditor.pak." >&2; exit 1; }
    mkdir -p "$VANILLA"
    "$REPAK" unpack -f -i "$XL.*" -i "$SOCKET.*" -o "$VANILLA" "$GAME_PAK"
fi

STAGE="$ROOT_DIR/staging/pak"
(cd "$ROOT_DIR/tools/AstroCoreSlotBuilder" && dotnet build -v q)
"$ROOT_DIR/tools/AstroCoreSlotBuilder/bin/Debug/net8.0/AstroCoreSlotBuilder" "$VANILLA/$XL.uasset" "$VANILLA/$SOCKET.uasset" \
    "$STAGE/AstroCore/Astro/Content/AstroCore/Slots/AstroCoreXXLSlot.uasset"

# Mod loaders with UE4SS support unpack UE4SS/ into a folder named after the mod_id. AstroCore.lua goes next to main.lua:
# AstroSlotExt registers it there for every other mod (see BundledLibraryPath).
UE4SS="$ROOT_DIR/staging/UE4SS"
rm -rf "$STAGE/AstroCore/UE4SS" "$STAGE/AstroSlotExt"
mkdir -p "$STAGE/AstroCore/UE4SS/Scripts" "$STAGE/AstroCore/UE4SS/dlls" "$STAGE/AstroSlotExt/UE4SS/dlls"
cp "$UE4SS/AstroCore/Scripts/main.lua" "$UE4SS/shared/AstroCore/AstroCore.lua" "$STAGE/AstroCore/UE4SS/Scripts/"
cp "$UE4SS/AstroCore/dlls/main.dll" "$STAGE/AstroCore/UE4SS/dlls/"
cp "$UE4SS/AstroCore/dlls/main.dll" "$STAGE/AstroSlotExt/UE4SS/dlls/"
sed "s/@VERSION@/$VERSION/" "$ROOT_DIR/tools/AstroCoreSlotBuilder/metadata.json" > "$STAGE/AstroCore/metadata.json"
sed "s/@VERSION@/$EXT_VERSION/" "$ROOT_DIR/native/AstroSlotExt/metadata.json" > "$STAGE/AstroSlotExt/metadata.json"

rm -f "$STAGE"/000-AstroCore-*_P.pak "$STAGE"/000-AstroSlotExt-*_P.pak
(cd "$STAGE" && "$REPAK" pack --version V8B AstroCore "000-AstroCore-${VERSION}_P.pak" && "$REPAK" pack --version V8B AstroSlotExt "000-AstroSlotExt-${EXT_VERSION}_P.pak")
