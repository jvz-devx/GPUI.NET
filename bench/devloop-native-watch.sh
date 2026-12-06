#!/usr/bin/env bash
# DX6 check (agent E): does `./gx dev` react to a native/ edit (A's <Watch> items for native/src, include, shaders)? In a fresh exported
# copy (no other agent's file is touched): start ./gx dev Gpx.DevLoopApp, wait for the first frame, append a comment line to a native
# .m file, then wait for a new first frame from a restarted app. Records ms from the save to that frame and what dotnet watch printed.
# Run under the lock: GPX_AGENT=<you> scripts/locked.sh bench/devloop-native-watch.sh [--no-hot-reload]
#   -> results/dx/native-watch-<stamp>/result.json   (--no-hot-reload is passed to ./gx dev)
set -uo pipefail
mode="${1:-}"
MAIN="$(cd "$(dirname "$0")/.." && pwd)"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="$MAIN/results/dx/native-watch-$STAMP"; mkdir -p "$OUT"
COPY="$MAIN/artifacts/dx-e/nwatch-$STAMP"
free_kib=$(df -Pk "$MAIN" | awk 'NR==2 {print $4}'); [ "$free_kib" -ge $((30 * 1024 * 1024)) ] || { echo "less than 30 GiB free"; exit 3; }
"$MAIN/gx" export "$COPY" > "$OUT/export.log" 2>&1 || { echo "export failed"; exit 1; }
ln -s "$MAIN/.tools" "$COPY/.tools"; ln -s "$MAIN/.cache" "$COPY/.cache"
cd "$COPY"
uptime_ns() { perl -MTime::HiRes=clock_gettime -e 'printf "%.0f", clock_gettime(8)*1e9'; }
presents() { grep -c GPX_FIRST_PRESENT "$OUT/dev.log" 2>/dev/null || true; }
cleanup() { pkill -TERM -f "$COPY" 2>/dev/null; sleep 1; pkill -KILL -f "$COPY" 2>/dev/null; cd "$MAIN"; rm -rf "$COPY"; }
trap cleanup EXIT
GPX_TRACE_STARTUP=1 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0 GPX_RENDERER=metal GPX_PASTEBOARD_NAME="dev.scratch.gpx.nwatch.$$" \
  ./gx dev ${mode:+$mode} Gpx.DevLoopApp < /dev/null > "$OUT/dev.log" 2>&1 &
for _ in $(seq 1 1200); do [ "$(presents)" -ge 1 ] && break; sleep 0.1; done
[ "$(presents)" -ge 1 ] || { echo '{"ok":false,"reason":"no first frame within 120 s"}' > "$OUT/result.json"; cat "$OUT/result.json"; exit 1; }
sleep 2
mfile="$(find native/src -name '*.m' | sort | head -n1)"
t_edit=$(uptime_ns)
printf '\n// native watch probe %s\n' "$STAMP" >> "$mfile"
for _ in $(seq 1 1200); do [ "$(presents)" -ge 2 ] && break; sleep 0.1; done
second="$(grep GPX_FIRST_PRESENT "$OUT/dev.log" | sed -n 2p)"
if [ -n "$second" ]; then
  t2="$(echo "$second" | sed -E 's/.*"uptime_ns":([0-9]+).*/\1/')"
  ms=$(awk -v a="$t_edit" -v b="$t2" 'BEGIN{printf "%.1f", (b-a)/1e6}'); ok=true; reason=""
else ms=null; ok=false; reason="no restart (no second first frame) within 120 s after the native edit"; fi
watch_lines="$(grep -E 'dotnet watch|File (updated|changed)|[Rr]estart|[Bb]uild' "$OUT/dev.log" | sed -E 's/"/\x27/g' | tail -n 12 | tr '\n' '|' )"
cat > "$OUT/result.json" <<EOF
{"stamp":"$STAMP","ok":$ok,"dev_mode":"${mode:-hot reload}","edited":"$mfile","save_to_restarted_first_frame_ms":$ms,"reason":"$reason","renderer":"metal","window":"on screen, not activated","watch_output":"$watch_lines","log":"results/dx/native-watch-$STAMP/dev.log"}
EOF
cat "$OUT/result.json"
