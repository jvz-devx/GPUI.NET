#!/usr/bin/env bash
# scripts/qa/testing-realwindow.sh <snapshot-dir> <N>: lane T's WorkbenchUiTests in --real-window mode (background window, never
# activated, private pasteboard) N times; records exit code, the frontmost app before/after, the general pasteboard changeCount
# before/after (read-only: NSPasteboard.changeCount, contents are never read) and metadata.json mode/active.
# Results: <main checkout>/results/Q/testing-realwindow-<stamp>/
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
src="$(cd "$1" && pwd)"; n="$2"
OUT="$QA_ROOT/results/Q/testing-realwindow-$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p "$OUT"
exe="$(ls -d "$src/artifacts/bin/WorkbenchUiTests"/debug*/WorkbenchUiTests | head -n1)"
pb() { /usr/bin/osascript -l JavaScript -e 'ObjC.import("AppKit"); $.NSPasteboard.generalPasteboard.changeCount' 2>/dev/null || echo "?"; }
front() { /usr/bin/osascript -l JavaScript -e 'ObjC.import("AppKit"); ObjC.unwrap($.NSWorkspace.sharedWorkspace.frontmostApplication.localizedName)' 2>/dev/null || echo "?"; }
printf 'run\trc\tsummary\tpb_before\tpb_after\tfront_before\tfront_after\n' > "$OUT/runs.tsv"
for i in $(seq 1 "$n"); do
  p0=$(pb); f0=$(front)
  GPX_LOCK_FILE="$QA_LOCK" "$src/scripts/locked.sh" /usr/bin/env GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.test.Q.$$" \
    GPX_TESTING_ARTIFACTS="$OUT/artifacts-$i" "$exe" --real-window --results "$OUT/run-$i.json" > "$OUT/run-$i.log" 2>&1; rc=$?
  p1=$(pb); f1=$(front)
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$i" "$rc" "$(grep -E '^== ' "$OUT/run-$i.log" | tail -n1)" "$p0" "$p1" "$f0" "$f1" >> "$OUT/runs.tsv"
done
grep -rhoE '"(mode|active)": *("[^"]*"|true|false)' "$OUT"/artifacts-*/ 2>/dev/null | sort | uniq -c > "$OUT/metadata-mode-active.txt"
cat "$OUT/runs.tsv" "$OUT/metadata-mode-active.txt"
echo "$OUT"
