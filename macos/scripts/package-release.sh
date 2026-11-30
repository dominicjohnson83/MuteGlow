#!/usr/bin/env bash
# Builds the universal, ad-hoc-signed MuteGlow.app and zips it into macos/dist:
#   MuteGlow-<version>-macOS.zip
# GitHub's tag source archives cover the source; no separate source zip is made.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:-1.0.0}"
export VERSION
scripts/build-app.sh

RELEASE_DIR="$PWD/dist"
mkdir -p "$RELEASE_DIR"
APP_ZIP="$RELEASE_DIR/MuteGlow-$VERSION-macOS.zip"
rm -f "$APP_ZIP"

echo "==> Zipping app"
# ditto keeps the code signature and extended attributes intact (plain `zip` can break them).
ditto -c -k --sequesterRsrc --keepParent build/MuteGlow.app "$APP_ZIP"

echo "==> Verifying app zip"
CHECK="$(mktemp -d)"
trap 'rm -rf "$CHECK"' EXIT
ditto -x -k "$APP_ZIP" "$CHECK"
codesign --verify --strict --verbose=2 "$CHECK/MuteGlow.app"

shasum -a 256 "$APP_ZIP"
