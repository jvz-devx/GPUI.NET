#!/usr/bin/env bash
# Cross-publishes tests/Gpx.Windows.Tests for win-x64 on the Mac: self-contained, JIT (CoreCLR runtime from the official
# Microsoft.NETCore.App.Runtime.win-x64 NuGet pack). This is NOT Native AOT: Native AOT for Windows needs the MSVC linker and
# Windows SDK libraries on a Windows host (cross-OS Native AOT is unsupported by .NET). Output: artifacts/windows/tests-win-x64/
# Usage: GPX_AGENT=G scripts/windows/publish-tests.sh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
source "$ROOT/scripts/env.sh"
OUT="$ROOT/artifacts/windows/tests-win-x64"
rm -rf "$OUT"
"$ROOT/scripts/locked.sh" "$DOTNET_ROOT/dotnet" publish "$ROOT/tests/Gpx.Windows.Tests/Gpx.Windows.Tests.csproj" \
  -c Release -r win-x64 --self-contained true -p:PublishAot=false -p:PublishTrimmed=false -p:DebugType=none \
  -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -o "$OUT"
echo "published: $OUT ($(du -sh "$OUT" | cut -f1), $(ls "$OUT" | wc -l | tr -d ' ') files)"
file "$OUT/Gpx.Windows.Tests.exe" || true
