#!/usr/bin/env bash
# Builds the AppKit+Metal baseline (no .NET) into artifacts/gx/baseline-native/GpxMetalBaseline.app with Xcode clang.
# Light (one small file); called by ./gx bench (under the lock). Skips the build when the binary is newer than main.m.
set -euo pipefail
source "$(cd "$(dirname "$0")/../../scripts" && pwd)/env.sh"
ROOT="$GPX_ROOT"
app="$ROOT/artifacts/gx/baseline-native/GpxMetalBaseline.app"
exe="$app/Contents/MacOS/GpxMetalBaseline"
src="$ROOT/bench/baseline-native/main.m"
if [ -x "$exe" ] && [ "$exe" -nt "$src" ]; then exit 0; fi
mkdir -p "$app/Contents/MacOS"
xcrun clang -fobjc-arc -O2 -mmacosx-version-min=14.0 -Wall -Werror -o "$exe" "$src" \
  -framework AppKit -framework Metal -framework QuartzCore
sed -e "s/@NAME@/GpxMetalBaseline/g" -e "s/@BUNDLE_ID@/dev.scratch.gpx.baseline-metal/g" -e "s/@VERSION@/0.1.0/g" \
    -e "s/@BUILD@/0.1.0/g" -e "s/@MINOS@/14.0/g" "$ROOT/packaging/Info.plist.in" | grep -v '^<!-- Template' > "$app/Contents/Info.plist"
echo "[gx] built $exe ($(stat -f %z "$exe") bytes)" >&2
