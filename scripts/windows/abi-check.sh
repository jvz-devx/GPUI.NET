#!/usr/bin/env bash
# Builds Gpx.Platform.Windows + the abi-check tool and verifies the Windows interop (vtable slots, call signatures,
# IIDs, struct sizes) against Windows.Win32.winmd from the official NuGet package. Output: results/windows/abi-check.json.
# Usage: GPX_AGENT=G scripts/windows/abi-check.sh      (heavy steps run under the shared lock)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
source "$ROOT/scripts/env.sh"
D="$DOTNET_ROOT/dotnet"
"$ROOT/scripts/locked.sh" "$D" build "$ROOT/src/Gpx.Platform.Windows/Gpx.Platform.Windows.csproj" -m:"$GPX_MAXCPU" -nodeReuse:false -v:q -nologo
"$ROOT/scripts/locked.sh" "$D" build "$ROOT/scripts/windows/abi-check/AbiCheck.csproj" -m:"$GPX_MAXCPU" -nodeReuse:false -v:q -nologo
WINMD="$(ls "$NUGET_PACKAGES"/microsoft.windows.sdk.win32metadata/*/Windows.Win32.winmd | sort | tail -n1)"
mkdir -p "$ROOT/results/windows"
"$D" "$ROOT/artifacts/bin/AbiCheck/debug/AbiCheck.dll" "$WINMD" "$ROOT/src/Gpx.Platform.Windows/Interop" \
  "$ROOT/artifacts/bin/Gpx.Platform.Windows/debug/Gpx.Platform.Windows.dll" "$ROOT/results/windows/abi-check.json"
