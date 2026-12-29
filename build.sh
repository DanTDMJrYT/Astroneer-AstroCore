#!/usr/bin/env bash
# Tests the toolkit and writes to release/:
#   000-AstroCore-<version>_P.pak        the XXL slot, for mods that use it and do not include it themselves
#   000-AstroCoreCheck-<version>_P.pak   the example mod
#   AstroCore-SDK-v<version>.zip         everything a modder needs
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
VERSION="$(sed -n 's/.*<Version>\(.*\)<.*/\1/p' sdk/AstroCore.Sdk.csproj)"
export REPAK="${REPAK:-$(command -v repak || echo "$HOME/astroneer_rtg_mod/raw/tools/repak_cli-x86_64-unknown-linux-gnu/repak")}"
export GAME_PAK="${GAME_PAK:-$HOME/.steam/debian-installation/steamapps/common/ASTRONEER/Astro/Content/Paks/pakchunk0-WindowsNoEditor.pak}"
[ -x "$REPAK" ] || { echo "repak not found. Install it or set REPAK=/path/to/repak." >&2; exit 1; }
[ -f "$GAME_PAK" ] || { echo "Astroneer not found. Set GAME_PAK=/path/to/pakchunk0-WindowsNoEditor.pak." >&2; exit 1; }
mkdir -p release

echo "== Tests"
dotnet build -v q -clp:ErrorsOnly sdk_tests
dotnet run --no-build --project sdk_tests

echo "== XXL slot"
XL="Astro/Content/Slots/ChassisSlots/XLChassisSlot_Extended"
SOCKET="Astro/Content/Models/Sockets/Socket_T4"
[ -f "raw/vanilla/$XL.uasset" ] && [ -f "raw/vanilla/$SOCKET.uasset" ] ||
    "$REPAK" unpack -q -f -i "$XL.*" -i "$SOCKET.*" -o raw/vanilla "$GAME_PAK"
# Other projects take the slot from this folder, so its path stays
STAGE="staging/pak/AstroCore"
mkdir -p "$STAGE/Astro/Content/AstroCore/Slots"
(cd tools/AstroCoreSlotBuilder && dotnet build -v q -clp:ErrorsOnly)
tools/AstroCoreSlotBuilder/bin/Debug/net8.0/AstroCoreSlotBuilder "raw/vanilla/$XL.uasset" "raw/vanilla/$SOCKET.uasset" "$STAGE/Astro/Content/AstroCore/Slots/AstroCoreXXLSlot.uasset"
sed "s/@VERSION@/$VERSION/" tools/AstroCoreSlotBuilder/metadata.json > "$STAGE/metadata.json"
"$REPAK" pack --version V8B "$STAGE" "release/000-AstroCore-${VERSION}_P.pak"

echo "== Example mod"
dotnet run --project examples/AstroCoreCheck -- release

echo "== SDK"
ZIP="release/AstroCore-SDK-v$VERSION.zip"
rm -f "$ZIP"
zip -q -r "$ZIP" README.md API.md CHANGELOG.md LICENSE sdk sdk_tests examples tools/ApiDump -x '*/bin/*' '*/obj/*' '*/__pycache__/*'

for f in release/000-AstroCore*-*_P.pak; do case "$f" in *-2.*) continue ;; esac
    if "$REPAK" list "$f" | grep -iE 'ue4ss|\.lua$|\.dll$'; then echo "$f contains UE4SS files" >&2; exit 1; fi
done
if unzip -l "$ZIP" | grep -iE 'ue4ss|\.lua$|\.dll$'; then echo "The SDK contains UE4SS files" >&2; exit 1; fi
echo "No UE4SS anywhere. Done."
