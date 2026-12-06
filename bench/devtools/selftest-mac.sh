#!/bin/bash
# Run: GPX_AGENT=<you> scripts/locked.sh bench/devtools/selftest-mac.sh   (agent E)
# DX10 Mac self-test: Debug DevLoopApp with Gpx.DevTools, inspector driven through AppKit events, frame read back.
cd "$(dirname "$0")/../.."
D=.tools/dotnet-sdk-11.0.100/dotnet
STAMP=$(date -u +%Y%m%dT%H%M%SZ); OUT="$PWD/results/dx/devtools-selftest-$STAMP"; mkdir -p "$OUT"
$D build bench/Gpx.DevLoopApp/Gpx.DevLoopApp.csproj -m:4 -nodeReuse:false -nologo -v:q -clp:NoSummary > "$OUT/build.log" 2>&1 || { tail -20 "$OUT/build.log"; echo BUILD_FAILED; exit 1; }
grep -E "warning|error" "$OUT/build.log" | head -5
exe=$(ls -d artifacts/bin/Gpx.DevLoopApp/debug*/Gpx.DevLoopApp | head -1)
GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME=dev.scratch.gpx.devtools.$$ GPX_DEVTOOLS_SELFTEST="$OUT" \
  /usr/bin/perl -e 'alarm shift; exec @ARGV' 60 "$exe" > "$OUT/stdout.txt" 2> "$OUT/stderr.txt"
echo "APP_EXIT=$?"
pgrep -f "$exe" && pkill -KILL -f "$exe"
grep -E "devtools-selftest|GPX_DEVTOOLS_SELFTEST" "$OUT/stderr.txt"
ls "$OUT"
