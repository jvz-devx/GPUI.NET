#!/usr/bin/env bash
# scripts/qa/run-once.sh <src-dir> <jit|aot> <out-dir> [suite-substring...]
# One iteration: runs every built test suite binary of <src-dir> once (TestKit protocol: --results <json>), with a per-suite
# timeout (QA_SUITE_TIMEOUT, default 300 s), GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 and a private pasteboard name, then checks for
# leftover processes and temp files. QA_EXTRA_DIRS="examples/WorkbenchUiTests ..." adds more TestKit-protocol executables
# (built by snapshot.sh --extra). GPX_TESTING_ARTIFACTS (lane T's Gpx.Testing) is pointed into <out-dir>/testing-artifacts. Writes <out-dir>/<Suite>.{json,log}, runs.tsv (suite rc seconds) and cleanup.txt.
# Call it through the lock (run-repeat.sh does): it launches windows/GPU work.
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
src="$1" mode="$2" out="$3"; shift 3
mkdir -p "$out"
source "$src/scripts/env.sh"     # DOTNET_ROOT for the framework-dependent Linux/Windows test hosts
export GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.qa.$$" GPX_TESTING_ARTIFACTS="$out/testing-artifacts"
marker="$out/.start-marker"; : > "$marker"; sleep 1
export QA_PIDS_FILE="$out/pids.txt"; : > "$QA_PIDS_FILE"
qa_host_json > "$out/host.json"
: > "$out/runs.tsv"
extra_dirs=(); for e in ${QA_EXTRA_DIRS:-}; do extra_dirs+=("$src/$e"); done
for t in "$src"/tests/*.Tests "$src"/tests/Gpx.Reliability ${extra_dirs[@]+"${extra_dirs[@]}"}; do
  n=$(basename "$t"); [ -d "$t" ] || continue
  if [ $# -gt 0 ]; then keep=0; for f in "$@"; do case "$n" in *"$f"*) keep=1 ;; esac; done; [ $keep = 1 ] || continue; fi
  if [ "$mode" = aot ]; then exe=$(ls -d "$src/artifacts/publish/$n"/release*/"$n" 2>/dev/null | head -n1)
  else exe=$(ls -d "$src/artifacts/bin/$n"/debug*/"$n" 2>/dev/null | head -n1); fi
  if [ -z "$exe" ] || [ ! -x "$exe" ]; then printf '%s\t%s\t%s\n' "$n" "missing" 0 >> "$out/runs.tsv"; continue; fi
  t0=$(date +%s)
  qa_timeout "${QA_SUITE_TIMEOUT:-300}" "$exe" --results "$out/$n.json" ${QA_FILTER:+--filter "$QA_FILTER"} > "$out/$n.log" 2>&1; rc=$?
  printf '%s\t%s\t%s\n' "$n" "$rc" "$(( $(date +%s) - t0 ))" >> "$out/runs.tsv"
done
sleep 1
qa_leftovers "$src/artifacts" "$QA_PIDS_FILE" "$marker" > "$out/cleanup.txt"
[ -s "$out/cleanup.txt" ] && qa_note "leftovers in $out/cleanup.txt" || true
exit 0
