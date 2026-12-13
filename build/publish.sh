#!/usr/bin/env bash
# Publishes self-contained single-file builds for Windows, macOS and Linux.
# Usage (from the repo root):  ./build/publish.sh                 # all targets
#                              ./build/publish.sh linux-x64       # one or more RIDs
#                              VERSION=1.2.0 ./build/publish.sh   # override the app version (CI uses the git tag)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJ="$ROOT/src/IpodMediaGrabber/IpodMediaGrabber.csproj"
DIST="$ROOT/dist"
RIDS=("$@")
EXTRA=()
[ -n "${VERSION:-}" ] && EXTRA=(-p:Version="$VERSION")
[ ${#RIDS[@]} -eq 0 ] && RIDS=(win-x64 win-arm64 osx-arm64 osx-x64 linux-x64 linux-arm64)

for rid in "${RIDS[@]}"; do
  out="$DIST/$rid"
  echo "==> $rid"
  rm -rf "$out"
  dotnet publish "$PROJ" -c Release -r "$rid" -o "$out" -p:EnableSourceControlManagerQueries=false ${EXTRA[@]+"${EXTRA[@]}"}
  rm -f "$out"/*.pdb   # stray native symbol files (SkiaSharp/HarfBuzz)

  case "$rid" in
    osx-*)
      app="$out/iPod Media Grabber.app"
      mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
      find "$out" -maxdepth 1 -type f -exec mv {} "$app/Contents/MacOS/" \;
      cp "$ROOT/build/Info.plist" "$app/Contents/Info.plist"
      if [ -n "${VERSION:-}" ] && [ -x /usr/libexec/PlistBuddy ]; then
        /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $VERSION" -c "Set :CFBundleShortVersionString $VERSION" "$app/Contents/Info.plist"
      fi
      cp "$ROOT/src/IpodMediaGrabber/Assets/icon.icns" "$app/Contents/Resources/icon.icns"
      chmod +x "$app/Contents/MacOS/ipod-media-grabber"
      # Apple Silicon refuses unsigned binaries: ad-hoc sign when building on a Mac.
      if command -v codesign >/dev/null 2>&1; then
        codesign --force --deep --sign - "$app"
      fi
      ;;
    linux-*)
      chmod +x "$out/ipod-media-grabber"
      ;;
  esac
done
echo "Done. Output in $DIST"
