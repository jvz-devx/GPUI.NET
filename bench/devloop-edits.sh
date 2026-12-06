#!/usr/bin/env bash
# DX6 edit-kind matrix (agent E): no-op build and edit -> build -> first frame for a UI edit (app code), a core edit (src/Gpx),
# a host edit (src/Gpx.Platform.Mac C#) and a native edit (native/ Objective-C shim), all in a fresh exported copy so no other
# agent's file is touched. Each edit appends one comment line (a real recompile of that project and its dependents).
# Run under the lock: GPX_AGENT=<you> scripts/locked.sh bench/devloop-edits.sh   -> results/bench/devloop-edits-<stamp>.json
set -uo pipefail
MAIN="$(cd "$(dirname "$0")/.." && pwd)"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
RAW="$MAIN/results/bench/raw/devloop-edits-$STAMP"; mkdir -p "$RAW"
COPY="$MAIN/artifacts/dx-e/edits-$STAMP"
free_kib=$(df -Pk "$MAIN" | awk 'NR==2 {print $4}'); [ "$free_kib" -ge $((30 * 1024 * 1024)) ] || { echo "less than 30 GiB free"; exit 3; }
"$MAIN/gx" export "$COPY" > "$RAW/export.log" 2>&1 || { echo "export failed"; exit 1; }
ln -s "$MAIN/.tools" "$COPY/.tools"; ln -s "$MAIN/.cache" "$COPY/.cache"
cd "$COPY"
D="$COPY/.tools/dotnet-sdk-11.0.100/dotnet"
export DOTNET_CLI_HOME="$MAIN/.cache/dotnet-home" NUGET_PACKAGES="$MAIN/.cache/nuget" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
P=bench/Gpx.DevLoopApp/Gpx.DevLoopApp.csproj
now() { perl -MTime::HiRes=time -e 'printf "%.3f", time'; }
uptime_ns() { perl -MTime::HiRes=clock_gettime -e 'printf "%.0f", clock_gettime(8)*1e9'; }
build() { "$D" build $P -m:4 -nodeReuse:false -nologo -v:q -clp:NoSummary -p:GpxDevTools=false > "$RAW/$1.build.log" 2>&1; }
launch() {  # prints ms from spawn to GPX_FIRST_PRESENT, or "null"
  local exe; exe="$(ls -d artifacts/bin/Gpx.DevLoopApp/debug*/Gpx.DevLoopApp | head -n1)"
  local log="$RAW/$1.run.log"; local t0; t0=$(uptime_ns)
  GPX_TRACE_STARTUP=1 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_RENDERER=metal GPX_PASTEBOARD_NAME="dev.scratch.gpx.edits.$$" "$exe" 2> "$log" > /dev/null &
  local pid=$!
  for _ in $(seq 1 300); do grep -q GPX_FIRST_PRESENT "$log" 2>/dev/null && break; kill -0 $pid 2>/dev/null || break; sleep 0.1; done
  kill -TERM $pid 2>/dev/null; sleep 0.5; kill -KILL $pid 2>/dev/null; wait $pid 2>/dev/null
  local line; line="$(grep -m1 GPX_FIRST_PRESENT "$log")"
  if [ -n "$line" ]; then local t; t="$(echo "$line" | sed -E 's/.*"uptime_ns":([0-9]+).*/\1/')"; awk -v a="$t0" -v b="$t" 'BEGIN{printf "%.1f", (b-a)/1e6}'; else echo null; fi
}
entries=""
measure() {  # kind file
  local kind="$1" file="$2" t0 t1 bs rc fp
  [ -n "$file" ] && printf '\n// devloop-edits %s %s\n' "$kind" "$STAMP" >> "$file"
  t0=$(now); build "$kind"; rc=$?; t1=$(now)
  bs=$(awk -v a="$t0" -v b="$t1" 'BEGIN{printf "%.2f", b-a}')
  fp=null; [ $rc = 0 ] && fp=$(launch "$kind")
  local tot=null; [ "$fp" != null ] && tot=$(awk -v b="$bs" -v f="$fp" 'BEGIN{printf "%.2f", b+f/1000}')
  echo "$kind: build_exit=$rc build_s=$bs first_present_ms=$fp edit_to_first_frame_s=$tot"
  entries="$entries{\"kind\":\"$kind\",\"edited\":\"$file\",\"build_exit\":$rc,\"build_s\":$bs,\"first_present_ms\":$fp,\"edit_to_first_frame_s\":$tot},"
}
measure fresh-clean-build ""          # first build of the fresh copy (managed + native shim)
measure noop ""                        # nothing changed
measure noop-2 ""
measure ui-edit bench/Gpx.DevLoopApp/Edit.cs
measure ui-edit-2 bench/Gpx.DevLoopApp/Edit.cs
measure core-edit src/Gpx/Ui.cs
measure core-edit-2 src/Gpx/Ui.cs
measure host-edit src/Gpx.Platform.Mac/MacDiagnostics.cs
native=$(find native -name '*.m' -not -path '*/wgpu/*' 2>/dev/null | sort | head -n1)
[ -n "$native" ] && measure native-edit "$native"
cd "$MAIN"
printf '{"suite":"devloop-edits","stamp":"%s","copy":"%s","renderer":"metal (GPX_RENDERER)","endpoints":"edit = one comment line appended to the file; build_s = dotnet build of bench/Gpx.DevLoopApp (Debug, JIT, -m:4, DevTools off); first_present_ms = spawn of the built app to its GPX_FIRST_PRESENT (background launch); edit_to_first_frame_s = build_s + first_present_ms. Tooling startup (shell, dotnet host) is included in build_s.","loadavg":"%s","runs":[%s]}\n' \
  "$STAMP" "${COPY#$MAIN/}" "$(sysctl -n vm.loadavg)" "${entries%,}" > "$MAIN/results/bench/devloop-edits-$STAMP.json"
echo "wrote results/bench/devloop-edits-$STAMP.json"
rm -rf "$COPY"
