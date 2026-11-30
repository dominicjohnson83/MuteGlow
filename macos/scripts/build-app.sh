#!/usr/bin/env bash
# Builds MuteGlow.app (release, ad-hoc signed) into ./build.
#   scripts/build-app.sh                 # universal (arm64 + x86_64) if possible, else native
#   VERSION=1.2.0 scripts/build-app.sh   # override CFBundleShortVersionString
# Requires: macOS 13+, Xcode or Command Line Tools with Swift 5.9+.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:-1.0.0}"
BUILD_DIR="build"
APP="$BUILD_DIR/MuteGlow.app"

# Keep the build machine's directory layout (and so a user name) out of the shipped binary.
PREFIX_MAP=(-Xswiftc -file-prefix-map -Xswiftc "$PWD=/muteglow")

echo "==> Building (release)"
if swift build -c release --arch arm64 --arch x86_64 "${PREFIX_MAP[@]}" >/dev/null 2>&1; then
  BIN_DIR="$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)"
  echo "    universal binary (arm64 + x86_64)"
else
  echo "    universal build unavailable; building for this Mac only"
  swift build -c release "${PREFIX_MAP[@]}"
  BIN_DIR="$(swift build -c release --show-bin-path)"
fi

echo "==> Assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN_DIR/MuteGlow" "$APP/Contents/MacOS/MuteGlow"
# Debug symbols only point back at local build directories.
strip -S "$APP/Contents/MacOS/MuteGlow"
cp Resources/Info.plist "$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$APP/Contents/Info.plist"

echo "==> Generating icon"
ICONSET="$BUILD_DIR/AppIcon.iconset"
rm -rf "$ICONSET"
swift scripts/make-icon.swift "$ICONSET" >/dev/null
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
rm -rf "$ICONSET"

echo "==> Ad-hoc signing (no certificate is created or trusted)"
codesign --force --sign - --options runtime --identifier io.github.dominicjohnson83.muteglow "$APP"
codesign --verify --strict --verbose=2 "$APP"

echo "==> Done: $APP"
lipo -archs "$APP/Contents/MacOS/MuteGlow" | sed 's/^/    architectures: /'
