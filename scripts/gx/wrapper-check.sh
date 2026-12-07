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

# ./gx test forces no-activation and a private pasteboard; scripts/dev.sh test keeps inherited values.
fake="$out/fake-dotnet"
printf '%s\n' '#!/usr/bin/env bash' 'echo "activate=$GPX_NO_ACTIVATE board=$GPX_PASTEBOARD_NAME args=$*"' > "$fake"
chmod +x "$fake"
for run in first second; do
  GPX_NO_ACTIVATE=0 GPX_PASTEBOARD_NAME=shared-board DOTNET="$fake" scripts/gx/test.sh --list > "$out/gx-$run.env"
  grep -Eq '^activate=1 board=dev\.scratch\.gpx\.test\.[0-9]+ ' "$out/gx-$run.env"
done
if [ "$(cut -d ' ' -f 2 "$out/gx-first.env")" = "$(cut -d ' ' -f 2 "$out/gx-second.env")" ]; then
  echo 'Separate gx test runs must use different private pasteboards' >&2; exit 1
fi
GPX_NO_ACTIVATE=0 GPX_PASTEBOARD_NAME=shared-board DOTNET="$fake" scripts/dev.sh test --list > "$out/dev.env"
grep -q '^activate=0 board=shared-board ' "$out/dev.env"

# Relative runner files and --results-dir resolve from the caller's directory, not the checkout.
root=$(pwd -P)
mkdir "$out/caller"
printf '%s\n' "$id" > "$out/caller/relative.only"
(cd "$out/caller" && "$root/scripts/gx/test.sh" --suite CounterTests --only relative.only --results relative.json --results-dir evidence)
jq -e --arg id "$id" 'length == 1 and .[0].name == $id' "$out/caller/relative.json" >/dev/null
cmp "$out/caller/relative.json" "$out/caller/evidence/CounterTests.json"
if [ -e relative.json ] || [ -e evidence ]; then echo 'Relative paths resolved from the checkout' >&2; exit 1; fi

# The direct driver keeps its disk preflight; the test wrapper never had one.
GPX_MIN_FREE_GIB=999999999 scripts/gx/test.sh --suite CounterTests --list --results-dir "$out/disk"
if GPX_MIN_FREE_GIB=999999999 "${DOTNET:-${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet}" run --file scripts/gx.cs -- test --suite CounterTests --list --results "$out/disk-direct" 2> "$out/disk-direct.err"; then
  echo 'Expected the direct driver to refuse an unattainable disk minimum' >&2; exit 1
fi
grep -q 'needs at least 999999999 GiB free' "$out/disk-direct.err"
echo 'Wrapper arguments, CPU limit, timeout, environment, caller paths, disk policy and evidence OK'
