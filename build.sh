#!/usr/bin/env bash
# Bopl² — reproducible local build.
#
#   ./build.sh                 build against the signature-only stubs (no game install needed), run tests,
#                              regenerate assets, produce dist/Bopl2-1.0.0.zip
#   BOPL_GAME_DIR=/path/to/Bopl\ Battle ./build.sh
#                              same, but compile against the real game assemblies (recommended before release)
#
# Requirements: .NET SDK 8+, Python 3 with numpy and pillow. Nothing is downloaded at run time by the mod
# itself; this script only fetches NuGet packages (Unity/BepInEx reference assemblies, xunit) during the build.
set -euo pipefail
cd "$(dirname "$0")"
VERSION=1.0.0
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "== assets"
python3 tools/assetgen/fxgen.py
python3 tools/assetgen/icongen.py
python3 tools/assetgen/sfxgen.py

echo "== tests"
dotnet test tests/Bopl2.Simulation.Tests -c Release --nologo

echo "== plugin"
GAME_ARGS=()
if [[ -n "${BOPL_GAME_DIR:-}" ]]; then GAME_ARGS=(-p:BoplGameDir="$BOPL_GAME_DIR"); fi
dotnet build src/Bopl2 -c Release --nologo "${GAME_ARGS[@]}"

echo "== package"
STAGE=dist/stage
rm -rf "$STAGE" && mkdir -p "$STAGE/plugins/Bopl2"
cp src/Bopl2/bin/Release/Bopl2.dll "$STAGE/plugins/Bopl2/"
cp packaging/manifest.json "$STAGE/"
cp packaging/icon.png "$STAGE/"
cp README.md CHANGELOG.md "$STAGE/"
cp LICENSE "$STAGE/plugins/Bopl2/LICENSE.txt"
python3 tools/package.py "$STAGE" "dist/Bopl2-$VERSION.zip"
echo "done: dist/Bopl2-$VERSION.zip"
