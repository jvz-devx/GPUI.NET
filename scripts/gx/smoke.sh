#!/usr/bin/env bash
# ./gx smoke [Example] [--no-package]: package (unless --no-package) and launch the .app executable in the background with
# GPX_SELFTEST=1, a private pasteboard and GPX_NO_ACTIVATE=1; wait for exit (GPX_SMOKE_TIMEOUT, default 90 s, then kill);
# check exit code, GPX_FIRST_PRESENT renderer=metal, selftest.json steps, PNG captures (decoded: size, distinct colours),
# frontmost app unchanged, no leftover process. Evidence: results/smoke/<stamp>/ (smoke.json, process.log, app outputs).
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
ex="Workbench"; pkg=1; extra=()
while [ $# -gt 0 ]; do
  case "$1" in
    --no-package) pkg=0 ;;
    --renderer) extra+=(--renderer "$2"); shift ;;   # metal|wgpu: GPX_RENDERER for the launched app (default: the app's choice)
    -*) die "smoke: unknown option $1" ;;
    *) ex="$1" ;;
  esac; shift
done
if [ $pkg = 1 ]; then "$S/package.sh" "$ex" || die "package failed"; fi
"$D" build "$ROOT/bench/Gpx.BenchRunner/Gpx.BenchRunner.csproj" -c Release -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q \
  || die "bench driver build failed"
R="$ROOT/artifacts/bin/Gpx.BenchRunner/release/Gpx.BenchRunner.dll"
if [ ${#extra[@]} -gt 0 ]; then exec "$D" "$R" smoke --app "$ex" --no-package "${extra[@]}"; fi
# No --renderer: two passes when wgpu-native is fetched: 1) the app's default lane (built-in Metal), checked against the renderer
# the window really uses (GPX_DIAG); 2) an opt-in wgpu pass (GPX_RENDERER=wgpu). Exit 0 only if all run passes succeed.
wtag="$(tr -d '[:space:]' < "$ROOT/native/wgpu/revision")"
if [ -f "$ROOT/.tools/wgpu-native/$wtag/osx-arm64/.verified" ]; then
  note "smoke pass 1/2: default renderer (metal)"
  "$D" "$R" smoke --app "$ex" --no-package; rc1=$?
  sleep 1   # result dirs are stamped per second
  note "smoke pass 2/2: wgpu lane (GPX_RENDERER=wgpu)"
  "$D" "$R" smoke --app "$ex" --no-package --renderer wgpu; rc2=$?
  note "smoke $ex: default lane $([ $rc1 = 0 ] && echo PASS || echo FAIL), wgpu lane $([ $rc2 = 0 ] && echo PASS || echo FAIL)"
  [ $rc1 = 0 ] && [ $rc2 = 0 ]
else
  note "smoke pass 1/1: default renderer (metal; wgpu-native not fetched)"
  "$D" "$R" smoke --app "$ex" --no-package
fi
