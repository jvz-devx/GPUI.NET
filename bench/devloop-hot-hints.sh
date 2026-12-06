#!/usr/bin/env bash
# M2 lane 2 (worker R): what the hot-reload restart hints (src/Gpx/App/HotReload.cs, HotReloadHints) print under a real dotnet watch.
# In a fresh exported copy (no other agent's file is touched) it runs ./gx dev Gpx.DevLoopApp and saves four edits to the copy's
# bench/Gpx.DevLoopApp, one at a time, recording what dotnet watch and the app printed after each save:
#   label     Edit.cs label literal (method body; control: applied, no hint)
#   field     DevLoopView gains "int _extra = 7;" and shows it in the label ("extra=0" on the live view = the silent wrong state)
#   init      DevLoopView "int _renders;" -> "int _renders = 1000;" (field initializer = constructor IL)
#   setup     a line added to the Application.Run(cx => ...) setup lambda in Program.cs (already ran, never runs again)
# Run under the lock: GPX_AGENT=<you> scripts/locked.sh bench/devloop-hot-hints.sh  -> results/dx/hot-hints-<stamp>/{result.json,dev.log}
# GPX_HOT_HINTS_COPY_ROOT=<dir> puts the export there (default artifacts/dx-e); the copy is deleted at the end (path + bytes logged).
set -uo pipefail
MAIN="$(cd "$(dirname "$0")/.." && pwd)"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="$MAIN/results/dx/hot-hints-$STAMP"; mkdir -p "$OUT"
COPY="${GPX_HOT_HINTS_COPY_ROOT:-$MAIN/artifacts/dx-e}/hot-hints-$STAMP"
free_kib=$(df -Pk "$MAIN" | awk 'NR==2 {print $4}'); [ "$free_kib" -ge $((30 * 1024 * 1024)) ] || { echo "less than 30 GiB free"; exit 3; }
"$MAIN/gx" export "$COPY" > "$OUT/export.log" 2>&1 || { echo "export failed"; exit 1; }
ln -s "$MAIN/.tools" "$COPY/.tools"; ln -s "$MAIN/.cache" "$COPY/.cache"
cd "$COPY"
uptime_ns() { perl -MTime::HiRes=clock_gettime -e 'printf "%.0f", clock_gettime(8)*1e9'; }
count() { grep -c "$1" "$OUT/dev.log" 2>/dev/null || true; }
cleanup() {
  pkill -TERM -f "$COPY" 2>/dev/null; sleep 1; pkill -KILL -f "$COPY" 2>/dev/null; cd "$MAIN"
  echo "deleting export $COPY ($(du -sk "$COPY" 2>/dev/null | awk '{print $1}') KiB)" | tee -a "$OUT/export.log"
  rm -rf "$COPY"
}
trap cleanup EXIT
GPX_TRACE_STARTUP=1 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_RENDERER=metal GPX_PASTEBOARD_NAME="dev.scratch.gpx.hothints.$$" \
  ./gx dev Gpx.DevLoopApp < /dev/null > "$OUT/dev.log" 2>&1 &
for _ in $(seq 1 1800); do [ "$(count GPX_FIRST_PRESENT)" -ge 1 ] && break; sleep 0.1; done
[ "$(count GPX_FIRST_PRESENT)" -ge 1 ] || { echo '{"ok":false,"reason":"no first frame within 180 s"}' > "$OUT/result.json"; cat "$OUT/result.json"; exit 1; }
sleep 3
P=bench/Gpx.DevLoopApp/Program.cs; E=bench/Gpx.DevLoopApp/Edit.cs
entries=""
edit_and_wait() {  # kind, perl substitution, file
  local kind="$1" expr="$2" f="$3"
  local start; start=$(wc -l < "$OUT/dev.log" | tr -d ' ')
  local reloads0 presents0; reloads0=$(count 'GPX_HOT_RELOAD {'); presents0=$(count GPX_FIRST_PRESENT)
  local t0; t0=$(uptime_ns)
  perl -0pi -e "$expr" "$f"
  for _ in $(seq 1 600); do
    [ "$(count 'GPX_HOT_RELOAD {')" -gt "$reloads0" ] && break
    [ "$(count GPX_FIRST_PRESENT)" -gt "$presents0" ] && break
    sleep 0.1
  done
  sleep 4   # let the re-render and any hint line land
  local seg; seg="$(tail -n +"$((start + 1))" "$OUT/dev.log")"
  local applied=false restarted=false; echo "$seg" | grep -q 'GPX_HOT_RELOAD {' && applied=true
  echo "$seg" | grep -q GPX_FIRST_PRESENT && restarted=true
  local hint; hint="$(echo "$seg" | grep -m1 GPX_HOT_RELOAD_HINT | sed -E 's/"/\x27/g')"
  # edit -> metadata update applied (GPX_HOT_RELOAD uptime_ns, same clock); the hint is printed by the same handler call right after it
  local applied_ms=null rl; rl="$(echo "$seg" | grep -m1 'GPX_HOT_RELOAD {')"
  if [ -n "$rl" ]; then applied_ms=$(awk -v a="$t0" -v b="$(echo "$rl" | sed -E 's/.*"uptime_ns":([0-9]+).*/\1/')" 'BEGIN{printf "%.1f", (b-a)/1e6}'); fi
  local label; label="$(echo "$seg" | grep GPX_DEVLOOP | tail -n1 | sed -E 's/.*"label":"([^"]*)".*/\1/' | sed -E 's/"/\x27/g')"
  local watch; watch="$(echo "$seg" | grep -E 'dotnet watch|[Rr]estart|rude' | sed -E 's/"/\x27/g' | head -n 4 | tr '\n' '|')"
  echo "$kind: applied=$applied (${applied_ms} ms) restarted=$restarted hint=${hint:-none} last_label=$label"
  entries="$entries{\"edit\":\"$kind\",\"applied_in_place\":$applied,\"save_to_applied_ms\":$applied_ms,\"restarted\":$restarted,\"hint\":\"$hint\",\"last_rendered_label\":\"$label\",\"watch\":\"$watch\"},"
  sleep 2
}
edit_and_wait label 's/"devloop edit 0"/"devloop edit hint-probe"/' "$E"
edit_and_wait field 's/    int _renders;\n/    int _renders;\n    int _extra = 7;\n/; s/string label = Edit\.Label\(\);/string label = Edit.Label() + " extra=" + _extra;/' "$P"
edit_and_wait init 's/    int _renders;\n/    int _renders = 1000;\n/' "$P"
edit_and_wait setup 's/(var handle = cx\.OpenWindow\([^\n]*\n)/$1            Console.Error.WriteLine("GPX_SETUP_PROBE ran");\n/' "$P"
probe=$(count 'GPX_SETUP_PROBE ran')
cat > "$OUT/result.json" <<EOF
{"stamp":"$STAMP","example":"bench/Gpx.DevLoopApp (fresh export, Debug JIT, dotnet watch hot reload, metal, background window, not activated)","setup_probe_lines_printed":$probe,"edits":[${entries%,}],"log":"results/dx/hot-hints-$STAMP/dev.log"}
EOF
cat "$OUT/result.json"
