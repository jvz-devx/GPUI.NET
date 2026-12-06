#!/usr/bin/env bash
# ./gx test: builds and runs every test executable (tests/*.Tests/<Name>.csproj, TestKit runner protocol:
# --results <file.json> [--filter s] [--list]). Writes results/tests/<stamp>/<Suite>.json + summary.json.
# Exit 1 if any suite fails, crashes, times out or does not build. Runs under the lock (./gx test).
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
OUT="$ROOT/results/tests/$STAMP"
mkdir -p "$OUT"
TIMEOUT="${GPX_TEST_TIMEOUT:-600}"
export GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.test.$$"
overall=0
summary="["
# tests/Gpx.Testing.Validation: lane TV's independent Gpx.Testing suite, headless here (its --real-window group is run separately).
for dir in "$ROOT"/tests/*.Tests "$ROOT"/tests/Gpx.Testing.Validation; do
  name="$(basename "$dir")"
  [ -f "$dir/$name.csproj" ] || continue
  note "build $name"
  t0=$(date +%s)
  if "$D" build "$dir/$name.csproj" -m:"$GPX_MAXCPU" -nodeReuse:false -v:q -nologo > "$OUT/$name.build.log" 2>&1; then
    exe="$(ls -d "$ROOT/artifacts/bin/$name"/debug*/"$name" 2>/dev/null | head -n1)"
    note "run $name"
    if [ -n "$exe" ] && [ -x "$exe" ]; then
      run_timeout "$TIMEOUT" "$exe" --results "$OUT/$name.json" "$@" > "$OUT/$name.log" 2>&1; rc=$?
    else
      run_timeout "$TIMEOUT" "$D" run --no-build --project "$dir/$name.csproj" -- --results "$OUT/$name.json" "$@" > "$OUT/$name.log" 2>&1; rc=$?
    fi
    tail -n 1 "$OUT/$name.log" >&2
    case $rc in 0) status=pass ;; 124) status=timeout ;; *) status=fail ;; esac
  else
    rc=-1; status=build_failed
    grep -E ' error ' "$OUT/$name.build.log" | sort -u | head -n 20 >&2
  fi
  secs=$(( $(date +%s) - t0 ))
  [ "$status" = pass ] || overall=1
  line="$(grep -E '^== ' "$OUT/$name.log" 2>/dev/null | tail -n1)"
  [ "$summary" = "[" ] || summary+=","
  summary+="{\"suite\":$(json_str "$name"),\"status\":\"$status\",\"exit_code\":$rc,\"seconds\":$secs,\"summary\":$(json_str "$line"),\"results\":$(json_str "results/tests/$STAMP/$name.json")}"
  note "$name: $status ($secs s)"
done
summary+="]"
printf '{"stamp":"%s","ok":%s,"suites":%s}\n' "$STAMP" "$([ $overall = 0 ] && echo true || echo false)" "$summary" > "$OUT/summary.json"
note "summary: results/tests/$STAMP/summary.json (overall $([ $overall = 0 ] && echo PASS || echo FAIL))"
exit $overall
