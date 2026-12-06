#!/usr/bin/env bash
# scripts/qa/run-repeat.sh --src <snapshot-dir> --mode jit|aot --n <N> [--out <dir>] [--suites "Core Render"] [--filter s]
# Repeats run-once.sh N times; each iteration takes the shared lock once (other lanes can interleave between iterations).
# Results: <out>/<mode>/iter-<i>/..., then summarize.py writes <out>/<mode>/summary.{md,json} with per-test flake rates.
# Default out: <main checkout>/results/Q/repeat-<stamp>.  Example (any host with a snapshot):
#   GPX_AGENT=Q scripts/qa/run-repeat.sh --src ../work/qa-src-X --mode jit --n 10
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
src="" mode=jit n=10 out="" suites=""
while [ $# -gt 0 ]; do
  case "$1" in
    --src) src="$2"; shift ;; --mode) mode="$2"; shift ;; --n) n="$2"; shift ;; --out) out="$2"; shift ;;
    --suites) suites="$2"; shift ;; --filter) export QA_FILTER="$2"; shift ;;
    *) qa_die "unknown option $1" ;;
  esac; shift
done
[ -n "$src" ] && [ -d "$src" ] || qa_die "--src <snapshot-dir> required"
src="$(cd "$src" && pwd)"
out="${out:-$QA_ROOT/results/Q/repeat-$(date -u +%Y%m%dT%H%M%SZ)}"
mkdir -p "$out/$mode"
[ -f "$src/QA-SNAPSHOT.txt" ] && cp "$src/QA-SNAPSHOT.txt" "$out/$mode/QA-SNAPSHOT.txt"
qa_note "repeat $mode x$n of $src -> $out/$mode"
for i in $(seq 1 "$n"); do
  qa_disk_gate >/dev/null
  # shellcheck disable=SC2086
  qa_locked "$QA_DIR/run-once.sh" "$src" "$mode" "$out/$mode/iter-$i" $suites
  if ! awk -F'\t' '$2 != "missing" {found=1} END {exit !found}' "$out/$mode/iter-$i/runs.tsv"; then
    qa_die "iteration $i: no test executable found in $src (build failed? see $src/qa-build-logs/)"
  fi
  fails=$(awk -F'\t' '$2 != "0"' "$out/$mode/iter-$i/runs.tsv" | cut -f1,2 | tr '\n' ' ')
  qa_note "iter $i/$n done; non-zero suites: ${fails:-none}"
done
/usr/bin/python3 "$QA_DIR/summarize.py" "$out/$mode" > /dev/null
qa_note "summary: $out/$mode/summary.md"
echo "$out/$mode"
