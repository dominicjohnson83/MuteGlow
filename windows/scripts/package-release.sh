#!/usr/bin/env bash
# Builds self-contained, single-file MuteGlow zips for Windows x64 and arm64.
# Works on macOS, Linux and Windows (Git Bash); needs the .NET 10 SDK and `zip`.
#
#   windows/scripts/package-release.sh [output-dir]      (default: windows/dist)
#
# The .NET runtime is bundled, so end users install nothing. Nothing is signed: Windows
# SmartScreen will warn on first run (see windows/README.md).
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="${1:-$root/dist}"
version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' "$root/Directory.Build.props" | head -n1)"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

for rid in win-x64 win-arm64; do
  echo "==> Publishing $rid"
  publish="$stage/publish-$rid"
  dotnet publish "$root/src/MuteGlow" -c Release -r "$rid" -p:PublishSingleFile=true -o "$publish" --nologo -v:q

  package="$stage/MuteGlow-$version-$rid"
  mkdir -p "$package"
  cp "$publish/MuteGlow.exe" "$package/"
  cp "$root/../LICENSE" "$package/LICENSE.txt"
  cp "$root/scripts/QUICKSTART.txt" "$package/README.txt"

  zip_path="$out/MuteGlow-$version-$rid.zip"
  rm -f "$zip_path"
  (cd "$stage" && zip -qr -X "$zip_path" "MuteGlow-$version-$rid")
  echo "    $zip_path"
done

(cd "$out" && shasum -a 256 MuteGlow-"$version"-win-*.zip)
