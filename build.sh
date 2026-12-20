#!/usr/bin/env bash
# Bopl² — reproducible local build.
#
#   ./build.sh                 build against the signature-only stubs (no game install needed), run tests,
#                              regenerate assets, produce dist/Bopl2-1.0.0.zip
#   BOPL_GAME_DIR=/path/to/Bopl\ Battle ./build.sh
#                              same, but compile against the real game assemblies (recommended before release)
#
#   ALLOW_DIRTY=1 ./build.sh   development build from a working tree with uncommitted changes (never for a
#                              release: the package then records "-dirty" next to the commit)
#
# Requirements: .NET SDK 8+, Python 3 with numpy and pillow. Nothing is downloaded at run time by the mod
# itself; this script only fetches NuGet packages (Unity/BepInEx reference assemblies, xunit) during the build,
# from the two feeds of NuGet.config, at the exact versions and content hashes of the committed lock files.
set -euo pipefail
cd "$(dirname "$0")"
VERSION=1.0.0
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "== source"
COMMIT=$(git rev-parse HEAD)
DIRTY=""
if [[ -n "$(git status --porcelain)" ]]; then
  if [[ "${ALLOW_DIRTY:-}" != "1" ]]; then
    echo "error: the working tree has uncommitted changes; commit them (or ALLOW_DIRTY=1 for a dev build)." >&2
    git status --short >&2
    exit 1
  fi
  DIRTY="-dirty"
fi
echo "commit $COMMIT$DIRTY"

echo "== assets"
python3 tools/assetgen/fxgen.py
python3 tools/assetgen/icongen.py
python3 tools/assetgen/sfxgen.py
# The generators are deterministic: regenerating must reproduce the committed assets bit for bit.
if [[ -z "$DIRTY" ]] && ! git diff --quiet -- assets packaging; then
  echo "error: regenerated assets differ from the committed ones:" >&2
  git diff --stat -- assets packaging >&2
  exit 1
fi

echo "== restore (locked)"
GAME_ARGS=()
if [[ -n "${BOPL_GAME_DIR:-}" ]]; then GAME_ARGS=(-p:BoplGameDir="$BOPL_GAME_DIR"); fi
dotnet restore tests/Bopl2.Simulation.Tests --locked-mode
dotnet restore src/Bopl2 --locked-mode "${GAME_ARGS[@]}"

echo "== tests"
dotnet test tests/Bopl2.Simulation.Tests -c Release --nologo --no-restore

echo "== plugin"
dotnet build src/Bopl2 -c Release --nologo --no-restore "${GAME_ARGS[@]}"

echo "== package"
STAGE=dist/stage
rm -rf "$STAGE" && mkdir -p "$STAGE/plugins/Bopl2"
cp src/Bopl2/bin/Release/Bopl2.dll "$STAGE/plugins/Bopl2/"
cp packaging/manifest.json "$STAGE/"
cp packaging/icon.png "$STAGE/"
cp CHANGELOG.md "$STAGE/"
# The Thunderstore page shows README.md alone: its links into the repository are made absolute, pinned to the
# commit this package is built from, so they keep working there.
sed -E "s#\]\((docs/[^)]+|CHANGELOG\.md)\)#](https://github.com/Clement-Plancon/bopl_squared/blob/$COMMIT/\1)#g" README.md > "$STAGE/README.md"
cp LICENSE "$STAGE/plugins/Bopl2/LICENSE.txt"
REFS="signature-only stubs (lib/GameStubs)"
if [[ -n "${BOPL_GAME_DIR:-}" ]]; then REFS="the game's own Assembly-CSharp.dll"; fi
cat > "$STAGE/plugins/Bopl2/BUILDINFO.txt" <<INFO
Bopl² $VERSION
source: https://github.com/Clement-Plancon/bopl_squared/tree/$COMMIT
commit: $COMMIT$DIRTY
compiled against: $REFS
sdk: $(dotnet --version)
INFO
python3 tools/package.py "$STAGE" "dist/Bopl2-$VERSION.zip"
echo "done: dist/Bopl2-$VERSION.zip"
