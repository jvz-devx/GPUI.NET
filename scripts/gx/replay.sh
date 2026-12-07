#!/usr/bin/env bash
# ./gx replay <fixture> | ./gx record <fixture>   (DX11; wrappers around agent C's input recorder, src/Gpx/Input/Recording.cs)
# A fixture (tests/fixtures/input/<name>.json, format "gpx-input-recording") is owned by the test that scripts and replays it.
# replay: finds the test suites whose sources name the fixture, builds them, runs only the tests matching it (--filter <name>):
#         the test replays the recording on the headless platform and compares final focus + re-recorded JSON with the file.
# record: runs only fixture-writing suites with --record-fixture; prints the diff against the previous file
#         (kept in results/replay/<stamp>/). Review the diff; the fixture's owner decides whether to keep it.
# Results: results/replay/<stamp>/{<suite>.json,<suite>.log,summary.json}; exit 1 when no test covers the fixture or one fails.
# Real-window recording (MacPlatform) needs RecordingOptions.AllowRealInput in the app; no app wires that to an env var yet.
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
D="${DOTNET:-$D}"
cd "$ROOT" || exit 1
mode="$1"; shift
[ $# -ge 1 ] || die "usage: ./gx $mode <fixture name or path> (fixtures: $(ls "$ROOT/tests/fixtures/input" 2>/dev/null | tr '\n' ' '))"
arg="$1"
name="$(basename "$arg" .json)"
fixture="$ROOT/tests/fixtures/input/$name.json"
[ -f "$fixture" ] || [ "$mode" = record ] || die "no fixture $fixture"
out="$ROOT/results/replay/$STAMP-$mode-$name"; mkdir -p "$out"
[ -f "$fixture" ] && cp "$fixture" "$out/before.json"
suites=()
for csproj in "$ROOT"/tests/*.Tests/*.csproj; do
  dir="$(dirname "$csproj")"
  suite="$(basename "$csproj" .csproj)"
  if [ "$mode" = record ]; then
    case "$suite" in Gpx.Input.Tests|Gpx.Kit.Tests) ;; *) continue ;; esac
  fi
  if grep -rqF "\"$name.json\"" "$dir" --include='*.cs'; then suites+=("$suite"); fi
done
[ ${#suites[@]} -gt 0 ] || die "no test under tests/*.Tests names \"$name.json\" (a fixture needs an owning test that scripts the scene)"
note "$mode $name: suites ${suites[*]}"
unset GPX_UPDATE_FIXTURES
record_args=()
[ "$mode" = record ] && record_args+=(--record-fixture)
status=0; json="["
for s in "${suites[@]}"; do
  project="$ROOT/tests/$s/$s.csproj"
  build_args=(-c Debug "-p:ArtifactsPath=${GPX_ARTIFACTS_PATH:-$ROOT/artifacts}")
  "$D" build "$project" "${build_args[@]}" -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q -clp:NoSummary > "$out/$s.build.log" 2>&1 \
    || { note "$s: build failed ($out/$s.build.log)"; status=1; json="$json{\"suite\":\"$s\",\"status\":\"build_failed\"},"; continue; }
  GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.replay.$$" \
    run_timeout 300 "$D" run --project "$project" "${build_args[@]}" --no-build -- --filter "$name" "${record_args[@]}" --results "$out/$s.json" > "$out/$s.log" 2>&1
  rc=$?
  n=$(grep -cE '^(PASS|FAIL) ' "$out/$s.log")
  grep -E '^(PASS|FAIL|SKIP) |^== ' "$out/$s.log"
  st=pass; [ $rc = 0 ] || st=fail; [ "$n" -gt 0 ] || st=no_tests
  [ $st = pass ] || status=1
  json="$json{\"suite\":\"$s\",\"status\":\"$st\",\"exit\":$rc,\"tests\":$n},"
done
json="${json%,}]"
changed=null
if [ "$mode" = record ]; then
  if [ -f "$out/before.json" ] && cmp -s "$out/before.json" "$fixture"; then changed=false; note "fixture unchanged"
  else changed=true; note "fixture changed:"; diff -u "$out/before.json" "$fixture" | head -80; fi
fi
printf '{"mode":"%s","fixture":"%s","stamp":"%s","suites":%s,"fixture_changed":%s,"ok":%s}\n' "$mode" "${fixture#$ROOT/}" "$STAMP" "$json" "$changed" \
  "$([ $status = 0 ] && echo true || echo false)" > "$out/summary.json"
note "$mode $name: $([ $status = 0 ] && echo OK || echo FAIL) -> ${out#$ROOT/}/summary.json"
exit $status
