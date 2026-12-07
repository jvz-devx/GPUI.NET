#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

out=$(mktemp -d)
echo "Wrapper check evidence: $out"
export GPX_MAXCPU=1 GPX_TEST_TIMEOUT=120
scripts/dev.sh test Gpx.Testing.Validation --real-window --list > "$out/real.list"
grep -q '^real-window/' "$out/real.list"
if grep -q 'Build succeeded' "$out/real.list"; then echo 'Build output leaked into the runner listing' >&2; exit 1; fi
scripts/gx/test.sh --suite Gpx.Testing.Validation --results-dir "$out/real" --real-window --list
grep -q '^real-window/' "$out/real/Gpx.Testing.Validation.log"

id='counter/the label re-renders after a state change'
printf '%s\n' "$id" > "$out/one test.only"
scripts/dev.sh test CounterTests --only "$out/one test.only" --results "$out/named results.json"
jq -e --arg id "$id" 'length == 1 and .[0].name == $id' "$out/named results.json" >/dev/null

scripts/gx/test.sh --suite CounterTests --filter 'the label re-renders' --results "$out/gx results.json" --results-dir "$out/evidence" 2> "$out/commands"
grep -q ' -m:1 ' "$out/commands"
test -s "$out/evidence/CounterTests.build.log"
cmp "$out/gx results.json" "$out/evidence/CounterTests.json"
jq -e '.ok and (.stamp | length > 0) and (.suites[0] | .status == "pass" and (.seconds | type == "number") and (.summary | startswith("== CounterTests:")) and (.results | endswith("/CounterTests.json")))' "$out/evidence/summary.json" >/dev/null

if GPX_TEST_TIMEOUT=0 scripts/gx/test.sh --suite CounterTests --list --results-dir "$out/timeout"; then
  echo 'Expected the zero-second timeout to fail' >&2; exit 1
fi
jq -e '(.ok | not) and (.suites[0] | .status == "timeout" and .exit_code == 124)' "$out/timeout/summary.json" >/dev/null
echo 'Wrapper arguments, CPU limit, timeout and evidence OK'
