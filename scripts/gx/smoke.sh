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
# No --renderer: test the packaged app's default lane (built-in Metal; Native AOT on macOS omits wgpu-native unless built with --wgpu on).
note "smoke: default renderer (metal)"
exec "$D" "$R" smoke --app "$ex" --no-package
