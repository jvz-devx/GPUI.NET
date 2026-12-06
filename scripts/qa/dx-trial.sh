#!/usr/bin/env bash
# scripts/qa/dx-trial.sh <dest-dir>
# DX reproducibility: ./gx export of this checkout to <dest-dir>, then the documented quickstart (docs/QUICKSTART.md, macOS arm64)
# run from it with a minimal environment (env -i: HOME, USER, TMPDIR, PATH=/usr/bin:/bin:/usr/sbin:/sbin, LANG), timing every step:
#   1 bootstrap (pinned SDK download + SHA-512, wgpu-native fetch, restore, build Counter; --no-run)
#   2 doctor --no-probe
#   3 first window: Counter exe, background window (GPX_BACKGROUND=1, not activated), Metal renderer, until GPX_FIRST_PRESENT
#   4 same with the app's default renderer (wgpu), 30 s limit (wgpu may get no drawable for a covered window: recorded, not hidden)
#   5 "make your own app": examples/Hello/{Hello.csproj,Program.cs} extracted verbatim from QUICKSTART.md §3, ./gx run Hello
#     (background window, metal) until first frame
#   6 headless test: ./gx dotnet run --project examples/CounterTests (through the lock)
#   7 ./gx publish Hello (Native AOT, fails on IL/AOT warnings)   8 ./gx package Hello (.app + DMG)
# Results: <main checkout>/results/Q/dx-<stamp>/ (steps.tsv: step rc seconds, per-step logs). Network: builds.dotnet.microsoft.com,
# api.nuget.org, github.com. Refuses below 30 GiB free. Heavy steps share the main checkout's lock (GPX_LOCK_FILE).
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
dst="${1:-}"; [ -n "$dst" ] || qa_die "usage: dx-trial.sh <dest-dir>"
qa_note "disk free: $(qa_disk_gate) GiB"
OUT="$QA_ROOT/results/Q/dx-$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p "$OUT"
now() { perl -MTime::HiRes=time -e 'printf "%.3f", time'; }
MINENV=(env -i HOME="$HOME" USER="${USER:-$(id -un)}" LOGNAME="${USER:-$(id -un)}" TMPDIR="${TMPDIR:-/tmp}" PATH=/usr/bin:/bin:/usr/sbin:/sbin
        LANG=en_US.UTF-8 TERM=dumb GPX_AGENT="$GPX_AGENT" GPX_LOCK_FILE="$QA_LOCK" GPX_NO_ACTIVATE=1)
printf 'step\trc\tseconds\tnote\n' > "$OUT/steps.tsv"
run_step() { # name timeout cmd...
  local name="$1" to="$2"; shift 2
  local t; t=$(now)
  ( cd "$dst" && qa_timeout "$to" "${MINENV[@]}" "$@" ) > "$OUT/$name.log" 2>&1; local rc=$?
  printf '%s\t%s\t%s\t\n' "$name" "$rc" "$(awk -v a="$t" -v b="$(now)" 'BEGIN{printf "%.1f", b-a}')" >> "$OUT/steps.tsv"
  qa_note "$name rc=$rc"
  return $rc
}
# first_frame name timeout renderer exe-or-cmd...: runs until a GPX_FIRST_PRESENT line appears, then stops the app.
first_frame() {
  local name="$1" to="$2" rend="$3"; shift 3
  local t; t=$(now); local log="$OUT/$name.log"
  local extra=(GPX_TRACE_STARTUP=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.qa.dx.$$")
  [ "$rend" = default ] || extra+=(GPX_RENDERER="$rend")
  ( cd "$dst" && exec "${MINENV[@]}" "${extra[@]}" "$@" ) > "$log" 2>&1 &
  local pid=$! waited=0 found=0
  while kill -0 $pid 2>/dev/null && [ $waited -lt $((to * 10)) ]; do
    if grep -q GPX_FIRST_PRESENT "$log" 2>/dev/null; then found=1; break; fi
    sleep 0.1; waited=$((waited + 1))
  done
  grep -q GPX_FIRST_PRESENT "$log" 2>/dev/null && found=1
  local secs; secs=$(awk -v a="$t" -v b="$(now)" 'BEGIN{printf "%.1f", b-a}')
  pkill -TERM -P $pid 2>/dev/null; kill -TERM $pid 2>/dev/null; sleep 2
  pkill -KILL -f "$dst/artifacts/bin/" 2>/dev/null || true
  local line; line=$(grep -m1 GPX_FIRST_PRESENT "$log" | cut -c1-200)
  printf '%s\t%s\t%s\t%s\n' "$name" "$([ $found = 1 ] && echo 0 || echo 1)" "$secs" "${line:-no GPX_FIRST_PRESENT within ${to}s}" >> "$OUT/steps.tsv"
  qa_note "$name first frame: ${line:-none}"
}
t0=$(now)
"$QA_ROOT/gx" export "$dst" > "$OUT/0-export.log" 2>&1 || qa_die "export failed"
printf '0-export\t0\t%s\t%s\n' "$(awk -v a="$t0" -v b="$(now)" 'BEGIN{printf "%.1f", b-a}')" "$(tail -n2 "$OUT/0-export.log" | head -n1)" >> "$OUT/steps.tsv"
dst="$(cd "$dst" && pwd)"
run_step 1-bootstrap 3000 ./gx bootstrap --no-run || true
run_step 2-doctor 300 ./gx doctor --no-probe || true
cexe="$(ls -d "$dst/artifacts/bin/Counter"/debug*/Counter 2>/dev/null | head -n1)"
if [ -n "$cexe" ]; then
  first_frame 3-counter-first-frame-metal 60 metal "$dst/scripts/locked.sh" "$cexe"
  first_frame 4-counter-first-frame-default 30 default "$dst/scripts/locked.sh" "$cexe"
fi
mkdir -p "$dst/examples/Hello"
awk '/^`examples\/Hello\/Hello.csproj`:/{f=1;next} f&&/^```xml/{p=1;next} p&&/^```/{exit} p' "$dst/docs/QUICKSTART.md" > "$dst/examples/Hello/Hello.csproj"
awk '/^`examples\/Hello\/Program.cs`:/{f=1;next} f&&/^```csharp/{p=1;next} p&&/^```/{exit} p' "$dst/docs/QUICKSTART.md" > "$dst/examples/Hello/Program.cs"
cp "$dst/examples/Hello/Hello.csproj" "$dst/examples/Hello/Program.cs" "$OUT/" 2>/dev/null
first_frame 5-hello-run-first-frame-metal 600 metal ./gx run Hello
run_step 6-countertests 900 ./scripts/locked.sh ./gx dotnet run --project examples/CounterTests || true
run_step 7-publish-hello 1800 ./gx publish Hello || true
run_step 8-package-hello 1800 ./gx package Hello || true
cp -R "$dst/results/dx" "$OUT/bootstrap-record" 2>/dev/null || true
printf 'total\t-\t%s\t\n' "$(awk -v a="$t0" -v b="$(now)" 'BEGIN{printf "%.1f", b-a}')" >> "$OUT/steps.tsv"
du -sh "$dst" "$dst/.tools" "$dst/.cache" "$dst/artifacts" > "$OUT/disk.txt" 2>/dev/null
qa_note "dx trial done: $OUT/steps.tsv"
cat "$OUT/steps.tsv"
echo "$OUT"
